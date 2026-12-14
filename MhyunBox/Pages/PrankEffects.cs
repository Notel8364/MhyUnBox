using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.Graphics;
using Windows.UI;

namespace MhyunBox.Pages;

public static class PrankEffects
{
	private struct POINT
	{
		public int X;

		public int Y;
	}

	private struct RECT
	{
		public int Left;

		public int Top;

		public int Right;

		public int Bottom;
	}

	private static DispatcherQueueTimer? _timer;

	private static Action? _onDone;

	private static Transform? _savedTransform;

	private static double _savedOpacity;

	private static PointInt32 _savedPos;

	private static SizeInt32 _savedSize;

	private static Border? _rainbowLayer;

	private const uint SwpNoZOrder = 4u;

	private const uint SwpNoActivate = 16u;

	public static bool IsPlaying => _timer != null;

	public static void FlyToCorners(Action? onDone = null)
	{
		MainWindow mw = GetWindow();
		if (mw == null || _timer != null)
		{
			onDone?.Invoke();
			return;
		}
		AppWindow aw = mw.GetAppWindow();
		Grid root = mw.GetRootGrid();
		if (aw == null || root == null)
		{
			onDone?.Invoke();
			return;
		}
		EnsureNormalState(aw);
		SaveState(root, aw);
		_onDone = onDone;
		ScaleTransform sc = new ScaleTransform();
		root.RenderTransform = new TransformGroup
		{
			Children = { (Transform)sc }
		};
		root.RenderTransformOrigin = new Point(0.5, 0.5);
		DisplayArea area = DisplayArea.Primary;
		RectInt32 work = area.WorkArea;
		int margin = 40;
		PointInt32[] corners = new PointInt32[4]
		{
			new PointInt32(work.X + margin, work.Y + margin),
			new PointInt32(work.X + work.Width - aw.Size.Width - margin, work.Y + margin),
			new PointInt32(work.X + margin, work.Y + work.Height - aw.Size.Height - margin),
			new PointInt32(work.X + work.Width - aw.Size.Width - margin, work.Y + work.Height - aw.Size.Height - margin)
		};
		Random rnd = new Random();
		int frames = 0;
		StartTimer(() =>
		{
			frames++;
			if (frames % 6 == 0)
			{
				PointInt32 pointInt = corners[rnd.Next(corners.Length)];
				try
				{
					MoveResizeWindow(aw, pointInt.X, pointInt.Y, aw.Size.Width, aw.Size.Height);
				}
				catch
				{
				}
			}
			double num = 0.72 + 0.28 * Math.Abs(Math.Sin((double)frames * 0.55));
			sc.ScaleX = num;
			sc.ScaleY = num;
			root.Opacity = 0.65 + 0.35 * Math.Abs(Math.Sin((double)frames * 0.9));
			if (frames >= 60)
			{
				Finish(root, aw);
			}
		}, TimeSpan.FromMilliseconds(28.0));
	}

	public static void RainbowPulse(Action? onDone = null)
	{
		MainWindow mw = GetWindow();
		if (mw == null || _timer != null)
		{
			onDone?.Invoke();
			return;
		}
		AppWindow aw = mw.GetAppWindow();
		Grid root = mw.GetRootGrid();
		if (root == null)
		{
			onDone?.Invoke();
			return;
		}
		if (aw != null)
		{
			EnsureNormalState(aw);
		}
		SaveState(root, aw);
		_onDone = onDone;
		ScaleTransform sc = new ScaleTransform();
		root.RenderTransform = new TransformGroup
		{
			Children = { (Transform)sc }
		};
		root.RenderTransformOrigin = new Point(0.5, 0.5);
		LinearGradientBrush brush = new LinearGradientBrush
		{
			StartPoint = new Point(0.0, 0.0),
			EndPoint = new Point(1.0, 1.0)
		};
		for (int i = 0; i < 7; i++)
		{
			brush.GradientStops.Add(new GradientStop
			{
				Offset = (double)i / 6.0,
				Color = HsvToRgb((double)i / 6.0 * 360.0, 1.0, 1.0)
			});
		}
		_rainbowLayer = new Border
		{
			Background = brush,
			Opacity = 0.55,
			IsHitTestVisible = false
		};
		root.Children.Add(_rainbowLayer);
		int baseW = _savedSize.Width;
		int baseH = _savedSize.Height;
		if (baseW <= 0 || baseH <= 0)
		{
			baseW = 1000;
			baseH = 680;
		}
		int frames = 0;
		StartTimer(() =>
		{
			frames++;
			for (int j = 0; j < brush.GradientStops.Count; j++)
			{
				double h = ((double)j / 6.0 * 360.0 + (double)frames * 6.0) % 360.0;
				brush.GradientStops[j].Color = HsvToRgb(h, 1.0, 1.0);
			}
			double num = 0.8 + 0.2 * Math.Sin((double)frames * 0.22);
			sc.ScaleX = num;
			sc.ScaleY = num;
			if (aw != null)
			{
				try
				{
					int num2 = (int)((double)baseW * num);
					int num3 = (int)((double)baseH * num);
					MoveResizeWindow(aw, _savedPos.X - (num2 - baseW) / 2, _savedPos.Y - (num3 - baseH) / 2, num2, num3);
				}
				catch
				{
				}
			}
			if (frames >= 70)
			{
				Finish(root, aw);
			}
		}, TimeSpan.FromMilliseconds(28.0));
	}

