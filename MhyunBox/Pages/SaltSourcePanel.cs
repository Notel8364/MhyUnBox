using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using MhyunBox.Services;
using MhyunBox.Settings;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI;

namespace MhyunBox.Pages;

public sealed partial class SaltSourcePanel : StackPanel
{
	private readonly Microsoft.UI.Dispatching.DispatcherQueue _queue;

	private TextBox _saltBox;

	private TextBox _versionBox;

	private TextBlock _saltFeedback;

	private TextBox _alaneBox;

	private TextBlock _alaneFeedback;

	private TextBox _auth404Box;

	private TextBox _auth404UserBox;

	private Button _auth404LoginButton;

	private PasswordBox _auth404PassBox;

	private TextBlock _auth404Feedback;

	private ComboBox _hwidModeBox;

	private string? _lastLauncherExe;

	private TextBlock _officialStatusText;

	private TextBlock _overallStatusText;

	private TextBlock _compareText;

	private Button _watchBtn;

	private Button _memScanBtn;

	private Button _memStopBtn;

	private ComboBox _memSecondsBox;

	private TextBlock _memStatusText;

	private TextBox _blacklistAddBox;

	private TextBlock _blacklistCountText;

	private Button _memLogBtn;

	private StackPanel _memCandidates;

	private StackPanel _memCandidateRows;

	private CancellationTokenSource _memScanCts;

	private Button _captureBtn;

	private Button _captureStopBtn;

	private ComboBox _captureSecondsBox;

	private TextBlock _captureText;

	private Button _fetchButton;

	private Border _card;

	public SaltSourcePanel()
	{
		_queue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
		Orientation = Orientation.Vertical;
		Spacing = 12.0;
		Margin = new Thickness(0.0, 12.0, 0.0, 24.0);
		try
		{
			ActivationService.StateChanged += OnActivationChanged;
		}
		catch
		{
		}
		Unloaded += OnUnloaded;
		RebuildForActivation();
	}

	private void RebuildForActivation()
	{
		Children.Clear();
		if (!ActivationService.IsActivated)
		{
			Children.Add(new TextBlock
			{
				Text = "盐值与版本：未激活，无法使用。请先在首页右侧「代理入口 / 激活」输入卡密激活。",
				FontSize = 12.0,
				Opacity = 0.85,
				TextWrapping = TextWrapping.Wrap,
				Margin = new Thickness(0.0, 12.0, 0.0, 12.0)
			});
			return;
		}
		Build();
		LoadFromSettings();
		try
		{
			CrcSaltSourceManager.StateChanged += OnSourceStateChanged;
		}
		catch
		{
		}
	}

	private void OnActivationChanged()
	{
		try
		{
			_queue.TryEnqueue(RebuildForActivation);
		}
		catch
		{
		}
	}

