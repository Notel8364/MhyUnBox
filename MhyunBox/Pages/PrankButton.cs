using System;
using System.Threading.Tasks;
using MhyunBox.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace MhyunBox.Pages;

public sealed partial class PrankButton : UserControl
{
	private readonly Button _btn;

	private readonly TranslateTransform _pos = new TranslateTransform();

	private readonly ScaleTransform _scale = new ScaleTransform();

	private readonly DispatcherQueueTimer _timer;

	private readonly Random _rnd = new Random();

	private double _x;

	private double _y;

	private double _vx;

	private double _vy;

	private double _mouseDx;

	private double _mouseDy;

	private bool _mouseInside;

	private double _traveled;

	private int _tauntStage;

	private bool _gaveUp;

	private int _surrenderCount;

	private bool _warned;

	private Grid? _stage;

	private Grid? _root;

	private bool _rootHooked;

	private DateTime _lastTick = DateTime.UtcNow;

	private static readonly string[] Taunts = new string[6] { "⚠ 不要点击", "说 了 别 点", "你追不上的 :)", "还在点？", "放弃抵抗吧", "真的…别点…" };

	private static readonly string[] Hints = new string[4] { "放弃吧，点右下角也追不上我的。", "看到没？我可是会跑的。", "这里建议放弃追逐呢.jpg", "我永远会在你手指到不了的地方等着你……" };

	public bool HasSurrendered => _gaveUp;

	public event Action? Surrendered;

	public PrankButton()
	{
		_btn = new Button
		{
			Content = Taunts[0],
			MinWidth = 108.0,
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top
		};
		TransformGroup group = new TransformGroup
		{
			Children = 
			{
				(Transform)_pos,
				(Transform)_scale
			}
		};
		_btn.RenderTransform = group;
		_btn.RenderTransformOrigin = new Point(0.5, 0.5);
		_btn.Click += OnClick;
		Grid stage = new Grid
		{
			Width = 320.0,
			Height = 120.0
		};
		stage.Children.Add(_btn);
		Content = stage;
		_stage = stage;
		Unloaded += (object sender, RoutedEventArgs e) =>
		{
			_timer?.Stop();
			UnhookRoot();
		};
		Loaded += (object sender, RoutedEventArgs e) =>
		{
			HookRoot();
			if (!_gaveUp)
			{
				_timer?.Start();
			}
		};
		_timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
		_timer.Interval = TimeSpan.FromMilliseconds(16.0);
		_timer.Tick += OnTick;
		_timer.Start();
	}

	private void HookRoot()
	{
		if (_rootHooked)
		{
			return;
		}
		try
		{
			Grid root = MainWindow.Instance?.GetRootGrid();
			if (root != null)
			{
				_root = root;
				_root.PointerMoved += OnRootPointerMoved;
				_rootHooked = true;
			}
		}
		catch
		{
		}
	}

	private void UnhookRoot()
	{
		try
		{
			if (_root != null && _rootHooked)
			{
				_root.PointerMoved -= OnRootPointerMoved;
			}
		}
		catch
		{
		}
		_root = null;
		_rootHooked = false;
	}

	private void OnRootPointerMoved(object sender, PointerRoutedEventArgs e)
	{
		if (_gaveUp || _root == null)
		{
			return;
		}
		try
		{
			Point pRoot = e.GetCurrentPoint(_root).Position;
			Point p = _root.TransformToVisual(this).TransformPoint(pRoot);
			_mouseInside = true;
			double cx = _x + _btn.ActualWidth / 2.0;
			double cy = _y + _btn.ActualHeight / 2.0;
			_mouseDx = cx - p.X;
			_mouseDy = cy - p.Y;
		}
		catch
		{
		}
	}

	private void OnTick(object sender, object e)
	{
		if (_gaveUp)
		{
			return;
		}
		DateTime now = DateTime.UtcNow;
		double dt = Math.Min(0.05, (now - _lastTick).TotalSeconds);
		_lastTick = now;
		if (dt <= 0.0)
		{
			return;
		}
		double dist = Math.Sqrt(_mouseDx * _mouseDx + _mouseDy * _mouseDy);
		if (_mouseInside && dist < 300.0 && dist > 0.001)
		{
			double force = (300.0 - dist) / 300.0;
			force *= force * 2600.0;
			_vx += _mouseDx / dist * force * dt;
			_vy += _mouseDy / dist * force * dt;
		}
		_vx *= 0.9;
		_vy *= 0.9;
		double speed = Math.Sqrt(_vx * _vx + _vy * _vy);
		if (speed < 0.5)
		{
			_vx = 0.0;
			_vy = 0.0;
			speed = 0.0;
		}
		_x += _vx * dt;
		_y += _vy * dt;
		double maxX = 320.0 - _btn.ActualWidth;
		double maxY = 120.0 - _btn.ActualHeight;
		if (maxX < 0.0)
		{
			maxX = 0.0;
		}
		if (maxY < 0.0)
		{
			maxY = 0.0;
		}
		if (_x < 0.0)
		{
			_x = 0.0;
			_vx = Math.Abs(_vx) * 0.8;
		}
		else if (_x > maxX)
		{
			_x = maxX;
			_vx = 0.0 - Math.Abs(_vx) * 0.8;
		}
		if (_y < 0.0)
		{
			_y = 0.0;
			_vy = Math.Abs(_vy) * 0.8;
		}
		else if (_y > maxY)
		{
			_y = maxY;
			_vy = 0.0 - Math.Abs(_vy) * 0.8;
		}
		_pos.X = _x;
		_pos.Y = _y;
		if (_stage != null)
		{
			double want = 120.0 + Math.Min(600.0, _traveled / 6.0);
			if (Math.Abs(_stage.Height - want) > 4.0)
			{
				_stage.Height = want;
			}
		}
		double sv = Math.Min(60.0, speed);
		double nx = ((speed > 0.001) ? Math.Abs(_vx / speed) : 0.0);
		double ny = ((speed > 0.001) ? Math.Abs(_vy / speed) : 0.0);
		_scale.ScaleX = Clamp(1.0 - (nx - ny) * (sv / 160.0), 0.2, 1.8);
		_scale.ScaleY = Clamp(1.0 - (ny - nx) * (sv / 100.0), 0.2, 1.8);
		_traveled += speed * dt;
		int stage = (int)(_traveled / 900.0);
		if (stage != _tauntStage && stage < Taunts.Length)
		{
			_tauntStage = stage;
			_btn.Content = Taunts[_tauntStage];
		}
	}