	public static void FlushDown(Action? onDone = null)
	{
		MainWindow mw = GetWindow();
		if (mw == null || _timer != null)
		{
			onDone?.Invoke();
			return;
		}
		AppWindow aw = mw.GetAppWindow();
		Grid root = mw.GetRootGrid();
		if (aw == null || root == null)
		{
			onDone?.Invoke();
			return;
		}
		EnsureNormalState(aw);
		SaveState(root, aw);
		_onDone = onDone;
		RotateTransform rot = new RotateTransform();
		TranslateTransform pos = new TranslateTransform();
		ScaleTransform scale = new ScaleTransform();
		root.RenderTransform = new TransformGroup
		{
			Children = 
			{
				(Transform)rot,
				(Transform)pos,
				(Transform)scale
			}
		};
		root.RenderTransformOrigin = new Point(0.5, 0.5);
		int frames = 0;
		StartTimer(() =>
		{
			frames++;
			double num = Math.Min(1.0, (double)frames / 66.0);
			double num2 = num * num;
			rot.Angle = 720.0 * num2;
			scale.ScaleX = 1.0 - 0.97 * num2;
			scale.ScaleY = 1.0 - 0.97 * num2;
			pos.Y = 220.0 * num2;
			root.Opacity = 1.0 - num2;
			if (frames >= 66)
			{
				try
				{
					MoveResizeWindow(aw, -30000, -30000, _savedSize.Width, _savedSize.Height);
				}
				catch
				{
				}
				DispatcherQueue.GetForCurrentThread().TryEnqueue(async () =>
				{
					await Task.Delay(1200);
					Finish(root, aw);
				});
				StopTimer();
			}
		}, TimeSpan.FromMilliseconds(28.0));
	}

	public static void FleeFromMouse(Action? onDone = null)
	{
		MainWindow mw = GetWindow();
		if (mw == null || _timer != null)
		{
			onDone?.Invoke();
			return;
		}
		AppWindow aw = mw.GetAppWindow();
		Grid root = mw.GetRootGrid();
		if (aw == null || root == null)
		{
			onDone?.Invoke();
			return;
		}
		EnsureNormalState(aw);
		SaveState(root, aw);
		_onDone = onDone;
		nint hwnd = IntPtr.Zero;
		try
		{
			hwnd = Win32Interop.GetWindowFromWindowId(aw.Id);
		}
		catch
		{
		}
		if (hwnd == IntPtr.Zero)
		{
			onDone?.Invoke();
			return;
		}
		RectInt32 work = DisplayArea.Primary.WorkArea;
		int frames = 0;
		StartTimer(() =>
		{
			frames++;
			try
			{
				if (!GetCursorPos(out var lpPoint) || !GetWindowRect(hwnd, out var lpRect))
				{
					return;
				}
				double num = (double)(lpRect.Left + lpRect.Right) / 2.0;
				double num2 = (double)(lpRect.Top + lpRect.Bottom) / 2.0;
				double num3 = num - (double)lpPoint.X;
				double num4 = num2 - (double)lpPoint.Y;
				double num5 = Math.Sqrt(num3 * num3 + num4 * num4);
				if (num5 > 0.001 && num5 < 420.0)
				{
					double num6 = (420.0 - num5) / 420.0 * 90.0;
					int val = (int)((double)lpRect.Left + num3 / num5 * num6);
					int val2 = (int)((double)lpRect.Top + num4 / num5 * num6);
					int num7 = lpRect.Right - lpRect.Left;
					int num8 = lpRect.Bottom - lpRect.Top;
					val = Math.Max(work.X - 40, Math.Min(val, work.X + work.Width - num7 + 40));
					val2 = Math.Max(work.Y - 40, Math.Min(val2, work.Y + work.Height - num8 + 40));
					MoveResizeWindow(aw, val, val2, num7, num8);
				}
			}
			catch
			{
			}
			if (frames >= 250)
			{
				Finish(root, aw);
			}
		}, TimeSpan.FromMilliseconds(28.0));
	}