	private void Build()
	{
		Border card = new Border
		{
			Background = TryThemeBrush("CardBackgroundFillColorDefaultBrush"),
			BorderBrush = TryThemeBrush("CardStrokeColorDefaultBrush"),
			BorderThickness = new Thickness(1.0),
			CornerRadius = new CornerRadius(12.0),
			Padding = new Thickness(20.0)
		};
		if (_card != null)
		{
			_card.ActualThemeChanged -= Card_ActualThemeChanged;
		}
		_card = card;
		card.ActualThemeChanged += Card_ActualThemeChanged;
		StackPanel root = new StackPanel
		{
			Spacing = 10.0
		};
		root.Children.Add(new TextBlock
		{
			Text = "盐值与版本（CrcSalt 获取）",
			FontSize = 14.0,
			FontWeight = FontWeights.SemiBold
		});
		root.Children.Add(new TextBlock
		{
			Text = "优先级链：手输盐值 → Alane（首位，不被覆盖）→ 404授权服（三层Fernet）→ 网易官方DLL（控制端口索取）。进游戏报 status=0x11（盐值对不上/版本号不对）时自动切换到下一个源重试；地址不可用自动回退之前可用地址。",
			FontSize = 12.0,
			Opacity = 0.8,
			TextWrapping = TextWrapping.Wrap
		});
		root.Children.Add(SectionHeader("当前盐值 / 启动器版本"));
		Grid saltGrid = new Grid
		{
			ColumnSpacing = 8.0
		};
		saltGrid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = new GridLength(280.0)
		});
		saltGrid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = new GridLength(150.0)
		});
		saltGrid.ColumnDefinitions.Add(new ColumnDefinition());
		_saltBox = new TextBox
		{
			PlaceholderText = "32 位十六进制盐值（留空=自动获取）",
			MaxLength = 32
		};
		SetColumn(_saltBox, 0);
		_versionBox = new TextBox
		{
			PlaceholderText = "启动器版本",
			MaxLength = 24
		};
		SetColumn(_versionBox, 1);
		Button saveBtn = new Button
		{
			Content = "保存并启用"
		};
		saveBtn.Click += SaveSalt_Click;
		SetColumn(saveBtn, 2);
		saltGrid.Children.Add(_saltBox);
		saltGrid.Children.Add(_versionBox);
		saltGrid.Children.Add(saveBtn);
		root.Children.Add(saltGrid);
		_saltFeedback = FeedbackText();
		root.Children.Add(_saltFeedback);
		root.Children.Add(SectionHeader("Alane 盐值请求地址（首位）"));
		_alaneBox = new TextBox
		{
			PlaceholderText = "http://191.40.41.220/api/crc_salt.txt"
		};
		_alaneBox.LostFocus += AlaneBox_LostFocus;
		root.Children.Add(_alaneBox);
		_alaneFeedback = FeedbackText();
		root.Children.Add(_alaneFeedback);
		root.Children.Add(SectionHeader("404盐值请求"));
		_auth404Box = new TextBox
		{
			PlaceholderText = "https://404.xthdx.wiki（备用 http://39.105.154.212:6669 自动回退）"
		};
		_auth404Box.LostFocus += Auth404Box_LostFocus;
		root.Children.Add(_auth404Box);
		Grid loginGrid = new Grid
		{
			ColumnSpacing = 8.0,
			Margin = new Thickness(0.0, 4.0, 0.0, 0.0)
		};
		loginGrid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = new GridLength(160.0)
		});
		loginGrid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = new GridLength(160.0)
		});
		loginGrid.ColumnDefinitions.Add(new ColumnDefinition());
		_auth404UserBox = new TextBox
		{
			PlaceholderText = "404 账号（回车 → 密码）"
		};
		_auth404UserBox.KeyDown += Auth404UserBox_KeyDown;
		SetColumn(_auth404UserBox, 0);
		_auth404PassBox = new PasswordBox
		{
			PlaceholderText = "密码（回车 → 登录）"
		};
		_auth404PassBox.KeyDown += Auth404PassBox_KeyDown;
		SetColumn(_auth404PassBox, 1);
		Button loginBtn = new Button
		{
			Content = "登录 404"
		};
		loginBtn.Click += Auth404Login_Click;
		_auth404LoginButton = loginBtn;
		SetColumn(loginBtn, 2);
		loginGrid.Children.Add(_auth404UserBox);
		loginGrid.Children.Add(_auth404PassBox);
		loginGrid.Children.Add(loginBtn);
		root.Children.Add(loginGrid);
		_auth404Feedback = FeedbackText();
		root.Children.Add(_auth404Feedback);
		Grid hwidGrid = new Grid
		{
			ColumnSpacing = 8.0
		};
		hwidGrid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = GridLength.Auto
		});
		hwidGrid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = new GridLength(150.0)
		});
		hwidGrid.ColumnDefinitions.Add(new ColumnDefinition());
		hwidGrid.Children.Add(new TextBlock
		{
			Text = "HWID 设备限制解除：",
			VerticalAlignment = VerticalAlignment.Center,
			FontSize = 12.0
		});
		_hwidModeBox = new ComboBox
		{
			SelectedIndex = 0
		};
		ThemeHelper.SolidComboPopup(_hwidModeBox);
		_hwidModeBox.Items.Add(new ComboBoxItem
		{
			Content = "真实 HWID"
		});
		_hwidModeBox.Items.Add(new ComboBoxItem
		{
			Content = "按账号伪装(推荐)"
		});
		_hwidModeBox.Items.Add(new ComboBoxItem
		{
			Content = "每次随机"
		});
		_hwidModeBox.Items.Add(new ComboBoxItem
		{
			Content = "固定值"
		});
		_hwidModeBox.SelectionChanged += HwidMode_SelectionChanged;
		SetColumn(_hwidModeBox, 1);
		hwidGrid.Children.Add(_hwidModeBox);
		root.Children.Add(hwidGrid);
		root.Children.Add(new TextBlock
		{
			Text = "官方 HWID=sha256(\"404-launcher-machine-guid-v2|\"+MachineGuid)。伪装/随机模式向服务端呈现虚拟设备指纹，绕过按设备的绑定与数量限制；伪装模式同一账号保持同一虚拟设备，避免设备数暴涨。",
			FontSize = 12.0,
			Opacity = 0.8,
			TextWrapping = TextWrapping.Wrap
		});
		root.Children.Add(SectionHeader("网易官方启动器（DLL 逆向索取，无效）"));
		Button officialBtn = new Button
		{
			Content = "一键：平台→启动器→取盐"
		};
		officialBtn.Click += OfficialOneClick_Click;
		ToolTipService.SetToolTip(officialBtn, "游戏已在跑就直接取盐；否则依次拉起发烧游戏平台与我的世界启动器");
		root.Children.Add(officialBtn);
		_watchBtn = new Button
		{
			Content = "守候+抓包取盐（先点我，再去启动游戏）"
		};
		_watchBtn.Click += WatchOfficial_Click;
		ToolTipService.SetToolTip(_watchBtn, "同时做两件事：守候抢连 + 抓全回环流量。点完马上去启动游戏；即使抢连失败，也能从抓到的真实报文里看到游戏发的登录帧");
		root.Children.Add(_watchBtn);
		_officialStatusText = new TextBlock
		{
			Text = "尚未扫描",
			FontSize = 12.0,
			Opacity = 0.85,
			TextWrapping = TextWrapping.Wrap
		};
		root.Children.Add(_officialStatusText);
		root.Children.Add(SectionHeader("内存扫盐值（推荐 · 需下载网易发烧我的世界启动器启动游戏）"));
		root.Children.Add(new TextBlock
		{
			Text = "※ 推荐优先用内存扫描取盐值：网易启动器普遍会掉线（一般只能存活 2~3 分钟），但这段时间**足够扫到盐值**——只要游戏已经完全进入服务器、角色可以活动，就立刻点「开始扫描」。还在加载/排队阶段扫到的不算。",
			FontSize = 12.0,
			Opacity = 0.85,
			TextWrapping = TextWrapping.Wrap,
			Foreground = new SolidColorBrush(Color.FromArgb(byte.MaxValue, byte.MaxValue, 183, 77)),
			Margin = new Thickness(0.0, 0.0, 0.0, 4.0)
		});
		StackPanel memBar = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Spacing = 8.0
		};
		_memScanBtn = new Button
		{
			Content = "开始扫描",
			MinWidth = 96.0
		};
		_memScanBtn.Click += MemScan_Click;
		ToolTipService.SetToolTip(_memScanBtn, "扫描正在运行的 javaw.exe 内存，找 byte[16] 形态的 CrcSalt（不需要开调试模式）");
		_memStopBtn = new Button
		{
			Content = "停止",
			MinWidth = 64.0,
			IsEnabled = false
		};
		_memStopBtn.Click += MemStop_Click;
		ToolTipService.SetToolTip(_memStopBtn, "立即中止扫描并输出已扫到的部分");
		_memSecondsBox = new ComboBox
		{
			MinWidth = 108.0
		};
		ThemeHelper.SolidComboPopup(_memSecondsBox);
		_memLogBtn = new Button
		{
			Content = "打开扫描日志",
			MinWidth = 116.0
		};
		_memLogBtn.Click += OpenMemLog_Click;
		ToolTipService.SetToolTip(_memLogBtn, "打开最近一次内存扫描保存的候选清单");
		memBar.Children.Add(_memScanBtn);
		memBar.Children.Add(_memStopBtn);
		memBar.Children.Add(_memSecondsBox);
		memBar.Children.Add(_memLogBtn);
		root.Children.Add(memBar);
		_memStatusText = new TextBlock
		{
			Text = "",
			FontSize = 12.0,
			TextWrapping = TextWrapping.Wrap,
			Margin = new Thickness(0.0, 4.0, 0.0, 0.0)
		};
		root.Children.Add(_memStatusText);
		_memCandidates = new StackPanel
		{
			Spacing = 4.0,
			Margin = new Thickness(0.0, 6.0, 0.0, 0.0)
		};
		root.Children.Add(_memCandidates);
		root.Children.Add(new TextBlock
		{
			Text = "盐值名单：扫出来的候选会先过这里。用途是**没有 Alane/404 可对比时**，把这些候选逐个拿去进服试，试过了不好使就加进来排除掉，下次不再试。",
			FontSize = 12.0,
			Opacity = 0.8,
			TextWrapping = TextWrapping.Wrap,
			Margin = new Thickness(0.0, 6.0, 0.0, 0.0)
		});
		StackPanel blBar = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Spacing = 8.0,
			Margin = new Thickness(0.0, 4.0, 0.0, 0.0)
		};
		_blacklistAddBox = new TextBox
		{
			PlaceholderText = "粘贴 32 位盐值后按回车加入名单",
			MinWidth = 250.0
		};
		_blacklistAddBox.KeyDown += BlacklistAddBox_KeyDown;
		Button blOpenBtn = new Button
		{
			Content = "查看名单",
			MinWidth = 92.0
		};
		blOpenBtn.Click += OpenBlacklist_Click;
		ToolTipService.SetToolTip(blOpenBtn, "打开名单弹窗：只显示首尾几位，可逐条删除");
		_blacklistCountText = new TextBlock
		{
			Text = "共 0 条",
			FontSize = 12.0,
			Opacity = 0.8,
			VerticalAlignment = VerticalAlignment.Center
		};
		blBar.Children.Add(_blacklistAddBox);
		blBar.Children.Add(blOpenBtn);
		blBar.Children.Add(_blacklistCountText);
		root.Children.Add(blBar);
		root.Children.Add(new TextBlock
		{
			Text = "取盐前提：未发现运行中的游戏进程，需要先让游戏真正跑起来：打开官方启动器 → 游戏中心 → 选一个服务器 → 点「跳转运行游戏」。注意：不要点启动器左下角的「开始游戏」，那样会直接和服务器断开连接。",
			FontSize = 12.0,
			Opacity = 0.8,
			TextWrapping = TextWrapping.Wrap,
			Foreground = new SolidColorBrush(Color.FromArgb(byte.MaxValue, byte.MaxValue, 183, 77)),
			Margin = new Thickness(0.0, 4.0, 0.0, 0.0)
		});
		Grid opGrid = new Grid
		{
			ColumnSpacing = 8.0
		};
		opGrid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = GridLength.Auto
		});
		opGrid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = GridLength.Auto
		});
		opGrid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = GridLength.Auto
		});
		_fetchButton = new Button
		{
			Content = "获取盐值（含三源对比）"
		};
		_fetchButton.Click += FetchSalt_Click;
		ToolTipService.SetToolTip(_fetchButton, "依次请求 Alane / 404 / 官方DLL，展示各自结果并把可用的盐值应用生效");
		SetColumn(_fetchButton, 0);
		Button resetBtn = new Button
		{
			Content = "重置失效标记"
		};
		resetBtn.Click += ResetFlags_Click;
		ToolTipService.SetToolTip(resetBtn, "清除各盐值源的本会话失效标记（status=0x11 轮换后重新按链尝试）");
		SetColumn(resetBtn, 1);
		opGrid.Children.Add(_fetchButton);
		opGrid.Children.Add(resetBtn);
		root.Children.Add(opGrid);
		_compareText = new TextBlock
		{
			Text = "",
			FontSize = 12.0,
			TextWrapping = TextWrapping.Wrap
		};
		root.Children.Add(_compareText);
		_overallStatusText = new TextBlock
		{
			Text = "",
			FontSize = 12.0,
			TextWrapping = TextWrapping.Wrap
		};
		root.Children.Add(_overallStatusText);
		card.Child = root;
		Children.Add(card);
	}

	private void Card_ActualThemeChanged(FrameworkElement sender, object args)
	{
		try
		{
			if (sender is Border b)
			{
				b.Background = TryThemeBrush("CardBackgroundFillColorDefaultBrush");
				b.BorderBrush = TryThemeBrush("CardStrokeColorDefaultBrush");
			}
		}
		catch
		{
		}
	}

	private static TextBlock SectionHeader(string text)
	{
		return new TextBlock
		{
			Text = text,
			FontSize = 13.0,
			FontWeight = FontWeights.SemiBold,
			Margin = new Thickness(0.0, 6.0, 0.0, 0.0)
		};
	}

	private static TextBlock FeedbackText()
	{
		return new TextBlock
		{
			Text = "",
			FontSize = 12.0,
			TextWrapping = TextWrapping.Wrap
		};
	}

	private static void SetColumn(FrameworkElement e, int col)
	{
		Grid.SetColumn(e, col);
	}

	private static Brush TryThemeBrush(string key)
	{
		try
		{
			return ThemeHelper.Resolve(key);
		}
		catch
		{
		}
		return new SolidColorBrush(Color.FromArgb(0, 0, 0, 0));
	}

	private static void SetFeedback(TextBlock block, string text, bool ok)
	{
		try
		{
			block.Text = text;
			block.Foreground = new SolidColorBrush(ok ? Color.FromArgb(byte.MaxValue, 129, 199, 132) : Color.FromArgb(byte.MaxValue, 229, 115, 115));
		}
		catch
		{
		}
	}

	private void LoadFromSettings()
	{
		try
		{
			AppSettings cfg = SettingsManager.Instance;
			FillDurations(_memSecondsBox, 1);
			ApplyBlacklist();
			RefreshBlacklistCount();
			string saltDefault = ((!string.IsNullOrWhiteSpace(cfg.CrcSalt)) ? cfg.CrcSalt : (cfg.LastGoodCrcSalt ?? ""));
			string versionDefault = ((!string.IsNullOrWhiteSpace(cfg.LastGoodLauncherVersion)) ? cfg.LastGoodLauncherVersion : (NeteaseYggdrasil.LauncherVersion ?? ""));
			_saltBox.Text = saltDefault;
			_versionBox.Text = versionDefault;
			_alaneBox.Text = CrcSaltSourceManager.AlaneAddress;
			_auth404Box.Text = CrcSaltSourceManager.Auth404Address;
			string text = cfg.Auth404HwidMode ?? "real";
			_hwidModeBox.SelectedIndex = text switch
			{
				"fixed" => 3, 
				"random" => 2, 
				"real" => 0, 
				_ => 1, 
			};
			bool loggedIn = !string.IsNullOrWhiteSpace(cfg.Auth404Token);
			Auth404Client.Auth404Account saved = Auth404Client.LoadAccount();
			if (loggedIn)
			{
				if (saved != null && !string.IsNullOrWhiteSpace(saved.Username))
				{
					_auth404UserBox.Text = saved.Username;
				}
				else if (!string.IsNullOrWhiteSpace(cfg.Auth404Username))
				{
					_auth404UserBox.Text = cfg.Auth404Username;
				}
				_auth404PassBox.Password = "";
			}
			else if (saved != null && !string.IsNullOrWhiteSpace(saved.Username))
			{
				_auth404UserBox.Text = saved.Username;
				if (!string.IsNullOrWhiteSpace(saved.Password))
				{
					_auth404PassBox.Password = saved.Password;
				}
			}
			else if (!string.IsNullOrWhiteSpace(cfg.Auth404Username))
			{
				_auth404UserBox.Text = cfg.Auth404Username;
			}
			if (loggedIn)
			{
				SetFeedback(_auth404Feedback, "已登录 404 账号 " + cfg.Auth404Username + "（账密已加密保存到本机" + ((saved != null && saved.SavedAt.Length > 0) ? ("，存档于 " + saved.SavedAt) : "") + "；密码框留空，需要重登时再填）", ok: true);
			}
			RefreshOverallStatus();
		}
		catch
		{
		}
	}

	private void SaveSalt_Click(object sender, RoutedEventArgs e)
	{
		try
		{
			string salt = (_saltBox.Text ?? "").Trim().ToUpperInvariant();
			string version = (_versionBox.Text ?? "").Trim();
			if (salt.Length == 0)
			{
				AppSettings cfg = SettingsManager.Instance;
				cfg.CrcSalt = "";
				SettingsManager.Save(cfg);
				SetFeedback(_saltFeedback, "已清空手输盐值，恢复按优先级链自动获取", ok: true);
				return;
			}
			if (salt.Length != 32 || !salt.All((char c) => Uri.IsHexDigit(c)))
			{
				SetFeedback(_saltFeedback, "盐值格式错误：需要 32 位十六进制（0-9A-F）", ok: false);
				return;
			}
			AppSettings cfg2 = SettingsManager.Instance;
			cfg2.CrcSalt = salt;
			if (!string.IsNullOrWhiteSpace(version))
			{
				cfg2.LastGoodLauncherVersion = version;
				NeteaseYggdrasil.LauncherVersion = version;
			}
			SettingsManager.Save(cfg2);
			NeteaseYggdrasil.CrcSalt = salt;
			cfg2.LastGoodCrcSalt = salt;
			SettingsManager.Save(cfg2);
			SetFeedback(_saltFeedback, "已启用手输盐值 " + CrcSaltSourceManager.Mask(salt) + (string.IsNullOrWhiteSpace(version) ? "" : ("，版本 " + version)), ok: true);
			CrcSaltSourceManager.SetStatus("使用手输盐值 " + CrcSaltSourceManager.Mask(salt));
		}
		catch (Exception ex)
		{
			SetFeedback(_saltFeedback, "保存失败: " + ex.Message, ok: false);
		}
	}

	private async void AlaneBox_LostFocus(object sender, RoutedEventArgs e)
	{
		string url = (_alaneBox.Text ?? "").Trim();
		if (url.Length == 0)
		{
			_alaneBox.Text = "http://191.40.41.220/api/crc_salt.txt";
			SetFeedback(_alaneFeedback, "已恢复默认地址 http://191.40.41.220/api/crc_salt.txt", ok: true);
			url = "http://191.40.41.220/api/crc_salt.txt";
		}
		try
		{
			AppSettings cfg = SettingsManager.Instance;
			cfg.AlaneSaltUrl = url;
			SettingsManager.Save(cfg);
		}
		catch
		{
		}
		SetFeedback(_alaneFeedback, "正在探测地址可用性…", ok: true);
		try
		{
			var (ok, salt, msg, fallback) = await CrcSaltSourceManager.ValidateAlaneAddressAsync(url, CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
			if (ok && salt != null)
			{
				SetFeedback(_alaneFeedback, msg + "（" + CrcSaltSourceManager.Mask(salt) + "，可在下方点「获取盐值（含三源对比）」应用）", ok: true);
				return;
			}
			string text = msg;
			if (!string.IsNullOrEmpty(fallback))
			{
				text = text + "。将自动回退到之前可用地址 " + fallback;
			}
			SetFeedback(_alaneFeedback, text, ok: false);
		}
		catch (Exception ex)
		{
			SetFeedback(_alaneFeedback, "地址探测异常: " + ex.Message, ok: false);
		}
	}

	private async void Auth404Box_LostFocus(object sender, RoutedEventArgs e)
	{
		string url = (_auth404Box.Text ?? "").Trim();
		if (url.Length == 0)
		{
			_auth404Box.Text = "https://404.xthdx.wiki";
			SetFeedback(_auth404Feedback, "已恢复默认地址 https://404.xthdx.wiki（备用 http://39.105.154.212:6669 自动回退）", ok: true);
			url = "https://404.xthdx.wiki";
		}
		try
		{
			AppSettings cfg = SettingsManager.Instance;
			cfg.Auth404BaseUrl = url;
			SettingsManager.Save(cfg);
		}
		catch
		{
		}
		if (!Uri.TryCreate(url, UriKind.Absolute, out Uri u) || (u.Scheme != "http" && u.Scheme != "https"))
		{
			SetFeedback(_auth404Feedback, "地址格式不正确：须为 http:// 或 https:// 开头的绝对地址", ok: false);
			return;
		}
		SetFeedback(_auth404Feedback, "正在探测地址可达性…", ok: true);
		try
		{
			using HttpClient http = new HttpClient
			{
				Timeout = TimeSpan.FromSeconds(8.0)
			};
			http.DefaultRequestHeaders.UserAgent.ParseAdd("404Launcher/1.3.9");
			using HttpResponseMessage resp = await http.GetAsync(new Uri(url.TrimEnd('/') + "/api/crc-salt")).ConfigureAwait(continueOnCapturedContext: true);
			int code = (int)resp.StatusCode;
			if (code == 401 || code == 403)
			{
				SetFeedback(_auth404Feedback, "地址可达（HTTP " + code + " 未授权，属正常）—— 请先登录 404 账号再取盐", ok: true);
			}
			else if (code == 404)
			{
				SetFeedback(_auth404Feedback, "地址可达但不存在 /api/crc-salt 接口（HTTP 404），请检查地址是否正确", ok: false);
			}
			else if (code >= 200 && code < 300)
			{
				SetFeedback(_auth404Feedback, "地址可达（HTTP " + code + "）", ok: true);
			}
			else
			{
				SetFeedback(_auth404Feedback, "地址响应异常：HTTP " + code, ok: false);
			}
		}
		catch (Exception ex)
		{
			SetFeedback(_auth404Feedback, "地址不可用：" + ex.GetType().Name + ": " + ex.Message + "（将自动回退 http://39.105.154.212:6669）", ok: false);
		}
	}

	private void HwidMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
	{
		try
		{
			string mode;
			if (_hwidModeBox.SelectedIndex != 0)
			{
				if (_hwidModeBox.SelectedIndex == 2)
				{
					mode = "random";
				}
				else
				{
					mode = ((_hwidModeBox.SelectedIndex == 3) ? "fixed" : "spoof");
				}
			}
			else
			{
				mode = "real";
			}
			AppSettings cfg = SettingsManager.Instance;
			cfg.Auth404HwidMode = mode;
			SettingsManager.Save(cfg);
			if (mode == "real")
			{
				string hwid = Auth404Client.ComputeHwid("real");
				SetFeedback(_auth404Feedback, "HWID 模式=真实（" + CrcSaltSourceManager.Mask(hwid) + " 位:" + hwid.Length + "）", ok: true);
			}
		}
		catch
		{
		}
	}

	private void Auth404UserBox_KeyDown(object sender, KeyRoutedEventArgs e)
	{
		if (e.Key == VirtualKey.Enter)
		{
			e.Handled = true;
			_auth404PassBox.Focus(FocusState.Programmatic);
		}
	}

	private void Auth404PassBox_KeyDown(object sender, KeyRoutedEventArgs e)
	{
		if (e.Key == VirtualKey.Enter)
		{
			e.Handled = true;
			Auth404Login_Click(_auth404LoginButton, new RoutedEventArgs());
		}
	}

	private async void Auth404Login_Click(object sender, RoutedEventArgs e)
	{
		Button btn = (Button)sender;
		string user = (_auth404UserBox.Text ?? "").Trim();
		string pass = _auth404PassBox.Password ?? "";
		if (user.Length == 0 || pass.Length == 0)
		{
			SetFeedback(_auth404Feedback, "请输入 404 账号和密码", ok: false);
			return;
		}
		btn.IsEnabled = false;
		SetFeedback(_auth404Feedback, "登录中…", ok: true);
		try
		{
			AppSettings cfg = SettingsManager.Instance;
			string mode = cfg.Auth404HwidMode ?? "real";
			string baseUrl = CrcSaltSourceManager.Auth404Address;
			var (ok, msg, token, hwid) = await Auth404Client.LoginAsync(baseUrl, user, pass, mode, cfg.Auth404FixedHwid, CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
			if (ok)
			{
				cfg.Auth404Token = token;
				cfg.Auth404Username = user;
				SettingsManager.Save(cfg);
				Auth404Client.SaveSession(token, user);
				Auth404Client.SaveAccount(user, pass, token, mode);
				_auth404UserBox.Text = "";
				_auth404PassBox.Password = "";
				SetFeedback(_auth404Feedback, msg + "，HWID=" + hwid.Substring(0, 8) + "…（账号已加密保存到本机，输入框已清空）", ok: true);
				CrcSaltSourceManager.MarkSuccess(SaltSourceKind.Auth404, "", "已登录");
			}
			else
			{
				SetFeedback(_auth404Feedback, msg, ok: false);
			}
		}
		catch (Exception ex)
		{
			Exception ex2 = ex;
			SetFeedback(_auth404Feedback, "登录异常: " + ex2.Message, ok: false);
		}
		finally
		{
			btn.IsEnabled = true;
		}
	}

	private async void OfficialOneClick_Click(object sender, RoutedEventArgs e)
	{
		Button btn = (Button)sender;
		btn.IsEnabled = false;
		_officialStatusText.Text = "扫盘中（扫盘 + 进程 + patchlist）…";
		try
		{
			LauncherScanResult scan = await LauncherScanner.ScanAsync(CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
			_lastLauncherExe = scan.FirstLauncher?.LauncherExe;
			StringBuilder sb = new StringBuilder();
			if (scan.FirstGameWithPort == null)
			{
				sb.Append("未发现游戏进程，正在按顺序拉起：\n");
				if (!LauncherScanner.IsFeverPlatformRunning())
				{
					var (fok, fmsg, _) = LauncherScanner.LaunchFeverPlatform();
					sb.Append("· ").Append(fmsg).Append('\n');
					if (fok)
					{
						await Task.Delay(3000).ConfigureAwait(continueOnCapturedContext: true);
					}
				}
				else
				{
					sb.Append("· 发烧平台已在运行\n");
				}
				if (!LauncherScanner.IsLauncherRunning())
				{
					var (lok, lmsg, _) = LauncherScanner.LaunchOfficialLauncher(_lastLauncherExe);
					sb.Append("· ").Append(lmsg);
					if (lok)
					{
						await Task.Delay(2000).ConfigureAwait(continueOnCapturedContext: true);
					}
				}
				else
				{
					sb.Append("· 我的世界启动器已在运行");
				}
				sb.Append('\n').Append("未发现运行中的游戏进程，需要先让游戏真正跑起来：打开官方启动器 → 游戏中心 → 选一个服务器 → 点「跳转运行游戏」。注意：不要点启动器左下角的「开始游戏」，那样会直接和服务器断开连接。");
				_officialStatusText.Text = sb.ToString();
				return;
			}
			sb.Append("启动器 ").Append(scan.Launchers.Count).Append(" 处");
			foreach (OfficialLauncherInfo l in scan.Launchers)
			{
				sb.Append("\n· ").Append(l.LauncherExe).Append("  版本=")
					.Append(string.IsNullOrEmpty(l.Version) ? "未知" : l.Version);
			}
			if (scan.FirstLauncher != null && !string.IsNullOrEmpty(scan.PatchlistVersion) && !string.Equals(scan.FirstLauncher.Version, scan.PatchlistVersion, StringComparison.Ordinal))
			{
				sb.Append("\n⚠ 已安装版本 ").Append(scan.FirstLauncher.Version).Append(" 落后于最新 ")
					.Append(scan.PatchlistVersion)
					.Append("，建议先更新官方启动器");
			}
			sb.Append("\n运行中相关进程 ").Append(scan.RunningGames.Count).Append(" 个");
			foreach (RunningGameInfo g in scan.RunningGames)
			{
				sb.Append("\n· pid=").Append(g.Pid).Append(' ')
					.Append(g.ProcessName)
					.Append(" 游戏端口=")
					.Append(g.LauncherPort)
					.Append(" 控制端口=")
					.Append(g.ControlPort)
					.Append(" gameid=")
					.Append(g.GameIdShort);
			}
			if (!string.IsNullOrEmpty(scan.PatchlistVersion))
			{
				sb.Append("\npatchlist 最新版本=").Append(scan.PatchlistVersion);
			}
			OfficialSaltResult official = await OfficialLauncherSaltClient.TryAcquireAsync(CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
			sb.Append("\nDLL 算法自检：").Append(official.AlgorithmSelfCheck ? "通过" : "失败");
			if (official.HandshakeDone)
			{
				sb.Append("\n控制端口握手：已连接 127.0.0.1:").Append(official.ControlPort);
			}
			if (!string.IsNullOrEmpty(official.Salt))
			{
				sb.Append("\n索取到盐值：").Append(CrcSaltSourceManager.Mask(official.Salt));
			}
			else
			{
				sb.Append("\n未索取到盐值：").Append(official.Message);
			}
			if (!string.IsNullOrEmpty(official.Version))
			{
				sb.Append("\n启动器版本（配对用）：").Append(official.Version);
			}
			_officialStatusText.Text = sb.ToString();
		}
		catch (Exception ex)
		{
			Exception ex2 = ex;
			_officialStatusText.Text = "扫描异常: " + ex2.Message;
		}
		finally
		{
			btn.IsEnabled = true;
		}
	}

	private async void CaptureTraffic_Click(object sender, RoutedEventArgs e)
	{
		if (!LogHelper.DebugEnabled)
		{
			_captureText.Text = "该功能仅在调试模式下可用：请先到设置里打开调试模式，再点此按钮。";
			return;
		}
		_captureBtn.IsEnabled = false;
		_captureStopBtn.IsEnabled = true;
		int seconds = 300;
		object selectedItem = _captureSecondsBox.SelectedItem;
		int s = default;
		int num;
		if (selectedItem is ComboBoxItem { Tag: var tag } && tag is int)
		{
			s = (int)tag;
			num = ((s > 0) ? 1 : 0);
		}
		else
		{
			num = 0;
		}
		if (num != 0)
		{
			seconds = s;
		}
		_captureText.Text = "正在扫盘定位控制端口…";
		int port = 0;
		try
		{
			RunningGameInfo game = (await LauncherScanner.ScanAsync(CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true)).FirstGameWithPort;
			if (game != null)
			{
				port = ((game.LauncherPort > 0) ? game.LauncherPort : game.ControlPort);
			}
			if (port > 0)
			{
				_captureText.Text = $"已定位控制端口 {port}（pid={game.Pid}），正在抓取 {seconds / 60} 分钟…\n" + "现在可以让游戏跑起来；随时点「停止抓取」提前结束并查看。";
			}
			else
			{
				_captureText.Text = $"未发现游戏进程，将抓取**全部** 127.0.0.1 回环流量（{seconds / 60} 分钟）。\n" + "现在请去启动官方启动器 → 游戏中心 → 选服务器 → 跳转运行游戏。\n抓满后自动出结果，也可随时点「停止抓取」。";
			}
			CaptureResult r = await OfficialTrafficCapture.CaptureAsync(port, seconds, CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
			_captureText.Text = OfficialTrafficCapture.BuildReport(r);
			LogHelper.Salt($"[抓包] 面板抓取完成 ok={r.Ok} 报文={r.Payloads.Count} 文件={r.PcapPath}");
		}
		catch (Exception ex)
		{
			Exception ex2 = ex;
			_captureText.Text = "抓取异常: " + ex2.Message;
		}
		finally
		{
			_captureBtn.IsEnabled = true;
			_captureStopBtn.IsEnabled = false;
		}
	}

	private async void WatchOfficial_Click(object sender, RoutedEventArgs e)
	{
		_watchBtn.IsEnabled = false;
		_officialStatusText.Text = "守候 + 抓包 已同时启动（最长 180 秒）…\n现在请去：官方启动器 → 游戏中心 → 选服务器 → 跳转运行游戏。\n游戏进程一出现就会自动抢连；即使抢连失败，也会把抓到的真实报文列出来。";
		try
		{
			string report = await OfficialLauncherSaltClient.WatchWithCaptureAsync(180, (string s) =>
			{
				LogHelper.Log(s);
			}, CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
			_officialStatusText.Text = report;
		}
		catch (Exception ex)
		{
			Exception ex2 = ex;
			_officialStatusText.Text = "守候异常: " + ex2.Message;
		}
		finally
		{
			_watchBtn.IsEnabled = true;
		}
	}

	private static void FillDurations(ComboBox box, int defaultIndex)
	{
		string[] labels = new string[4] { "1 分钟", "3 分钟", "5 分钟", "10 分钟" };
		int[] secs = new int[4] { 60, 180, 300, 600 };
		for (int i = 0; i < labels.Length; i++)
		{
			box.Items.Add(new ComboBoxItem
			{
				Content = labels[i],
				Tag = secs[i]
			});
		}
		box.SelectedIndex = defaultIndex;
	}

	private static int SelectedSeconds(ComboBox box, int fallback)
	{
		if (box.SelectedItem is ComboBoxItem { Tag: var tag } && tag is int s && s > 0)
		{
			return s;
		}
		return fallback;
	}

	private async void MemScan_Click(object sender, RoutedEventArgs e)
	{
		_memScanBtn.IsEnabled = false;
		_memStopBtn.IsEnabled = true;
		_memScanCts = new CancellationTokenSource();
		int seconds = SelectedSeconds(_memSecondsBox, 300);
		try
		{
			RunningGameInfo game = (await LauncherScanner.ScanProcessesOnlyAsync(_memScanCts.Token).ConfigureAwait(continueOnCapturedContext: true)).FirstGameWithPort;
			if (game == null)
			{
				_memStatusText.Text = "未发现游戏进程。请先让游戏**完全进入服务器、角色可活动**后再扫描。";
				return;
			}
			int pid = game.Pid;
			_memStatusText.Text = $"正在扫描 pid={pid} {game.ProcessName}（最多 {seconds / 60} 分钟）…\n" + "确认游戏已完全进入服务器并可活动，否则扫到的不算数。";
			GameMemoryScanner.FilteredCount = 0;
			GameMemoryScanner.FilterReasons.Clear();
			List<string> known = OfficialLauncherSaltClient.GetKnownSalts();
			Task<List<MemoryHit>> textTask = GameMemoryScanner.ScanForSaltAsync(pid, 3221225472L, _memScanCts.Token);
			Task<List<MemoryHit>> binTask = GameMemoryScanner.ScanForBinarySaltAsync(pid, known, 3221225472L, _memScanCts.Token);
			List<MemoryHit> textHits = await textTask.ConfigureAwait(continueOnCapturedContext: true);
			List<MemoryHit> binHits = await binTask.ConfigureAwait(continueOnCapturedContext: true);
			StringBuilder sb = new StringBuilder();
			sb.Append("扫描完成（pid=").Append(pid).Append("）\n");
			sb.Append("文本候选 ").Append(textHits.Count).Append(" 个（已过滤 ")
				.Append(GameMemoryScanner.FilteredCount)
				.Append(" 个）\n");
			if (GameMemoryScanner.FilterReasons.Count > 0)
			{
				sb.Append("过滤原因：");
				foreach (KeyValuePair<string, int> kv in GameMemoryScanner.FilterReasons)
				{
					sb.Append(kv.Key).Append('×').Append(kv.Value)
						.Append("  ");
				}
				sb.Append('\n');
			}
			List<MemoryHit> matched = GameMemoryScanner.MatchKnown(textHits, known);
			if (matched.Count > 0)
			{
				sb.Append("\n★★ 文本形态命中已知盐值：\n");
				foreach (MemoryHit m in matched)
				{
					sb.Append("  ").Append(m.ToString()).Append('\n');
				}
			}
			sb.Append('\n');
			if (binHits.Count > 0)
			{
				sb.Append("★★★ 二进制形态命中：\n");
				foreach (MemoryHit b in binHits.Take(10))
				{
					sb.Append("  ").Append(b.ToString()).Append('\n');
				}
			}
			else
			{
				sb.Append("二进制形态未命中（已试 ").Append(known.Count).Append(" 个已知盐值）\n");
			}
			string dump = GameMemoryScanner.SaveHits(textHits, pid);
			sb.Append("\n已保存：").Append(dump);
			_memStatusText.Text = sb.ToString();
			RenderCandidates(binHits, matched, textHits);
		}
		catch (OperationCanceledException)
		{
			_memStatusText.Text = "已停止扫描。";
		}
		catch (Exception ex2)
		{
			Exception ex3 = ex2;
			_memStatusText.Text = "扫描异常: " + ex3.GetType().Name + ": " + ex3.Message;
		}
		finally
		{
			try
			{
				_memScanCts?.Dispose();
			}
			catch
			{
			}
			_memScanCts = null;
			_memScanBtn.IsEnabled = true;
			_memStopBtn.IsEnabled = false;
		}
	}

	private void MemStop_Click(object sender, RoutedEventArgs e)
	{
		_memStopBtn.IsEnabled = false;
		_memStatusText.Text = "正在停止…";
		try
		{
			_memScanCts?.Cancel();
		}
		catch
		{
		}
	}

	private void RenderCandidates(List<MemoryHit> binHits, List<MemoryHit> matched, List<MemoryHit> textHits)
	{
		_memCandidates.Children.Clear();
		List<MemoryHit> ordered = new List<MemoryHit>();
		HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (MemoryHit h in binHits)
		{
			if (seen.Add(h.Value))
			{
				ordered.Add(h);
			}
		}
		if (ordered.Count == 0)
		{
			_memCandidates.Children.Add(new TextBlock
			{
				Text = "没有二进制解码命中的 32B 盐值（文本十六进制候选均为噪声，已不加载；完整清单见保存的文件）。",
				FontSize = 12.0,
				Opacity = 0.7,
				TextWrapping = TextWrapping.Wrap
			});
			return;
		}
		_memCandidates.Children.Add(new TextBlock
		{
			Text = "候选（点「应用」直接填进程序生效；试过不好使可点「排除」）：",
			FontSize = 12.0,
			Opacity = 0.85,
			Margin = new Thickness(0.0, 0.0, 0.0, 4.0)
		});
		Border box = new Border
		{
			BorderThickness = new Thickness(1.0),
			CornerRadius = new CornerRadius(4.0),
			Padding = new Thickness(8.0, 6.0, 8.0, 6.0),
			BorderBrush = new SolidColorBrush(Color.FromArgb(120, 128, 128, 128))
		};
		_memCandidateRows = new StackPanel
		{
			Spacing = 4.0
		};
		box.Child = _memCandidateRows;
		_memCandidates.Children.Add(box);
		foreach (MemoryHit h2 in ordered.Take(12))
		{
			bool isBinary = h2.Encoding.StartsWith("BIN", StringComparison.OrdinalIgnoreCase);
			Grid row = new Grid
			{
				ColumnSpacing = 8.0,
				Margin = new Thickness(0.0, 2.0, 0.0, 2.0)
			};
			row.ColumnDefinitions.Add(new ColumnDefinition
			{
				Width = new GridLength(1.0, GridUnitType.Star)
			});
			row.ColumnDefinitions.Add(new ColumnDefinition
			{
				Width = GridLength.Auto
			});
			row.ColumnDefinitions.Add(new ColumnDefinition
			{
				Width = GridLength.Auto
			});
			TextBlock textBlock = new TextBlock();
			textBlock.Text = (isBinary ? "★ " : "   ") + h2.Value.Substring(0, 8) + "…" + h2.Value.Substring(28) + "   [" + h2.Encoding + "]" + (isBinary ? "   ← 推荐，直接应用" : "");
			textBlock.FontSize = 12.0;
			textBlock.VerticalAlignment = VerticalAlignment.Center;
			textBlock.FontFamily = new FontFamily("Consolas");
			textBlock.Foreground = (isBinary ? new SolidColorBrush(Color.FromArgb(byte.MaxValue, 76, 175, 80)) : null);
			TextBlock tb = textBlock;
			ToolTipService.SetToolTip(tb, h2.Value + "  " + h2.Address + (isBinary ? "\n按 16 字节原始字节命中：该盐值确实驻留在游戏内存中，可信度最高。" : ""));
			SetColumn(tb, 0);
			Button apply = new Button
			{
				Content = "应用",
				Tag = h2.Value
			};
			apply.Click += ApplyScannedSalt_Click;
			SetColumn(apply, 1);
			Button exclude = new Button
			{
				Content = "排除",
				Tag = h2.Value
			};
			exclude.Click += ExcludeSalt_Click;
			SetColumn(exclude, 2);
			row.Children.Add(tb);
			row.Children.Add(apply);
			row.Children.Add(exclude);
			row.Tag = h2.Value;
			_memCandidateRows.Children.Add(row);
		}
	}

	private void ApplyScannedSalt_Click(object sender, RoutedEventArgs e)
	{
		try
		{
			if (((Button)sender).Tag is string { Length: 32 } salt)
			{
				NeteaseYggdrasil.CrcSalt = salt;
				AppSettings cfg = SettingsManager.Instance;
				cfg.CrcSalt = salt;
				cfg.LastGoodCrcSalt = salt;
				SettingsManager.Save(cfg);
				_saltBox.Text = salt;
				SetFeedback(_saltFeedback, "已应用扫描到的盐值 " + CrcSaltSourceManager.Mask(salt) + "，并写入设置（下次进游戏生效）", ok: true);
				LogHelper.Salt("[内存] 已应用扫描盐值 " + salt);
				CrcSaltSourceManager.MarkSuccess(SaltSourceKind.Official, salt, "游戏进程内存扫描命中");
			}
		}
		catch (Exception ex)
		{
			SetFeedback(_saltFeedback, "应用失败: " + ex.Message, ok: false);
		}
	}

	private void ExcludeSalt_Click(object sender, RoutedEventArgs e)
	{
		try
		{
			if (!(((Button)sender).Tag is string salt))
			{
				return;
			}
			List<string> items = ParseBlacklist(SettingsManager.Instance.SaltBlacklist);
			if (!items.Contains(salt, StringComparer.OrdinalIgnoreCase))
			{
				items.Add(salt.ToUpperInvariant());
			}
			SaveBlacklist(items);
			RefreshBlacklistCount();
			for (int i = _memCandidateRows.Children.Count - 1; i >= 0; i--)
			{
				if (_memCandidateRows.Children[i] is FrameworkElement { Tag: string tag } && string.Equals(tag, salt, StringComparison.OrdinalIgnoreCase))
				{
					_memCandidateRows.Children.RemoveAt(i);
				}
			}
			SetFeedback(_saltFeedback, "已排除 " + CrcSaltSourceManager.Mask(salt) + "（下次扫描不再列出）", ok: true);
		}
		catch
		{
		}
	}

	private async void BlacklistAddBox_KeyDown(object sender, KeyRoutedEventArgs e)
	{
		if (e.Key != VirtualKey.Enter)
		{
			return;
		}
		e.Handled = true;
		string raw = (_blacklistAddBox.Text ?? "").Trim();
		Match m = Regex.Match(raw, "(?<![0-9A-Za-z])([0-9A-Fa-f]{32})(?![0-9A-Za-z])");
		if (!m.Success)
		{
			await ShowMsgAsync("没识别到 32 位盐值", "请输入或粘贴一个 32 位十六进制盐值，例如：\n387090BD9CE8C8143F952E397153890A");
			return;
		}
		string salt = m.Groups[1].Value.ToUpperInvariant();
		AppSettings cfg = SettingsManager.Instance;
		List<string> items = ParseBlacklist(cfg.SaltBlacklist);
		if (!items.Contains(salt, StringComparer.OrdinalIgnoreCase))
		{
			items.Add(salt);
		}
		cfg.SaltBlacklist = string.Join(",", items);
		SettingsManager.Save(cfg);
		ApplyBlacklist();
		RefreshBlacklistCount();
		_blacklistAddBox.Text = "";
	}

	private static List<string> ParseBlacklist(string text)
	{
		List<string> items = new List<string>();
		string[] array = (text ?? "").Split(new char[3] { ',', '\n', ';' }, StringSplitOptions.RemoveEmptyEntries);
		foreach (string part in array)
		{
			string t = part.Trim().ToUpperInvariant();
			if (t.Length == 32 && !items.Contains(t, StringComparer.OrdinalIgnoreCase))
			{
				items.Add(t);
			}
		}
		return items;
	}

	private static void SaveBlacklist(List<string> items)
	{
		AppSettings cfg = SettingsManager.Instance;
		cfg.SaltBlacklist = string.Join(",", items);
		SettingsManager.Save(cfg);
		ApplyBlacklist();
	}

	private void RefreshBlacklistCount()
	{
		try
		{
			int n = ParseBlacklist(SettingsManager.Instance.SaltBlacklist).Count;
			_blacklistCountText.Text = "共 " + n + " 条";
		}
		catch
		{
		}
	}

	private async void OpenBlacklist_Click(object sender, RoutedEventArgs e)
	{
		List<string> items = ParseBlacklist(SettingsManager.Instance.SaltBlacklist);
		if (items.Count == 0)
		{
			await ShowMsgAsync("名单是空的", "在上面输入框里粘贴一个 32 位盐值，按回车即可加入。\n\n用途：没有 Alane/404 可对比时，扫到的候选逐个拿去进服试；\n试过不好使的就加进来，下次扫描直接排除。");
			return;
		}
		StackPanel panel = new StackPanel
		{
			Spacing = 6.0
		};
		panel.Children.Add(new TextBlock
		{
			Text = "首尾各露 6 位，中间省略。点右侧删除可从名单移除：",
			FontSize = 12.0,
			Opacity = 0.8,
			TextWrapping = TextWrapping.Wrap
		});
		foreach (string it in items)
		{
			Grid row = new Grid
			{
				ColumnSpacing = 8.0
			};
			row.ColumnDefinitions.Add(new ColumnDefinition
			{
				Width = new GridLength(1.0, GridUnitType.Star)
			});
			row.ColumnDefinitions.Add(new ColumnDefinition
			{
				Width = GridLength.Auto
			});
			TextBlock tb = new TextBlock
			{
				Text = it.Substring(0, 6) + "…" + it.Substring(26),
				FontSize = 13.0,
				VerticalAlignment = VerticalAlignment.Center,
				FontFamily = new FontFamily("Consolas")
			};
			ToolTipService.SetToolTip(tb, it);
			SetColumn(tb, 0);
			Button del = new Button
			{
				Content = "删除",
				Tag = it
			};
			del.Click += BlacklistDelete_Click;
			SetColumn(del, 1);
			row.Children.Add(tb);
			row.Children.Add(del);
			panel.Children.Add(row);
		}
		ContentDialog dlg = new ContentDialog
		{
			Title = "盐值名单（" + items.Count + " 条）",
			Content = new ScrollViewer
			{
				Content = panel,
				MaxHeight = 360.0
			},
			CloseButtonText = "关闭",
			XamlRoot = XamlRoot
		};
		await DialogGate.ShowAsync(dlg);
	}

	private void BlacklistDelete_Click(object sender, RoutedEventArgs e)
	{
		try
		{
			object tag = ((Button)sender).Tag;
			string victim = tag as string;
			if (victim != null)
			{
				List<string> items = ParseBlacklist(SettingsManager.Instance.SaltBlacklist);
				items.RemoveAll((string x) => string.Equals(x, victim, StringComparison.OrdinalIgnoreCase));
				SaveBlacklist(items);
				RefreshBlacklistCount();
			}
		}
		catch
		{
		}
	}

	private void OpenMemLog_Click(object sender, RoutedEventArgs e)
	{
		try
		{
			string dir = Path.Combine(Path.GetTempPath(), "MhyunBoxCapture");
			if (!Directory.Exists(dir))
			{
				_memStatusText.Text = "还没有扫描记录（目录不存在）：" + dir;
				return;
			}
			FileInfo[] files = new DirectoryInfo(dir).GetFiles("memsalt_*.txt");
			if (files.Length == 0)
			{
				_memStatusText.Text = "还没有内存扫描候选清单。先跑一次扫描再点这里。";
				return;
			}
			FileInfo latest = files.OrderByDescending((FileInfo f) => f.LastWriteTime).First();
			Process.Start(new ProcessStartInfo
			{
				FileName = latest.FullName,
				UseShellExecute = true
			});
			_memStatusText.Text = "已打开：" + latest.FullName;
		}
		catch (Exception ex)
		{
			_memStatusText.Text = "打开失败: " + ex.Message;
		}
	}

	private async Task ShowMsgAsync(string title, string body)
	{
		try
		{
			ContentDialog dlg = new ContentDialog
			{
				Title = title,
				Content = body,
				CloseButtonText = "知道了",
				XamlRoot = XamlRoot
			};
			await DialogGate.ShowAsync(dlg);
		}
		catch
		{
			try
			{
				_memStatusText.Text = title + "：" + body;
			}
			catch
			{
			}
		}
	}

	private static void ApplyBlacklist()
	{
		try
		{
			AppSettings cfg = SettingsManager.Instance;
			HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			string[] array = (cfg.SaltBlacklist ?? "").Split(new char[3] { ',', '\n', ';' }, StringSplitOptions.RemoveEmptyEntries);
			foreach (string part in array)
			{
				string t = part.Trim().ToUpperInvariant();
				if (t.Length == 32)
				{
					set.Add(t);
				}
			}
			GameMemoryScanner.CustomBlacklist = set;
		}
		catch
		{
		}
	}

	private void StopCapture_Click(object sender, RoutedEventArgs e)
	{
		_captureStopBtn.IsEnabled = false;
		_captureText.Text = "正在停止抓取并解析已抓到的部分…";
		OfficialTrafficCapture.StopCapture();
	}

	private async void FetchSalt_Click(object sender, RoutedEventArgs e)
	{
		Button btn = (Button)sender;
		btn.IsEnabled = false;
		SetFeedback(_saltFeedback, "正在请求三个盐值源（Alane → 404 → 官方DLL）…", ok: true);
		_compareText.Text = "";
		try
		{
			List<SaltSourceComparison> rows = await CrcSaltSourceManager.CompareSourcesAsync(CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
			StringBuilder sb = new StringBuilder();
			foreach (SaltSourceComparison r in rows)
			{
				sb.Append(r.StatusLine);
				if (!string.IsNullOrEmpty(r.Address))
				{
					sb.Append("\n    地址 ").Append(r.Address);
				}
				if (!string.IsNullOrEmpty(r.Version))
				{
					sb.Append("\n    版本 ").Append(r.Version);
				}
				sb.Append('\n');
			}
			sb.Append('\n').Append(CrcSaltSourceManager.BuildComparisonVerdict(rows));
			_compareText.Text = sb.ToString();
			SaltSourceComparison hit = rows.FirstOrDefault((SaltSourceComparison saltSourceComparison) => saltSourceComparison.Ok && saltSourceComparison.Salt != null);
			if (hit != null)
			{
				string salt = hit.Salt;
				string version = (string.IsNullOrWhiteSpace(hit.Version) ? null : hit.Version);
				NeteaseYggdrasil.CrcSalt = salt;
				if (version != null)
				{
					NeteaseYggdrasil.LauncherVersion = version;
					_versionBox.Text = version;
				}
				_saltBox.Text = salt;
				AppSettings cfg = SettingsManager.Instance;
				cfg.CrcSalt = salt;
				if (version != null)
				{
					cfg.LastGoodLauncherVersion = version;
				}
				cfg.LastGoodCrcSalt = salt;
				SettingsManager.Save(cfg);
				CrcSaltSourceManager.MarkSuccess(hit.Kind, salt, "面板应用");
				SetFeedback(_saltFeedback, "已应用盐值（来源 " + hit.Name + "）：" + CrcSaltSourceManager.Mask(salt) + ((version == null) ? "" : ("，版本 " + version)), ok: true);
			}
			else
			{
				SetFeedback(_saltFeedback, "三个源均不可用，保持当前盐值", ok: false);
			}
			RefreshOverallStatus();
		}
		catch (Exception ex)
		{
			Exception ex2 = ex;
			SetFeedback(_saltFeedback, "获取异常: " + ex2.Message, ok: false);
		}
		finally
		{
			btn.IsEnabled = true;
		}
	}

	private void ResetFlags_Click(object sender, RoutedEventArgs e)
	{
		try
		{
			CrcSaltSourceManager.ResetSessionFlags();
			RefreshOverallStatus();
			SetFeedback(_saltFeedback, "已重置各盐值源失效标记（0x11 后可重新按链尝试）", ok: true);
		}
		catch
		{
		}
	}

	private void RefreshOverallStatus()
	{
		try
		{
			_overallStatusText.Text = CrcSaltSourceManager.BuildStatusLines();
		}
		catch
		{
		}
	}

	private void OnSourceStateChanged()
	{
		_queue.TryEnqueue(RefreshOverallStatus);
	}

	private void OnUnloaded(object sender, RoutedEventArgs e)
	{
		try
		{
			CrcSaltSourceManager.StateChanged -= OnSourceStateChanged;
		}
		catch
		{
		}
	}
}