	private async void OnClick(object sender, RoutedEventArgs e)
	{
		if (!_warned)
		{
			if (!(await ShowEpilepsyWarningAsync()))
			{
				_btn.Content = "明智的选择";
				return;
			}
			_warned = true;
		}
		if (_gaveUp)
		{
			PrankEffectsNext();
			return;
		}
		_gaveUp = true;
		_surrenderCount = 0;
		_timer.Stop();
		_vx = 0.0;
		_vy = 0.0;
		_x = 0.0;
		_y = 0.0;
		_pos.X = 0.0;
		_pos.Y = 0.0;
		_scale.ScaleX = 1.0;
		_scale.ScaleY = 1.0;
		_btn.Content = "…你偏要点是吧";
		Shake();
		Surrendered?.Invoke();
	}

	private async Task<bool> ShowEpilepsyWarningAsync()
	{
		try
		{
			TextBlock body = new TextBlock
			{
				Text = "⚠ 光敏性癫痫警告\n\n接下来的效果包含：窗口快速闪烁、高速旋转、剧烈缩放与彩虹强色变化。\n\n如果你或身边的人有光敏性癫痫、眩晕、偏头痛史，请**不要继续**。\n效果仅持续数秒，窗口会自动还原，不会影响程序本身。",
				TextWrapping = TextWrapping.Wrap,
				FontSize = 13.0
			};
			ContentDialog dlg = new ContentDialog
			{
				Title = "⚠ 光敏性癫痫警告",
				Content = body,
				PrimaryButtonText = "我已知晓，继续",
				CloseButtonText = "算了",
				DefaultButton = ContentDialogButton.Close,
				XamlRoot = XamlRoot
			};
			return await DialogGate.ShowAsync(dlg) == ContentDialogResult.Primary;
		}
		catch
		{
			return true;
		}
	}

	private void PrankEffectsNext()
	{
		try
		{
			if (PrankEffects.IsPlaying)
			{
				_btn.Content = "等会儿…";
				return;
			}
			_surrenderCount++;
			switch (_surrenderCount % 4)
			{
			case 1:
				_btn.Content = "抓不住我吧~";
				PrankEffects.FlyToCorners(() =>
				{
					_btn.Content = "回来啦";
				});
				break;
			case 2:
				_btn.Content = "彩虹时间！";
				PrankEffects.RainbowPulse(() =>
				{
					_btn.Content = "回来啦";
				});
				break;
			case 3:
				_btn.Content = "被冲走了…";
				PrankEffects.FlushDown(() =>
				{
					_btn.Content = "又转回来了";
				});
				break;
			default:
				_btn.Content = "整个窗口也躲你";
				PrankEffects.FleeFromMouse(() =>
				{
					_btn.Content = "躲累了";
				});
				break;
			}
		}
		catch
		{
		}
	}

	private void Reset()
	{
		_gaveUp = false;
		_vx = 0.0;
		_vy = 0.0;
		_x = 0.0;
		_y = 0.0;
		_pos.X = 0.0;
		_pos.Y = 0.0;
		_scale.ScaleX = 1.0;
		_scale.ScaleY = 1.0;
		_traveled = 0.0;
		_tauntStage = 0;
		_btn.Content = Taunts[0];
		if (_stage != null)
		{
			_stage.Height = 120.0;
		}
		_lastTick = DateTime.UtcNow;
		_timer.Start();
	}

	private async void Shake()
	{
		for (int i = 0; i < 6; i++)
		{
			_pos.X = ((i % 2 == 0) ? 4.0 : (-4.0));
			await Task.Delay(28);
		}
		_pos.X = 0.0;
	}

	private static double Clamp(double v, double lo, double hi)
	{
		if (v < lo)
		{
			return lo;
		}
		return (v > hi) ? hi : v;
	}
}