	[DllImport("user32.dll")]
	private static extern bool GetCursorPos(out POINT lpPoint);

	[DllImport("user32.dll")]
	private static extern bool GetWindowRect(nint hWnd, out RECT lpRect);

	private static void EnsureNormalState(AppWindow aw)
	{
		try
		{
			if (aw.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Maximized } op)
			{
				op.Restore();
			}
		}
		catch
		{
		}
	}

	[DllImport("user32.dll", SetLastError = true)]
	private static extern bool SetWindowPos(nint hWnd, nint hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

	private static void MoveResizeWindow(AppWindow aw, int x, int y, int w, int h)
	{
		if (w > 0 && h > 0)
		{
			try
			{
				aw.Resize(new SizeInt32(w, h));
			}
			catch
			{
			}
		}
		try
		{
			aw.Move(new PointInt32(x, y));
		}
		catch
		{
		}
		try
		{
			nint hwnd = Win32Interop.GetWindowFromWindowId(aw.Id);
			if (hwnd != IntPtr.Zero)
			{
				SetWindowPos(hwnd, IntPtr.Zero, x, y, w, h, 20u);
			}
		}
		catch
		{
		}
	}

	private static MainWindow? GetWindow()
	{
		try
		{
			return MainWindow.Instance;
		}
		catch
		{
			return null;
		}
	}

	private static void SaveState(Grid root, AppWindow? aw)
	{
		_savedTransform = root.RenderTransform;
		_savedOpacity = root.Opacity;
		if (aw != null)
		{
			try
			{
				_savedPos = aw.Position;
				_savedSize = aw.Size;
			}
			catch
			{
			}
		}
	}

	private static void Finish(Grid root, AppWindow? aw)
	{
		StopTimer();
		if (_rainbowLayer != null)
		{
			try
			{
				root.Children.Remove(_rainbowLayer);
			}
			catch
			{
			}
			_rainbowLayer = null;
		}
		root.RenderTransform = _savedTransform;
		root.Opacity = _savedOpacity;
		if (aw != null)
		{
			try
			{
				MoveResizeWindow(aw, _savedPos.X, _savedPos.Y, _savedSize.Width, _savedSize.Height);
			}
			catch
			{
			}
		}
		Action done = _onDone;
		_onDone = null;
		done?.Invoke();
	}

	private static void StartTimer(Action tick, TimeSpan interval)
	{
		StopTimer();
		_timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
		_timer.Interval = interval;
		_timer.Tick += delegate
		{
			try
			{
				tick();
			}
			catch
			{
				StopTimer();
			}
		};
		_timer.Start();
	}

	private static void StopTimer()
	{
		try
		{
			_timer?.Stop();
		}
		catch
		{
		}
		_timer = null;
	}

	private static Color HsvToRgb(double h, double s, double v)
	{
		h = (h % 360.0 + 360.0) % 360.0;
		double c = v * s;
		double x = c * (1.0 - Math.Abs(h / 60.0 % 2.0 - 1.0));
		double m = v - c;
		double r = 0.0;
		double g = 0.0;
		double b = 0.0;
		if (h < 60.0)
		{
			r = c;
			g = x;
		}
		else if (h < 120.0)
		{
			r = x;
			g = c;
		}
		else if (h < 180.0)
		{
			g = c;
			b = x;
		}
		else if (h < 240.0)
		{
			g = x;
			b = c;
		}
		else if (h < 300.0)
		{
			r = x;
			b = c;
		}
		else
		{
			r = c;
			b = x;
		}
		return Color.FromArgb(byte.MaxValue, (byte)((r + m) * 255.0), (byte)((g + m) * 255.0), (byte)((b + m) * 255.0));
	}
}
