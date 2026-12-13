using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using WinRT.Interop;
using Windows.Graphics;
using Windows.System;

namespace MhyunBox.Services;

public static class BlackScreenService
{
	private delegate nint KeyboardHookProc(int nCode, nint wParam, nint lParam);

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

	private static Window? _overlayWindow;

	private static AppWindow? _overlayAppWindow;

	private static Microsoft.UI.Dispatching.DispatcherQueue? _queue;

	private static Microsoft.UI.Dispatching.DispatcherQueueTimer? _fadeTimer;

	private static bool _active;

	private static bool _restoring;

	private static double _currentLevel = 1.0;

	private static readonly object Sync = new object();

	private const int OverlayMarginPx = 2;

	private static readonly List<GammaDisplay> GammaDisplays = new List<GammaDisplay>();

	private static readonly List<BrightnessDisplay> BrightnessDisplays = new List<BrightnessDisplay>();

	private static PhysicalMonitor[]? _physicalMonitors;

	private static KeyboardHookProc? _hookProc;

	private static nint _hookHandle;

	public static bool IsActive
	{
		get
		{
			lock (Sync)
			{
				return _active;
			}
		}
	}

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
		_queue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
		LogHelper.Force("[黑屏] 已进入黑屏（Esc 恢复）");
		try
		{
			CaptureDisplayState();
			LogHelper.Force($"[黑屏] 亮度控制：gamma 显示器 {GammaDisplays.Count} 块，DDC/CI 物理亮度显示器 {BrightnessDisplays.Count} 块");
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
		StartFade(0.02, restoring: false);
	}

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
		if (wasActive)
		{
			UninstallEscHook();
			LogHelper.Force("[黑屏] 正在恢复亮度并关闭黑幕");
			StartFade(1.0, restoring: true);
		}
	}

	private static void CreateOverlayWindow()
	{
		try
		{
			Window window = new Window();
			Border root = (Border)(window.Content = new Border
			{
				Background = new SolidColorBrush(Colors.Black),
				Child = new Grid
				{
					Background = new SolidColorBrush(Colors.Black),
					IsHitTestVisible = true
				}
			});
			root.KeyDown += Overlay_KeyDown;
			window.Closed += delegate
			{
				lock (Sync)
				{
					if (_active)
					{
						_active = false;
						_restoring = true;
					}
				}
				UninstallEscHook();
				RestoreGammaImmediate();
			};
			nint hwnd = WindowNative.GetWindowHandle(window);
			AppWindow appWindow = (_overlayAppWindow = AppWindow.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(hwnd)));
			_overlayWindow = window;
			if (appWindow.Presenter is OverlappedPresenter overlapped)
			{
				overlapped.SetBorderAndTitleBar(hasBorder: false, hasTitleBar: false);
				overlapped.IsResizable = false;
				overlapped.IsMaximizable = false;
				overlapped.IsMinimizable = false;
				overlapped.IsAlwaysOnTop = true;
			}
			SetWindowLongPtr(hwnd, -20, new IntPtr(((IntPtr)GetWindowLongPtr(hwnd, -20)).ToInt64() | 8 | 0x80));
			int x = GetSystemMetrics(76);
			int y = GetSystemMetrics(77);
			int w = GetSystemMetrics(78);
			int h = GetSystemMetrics(79);
			if (w <= 0 || h <= 0)
			{
				w = GetSystemMetrics(0);
				h = GetSystemMetrics(1);
				x = 0;
				y = 0;
			}
			x -= 2;
			y -= 2;
			w += 4;
			h += 4;
			appWindow.MoveAndResize(new RectInt32(x, y, w, h));
			SetWindowPos(hwnd, new IntPtr(-1), x, y, w, h, 4u);
			window.Activate();
			SetWindowPos(hwnd, new IntPtr(-1), 0, 0, 0, 0, 7u);
			root.Focus(FocusState.Programmatic);
			LogHelper.Log($"[黑屏] 黑幕窗口 {w}x{h} @ ({x},{y})（虚拟桌面外扩 {2}px）");
		}
		catch (Exception ex)
		{
			LogHelper.LogError(ex, "[黑屏] 创建黑幕窗口失败");
		}
	}

	private static void Overlay_KeyDown(object sender, KeyRoutedEventArgs e)
	{
		if (e.Key == VirtualKey.Escape)
		{
			e.Handled = true;
			Stop();
		}
	}

	private static void CloseOverlayWindow()
	{
		Window window;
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
			_queue?.TryEnqueue(() =>
			{
				try
				{
					window.Close();
				}
				catch
				{
				}
			});
		}
		catch
		{
		}
	}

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

	private static void CaptureGammaDisplays()
	{
		DisplayDeviceW info = new DisplayDeviceW
		{
			cb = Marshal.SizeOf<DisplayDeviceW>()
		};
		for (uint i = 0u; EnumDisplayDevicesW(IntPtr.Zero, i, ref info, 0u); i++)
		{
			if ((info.StateFlags & 1) == 0)
			{
				continue;
			}
			nint dc = CreateDCW("DISPLAY", info.DeviceName, null, IntPtr.Zero);
			if (dc != IntPtr.Zero)
			{
				GammaRamp ramp = CreateGammaRamp();
				if (GetDeviceGammaRamp(dc, ref ramp))
				{
					GammaDisplays.Add(new GammaDisplay
					{
						Name = info.DeviceName,
						Dc = dc,
						Original = ramp
					});
				}
				else
				{
					DeleteDC(dc);
				}
			}
		}
		if (GammaDisplays.Count != 0)
		{
			return;
		}
		nint dc2 = GetDC(IntPtr.Zero);
		if (dc2 != IntPtr.Zero)
		{
			GammaRamp ramp2 = CreateGammaRamp();
			if (GetDeviceGammaRamp(dc2, ref ramp2))
			{
				GammaDisplays.Add(new GammaDisplay
				{
					Name = "PRIMARY",
					Dc = dc2,
					Original = ramp2
				});
			}
			else
			{
				ReleaseDC(IntPtr.Zero, dc2);
			}
		}
	}

	private static void CapturePhysicalBrightness()
	{
		EnumMonitorsProc proc = EnumMonitorCallback;
		if (EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, proc, IntPtr.Zero))
		{
			GC.KeepAlive(proc);
		}
	}

	private static bool EnumMonitorCallback(nint hMonitor, nint hdcMonitor, ref Rect lprcMonitor, nint dwData)
	{
		uint count = 0u;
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
		PhysicalMonitor[] array = monitors;
		for (int i = 0; i < array.Length; i++)
		{
			PhysicalMonitor monitor = array[i];
			if (GetMonitorBrightness(monitor.Handle, out var min, out var current, out var max))
			{
				BrightnessDisplays.Add(new BrightnessDisplay
				{
					Handle = monitor.Handle,
					Min = min,
					Max = max,
					Original = current
				});
			}
		}
		return true;
	}

	private static void ApplyGamma(double level)
	{
		level = Math.Max(0.0, Math.Min(1.0, level));
		foreach (GammaDisplay display in GammaDisplays)
		{
			GammaRamp source = display.Original;
			GammaRamp ramp = CreateGammaRamp();
			for (int i = 0; i < 256; i++)
			{
				ramp.Red[i] = (ushort)Math.Min(65535.0, (double)(int)source.Red[i] * level);
				ramp.Green[i] = (ushort)Math.Min(65535.0, (double)(int)source.Green[i] * level);
				ramp.Blue[i] = (ushort)Math.Min(65535.0, (double)(int)source.Blue[i] * level);
			}
			if (SetDeviceGammaRamp(display.Dc, ref ramp))
			{
			}
		}
		foreach (BrightnessDisplay display2 in BrightnessDisplays)
		{
			uint value = (uint)((double)display2.Min + (double)(display2.Max - display2.Min) * level);
			SetMonitorBrightness(display2.Handle, Math.Max(display2.Min, Math.Min(display2.Max, value)));
		}
	}

	private static void RestoreGammaImmediate()
	{
		foreach (GammaDisplay display in GammaDisplays)
		{
			GammaRamp ramp = display.Original;
			try
			{
				SetDeviceGammaRamp(display.Dc, ref ramp);
			}
			catch
			{
			}
		}
		foreach (BrightnessDisplay display2 in BrightnessDisplays)
		{
			try
			{
				SetMonitorBrightness(display2.Handle, display2.Original);
			}
			catch
			{
			}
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
			catch
			{
			}
		}
		GammaDisplays.Clear();
	}

	private static void ReleaseBrightnessDevices()
	{
		PhysicalMonitor[] monitors = _physicalMonitors;
		_physicalMonitors = null;
		BrightnessDisplays.Clear();
		if (monitors == null || monitors.Length == 0)
		{
			return;
		}
		try
		{
			DestroyPhysicalMonitors((uint)monitors.Length, monitors);
		}
		catch
		{
		}
	}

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
		_fadeTimer.Interval = TimeSpan.FromMilliseconds(60.0);
		_fadeTimer.IsRepeating = true;
		double from = _currentLevel;
		int frame = 0;
		_fadeTimer.Tick += delegate
		{
			frame++;
			double num = Math.Min(1.0, (double)frame / 15.0);
			double num2 = num * num * (3.0 - 2.0 * num);
			_currentLevel = from + (target - from) * num2;
			ApplyGamma(_currentLevel);
			if (frame >= 15)
			{
				_fadeTimer?.Stop();
				FinishFade(restoring);
			}
		};
		_fadeTimer.Start();
	}

	private static void FinishFade(bool restoring)
	{
		if (restoring)
		{
			RestoreGammaImmediate();
			CloseOverlayWindow();
			lock (Sync)
			{
				_active = false;
				_restoring = false;
			}
			LogHelper.Force("[黑屏] 已恢复亮度并关闭黑幕");
		}
	}

	private static void InstallEscHook()
	{
		try
		{
			_hookProc = HookCallback;
			_hookHandle = SetWindowsHookEx(13, _hookProc, GetModuleHandle(IntPtr.Zero), 0u);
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
		if (nCode >= 0 && wParam == 256)
		{
			int vk = Marshal.ReadInt32(lParam);
			if (vk == 27 && IsActive)
			{
				_queue?.TryEnqueue(() =>
				{
					Stop();
				});
				return new IntPtr(1);
			}
		}
		return CallNextHookEx(_hookHandle, nCode, wParam, lParam);
	}

	[DllImport("gdi32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool GetDeviceGammaRamp(nint hdc, ref GammaRamp ramp);

	[DllImport("gdi32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool SetDeviceGammaRamp(nint hdc, ref GammaRamp ramp);

	[DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
	private static extern nint CreateDCW(string? lpszDriver, string? lpszDevice, string? lpszOutput, nint lpvInitData);

	[DllImport("gdi32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool DeleteDC(nint hdc);

	[DllImport("user32.dll")]
	private static extern nint GetDC(nint hWnd);

	[DllImport("user32.dll")]
	private static extern int ReleaseDC(nint hWnd, nint hDC);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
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
	private static extern bool DestroyPhysicalMonitors(uint dwPhysicalMonitorArraySize, [In][Out] PhysicalMonitor[] pPhysicalMonitorArray);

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
