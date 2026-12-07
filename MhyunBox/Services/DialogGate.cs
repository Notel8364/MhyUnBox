using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using WinRT.Interop;
using Windows.UI;

namespace MhyunBox.Services;

public static class DialogGate
{
	private static readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);

	private static bool _dialogVisible;

	private const int HTCAPTION = 2;

	private const uint WM_NCLBUTTONDOWN = 161u;

	public static bool IsDialogVisible => _dialogVisible;

	/// <summary>
	/// 修复登录环境等低频高风险操作前调用：若上一次弹窗异常退出，锁可能没还回来，
	/// 表现为点按钮没反应。这里只在确实没有可见弹窗时释放残留门控。
	/// </summary>
	public static void ResetStaleGate()
	{
		if (_dialogVisible)
		{
			return;
		}
		while (_gate.CurrentCount == 0)
		{
			try { _gate.Release(); } catch (SemaphoreFullException) { break; }
		}
	}

	/// <summary>弹窗跟随主窗口主题（避免深色程序界面弹出白底对话框）。</summary>
	public static void ApplyTheme(ContentDialog dialog)
	{
		try
		{
			if (dialog == null)
			{
				return;
			}
			ElementTheme theme = MainWindow.Instance?.AppElementTheme ?? ElementTheme.Default;
			dialog.RequestedTheme = theme;
			// 弹窗必须实色：原先只在深色时刷半透明卡片色，浅色/透明主题下弹窗沿用
			// 系统的 Acrylic 画笔，在壁纸/视频背景上被穿透。这里按当前主题刷不透明底色。
			Color surface = MhyunBox.Services.ThemeHelper.DialogSurfaceColor();
			dialog.Background = new SolidColorBrush(surface);
			// 黑底深色主题下弹窗进一步刷纯黑，与左侧导航栏一致。
			MhyunBox.Services.ThemeHelper.ApplyBlackDialogSurface(dialog);
		}
		catch (Exception ex)
		{
			LogHelper.DebugError(ex, "[弹窗] 应用主题失败");
		}
	}
	public static async Task<ContentDialogResult> ShowAsync(ContentDialog dialog)
	{
		if (!await _gate.WaitAsync(TimeSpan.FromSeconds(5.0)))
		{
			LogHelper.LogError(new TimeoutException("DialogGate 门控等待超时（可能有弹窗未正常关闭）"), "弹窗打开失败");
			MainWindow.Instance?.ShowToast("弹窗打开异常，请重试", false);
		}
		try
		{
			_dialogVisible = true;
			try
			{
				ApplyTheme(dialog);
				return await dialog.ShowAsync();
			}
			// HResult 是 int（0x8000FFFF 这类在 int 里是负数），直接和 uint 常量比较永远不成立，
			// 导致这条「弹窗宿主已销毁」的兜底从来没生效过；先转成无符号再比。
			catch (COMException ex) when (unchecked((uint)ex.HResult) == 2147483673u)
			{
				return ContentDialogResult.None;
			}
			catch (Exception ex)
			{
				LogHelper.LogError(ex, "弹窗显示失败");
				MainWindow.Instance?.ShowToast("弹窗打开失败：" + ex.Message, false);
				return ContentDialogResult.None;
			}
			finally
			{
				_dialogVisible = false;
			}
		}
		finally
		{
			try
			{
				_gate.Release();
			}
			catch (SemaphoreFullException)
			{
			}
		}
	}

	public static FrameworkElement CreateDragBar(string hint = "按住此处拖动窗口")
	{
		Grid bar = new Grid
		{
			Height = 32.0,
			Background = new SolidColorBrush(Color.FromArgb(30, 128, 128, 128)),
			CornerRadius = new CornerRadius(6.0),
			VerticalAlignment = VerticalAlignment.Top
		};
		bar.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = GridLength.Auto
		});
		bar.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = new GridLength(1.0, GridUnitType.Star)
		});
		TextBlock textBlock = new TextBlock
		{
			Text = "≡",
			FontSize = 16.0,
			VerticalAlignment = VerticalAlignment.Center,
			Margin = new Thickness(10.0, 0.0, 6.0, 0.0),
			Opacity = 0.7
		};
		Grid.SetColumn(textBlock, 0);
		bar.Children.Add(textBlock);
		TextBlock textBlock2 = new TextBlock
		{
			Text = hint,
			FontSize = 12.0,
			VerticalAlignment = VerticalAlignment.Center,
			HorizontalAlignment = HorizontalAlignment.Center,
			Opacity = 0.55
		};
		Grid.SetColumn(textBlock2, 1);
		bar.Children.Add(textBlock2);
		bool dragging = false;
		bar.AddHandler(UIElement.PointerPressedEvent, (PointerEventHandler)delegate(object sender, PointerRoutedEventArgs e)
		{
			if (!dragging && e.GetCurrentPoint(bar).Properties.IsLeftButtonPressed)
			{
				nint num = MainWindowHandle();
				if (num != IntPtr.Zero)
				{
					dragging = true;
					SendMessageW(num, 161u, 2, IntPtr.Zero);
					dragging = false;
				}
			}
		}, handledEventsToo: true);
		PointerEventHandler handler = delegate
		{
			dragging = false;
		};
		bar.AddHandler(UIElement.PointerReleasedEvent, handler, handledEventsToo: true);
		bar.AddHandler(UIElement.PointerCanceledEvent, handler, handledEventsToo: true);
		bar.Unloaded += delegate
		{
			dragging = false;
		};
		return bar;
	}

	private static nint MainWindowHandle()
	{
		try
		{
			if (MainWindow.Instance != null)
			{
				return WindowNative.GetWindowHandle(MainWindow.Instance);
			}
		}
		catch
		{
		}
		return IntPtr.Zero;
	}

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern nint SendMessageW(nint hWnd, uint msg, nint wParam, nint lParam);
}
