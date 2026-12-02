using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using WinRT.Interop;

namespace MhyunBox.Services;

/// <summary>
/// 黑屏(Esc)：给所有显示器盖一层纯黑置顶窗口，后台进程与服务照常运行。
/// 同时用 GDI 伽马斜坡把屏幕亮度平滑压到最低并记住原值，Esc 时平滑恢复并撤掉黑幕。
///
/// 设计要点：
/// 1) 窗口定位到虚拟桌面（可为负坐标，覆盖多显示器），WS_EX_TOPMOST + 无边框 + 不激活；
/// 2) 亮度走 gdi32!SetDeviceGammaRamp（伽马压暗，对所有显示器/远程桌面都有效），
///    不用 WMI WmiMonitorBrightness（外接显示器普遍不支持）；
/// 3) 原伽马斜坡常驻内存，Esc 恢复时按原曲线回写，不依赖用户手动记亮度；
/// 4) 全局 WH_KEYBOARD_LL 钩子捕获 Esc——黑幕窗口覆盖全屏后其他窗口拿不到焦点，
///    只靠窗口 KeyDown 会在焦点漂移时失效。
/// </summary>
public static class BlackScreenService
{
	private static Window? _overlayWindow;
	private static AppWindow? _overlayAppWindow;
	private static DispatcherQueue? _queue;
	private static DispatcherQueueTimer? _fadeTimer;
	private static bool _active;
	private static bool _restoring;
	private static double _currentLevel = 1.0;
	private static readonly object Sync = new object();

	// 黑幕外扩：虚拟桌面边缘/任务栏接缝处经常留 1px 亮边，统一外扩 2px
	private const int OverlayMarginPx = 2;

	// 每块显示器的原始伽马斜坡；GDI 的 GetDC(IntPtr.Zero) 只覆盖主屏，多屏必须逐屏抓
	private static readonly List<GammaDisplay> GammaDisplays = new List<GammaDisplay>();

	// DDC/CI 物理亮度（显示器支持时）；gamma 在部分显卡/远程桌面上会被忽略，这里做真实亮度双保险
	private static readonly List<BrightnessDisplay> BrightnessDisplays = new List<BrightnessDisplay>();
	private static PhysicalMonitor[]? _physicalMonitors;

	/// <summary>黑幕是否处于活动状态。</summary>
	public static bool IsActive
	{
		get { lock (Sync) { return _active; } }
	}

	/// <summary>进入黑屏：建全屏黑幕 + 平滑压暗 + 安装 Esc 钩子。</summary>
	public static void Start()
	{
		lock (Sync)
		{
			if (_active)
			{
				return;
			}
			_active = true;
			_restoring = false;
		}
		_queue = DispatcherQueue.GetForCurrentThread();
		LogHelper.Force("[黑屏] 已进入黑屏（Esc 恢复）");
		try
		{
			CaptureDisplayState();
			LogHelper.Force(
				$"[黑屏] 亮度控制：gamma 显示器 {GammaDisplays.Count} 块，DDC/CI 物理亮度显示器 {BrightnessDisplays.Count} 块"
			);
			if (GammaDisplays.Count == 0 && BrightnessDisplays.Count == 0)
			{
				LogHelper.Force("[黑屏] 当前驱动未提供可调亮度接口，依靠不透明黑幕覆盖实现全黑");
			}
		}
		catch (Exception ex)
		{
			LogHelper.DebugError(ex, "[黑屏] 读取原始亮度/伽马失败，仅使用黑幕覆盖");
		}
		_queue?.TryEnqueue(CreateOverlayWindow);
		InstallEscHook();
		StartFade(target: 0.02, restoring: false);
	}

	/// <summary>退出黑屏：平滑恢复原亮度 + 撤掉黑幕 + 卸载 Esc 钩子。</summary>
	public static void Stop()
	{
		bool wasActive;
		lock (Sync)
		{
			wasActive = _active;
			if (!_active || _restoring)
			{
				return;
			}
			_restoring = true;
		}
		if (!wasActive)
		{
			return;
		}
		UninstallEscHook();
		LogHelper.Force("[黑屏] 正在恢复亮度并关闭黑幕");
		StartFade(target: 1.0, restoring: true);
	}

	// ---------- 窗口 ----------

	private static void CreateOverlayWindow()
	{
		try
		{
			Window window = new Window();
			Border root = new Border
			{
				Background = new SolidColorBrush(Colors.Black),
				Child = new Grid
				{
					Background = new SolidColorBrush(Colors.Black),
					IsHitTestVisible = true
				}
			};
			window.Content = root;
			root.KeyDown += Overlay_KeyDown;
			window.Closed += delegate
			{
				lock (Sync)
				{
					if (_active)
					{
						// 窗口被外部关闭时也要恢复亮度，避免屏幕永久压暗
						_active = false;
						_restoring = true;
					}
				}
				UninstallEscHook();
				RestoreGammaImmediate();
			};

			nint hwnd = WindowNative.GetWindowHandle(window);
			AppWindow appWindow = AppWindow.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(hwnd));
			_overlayAppWindow = appWindow;
			_overlayWindow = window;

			// 无边框、不可缩放、置顶，且不让任务栏/Alt-Tab 显示这个黑幕窗口
			if (appWindow.Presenter is OverlappedPresenter overlapped)
			{
				overlapped.SetBorderAndTitleBar(false, false);
				overlapped.IsResizable = false;
				overlapped.IsMaximizable = false;
				overlapped.IsMinimizable = false;
				overlapped.IsAlwaysOnTop = true;
			}
			nint exStyle = GetWindowLongPtr(hwnd, -20); // GWL_EXSTYLE
			SetWindowLongPtr(hwnd, -20, new nint(exStyle.ToInt64() | 0x00000008L /*WS_EX_TOPMOST*/ | 0x00000080L /*WS_EX_TOOLWINDOW*/));

			// 虚拟桌面坐标：多显示器时左上角可能为负，必须覆盖整块虚拟桌面；外扩 2px 消除边缘亮缝
			int x = GetSystemMetrics(76);  // SM_XVIRTUALSCREEN
			int y = GetSystemMetrics(77);  // SM_YVIRTUALSCREEN
			int w = GetSystemMetrics(78);  // SM_CXVIRTUALSCREEN
			int h = GetSystemMetrics(79);  // SM_CYVIRTUALSCREEN
			if (w <= 0 || h <= 0)
			{
				w = GetSystemMetrics(0);   // SM_CXSCREEN
				h = GetSystemMetrics(1);   // SM_CYSCREEN
				x = 0;
				y = 0;
			}
			x -= OverlayMarginPx;
			y -= OverlayMarginPx;
			w += OverlayMarginPx * 2;
			h += OverlayMarginPx * 2;
			appWindow.MoveAndResize(new Windows.Graphics.RectInt32(x, y, w, h));
			// 显式 HWND_TOPMOST 且不带 SWP_NOZORDER，确保黑幕压过任务栏/其它置顶窗口
			SetWindowPos(hwnd, new nint(-1), x, y, w, h, 0x0004 /*SWP_NOACTIVATE*/);
			window.Activate();
			SetWindowPos(hwnd, new nint(-1), 0, 0, 0, 0, 0x0004 | 0x0001 | 0x0002 /*NOACTIVATE|NOMOVE|NOSIZE*/);
			root.Focus(FocusState.Programmatic);
			LogHelper.Log($"[黑屏] 黑幕窗口 {w}x{h} @ ({x},{y})（虚拟桌面外扩 {OverlayMarginPx}px）");
		}
		catch (Exception ex)
		{
			LogHelper.LogError(ex, "[黑屏] 创建黑幕窗口失败");
		}
	}

	private static void Overlay_KeyDown(object sender, KeyRoutedEventArgs e)
	{
		if (e.Key == Windows.System.VirtualKey.Escape)
		{
			e.Handled = true;
			Stop();
		}
	}

	private static void CloseOverlayWindow()
	{
		Window? window;
		lock (Sync)
		{
			window = _overlayWindow;
			_overlayWindow = null;
			_overlayAppWindow = null;
		}
		if (window == null)
		{
			return;
		}
		try
		{
			_queue?.TryEnqueue(delegate
			{
				try { window.Close(); } catch { }
			});
		}
		catch
		{
		}
	}

	// ---------- 亮度（逐屏 GDI 伽马 + DDC/CI 物理亮度双保险） ----------

	private static void CaptureDisplayState()
	{
		ReleaseBrightnessDevices();
		ReleaseGammaDisplays();
		CaptureGammaDisplays();
		CapturePhysicalBrightness();
	}

	private static GammaRamp CreateGammaRamp()
	{
		return new GammaRamp
		{
			Red = new ushort[256],
			Green = new ushort[256],
			Blue = new ushort[256]
		};
	}

	/// <summary>
	/// 逐屏抓 gamma：GetDC(IntPtr.Zero) 只有主屏，多显示器时副屏亮度不会变。
	/// 数组必须先分配，default(GammaRamp) 传给 SetDeviceGammaRamp 会因为 ByValArray 空指针失败。
	/// </summary>
	private static void CaptureGammaDisplays()
	{
		DisplayDeviceW info = new DisplayDeviceW { cb = Marshal.SizeOf<DisplayDeviceW>() };
		for (uint i = 0; EnumDisplayDevicesW(nint.Zero, i, ref info, 0); i++)
		{
			if ((info.StateFlags & 0x00000001u /*DISPLAY_DEVICE_ACTIVE*/) == 0)
			{
				continue;
			}
			nint dc = CreateDCW("DISPLAY", info.DeviceName, null, IntPtr.Zero);
			if (dc == IntPtr.Zero)
			{
				continue;
			}
			GammaRamp ramp = CreateGammaRamp();
			if (GetDeviceGammaRamp(dc, ref ramp))
			{
				GammaDisplays.Add(new GammaDisplay { Name = info.DeviceName, Dc = dc, Original = ramp });
			}
			else
			{
				DeleteDC(dc);
			}
		}
		if (GammaDisplays.Count == 0)
		{
			// 枚举 DC 失败时退回主屏 GetDC；仍保留数组分配，避免老代码里的空指针问题
			nint dc = GetDC(IntPtr.Zero);
			if (dc != IntPtr.Zero)
			{
				GammaRamp ramp = CreateGammaRamp();
				if (GetDeviceGammaRamp(dc, ref ramp))
				{
					GammaDisplays.Add(new GammaDisplay { Name = "PRIMARY", Dc = dc, Original = ramp });
				}
				else
				{
					ReleaseDC(IntPtr.Zero, dc);
				}
			}
		}
	}

	/// <summary>
	/// DDC/CI 物理亮度：gamma 在部分显卡驱动/远程桌面/多屏环境下会被忽略，
	/// 直接改显示器背光才能兑现「亮度调最低」。不支持的显示器自动跳过。
	/// </summary>
	private static void CapturePhysicalBrightness()
	{
		EnumMonitorsProc proc = EnumMonitorCallback;
		if (!EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, proc, IntPtr.Zero))
		{
			return;
		}
		GC.KeepAlive(proc);
	}

	private static bool EnumMonitorCallback(nint hMonitor, nint hdcMonitor, ref Rect lprcMonitor, nint dwData)
	{
		uint count = 0;
		if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMonitor, out count) || count == 0)
		{
			return true;
		}
		PhysicalMonitor[] monitors = new PhysicalMonitor[count];
		if (!GetPhysicalMonitorsFromHMONITOR(hMonitor, count, monitors))
		{
			return true;
		}
		_physicalMonitors = monitors;
		foreach (PhysicalMonitor monitor in monitors)
		{
			if (!GetMonitorBrightness(monitor.Handle, out uint min, out uint current, out uint max))
			{
				continue;
			}
			BrightnessDisplays.Add(new BrightnessDisplay
			{
				Handle = monitor.Handle,
				Min = min,
				Max = max,
				Original = current
			});
		}
		return true;
	}

	/// <summary>按 level 缩放原始伽马曲线并改物理背光：level=1 原样，level→0 最低。</summary>
	private static void ApplyGamma(double level)
	{
		level = Math.Max(0.0, Math.Min(1.0, level));
		foreach (GammaDisplay display in GammaDisplays)
		{
			GammaRamp source = display.Original;
			GammaRamp ramp = CreateGammaRamp();
			for (int i = 0; i < 256; i++)
			{
				ramp.Red[i] = (ushort)Math.Min(65535, source.Red[i] * level);
				ramp.Green[i] = (ushort)Math.Min(65535, source.Green[i] * level);
				ramp.Blue[i] = (ushort)Math.Min(65535, source.Blue[i] * level);
			}
			if (!SetDeviceGammaRamp(display.Dc, ref ramp))
			{
				continue;
			}
		}
		foreach (BrightnessDisplay display in BrightnessDisplays)
		{
			uint value = (uint)(display.Min + (display.Max - display.Min) * level);
			SetMonitorBrightness(display.Handle, Math.Max(display.Min, Math.Min(display.Max, value)));
		}
	}

	private static void RestoreGammaImmediate()
	{
		foreach (GammaDisplay display in GammaDisplays)
		{
			GammaRamp ramp = display.Original;
			try { SetDeviceGammaRamp(display.Dc, ref ramp); } catch { }
		}
		foreach (BrightnessDisplay display in BrightnessDisplays)
		{
			try { SetMonitorBrightness(display.Handle, display.Original); } catch { }
		}
		_currentLevel = 1.0;
		ReleaseBrightnessDevices();
		ReleaseGammaDisplays();
	}

	private static void ReleaseGammaDisplays()
	{
		foreach (GammaDisplay display in GammaDisplays)
		{
			try
			{
				if (display.Name == "PRIMARY")
				{
					ReleaseDC(IntPtr.Zero, display.Dc);
				}
				else
				{
					DeleteDC(display.Dc);
				}
			}
			catch { }
		}
		GammaDisplays.Clear();
	}

	private static void ReleaseBrightnessDevices()
	{
		PhysicalMonitor[]? monitors = _physicalMonitors;
		_physicalMonitors = null;
		BrightnessDisplays.Clear();
		if (monitors == null || monitors.Length == 0)
		{
			return;
		}
		try { DestroyPhysicalMonitors((uint)monitors.Length, monitors); } catch { }
	}

	/// <summary>用 DispatcherQueueTimer 做约 900ms 的线性亮度过渡（60ms 一帧）。</summary>
	private static void StartFade(double target, bool restoring)
	{
		_fadeTimer?.Stop();
		_fadeTimer = _queue?.CreateTimer();
		if (_fadeTimer == null)
		{
			ApplyGamma(target);
			FinishFade(restoring);
			return;
		}
		_fadeTimer.Interval = TimeSpan.FromMilliseconds(60);
		_fadeTimer.IsRepeating = true;
		double from = _currentLevel;
		int frame = 0;
		const int TotalFrames = 15;
		_fadeTimer.Tick += delegate
		{
			frame++;
			double t = Math.Min(1.0, (double)frame / TotalFrames);
			// 缓入缓出，避免亮度突变刺眼
			double eased = t * t * (3.0 - 2.0 * t);
			_currentLevel = from + (target - from) * eased;
			ApplyGamma(_currentLevel);
			if (frame >= TotalFrames)
			{
				_fadeTimer?.Stop();
				FinishFade(restoring);
			}
		};
		_fadeTimer.Start();
	}

	private static void FinishFade(bool restoring)
	{
		if (!restoring)
		{
			return;
		}
		RestoreGammaImmediate();
		CloseOverlayWindow();
		lock (Sync)
		{
			_active = false;
			_restoring = false;
		}
		LogHelper.Force("[黑屏] 已恢复亮度并关闭黑幕");
	}

	// ---------- 全局 Esc 钩子 ----------

	private delegate nint KeyboardHookProc(int nCode, nint wParam, nint lParam);

	private static KeyboardHookProc? _hookProc;
	private static nint _hookHandle;

	private static void InstallEscHook()
	{
		try
		{
			_hookProc = HookCallback;
			_hookHandle = SetWindowsHookEx(13 /*WH_KEYBOARD_LL*/, _hookProc, GetModuleHandle(IntPtr.Zero), 0);
			if (_hookHandle == IntPtr.Zero)
			{
				LogHelper.Log("[黑屏] Esc 全局钩子安装失败，黑幕窗口仍可用窗口内 Esc 恢复");
			}
		}
		catch (Exception ex)
		{
			LogHelper.DebugError(ex, "[黑屏] 安装 Esc 钩子异常");
		}
	}

	private static void UninstallEscHook()
	{
		try
		{
			if (_hookHandle != IntPtr.Zero)
			{
				UnhookWindowsHookEx(_hookHandle);
				_hookHandle = IntPtr.Zero;
			}
			_hookProc = null;
		}
		catch
		{
		}
	}

	private static nint HookCallback(int nCode, nint wParam, nint lParam)
	{
		if (nCode >= 0 && wParam == (nint)0x0100 /*WM_KEYDOWN*/)
		{
			int vk = Marshal.ReadInt32(lParam);
			if (vk == 0x1B /*VK_ESCAPE*/ && IsActive)
			{
				// 钩子回调不在 UI 线程，必须 marshal 到 DispatcherQueue
				_queue?.TryEnqueue(delegate { Stop(); });
				return new nint(1); // 吞掉 Esc，避免同时触发设置页快捷键
			}
		}
		return CallNextHookEx(_hookHandle, nCode, wParam, lParam);
	}

	// ---------- P/Invoke ----------

	private sealed class GammaDisplay
	{
		public string Name = "";
		public nint Dc;
		public GammaRamp Original;
	}

	private sealed class BrightnessDisplay
	{
		public nint Handle;
		public uint Min;
		public uint Max;
		public uint Original;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct GammaRamp
	{
		[MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)]
		public ushort[] Red;

		[MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)]
		public ushort[] Green;

		[MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)]
		public ushort[] Blue;
	}

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct DisplayDeviceW
	{
		public int cb;

		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
		public string DeviceName;

		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
		public string DeviceString;

		public uint StateFlags;

		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
		public string DeviceID;

		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
		public string DeviceKey;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct Rect
	{
		public int Left;
		public int Top;
		public int Right;
		public int Bottom;
	}

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct PhysicalMonitor
	{
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
		public string Description;

		public nint Handle;
	}

	private delegate bool EnumMonitorsProc(nint hMonitor, nint hdcMonitor, ref Rect lprcMonitor, nint dwData);

	[DllImport("gdi32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool GetDeviceGammaRamp(nint hdc, ref GammaRamp ramp);

	[DllImport("gdi32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool SetDeviceGammaRamp(nint hdc, ref GammaRamp ramp);

	[DllImport("gdi32.dll", EntryPoint = "CreateDCW", CharSet = CharSet.Unicode)]
	private static extern nint CreateDCW(string? lpszDriver, string? lpszDevice, string? lpszOutput, nint lpvInitData);

	[DllImport("gdi32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool DeleteDC(nint hdc);

	[DllImport("user32.dll")]
	private static extern nint GetDC(nint hWnd);

	[DllImport("user32.dll")]
	private static extern int ReleaseDC(nint hWnd, nint hDC);

	[DllImport("user32.dll", EntryPoint = "EnumDisplayDevicesW", CharSet = CharSet.Unicode)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool EnumDisplayDevicesW(nint lpDevice, uint iDevNum, ref DisplayDeviceW lpDisplayDevice, uint dwFlags);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool EnumDisplayMonitors(nint hdc, nint lprcClip, EnumMonitorsProc lpfnEnum, nint dwData);

	[DllImport("dxva2.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(nint hMonitor, out uint pdwNumberOfPhysicalMonitors);

	[DllImport("dxva2.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool GetPhysicalMonitorsFromHMONITOR(nint hMonitor, uint dwPhysicalMonitorArraySize, [Out] PhysicalMonitor[] pPhysicalMonitorArray);

	[DllImport("dxva2.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool DestroyPhysicalMonitors(uint dwPhysicalMonitorArraySize, [In, Out] PhysicalMonitor[] pPhysicalMonitorArray);

	[DllImport("dxva2.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool GetMonitorBrightness(nint hMonitor, out uint pdwMinimumBrightness, out uint pdwCurrentBrightness, out uint pdwMaximumBrightness);

	[DllImport("dxva2.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool SetMonitorBrightness(nint hMonitor, uint dwNewBrightness);

	[DllImport("user32.dll")]
	private static extern nint SetWindowsHookEx(int idHook, KeyboardHookProc lpfn, nint hMod, uint dwThreadId);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool UnhookWindowsHookEx(nint hHook);

	[DllImport("user32.dll")]
	private static extern nint CallNextHookEx(nint hHook, int nCode, nint wParam, nint lParam);

	[DllImport("kernel32.dll", CharSet = CharSet.Auto)]
	private static extern nint GetModuleHandle(nint lpModuleName);

	[DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
	private static extern nint GetWindowLongPtr(nint hWnd, int nIndex);

	[DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
	private static extern nint SetWindowLongPtr(nint hWnd, int nIndex, nint dwNewLong);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool SetWindowPos(nint hWnd, nint hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

	[DllImport("user32.dll")]
	private static extern int GetSystemMetrics(int nIndex);
}
