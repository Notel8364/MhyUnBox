using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using MhyunBox.Services;
using MhyunBox.Settings;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;
using Windows.UI;

namespace MhyunBox.Pages;

public sealed partial class LoginPage : Page
{
	private static readonly Regex PhoneRegex = new Regex("^1[3-9]\\d{9}$", RegexOptions.Compiled);

	private readonly Microsoft.UI.Dispatching.DispatcherQueue _queue;

	/// <summary>「验证并绑定」按钮右侧的就地状态文字（黑底主题下 Toast 会被页面埋掉）。</summary>
	private const string VerifyHintDefault = "Enter 可下一行与确认";

	private TextBlock? _verifyStatusText;

	private Microsoft.UI.Dispatching.DispatcherQueueTimer? _verifyStatusTimer;

	private bool _smsCodeSent;

	private bool _busy;

	private StackPanel LoginRoot;

	private InfoBar StatusBar;

	private InfoBar ActivationGateBar;

	private TextBlock ActivationGateText;

	private Button GoActivateButton;

	private ComboBox ChannelSelect;

	private Button RegisterButton;

	private TextBlock AccountLabel;

	private TextBox AccountBox;

	private ComboBox EmailDomainSelect;

	private TextBlock PasswordLabel;

	private Grid PasswordRow;

	private PasswordBox PasswordBox;

	private Button SendCodeButton;

	private Border CookieConvertPanel;

	private TextBox CookieEmailBox;

	private PasswordBox CookiePasswordBox;

	private Button CookieConvertButton;

	private Button CopyCookieButton;

	private TextBlock CookieConvertHint;

	private TextBlock ChannelHint;

	private Button VerifyButton;

	/// <summary>「修复登录环境」按钮与就地状态（重置设备指纹、清理旧会话，对应 code=32 环境异常）。</summary>
	private Button LoginEnvRepairButton;

	private TextBlock? _envRepairStatusText;

	/// <summary>第二种脱维护保活：登录节点自选 + 两个保活按钮（对齐沙盒的节点隔离/设备隔离）。</summary>
	private ComboBox LoginCoreNodeCombo;

	private Button SwitchNodeKeepAliveButton;

	private Button ResetFingerprintKeepAliveButton;

	private TextBlock? _keepAliveStatusText;

	private ProgressRing BusyRing;

	private TextBlock AutoLoginHint;

	private Button AutoLoginAllButton;

	private Button DelAllButton;

	private StackPanel SessionListPanel;

	private string SelectedChannel => ((ChannelSelect.SelectedItem as ComboBoxItem)?.Tag as string) ?? "netease";

	private static AccountStore.LocalAccount? Current => AccountStore.Current;

	public LoginPage()
	{
		_queue = base.DispatcherQueue;
		base.Content = BuildUi();
		base.SizeChanged += Page_SizeChanged;
		ChannelSelect.SelectedIndex = 0;
		base.Unloaded += OnUnloaded;
		base.Loaded += OnLoaded;
	}

	private void OnLoaded(object sender, RoutedEventArgs e)
	{
		AccountStore.Changed += OnStoreChanged;
		ElsewhereLoginNotice.Changed += OnElsewhereChanged;
		ActivationService.StateChanged += OnActivationChanged;
		base.KeyDown += OnPageKeyDown;
		RefreshAccountList();
		UpdateActivationGate();
		LoadSelectedCoreNode();
		RelayoutLogin(base.ActualWidth);
	}

	private void OnUnloaded(object sender, RoutedEventArgs e)
	{
		AccountStore.Changed -= OnStoreChanged;
		ElsewhereLoginNotice.Changed -= OnElsewhereChanged;
		ActivationService.StateChanged -= OnActivationChanged;
		base.KeyDown -= OnPageKeyDown;
	}

	private void OnElsewhereChanged()
	{
		_queue.TryEnqueue(delegate
		{
			RefreshAccountList();
			ShowInfo("检测到账号疑似在别处登录，已在账号列表中标记提醒（仅提醒，不影响使用；重新登录成功后自动清除）。", ok: false, "别处登录提醒");
		});
	}

	private void Page_SizeChanged(object sender, SizeChangedEventArgs e)
	{
		RelayoutLogin(e.NewSize.Width);
	}

	private void RelayoutLogin(double width)
	{
		if (width <= 0.0)
		{
			return;
		}
		bool flag = width >= 1200.0;
		LoginRoot.HorizontalAlignment = (flag ? HorizontalAlignment.Center : HorizontalAlignment.Left);
		LoginRoot.MaxWidth = (flag ? 1000.0 : 680.0);
		// 关键修复：ScrollViewer 会按「无限宽度」测量内容，超长一行文本（原自动登录说明）
		// 会把整张卡片撑出视口右侧（HorizontalScrollBarVisibility=Disabled 只禁滚动，不约束宽度）。
		// 这里把内容宽度显式钉在视口宽度内，任何长文本都会按 TextWrapping 正常换行，不再拉宽布局。
		LoginRoot.Width = Math.Max(320.0, Math.Min(width, LoginRoot.MaxWidth));
	}

	private void OnPageKeyDown(object sender, KeyRoutedEventArgs e)
	{
		object focusedElement = FocusManager.GetFocusedElement(base.XamlRoot);
		// 用 ReferenceEquals 明确表达「判断焦点是不是在这两个控件上」，
		// 直接 == 会被编译器当成可疑的引用比较（CS0252）
		bool flag = ReferenceEquals(focusedElement, AccountBox);
		bool flag2 = ReferenceEquals(focusedElement, PasswordBox);
		if (e.Key == VirtualKey.Enter && VerifyButton.IsEnabled && (flag | flag2) && !AccountBox.AcceptsReturn)
		{
			e.Handled = true;
			Verify_Click(sender, new RoutedEventArgs());
		}
	}

	private void OnActivationChanged()
	{
		_queue.TryEnqueue(UpdateActivationGate);
	}

	private void OnStoreChanged()
	{
		_queue.TryEnqueue(RefreshAccountList);
	}

	private void UpdateActivationGate()
	{
		bool isActivated = ActivationService.IsActivated;
		ActivationGateBar.IsOpen = !isActivated;
		ActivationGateText.Text = (isActivated ? "已激活，可绑定账号。" : "请先在首页右侧「代理入口 / 激活」输入卡密完成激活后再绑定账号。");
		ChannelSelect.IsEnabled = isActivated;
		AccountBox.IsEnabled = isActivated;
		PasswordBox.IsEnabled = isActivated;
		CookieEmailBox.IsEnabled = isActivated;
		CookiePasswordBox.IsEnabled = isActivated;
		CookieConvertButton.IsEnabled = isActivated;
		VerifyButton.IsEnabled = isActivated && !_busy;
		AutoLoginAllButton.IsEnabled = isActivated && !_busy;
	}

	private void ShowInfo(string message, bool ok, string? title = null)
	{
		_ = title;
		_queue.TryEnqueue(delegate
		{
			// 黑底主题的 ContentCard 是不透明纯黑，顶层 Toast 仍会被页面内容埋掉。
			// 状态直接写在「验证并绑定」按钮右侧，任何主题下都看得见。
			if (_verifyStatusText == null)
			{
				MainWindow.Instance?.ShowToast(message, ok);
				return;
			}
			_verifyStatusText.Text = message;
			_verifyStatusText.Opacity = 1.0;
			_verifyStatusText.Foreground = new SolidColorBrush(ok
				? Windows.UI.Color.FromArgb(255, 60, 179, 113)
				: Windows.UI.Color.FromArgb(255, 255, 99, 71));
			if ((object)_verifyStatusTimer == null)
			{
				_verifyStatusTimer = _queue.CreateTimer();
				_verifyStatusTimer.Interval = TimeSpan.FromSeconds(6.0);
				_verifyStatusTimer.Tick += delegate
				{
					_verifyStatusTimer?.Stop();
					if (_verifyStatusText != null)
					{
						_verifyStatusText.Text = VerifyHintDefault;
						_verifyStatusText.ClearValue(TextBlock.ForegroundProperty);
						_verifyStatusText.Opacity = 0.7;
					}
				};
			}
			_verifyStatusTimer.Stop();
			_verifyStatusTimer.Start();
		});
	}

	private void SetBusy(bool busy)
	{
		_busy = busy;
		VerifyButton.IsEnabled = !busy && ActivationService.IsActivated;
		BusyRing.IsActive = busy;
		BusyRing.Visibility = ((!busy) ? Visibility.Collapsed : Visibility.Visible);
	}

	// 主题笔刷统一走 ThemeHelper：App.xaml 未定义 ThemeDictionaries，
	// 代码查找只能拿到应用级（启动时）主题的浅色画笔，深色主题下必须按当前主题解析
	private static Brush? ThemeBrush(string key)
	{
		return ThemeHelper.Resolve(key);
	}

	private static Brush CardBrush(string key)
	{
		return ThemeHelper.Resolve(key);
	}

	private static Border Card(double radius, double padH, double padV, string? fillKey = null)
	{
		return new Border
		{
			Background = CardBrush(fillKey ?? "CardBackgroundFillColorDefaultBrush"),
			BorderBrush = ThemeBrush("CardStrokeColorDefaultBrush"),
			BorderThickness = new Thickness(1.0),
			CornerRadius = new CornerRadius(radius),
			Padding = new Thickness(padH, padV, padH, padV)
		};
	}

	private static ComboBoxItem ChannelItem(string content, string tag)
	{
		return new ComboBoxItem
		{
			Content = content,
			Tag = tag
		};
	}

	private UIElement BuildUi()
	{
		LoginRoot = new StackPanel
		{
			Padding = new Thickness(40.0, 28.0, 40.0, 28.0),
			Spacing = 12.0,
			MaxWidth = 680.0,
			HorizontalAlignment = HorizontalAlignment.Left
		};
		LoginRoot.Children.Add(new TextBlock
		{
			Text = "账号绑定",
			FontSize = 28.0,
			FontWeight = FontWeights.Bold,
			Margin = new Thickness(0.0, 0.0, 0.0, 8.0)
		});
		StatusBar = new InfoBar
		{
			IsOpen = false,
			IsClosable = true
		};
		LoginRoot.Children.Add(StatusBar);
		ActivationGateBar = new InfoBar
		{
			IsOpen = false,
			IsClosable = false
		};
		ActivationGateText = new TextBlock
		{
			TextWrapping = TextWrapping.Wrap,
			VerticalAlignment = VerticalAlignment.Center
		};
		GoActivateButton = new Button
		{
			Content = "去激活",
			VerticalAlignment = VerticalAlignment.Center
		};
		GoActivateButton.Click += GoActivate_Click;
		StackPanel stackPanel = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Spacing = 12.0
		};
		stackPanel.Children.Add(ActivationGateText);
		stackPanel.Children.Add(GoActivateButton);
		ActivationGateBar.Content = stackPanel;
		LoginRoot.Children.Add(ActivationGateBar);
		LoginRoot.Children.Add(BuildVerifyPanel());
		LoginRoot.Children.Add(BuildSessionCard());
		return new ScrollViewer
		{
			VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
			HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
			Content = LoginRoot
		};
	}

	private Border BuildVerifyPanel()
	{
		Border border = Card(12.0, 16.0, 12.0);
		border.Margin = new Thickness(0.0, 8.0, 0.0, 0.0);
		border.Name = "VerifyPanel";
		StackPanel stackPanel = new StackPanel
		{
			Spacing = 8.0
		};
		stackPanel.Children.Add(new TextBlock
		{
			Text = "登录渠道"
		});
		ChannelSelect = new ComboBox
		{
			MinWidth = 220.0,
			VerticalAlignment = VerticalAlignment.Center
		};
		ThemeHelper.SolidComboPopup(ChannelSelect);
		ChannelSelect.Items.Add(ChannelItem("网易账号（邮箱/手机号）", "netease"));
		ChannelSelect.Items.Add(ChannelItem("4399 账号（用户名/手机号）", "4399"));
		ChannelSelect.Items.Add(ChannelItem("Cookie 加载账号", "cookie"));
		ChannelSelect.SelectionChanged += ChannelSelect_Changed;
		RegisterButton = new Button
		{
			Content = "注册账号",
			VerticalAlignment = VerticalAlignment.Center
		};
		RegisterButton.Click += Register_Click;
		StackPanel stackPanel2 = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Spacing = 8.0
		};
		stackPanel2.Children.Add(ChannelSelect);
		stackPanel2.Children.Add(RegisterButton);
		stackPanel.Children.Add(stackPanel2);
		AccountLabel = new TextBlock
		{
			Text = "网易账号"
		};
		stackPanel.Children.Add(AccountLabel);
		AccountBox = new TextBox();
		AccountBox.KeyDown += AccountBox_KeyDown;
		AccountBox.TextChanged += AccountBox_TextChanged;
		EmailDomainSelect = new ComboBox
		{
			MinWidth = 132.0,
			VerticalAlignment = VerticalAlignment.Center,
			SelectedIndex = 0,
			Visibility = Visibility.Collapsed
		};
		ThemeHelper.SolidComboPopup(EmailDomainSelect);
		EmailDomainSelect.Items.Add(ChannelItem("@163.com", "163.com"));
		EmailDomainSelect.Items.Add(ChannelItem("@qq.com", "qq.com"));
		EmailDomainSelect.Items.Add(ChannelItem("@126.com", "126.com"));
		EmailDomainSelect.Items.Add(ChannelItem("@yeah.net", "yeah.net"));
		EmailDomainSelect.Items.Add(ChannelItem("@vip.163.com", "vip.163.com"));
		EmailDomainSelect.Items.Add(ChannelItem("@188.com", "188.com"));
		Grid grid = new Grid
		{
			ColumnSpacing = 8.0
		};
		grid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = new GridLength(1.0, GridUnitType.Star)
		});
		grid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = GridLength.Auto
		});
		Grid.SetColumn(AccountBox, 0);
		grid.Children.Add(AccountBox);
		Grid.SetColumn(EmailDomainSelect, 1);
		grid.Children.Add(EmailDomainSelect);
		stackPanel.Children.Add(grid);
		PasswordLabel = new TextBlock
		{
			Text = "登录密码"
		};
		stackPanel.Children.Add(PasswordLabel);
		PasswordBox = new PasswordBox();
		SendCodeButton = new Button
		{
			Content = "发送验证码",
			MinWidth = 112.0,
			Visibility = Visibility.Collapsed
		};
		SendCodeButton.Click += SendCode_Click;
		PasswordRow = new Grid
		{
			ColumnSpacing = 8.0
		};
		PasswordRow.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = new GridLength(1.0, GridUnitType.Star)
		});
		PasswordRow.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = GridLength.Auto
		});
		Grid.SetColumn(PasswordBox, 0);
		PasswordRow.Children.Add(PasswordBox);
		Grid.SetColumn(SendCodeButton, 1);
		PasswordRow.Children.Add(SendCodeButton);
		stackPanel.Children.Add(PasswordRow);
		CookieConvertPanel = Card(8.0, 12.0, 10.0, "CardBackgroundFillColorSecondaryBrush");
		CookieConvertPanel.Visibility = Visibility.Collapsed;
		StackPanel stackPanel3 = new StackPanel
		{
			Spacing = 6.0
		};
		stackPanel3.Children.Add(new TextBlock
		{
			Text = "网易账密转 Cookie",
			FontWeight = FontWeights.SemiBold
		});
		stackPanel3.Children.Add(new TextBlock
		{
			Text = "输入网易邮箱与密码生成 x19 Cookie 填入上方再「验证并绑定」（替代桌面版「网易163账号转Cookies」工具）。生成的 Cookie 会保存到本机，密码不保存。",
			Opacity = 0.7,
			FontSize = 12.0,
			TextWrapping = TextWrapping.Wrap
		});
		CookieEmailBox = new TextBox
		{
			PlaceholderText = "网易邮箱账号（如 name@163.com，可只填 name）"
		};
		stackPanel3.Children.Add(CookieEmailBox);
		CookiePasswordBox = new PasswordBox
		{
			PlaceholderText = "登录密码"
		};
		stackPanel3.Children.Add(CookiePasswordBox);
		CookieConvertButton = new Button
		{
			Content = "账密转Cookie"
		};
		CookieConvertButton.Click += CookieConvert_Click;
		CopyCookieButton = new Button
		{
			Content = "一键复制 Cookie",
			Visibility = Visibility.Collapsed
		};
		CopyCookieButton.Click += CopyCookie_Click;
		CookieConvertHint = new TextBlock
		{
			VerticalAlignment = VerticalAlignment.Center,
			FontSize = 12.0,
			Opacity = 0.7,
			TextWrapping = TextWrapping.Wrap
		};
		StackPanel stackPanel4 = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Spacing = 8.0
		};
		stackPanel4.Children.Add(CookieConvertButton);
		stackPanel4.Children.Add(CopyCookieButton);
		stackPanel4.Children.Add(CookieConvertHint);
		stackPanel3.Children.Add(stackPanel4);
		CookieConvertPanel.Child = stackPanel3;
		stackPanel.Children.Add(CookieConvertPanel);
		ChannelHint = new TextBlock
		{
			FontSize = 12.0,
			Opacity = 0.7,
			TextWrapping = TextWrapping.Wrap,
			Visibility = Visibility.Collapsed
		};
		stackPanel.Children.Add(ChannelHint);
		VerifyButton = new Button
		{
			Content = "验证并绑定",
			HorizontalAlignment = HorizontalAlignment.Left,
			Margin = new Thickness(0.0, 4.0, 0.0, 0.0)
		};
		VerifyButton.Click += Verify_Click;
		BusyRing = new ProgressRing
		{
			Width = 16.0,
			Height = 16.0,
			IsActive = false,
			Visibility = Visibility.Collapsed,
			VerticalAlignment = VerticalAlignment.Center
		};
		StackPanel stackPanel5 = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Spacing = 10.0
		};
		stackPanel5.Children.Add(VerifyButton);
		stackPanel5.Children.Add(BusyRing);
		_verifyStatusText = new TextBlock
		{
			Text = VerifyHintDefault,
			VerticalAlignment = VerticalAlignment.Center,
			FontSize = 12.0,
			Opacity = 0.7,
			TextWrapping = TextWrapping.Wrap,
			MaxWidth = 460.0
		};
		stackPanel5.Children.Add(_verifyStatusText);
		stackPanel.Children.Add(stackPanel5);
		// 修复登录环境（2026-11-24）：机理参考 404Launcher 逆向报告——网易按设备指纹/网络出口判定
		// 「登录环境异常 code=32」。此处备份并重置本机设备指纹、清理绑定旧指纹的会话材料，
		// 等价于 404 删除 .nel_state\device.json 后重启重新注册；账密与角色保留，只需重新登录。
		LoginEnvRepairButton = new Button
		{
			Content = "修复登录环境",
			Margin = new Thickness(0.0, 2.0, 0.0, 0.0)
		};
		LoginEnvRepairButton.Click += RepairLoginEnvironment_Click;
		_envRepairStatusText = new TextBlock
		{
			Text = "出现「登录环境异常 / code=32」时点此修复（重置设备指纹并清理旧会话，需重新登录）",
			VerticalAlignment = VerticalAlignment.Center,
			FontSize = 12.0,
			Opacity = 0.7,
			TextWrapping = TextWrapping.Wrap,
			MaxWidth = 460.0
		};
		StackPanel repairRow = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Spacing = 10.0
		};
		repairRow.Children.Add(LoginEnvRepairButton);
		repairRow.Children.Add(_envRepairStatusText);
		stackPanel.Children.Add(repairRow);
		stackPanel.Children.Add(BuildKeepAliveCard());
		border.Child = stackPanel;
		return border;
	}

	/// <summary>
	/// 第二种脱维护保活（2026-12-07）：调研证实沙盒能进服的净效果是「设备身份 + 会话缓存
	/// 被隔离重置」而非换出口 IP。这里给两条独立路径：换登录节点保活 / 重置设备指纹保活，
	/// 并支持在下拉里自选各网易登录网关节点，绕开按环境拒绝的接入点（code=32 假维护）。
	/// </summary>
	private Border BuildKeepAliveCard()
	{
		Border border = Card(12.0, 16.0, 12.0);
		StackPanel root = new StackPanel { Spacing = 10.0 };
		root.Children.Add(new TextBlock
		{
			Text = "脱维护保活（第二种方式）",
			FontWeight = Microsoft.UI.Text.FontWeights.SemiBold
		});
		root.Children.Add(new TextBlock
		{
			Text = "登录报「地区维护 / code=32」且换网络无效时，说明是当前登录节点或设备指纹被按环境拒绝。"
				+ "沙盒包住官方启动器能进服，本质是重建了设备身份与会话缓存、并换了接入节点。下面两条路径可分别尝试。",
			FontSize = 12.0,
			Opacity = 0.7,
			TextWrapping = TextWrapping.Wrap,
			MaxWidth = 460.0
		});

		// 节点自选下拉
		LoginCoreNodeCombo = new ComboBox
		{
			Header = "登录节点（切节点保活前先选这里）",
			MinWidth = 300.0
		};
		ThemeHelper.SolidComboPopup(LoginCoreNodeCombo);
		foreach (KeyValuePair<string, string> choice in NeteaseLogin.CoreNodeChoices)
		{
			LoginCoreNodeCombo.Items.Add(ChannelItem(choice.Key, choice.Value));
		}
		LoginCoreNodeCombo.SelectionChanged += LoginCoreNodeCombo_SelectionChanged;
		root.Children.Add(LoginCoreNodeCombo);

		// 两个保活按钮
		SwitchNodeKeepAliveButton = new Button
		{
			Content = "① 换节点保活",
			MinWidth = 132.0,
			Margin = new Thickness(0.0, 2.0, 0.0, 2.0)
		};
		SwitchNodeKeepAliveButton.Click += SwitchNodeKeepAlive_Click;
		ResetFingerprintKeepAliveButton = new Button
		{
			Content = "② 重置指纹保活",
			MinWidth = 132.0,
			Margin = new Thickness(0.0, 2.0, 0.0, 2.0)
		};
		ResetFingerprintKeepAliveButton.Click += ResetFingerprintKeepAlive_Click;
		_keepAliveStatusText = new TextBlock
		{
			Text = "①保留设备指纹、只换节点并清会话；②重置设备指纹、保留当前节点。均需重新登录一次。",
			VerticalAlignment = VerticalAlignment.Center,
			FontSize = 12.0,
			Opacity = 0.7,
			TextWrapping = TextWrapping.Wrap,
			MaxWidth = 460.0
		};
		StackPanel buttons = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Spacing = 10.0
		};
		buttons.Children.Add(SwitchNodeKeepAliveButton);
		buttons.Children.Add(ResetFingerprintKeepAliveButton);
		buttons.Children.Add(_keepAliveStatusText);
		root.Children.Add(buttons);
		border.Child = root;
		return border;
	}

	private void LoginCoreNodeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
	{
		if (_loadingNodes)
		{
			return;
		}
		string node = (LoginCoreNodeCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
		AppSettings settings = SettingsManager.Instance;
		settings.LoginCoreNode = node ?? "";
		SettingsManager.Save(settings);
		// 立即清缓存，让下次登录用新节点；无需重启程序。
		NeteaseLogin.ResetCoreEndpoints();
		LogHelper.Log("[保活] 登录节点已切换为：" + (string.IsNullOrWhiteSpace(node) ? "自动" : node));
	}

	private bool _loadingNodes;

	private void LoadSelectedCoreNode()
	{
		_loadingNodes = true;
		try
		{
			string node = SettingsManager.Instance.LoginCoreNode ?? "";
			ComboBoxItem? match = LoginCoreNodeCombo.Items.OfType<ComboBoxItem>()
				.FirstOrDefault((ComboBoxItem it) => string.Equals(it.Tag as string, node, StringComparison.OrdinalIgnoreCase));
			LoginCoreNodeCombo.SelectedItem = match ?? LoginCoreNodeCombo.Items[0];
		}
		finally
		{
			_loadingNodes = false;
		}
	}

	private Border BuildSessionCard()
	{
		Border border = Card(12.0, 16.0, 12.0);
		StackPanel stackPanel = new StackPanel
		{
			Spacing = 10.0
		};
		AutoLoginHint = new TextBlock
		{
			FontSize = 12.0,
			Opacity = 0.7,
			TextWrapping = TextWrapping.Wrap
		};
		AutoLoginAllButton = new Button
		{
			Content = "自动登录",
			MinWidth = 104.0,
			Margin = new Thickness(8.0, 2.0, 0.0, 2.0)
		};
		AutoLoginAllButton.Click += AutoLoginAll_Click;
		DelAllButton = new Button
		{
			Content = "全部删除",
			MinWidth = 96.0,
			Margin = new Thickness(0.0, 2.0, 4.0, 2.0)
		};
		DelAllButton.Click += DeleteAllSessions_Click;
		StackPanel stackPanel2 = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Spacing = 10.0,
			HorizontalAlignment = HorizontalAlignment.Right
		};
		stackPanel2.Children.Add(AutoLoginAllButton);
		stackPanel2.Children.Add(DelAllButton);
		Grid grid = new Grid
		{
			ColumnSpacing = 12.0,
			RowSpacing = 4.0
		};
		grid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = new GridLength(1.0, GridUnitType.Auto)
		});
		grid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = new GridLength(1.0, GridUnitType.Star)
		});
		grid.RowDefinitions.Add(new RowDefinition
		{
			Height = GridLength.Auto
		});
		grid.RowDefinitions.Add(new RowDefinition
		{
			Height = GridLength.Auto
		});
		TextBlock textBlock = new TextBlock
		{
			Text = "账号会话",
			FontWeight = FontWeights.SemiBold,
			VerticalAlignment = VerticalAlignment.Center
		};
		Grid.SetColumn(textBlock, 0);
		Grid.SetRow(textBlock, 0);
		grid.Children.Add(textBlock);
		stackPanel2.VerticalAlignment = VerticalAlignment.Center;
		stackPanel2.HorizontalAlignment = HorizontalAlignment.Right;
		Grid.SetColumn(stackPanel2, 1);
		Grid.SetRow(stackPanel2, 0);
		grid.Children.Add(stackPanel2);
		AutoLoginHint.HorizontalAlignment = HorizontalAlignment.Left;
		AutoLoginHint.VerticalAlignment = VerticalAlignment.Top;
		Grid.SetColumn(AutoLoginHint, 0);
		Grid.SetRow(AutoLoginHint, 1);
		Grid.SetColumnSpan(AutoLoginHint, 2);
		grid.Children.Add(AutoLoginHint);
		stackPanel.Children.Add(grid);
		// 兼容网易发烧启动器（2026-11-20 新增，仅此页显示）：
		// 开 = MhyunBox 让出会话优先级，切断所有自动建立新会话的链路（账密保活/自动重登/code=22 自动恢复/
		// 自动角色刷新/认证启动重建会话），只复用已保存会话（uni_sauth 校验），不顶掉官方启动器的同账号会话；
		// 关（默认）= 脱盒自主模式：自动链路全开，被顶立即自动重登抢回（优先级高于网易我的世界启动器）。
		ToggleSwitch compatSwitch = new ToggleSwitch
		{
			OnContent = "兼容网易",
			OffContent = "不兼容网易",
			IsOn = SettingsManager.Instance.CompatNeteaseLauncher,
			Margin = new Thickness(0.0, 2.0, 0.0, 0.0)
		};
		ToolTipService.SetToolTip(compatSwitch,
			"开启后 MhyunBox 不再自动重登/保活/重建会话（这些操作会顶掉官方启动器的同账号会话），"
			+ "只复用已保存的会话；需要换会话时请手动重新登录。"
			+ "关闭则回到脱盒自主模式：会话被顶时自动重登抢回，优先级高于官方启动器。");
		compatSwitch.Toggled += delegate
		{
			try
			{
				AppSettings instance = SettingsManager.Instance;
				instance.CompatNeteaseLauncher = compatSwitch.IsOn;
				SettingsManager.Save(instance);
				// 重新开启兼容模式时重置 code=10 一次性自动重登标记，给新一轮会话一次兜底机会
				if (compatSwitch.IsOn)
				{
					NeteaseAuthBridge.ResetCompatCode10Relog();
				}
				LogHelper.Log("[账号绑定] 兼容网易发烧启动器 => " + (compatSwitch.IsOn ? "开（让出会话优先级，不自动重建会话）" : "关（脱盒自主模式，被顶自动抢回）"));
				MainWindow.Instance?.ShowToast(compatSwitch.IsOn
					? "已开启兼容模式：MhyunBox 不再自动重建会话，官方启动器不会被顶"
					: "已关闭兼容模式：脱盒自主模式，会话被顶时自动重登抢回", ok: true);
			}
			catch (Exception exCompat)
			{
				LogHelper.LogError(exCompat, "[账号绑定] 切换兼容模式失败");
			}
		};
		// 两个开关打横放（2026-11-20）：左 = 兼容网易开关，右 = 代理流模式开关，同一行并排。
		StackPanel switchRow = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Spacing = 24.0,
			Margin = new Thickness(0.0, 2.0, 0.0, 0.0)
		};
		switchRow.Children.Add(compatSwitch);
		// 代理流模式开关（2026-11-20 从「客户端配置与启动」卡移回账号绑定页，与兼容开关同款右侧状态提示，不带标题）：
		// 关 = 正常代理登录（单目标直连），开 = 防DDOS模式；与设置页 / 首页 / 快速启动共用同一份设置。
		try
		{
			switchRow.Children.Add(SettingsPage.CreateProxyModeSelector(withHeader: false));
		}
		catch (Exception exMode)
		{
			LogHelper.DebugError(exMode, "[账号绑定] 代理流模式开关构建失败");
		}
		stackPanel.Children.Add(switchRow);
		// 自动登录的保活机制已内置（账密每 6 小时重登一次），不再提供单独开关与长说明文案。
		// 风控提醒横幅与冷静期已移除（2026-11-11）：登录环境异常问题不复存在，程序不设自设门槛。
		SessionListPanel = new StackPanel
		{
			Spacing = 8.0
		};
		stackPanel.Children.Add(new ScrollViewer
		{
			MaxHeight = 400.0,
			VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
			HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
			Content = SessionListPanel
		});
		border.Child = stackPanel;
		return border;
	}

	private void ChannelSelect_Changed(object sender, SelectionChangedEventArgs e)
	{
		_smsCodeSent = false;
		bool flag = SelectedChannel == "cookie";
		bool flag2 = SelectedChannel == "4399";
		AccountBox.AcceptsReturn = flag;
		AccountBox.MinHeight = (flag ? 84.0 : 0.0);
		AccountBox.TextWrapping = ((!flag) ? TextWrapping.NoWrap : TextWrapping.Wrap);
		PasswordRow.Visibility = (flag ? Visibility.Collapsed : Visibility.Visible);
		PasswordLabel.Visibility = (flag ? Visibility.Collapsed : Visibility.Visible);
		CookieConvertPanel.Visibility = ((!flag) ? Visibility.Collapsed : Visibility.Visible);
		CopyCookieButton.Visibility = ((!flag) ? Visibility.Collapsed : Visibility.Visible);
		RegisterButton.Visibility = (flag ? Visibility.Collapsed : Visibility.Visible);
		if (flag2)
		{
			ChannelHint.Text = "提示：推荐直接在程序内用「4399 账号密码登录」绑定；手机号可点「发送验证码」改用短信验证码登录。";
			ChannelHint.Visibility = Visibility.Visible;
		}
		else
		{
			ChannelHint.Visibility = Visibility.Collapsed;
		}
		if (!flag)
		{
			CookieConvertHint.Text = "";
		}
		UpdateChannelMarkers();
	}

	private void AccountBox_TextChanged(object sender, TextChangedEventArgs e)
	{
		_smsCodeSent = false;
		UpdateChannelMarkers();
	}

	private static bool IsPhone(string account)
	{
		if (!string.IsNullOrWhiteSpace(account))
		{
			return PhoneRegex.IsMatch(account.Trim());
		}
		return false;
	}

	private void UpdateChannelMarkers()
	{
		string selectedChannel = SelectedChannel;
		if (selectedChannel == "cookie")
		{
			AccountLabel.Text = "x19 Cookie";
			AccountBox.PlaceholderText = "粘贴由网易账密转换出的 x19 Cookie JSON";
			SendCodeButton.Visibility = Visibility.Collapsed;
			EmailDomainSelect.Visibility = Visibility.Collapsed;
			return;
		}
		bool flag = selectedChannel == "4399";
		if (IsPhone(AccountBox.Text))
		{
			// 用户定版（2026-11-01）：手机号只走短信验证码登录（密码登录仅用于邮箱/用户名）
			AccountLabel.Text = (flag ? "4399 手机号" : "网易手机号");
			AccountBox.PlaceholderText = "11 位手机号";
			SendCodeButton.Visibility = Visibility.Visible;
			if (_smsCodeSent)
			{
				PasswordLabel.Text = "验证码";
				PasswordBox.PlaceholderText = "输入接收到的短信验证码";
			}
			else
			{
				PasswordLabel.Text = "短信验证码";
				PasswordBox.PlaceholderText = "点「发送验证码」后输入短信验证码（手机号不支持密码登录）";
			}
			EmailDomainSelect.Visibility = Visibility.Collapsed;
		}
		else
		{
			SendCodeButton.Visibility = Visibility.Collapsed;
			AccountLabel.Text = (flag ? "4399 账号" : "网易账号");
			AccountBox.PlaceholderText = (flag ? "4399 用户名或手机号" : "网易账号（邮箱或手机号）");
			PasswordLabel.Text = "登录密码";
			PasswordBox.PlaceholderText = "登录密码（仅本次验证使用，不保存）";
			EmailDomainSelect.Visibility = (flag ? Visibility.Collapsed : Visibility.Visible);
		}
	}

	private void AccountBox_KeyDown(object sender, KeyRoutedEventArgs e)
	{
		if (e.Key == VirtualKey.Enter)
		{
			e.Handled = true;
			if (string.IsNullOrWhiteSpace(AccountBox.Text))
			{
				ShowInfo("请先输入账号", ok: false);
				AccountBox.Focus(FocusState.Programmatic);
			}
			else if (PasswordRow.Visibility == Visibility.Visible && string.IsNullOrEmpty(PasswordBox.Password))
			{
				PasswordBox.Focus(FocusState.Programmatic);
			}
			else
			{
				VerifyButton.Focus(FocusState.Programmatic);
			}
		}
	}

	private string MergeEmailDomain(string input)
	{
		string text = input?.Trim() ?? "";
		if (string.IsNullOrWhiteSpace(text) || text.Contains('@'))
		{
			return text;
		}
		string text2 = (EmailDomainSelect.SelectedItem as ComboBoxItem)?.Tag as string;
		if (string.IsNullOrWhiteSpace(text2))
		{
			text2 = "163.com";
		}
		return text + "@" + text2;
	}

	private async void SendCode_Click(object sender, RoutedEventArgs e)
	{
		string phone = AccountBox.Text.Trim();
		if (string.IsNullOrWhiteSpace(phone))
		{
			ShowInfo("请先填写手机号", ok: false);
			return;
		}
		if (!IsPhone(phone))
		{
			ShowInfo("请填写 11 位手机号后再获取验证码", ok: false);
			return;
		}
		SendCodeButton.IsEnabled = false;
		StatusBar.IsOpen = false;
		string channel = SelectedChannel;
		string? verifyUrl = null;
		NeteaseLogin.SmsUpVerifyInfo? smsUp = null;
		string? directTicket = null;
		try
		{
			string message;
			bool flag;
			if (channel == "4399")
			{
				var (ok4, msg4) = await Task.Run(async delegate
				{
					using Login4399Service svc = new Login4399Service();
					return await svc.SendSmsCodeAsync(phone);
				});
				flag = ok4;
				message = msg4;
			}
			else
			{
				var (okN, msgN, urlN, smsUpN, ticketN) = await Task.Run(async delegate
				{
					using NeteaseLogin login = new NeteaseLogin();
					return await login.SendSmsCodeAsync(phone);
				});
				flag = okN;
				message = msgN;
				verifyUrl = urlN;
				smsUp = smsUpN;
				directTicket = ticketN;
			}
			if (flag)
			{
				_smsCodeSent = true;
			}
			ShowInfo(message, flag, flag ? "验证码已发送" : null);
			// 上行验证通过：get_sms 直接返回 ticket → 自动完成登录绑定（免验证码）
			if (flag && !string.IsNullOrWhiteSpace(directTicket))
			{
				_ = CompleteMobileTicketLoginAsync(phone, directTicket);
				UpdateChannelMarkers();
				return;
			}
			// 短信上行验证（code=1373）：展示指引（向指定号码发送内容）+ 完成后自动重试
			if (!flag && smsUp != null)
			{
				ShowSmsUpDialog(phone, channel, smsUp);
			}
			// 验证码发送达到上限 / 触发风控：引导完成网易安全验证（页面可能要求向指定手机号发送短信），完成后自动重试
			else if (!flag && !string.IsNullOrEmpty(message) && (message.Contains("上限") || message.Contains("频繁") || message.Contains("稍后再试") || message.Contains("too many") || message.Contains("Too Many") || message.Contains("frequency") || verifyUrl != null))
			{
				ShowRiskVerifyDialog(phone, channel, verifyUrl);
			}
			UpdateChannelMarkers();
		}
		finally
		{
			SendCodeButton.IsEnabled = true;
		}
	}

	private async void CookieConvert_Click(object sender, RoutedEventArgs e)
	{
		if (SelectedChannel != "cookie")
		{
			return;
		}
		string email = MergeEmailDomain(CookieEmailBox.Text);
		string password = CookiePasswordBox.Password;
		if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
		{
			ShowInfo("请填写网易邮箱和登录密码后再转换", ok: false, "转换失败");
			return;
		}
		CookieConvertButton.IsEnabled = false;
		CookieConvertHint.Text = "正在转换…";
		StatusBar.IsOpen = false;
		try
		{
			NeteaseLogin login = new NeteaseLogin();
			NeteaseLoginResult neteaseLoginResult;
			try
			{
				neteaseLoginResult = await Task.Run(() => login.LoginAsync(email, password, createSession: false));
			}
			finally
			{
				if (login != null)
				{
					((IDisposable)login).Dispose();
				}
			}
			if (neteaseLoginResult.Success && !string.IsNullOrWhiteSpace(neteaseLoginResult.CookieJson))
			{
				AccountBox.Text = neteaseLoginResult.CookieJson;
				CookieConvertHint.Text = "已生成 Cookie，请点「验证并绑定」完成绑定。";
				ShowInfo(string.IsNullOrWhiteSpace(neteaseLoginResult.Nickname) ? "Cookie 转换成功" : ("Cookie 转换成功：" + neteaseLoginResult.Nickname), ok: true, "转换成功");
				return;
			}
			CookieConvertHint.Text = "";
			ShowInfo(neteaseLoginResult.Message, ok: false, "转换失败");
			if (!string.IsNullOrWhiteSpace(neteaseLoginResult.VerifyUrl))
			{
				OpenVerifyUrl(neteaseLoginResult.VerifyUrl);
			}
		}
		catch (Exception ex)
		{
			Exception ex2 = ex;
			CookieConvertHint.Text = "";
			LogHelper.LogError(ex2, "账密转 Cookie 异常");
			ShowInfo("转换异常：" + ex2.Message, ok: false, "转换失败");
		}
		finally
		{
			CookieConvertButton.IsEnabled = true;
		}
	}

	private void CopyCookie_Click(object sender, RoutedEventArgs e)
	{
		string text = AccountBox.Text.Trim();
		if (string.IsNullOrWhiteSpace(text))
		{
			ShowInfo("当前没有可复制的 Cookie 内容", ok: false);
			return;
		}
		DataPackage dataPackage = new DataPackage();
		dataPackage.SetText(text);
		Clipboard.SetContent(dataPackage);
		ShowInfo("Cookie 已复制到剪贴板", ok: true);
	}

	private async void Verify_Click(object sender, RoutedEventArgs e)
	{
		string selectedChannel = SelectedChannel;
		string account = AccountBox.Text.Trim();
		string password = PasswordBox.Password;
		bool flag = selectedChannel == "cookie";
		// 用户定版（2026-11-01）：手机号只走短信验证码登录——未发送验证码时不接受密码提交
		if (!flag && IsPhone(account) && !_smsCodeSent)
		{
			ShowInfo("手机号登录请点「发送验证码」后输入短信验证码；密码登录请使用邮箱账号" + ((selectedChannel == "4399") ? "或 4399 用户名" : ""), ok: false);
			return;
		}
		if (string.IsNullOrWhiteSpace(account) || (!flag && string.IsNullOrWhiteSpace(password)))
		{
			if (flag)
			{
				ShowInfo("请先粘贴 x19 Cookie 后再加载账号", ok: false);
			}
			else if (IsPhone(account) && _smsCodeSent)
			{
				ShowInfo("请填写手机号和短信验证码后再登录", ok: false);
			}
			else
			{
				ShowInfo((selectedChannel == "netease") ? "请填写网易账号（邮箱或手机号）和登录密码后再验证" : "请填写 4399 账号和密码后再验证", ok: false);
			}
			return;
		}
		SetBusy(busy: true);
		// 手动登录优先：挂起该账号的自动重登（否则旧 Cookie 的自动链路会与新账密登录并发，
		// 网易侧表现为「登录环境异常 code=32」，用户看到的就是新账密也登不上）。
		AccountAutoLoginService.BeginManualLogin(selectedChannel, account);
		StatusBar.IsOpen = false;
		try
		{
			bool flag2 = IsPhone(account);
			bool smsLogin = flag2 && _smsCodeSent;
			string storeChannel = selectedChannel;
			NeteaseLoginResult neteaseLoginResult;
			if (selectedChannel == "netease")
			{
				if (smsLogin)
				{
					storeChannel = "netease-mobile";
					NeteaseLogin smsLoginService = new NeteaseLogin();
					try
					{
						neteaseLoginResult = await Task.Run(() => smsLoginService.LoginWithSmsCodeAsync(account, password));
					}
					finally
					{
						if (smsLoginService != null)
						{
							((IDisposable)smsLoginService).Dispose();
						}
					}
				}
				else
				{
					// 网易密码登录只可能是邮箱（手机号已在入口处拦截，只走验证码）
					string merged = MergeEmailDomain(account);
					NeteaseLogin login = new NeteaseLogin();
					try
					{
						neteaseLoginResult = await Task.Run(() => login.LoginAsync(merged, password));
					}
					finally
					{
						if (login != null)
						{
							((IDisposable)login).Dispose();
						}
					}
				}
			}
			else if (flag)
			{
				NeteaseLogin cookieLogin = new NeteaseLogin();
				try
				{
					neteaseLoginResult = await Task.Run(() => cookieLogin.LoginWithCookieAsync(account, "netease"));
					if (neteaseLoginResult.Success)
					{
						neteaseLoginResult.CookieJson = account;
						account = CookieAccount(account);
						storeChannel = "netease";
					}
				}
				finally
				{
					if (cookieLogin != null)
					{
						((IDisposable)cookieLogin).Dispose();
					}
				}
			}
			else
			{
				storeChannel = (smsLogin ? "4399-mobile" : "4399");
				neteaseLoginResult = await Task.Run(async delegate
				{
					string cookie;
					using (Login4399Service svc = new Login4399Service())
					{
						Login4399Result login4399Result = (smsLogin ? (await svc.LoginWithSmsCodeAsync(account, password)) : (await svc.LoginAsync(account, password)));
						Login4399Result login4399Result2 = login4399Result;
						Login4399Result login4399Result3 = login4399Result2;
						if (!login4399Result3.Success)
						{
							return new NeteaseLoginResult
							{
								Success = false,
								Message = login4399Result3.Message
							};
						}
						cookie = login4399Result3.CookieJson;
					}
					using NeteaseLogin netease = new NeteaseLogin();
					NeteaseLoginResult neteaseLoginResult2 = await netease.LoginWithCookieAsync(cookie, "4399pc");
					if (neteaseLoginResult2.Success && string.IsNullOrWhiteSpace(neteaseLoginResult2.CookieJson))
					{
						neteaseLoginResult2.CookieJson = cookie;
					}
					return neteaseLoginResult2;
				});
			}
			if (neteaseLoginResult.Success)
			{
				if (string.IsNullOrWhiteSpace(neteaseLoginResult.CookieJson))
				{
					neteaseLoginResult.CookieJson = Current?.CookieJson ?? "";
				}
				string item = AccountStore.BindVerified(storeChannel, account, neteaseLoginResult).Message;
				// 手动登录成功：解除该账号的自动登录暂停（手动不受限，成功即说明会话已恢复）
				AccountAutoLoginService.ClearAutoLoginSuspension(storeChannel, account);
				// 账密登录（4399 账密 / 网易账密直登，均非短信验证码）：明文保存账密，供自动重登持续换新会话（每 30 分钟账密重拉 + 失效兜底）
				if ((storeChannel == "4399" || storeChannel == "netease") && !smsLogin && !string.IsNullOrWhiteSpace(password))
				{
					// 网易账密登录实际用的是补全域名后的账号，保存完整登录账号以便自动重登时直接使用
					string credUser = (storeChannel != "netease" || IsPhone(account)) ? account : MergeEmailDomain(account);
					AccountStore.LocalAccount saved = AccountStore.All.FirstOrDefault((AccountStore.LocalAccount a) => string.Equals(a.Channel, storeChannel, StringComparison.Ordinal) && string.Equals(a.Account, account, StringComparison.OrdinalIgnoreCase));
					if (saved != null && (saved.LoginUserPlain != credUser || saved.LoginPassPlain != password))
					{
						saved.SetCredentials(credUser, password);
						AccountStore.Save(saved);
						LogHelper.Log("[账号存储] 已保存 " + storeChannel + " 账密（本地加密，用于自动账密重登）: " + AccountStore.Mask(account));
					}
				}
				ShowInfo("登录成功 · " + item, ok: true);
				RefreshAccountList();
				PasswordBox.Password = "";
				AccountBox.Text = "";
				ElsewhereLoginNotice.Clear(storeChannel, account);
				_ = ProbeElsewhereLoginAsync(storeChannel, account, neteaseLoginResult.EntityId, neteaseLoginResult.Token);
				await CaptureRolesAsync(account, neteaseLoginResult, storeChannel);
				AccountBox.Focus(FocusState.Programmatic);
			}
			else
			{
				string failMessage = neteaseLoginResult.Message;
				// 命中 code=32 / login abnormally：给出去向明确的本地侧修复入口，避免用户反复试账密
				if (AccountAutoLoginService.IsLoginEnvironmentBlockText(failMessage))
				{
					failMessage += "\n\n可点下方「修复登录环境」：备份并重置本机设备指纹、清理旧会话后重新登录。若修复后仍报该错误，属于网络出口风控，请关闭加速器/VPN 或更换网络再试。";
				}
				ShowInfo(failMessage, ok: false);
				if (!string.IsNullOrWhiteSpace(neteaseLoginResult.VerifyUrl))
				{
					// 网易要求安全验证（code=1351）：自动打开验证页，并给出「完成验证后一键自动重登」入口
					OpenVerifyUrl(neteaseLoginResult.VerifyUrl);
					ShowRiskVerifyDialog(account, selectedChannel, neteaseLoginResult.VerifyUrl);
				}
			}
		}
		finally
		{
			SetBusy(busy: false);
		}
	}

	private static string CookieAccount(string cookieJson)
	{
		try
		{
			using JsonDocument jsonDocument = JsonDocument.Parse(cookieJson);
			JsonElement rootElement = jsonDocument.RootElement;
			if (rootElement.ValueKind == JsonValueKind.Object && rootElement.TryGetProperty("sdkuid", out var value) && value.ValueKind == JsonValueKind.String)
			{
				string text = value.GetString();
				if (!string.IsNullOrWhiteSpace(text))
				{
					return text;
				}
			}
			if (rootElement.ValueKind == JsonValueKind.Object && rootElement.TryGetProperty("sessionid", out var value2) && value2.ValueKind == JsonValueKind.String)
			{
				string text2 = value2.GetString();
				if (!string.IsNullOrWhiteSpace(text2))
				{
					return text2;
				}
			}
		}
		catch
		{
		}
		return "Cookie账号";
	}

	private static async Task CaptureRolesAsync(string account, NeteaseLoginResult result, string channel)
	{
		if (!string.IsNullOrWhiteSpace(result.EntityId) && !string.IsNullOrWhiteSpace(result.Token))
		{
			var (flag, dictionary, text) = await NeteaseRoleService.CaptureRolesAsync(serverNames: ServerPresets.All.Select((ServerPreset p) => p.Name).ToList(), userId: result.EntityId, userToken: result.Token);
			if (flag)
			{
				AccountStore.UpdateRoles(channel, account, dictionary);
			}
			List<string> values = dictionary.SelectMany((KeyValuePair<string, List<string>> kv) => kv.Value).ToList();
			LogHelper.Log("[角色抓取] " + account + " " + channel + " => " + (flag ? string.Join(" / ", values) : text));
		}
	}

	/// <summary>登录后顺手探测一次商城接口：若提示疑似别处登录则标记提醒（仅提醒，不影响使用）。</summary>
	private static async Task ProbeElsewhereLoginAsync(string channel, string account, string entityId, string token)
	{
		try
		{
			if (string.IsNullOrWhiteSpace(entityId) || string.IsNullOrWhiteSpace(token))
			{
				return;
			}
			await NeteaseShopService.GetCurrencyAsync(entityId, token);
		}
		catch (Exception ex) when (ElsewhereLoginNotice.IsElsewhereMessage(ex.Message))
		{
			ElsewhereLoginNotice.Mark(channel, account, "登录后探测商城：疑似在别处登录。" + ex.Message);
		}
		catch
		{
		}
	}

	private void Register_Click(object sender, RoutedEventArgs e)
	{
		string selectedChannel = SelectedChannel;
		string text = ((!(selectedChannel == "netease")) ? ((!(selectedChannel == "4399")) ? "" : "https://pt.4399.com/reg/") : "https://zc.reg.163.com/regInitialized?onlyNetease=1&fromH5=1&tp=4#/");
		string text2 = text;
		if (string.IsNullOrEmpty(text2))
		{
			ShowInfo("当前渠道暂不支持注册（Cookie 加载账号无需注册）", ok: false);
			return;
		}
		try
		{
			Process.Start(new ProcessStartInfo(text2)
			{
				UseShellExecute = true
			});
		}
		catch (Exception ex)
		{
			LogHelper.LogError(ex, "打开注册页面失败");
			ShowInfo("打开注册页面失败", ok: false);
		}
	}

	private void GoActivate_Click(object sender, RoutedEventArgs e)
	{
		MainWindow.Instance?.NavigateTo("HomePage");
	}

	private static void OpenVerifyUrl(string url)
	{
		try
		{
			Process.Start(new ProcessStartInfo(url)
			{
				UseShellExecute = true
			});
		}
		catch
		{
		}
	}

	private static string AccountUidLabel(AccountStore.LocalAccount acc)
	{
		string channel = acc.Channel;
		if (1 == 0)
		{
		}
		string text = channel switch
		{
			"netease" => "网易:", 
			"netease-mobile" => "网易手机:", 
			"4399" => "4399:", 
			"4399-mobile" => "4399手机:", 
			_ => "", 
		};
		if (1 == 0)
		{
		}
		string text2 = text + (acc.Account ?? "(空账号)");
		if (!string.IsNullOrWhiteSpace(acc.Nickname) && !string.Equals(acc.Nickname, acc.Account, StringComparison.Ordinal))
		{
			text2 = text2 + "（" + acc.Nickname + "）";
		}
		if (!string.IsNullOrWhiteSpace(acc.EntityId))
		{
			text2 = text2 + "  uid:" + acc.EntityId;
		}
		return text2;
	}

	private void RefreshAccountList()
	{
		if (SessionListPanel == null)
		{
			return;
		}
		SessionListPanel.Children.Clear();
		List<AccountStore.LocalAccount> list = AccountStore.All.ToList();
		if (list.Count == 0)
		{
			AutoLoginAllButton.Visibility = Visibility.Collapsed;
			AutoLoginHint.Text = "";
			SessionListPanel.Children.Add(new TextBlock
			{
				Text = "暂无保存的账号会话，请先在上方登录绑定账号。",
				Opacity = 0.6,
				TextWrapping = TextWrapping.Wrap
			});
			return;
		}
		bool flag = list.Any((AccountStore.LocalAccount a) => a.AutoLogin);
		AutoLoginAllButton.Visibility = Visibility.Visible;
		AutoLoginAllButton.Content = (flag ? "关闭自动登录" : "自动登录");
		// 用户定版：账号会话区不再显示保活说明长文案（自动登录状态由按钮本身表达）。
		AutoLoginHint.Text = "";
		// 平铺展示全部账号（用户定版：不再按渠道插分组头，账号列表直接排列）
		foreach (AccountStore.LocalAccount item in list)
		{
			SessionListPanel.Children.Add(BuildAccountRow(item));
		}
	}

	/// <summary>
	/// 验证码达上限 / 网易风控时的安全验证引导（逆向参考 404Launcher 的 verify_url 模式）：
	/// 1. 打开网易安全验证页面（响应里的 verify_url 优先；页面可能要求向指定手机号发送短信验证，用手机发一条即可）；
	/// 2. 用户完成验证后点「我已完成验证」：
	///    - 邮箱/用户名 + 密码账号：自动重新执行登录，直接拿正常有效 token 完成绑定；
	///    - 手机号账号：自动重新发送验证码（完成验证后上限/风控通常已解除）。
	/// </summary>
	private async void ShowRiskVerifyDialog(string account, string channel, string? verifyUrl)
	{
		try
		{
			bool hasPassword = !IsPhone(account) && !string.IsNullOrEmpty(PasswordBox.Password);
			string finishText = hasPassword ? "我已完成验证，立即重新登录" : "我已完成验证，重新发送验证码";
			ContentDialog contentDialog = new ContentDialog
			{
				Title = "需要完成网易安全验证",
				Content = new TextBlock
				{
					Text = (IsPhone(account)
						? "该手机号今日免费验证码发送数量已达上限（或触发了风控），需要先完成一次网易安全验证：\n\n"
						: "网易检测到本次登录存在风险，需要先完成一次账号安全验证：\n\n")
						+ "1. 点「打开网易安全验证页面」，在页面完成验证（可能要求向指定手机号发送验证短信，请按页面提示用手机发送）\n"
						+ "2. 完成后回到这里点「" + finishText + "」，程序会自动继续登录\n\n"
						+ "完成验证后本机网络环境的风险等级会降低，登录/验证码通常即可恢复正常。",
					TextWrapping = TextWrapping.Wrap
				},
				PrimaryButtonText = "打开网易安全验证页面",
				SecondaryButtonText = finishText,
				CloseButtonText = "取消",
				DefaultButton = ContentDialogButton.Primary,
				XamlRoot = XamlRoot
			};
			ContentDialogResult result = await DialogGate.ShowAsync(contentDialog);
			if (result == ContentDialogResult.Primary)
			{
				string url = (string.IsNullOrWhiteSpace(verifyUrl) ? "https://pay.163.com/" : verifyUrl);
				Process.Start(new ProcessStartInfo(url)
				{
					UseShellExecute = true
				});
				ShowInfo("已打开网易安全验证页面，完成验证后回来点「" + finishText + "」继续", ok: true, "安全验证");
				// 弹窗已被 Primary 消费关闭：再弹一次只留「我已完成」入口，方便用户验证完直接继续
				await ShowRiskVerifyFinishDialog(account, channel, verifyUrl);
			}
			else if (result == ContentDialogResult.Secondary)
			{
				await FinishRiskVerifyAsync(account, channel);
			}
		}
		catch
		{
		}
	}

	/// <summary>
	/// 短信上行验证弹窗（mkey code=1373）：网易要求用本机号向指定号码发送特定内容的短信完成验证。
	/// 用户定版（2026-11-03）：点「我已发送」弹窗不关闭，就地轮询 10 秒；
	/// 轮询成功自动登录并关闭弹窗，10 秒未成功则恢复原界面，可再次点击。
	/// </summary>
	private async void ShowSmsUpDialog(string phone, string channel, NeteaseLogin.SmsUpVerifyInfo smsUp)
	{
		try
		{
			string url = smsUp.VerifyUrl;
			LogHelper.Log("[smsup] 弹出短信上行验证指引: phone=" + AccountStore.Mask(phone) + ", reason=" + smsUp.Reason + ", content=" + smsUp.Content + ", 字段=" + string.Join(";", smsUp.ReplyFields.Select((KeyValuePair<string, string> kv) => kv.Key + "=" + kv.Value)) + ", verifyUrl=" + (url ?? "(无)"));
			string tryButtonText = "我已发送，尝试登录";
			string guideText = smsUp.Guide + "\n\n点「" + tryButtonText + "」检查验证状态；成功后自动完成登录。\n注意：必须用账号绑定的那个手机号（本机）发送，用别的号码发网易不会确认。";
			TextBlock tblock = new TextBlock
			{
				Text = guideText,
				TextWrapping = TextWrapping.Wrap,
				IsTextSelectionEnabled = true
			};
			ContentDialog dialog = new ContentDialog
			{
				Title = "需要短信上行验证",
				Content = tblock,
				PrimaryButtonText = ((string.IsNullOrWhiteSpace(url)) ? tryButtonText : "打开网易验证页面"),
				SecondaryButtonText = ((string.IsNullOrWhiteSpace(url)) ? "" : tryButtonText),
				CloseButtonText = "取消",
				DefaultButton = ContentDialogButton.Primary,
				XamlRoot = XamlRoot
			};
			bool busy = false;
			async void OnClick(ContentDialogButtonClickEventArgs args, bool isTryLogin)
			{
				args.Cancel = true; // 弹窗保持打开，轮询结束后再决定关闭或恢复
				if (busy)
				{
					return;
				}
				if (!isTryLogin)
				{
					try
					{
						Process.Start(new ProcessStartInfo(url)
						{
							UseShellExecute = true
						});
					}
					catch
					{
					}
					return;
				}
				busy = true;
				dialog.IsPrimaryButtonEnabled = false;
				dialog.IsSecondaryButtonEnabled = false;
				tblock.Text = "正在等待上行短信验证生效…（10 秒内自动确认，成功后自动登录）";
				Progress<string> progress = new Progress<string>(delegate (string t)
				{
					tblock.Text = t;
				});
				bool done = await TrySmsUpCheckOnceAsync(phone, channel, smsUp, progress);
				if (done)
				{
					LogHelper.Log("[smsup] 上行验证完成，关闭指引弹窗");
					dialog.Hide();
					return;
				}
				// 未通过：恢复原界面，可再次点击
				tblock.Text = guideText + "\n\n刚刚 10 秒内未确认到上行短信，发送后稍等片刻可再点一次。";
				dialog.IsPrimaryButtonEnabled = true;
				dialog.IsSecondaryButtonEnabled = true;
				busy = false;
			}
			dialog.PrimaryButtonClick += delegate (ContentDialog s, ContentDialogButtonClickEventArgs args)
			{
				OnClick(args, string.IsNullOrWhiteSpace(url));
			};
			dialog.SecondaryButtonClick += delegate (ContentDialog s, ContentDialogButtonClickEventArgs args)
			{
				OnClick(args, true);
			};
			await DialogGate.ShowAsync(dialog);
		}
		catch
		{
		}
	}

	/// <summary>
	/// 单次触发的上行验证确认（点一次触发一轮轮询）：get_sms 初查 →
	/// 仍要求上行验证时，按 WPFLauncher_Hook 还原的协议循环调 verify_sms（up_content=回复内容），
	/// 每 5 秒一次、最长 10 秒；拿到 ticket 自动免验证码直登绑定。
	/// dialogProgress：弹窗内进度文本回调（可选）。
	/// </summary>
	private async Task<bool> TrySmsUpCheckOnceAsync(string phone, string channel, NeteaseLogin.SmsUpVerifyInfo? smsUpHint, IProgress<string>? dialogProgress = null)
	{
		SendCodeButton.IsEnabled = false;
		StatusBar.IsOpen = false;
		try
		{
			if (channel == "4399")
			{
				var (ok4, msg4) = await Task.Run(async delegate
				{
					using Login4399Service svc = new Login4399Service();
					return await svc.SendSmsCodeAsync(phone);
				});
				ShowInfo(msg4, ok4, ok4 ? "验证码已发送" : null);
				if (ok4)
				{
					_smsCodeSent = true;
					UpdateChannelMarkers();
					return true;
				}
				return false;
			}
			using NeteaseLogin login = new NeteaseLogin();
			var (ok, msg, _, smsUp, ticket) = await login.SendSmsCodeAsync(phone);
			if (ok && !string.IsNullOrWhiteSpace(ticket))
			{
				LogHelper.Log("[smsup] 检查通过：get_sms 返回 ticket，自动免验证码直登");
				await CompleteMobileTicketLoginAsync(phone, ticket);
				return true;
			}
			if (ok)
			{
				LogHelper.Log("[smsup] 检查通过：验证码已正常下发，可输入验证码登录");
				_smsCodeSent = true;
				ShowInfo("短信验证已通过！" + msg, ok: true);
				UpdateChannelMarkers();
				return true;
			}
			if (smsUp == null && smsUpHint != null)
			{
				smsUp = smsUpHint;
			}
			if (smsUp != null)
			{
				// 轮询确认：verify_sms(up_content=回复内容) 每 5 秒一次，最长 10 秒
				// （协议来源：WPFLauncher_Hook MpayLogin.VerifySms —— up_content 必须传 reply_sms.content）
				LogHelper.Log("[smsup] 进入轮询确认（最长 10 秒，每 5 秒一次 verify_sms up_content=" + smsUp.Content + "）");
				const int maxTries = 3; // 第 0/5/10 秒各确认一次，共约 10 秒
				for (int i = 1; i <= maxTries; i++)
				{
					string progressText = "正在等待上行短信验证生效…（" + i + "/" + maxTries + "，共 10 秒）";
					ShowInfo(progressText, ok: true, "短信验证");
					dialogProgress?.Report(progressText);
					var (t, _) = await login.TrySmsUpConfirmAsync(phone, smsUp.Content);
					if (!string.IsNullOrWhiteSpace(t))
					{
						LogHelper.Log("[smsup] 第 " + i + " 次确认拿到 ticket，自动直登");
						await CompleteMobileTicketLoginAsync(phone, t);
						return true;
					}
					if (i < maxTries)
					{
						await Task.Delay(5000);
					}
				}
				LogHelper.Log("[smsup] 10 秒内未确认收到上行短信");
				ShowInfo("10 秒内未确认收到上行短信。请核对：①用的是账号绑定的本机号（不是别的手机）\n②短信内容一字不差「" + smsUp.Content + "」\n③手机发送记录里确有发往 " + smsUp.ReplyFields.GetValueOrDefault("number", "(见指引)") + " 的那条\n可在弹窗里再点一次重试。", ok: false, "短信验证");
				return false;
			}
			ShowInfo(msg, ok: false);
			return false;
		}
		catch (Exception ex)
		{
			ShowInfo("检查失败：" + ex.Message, ok: false);
			return false;
		}
		finally
		{
			SendCodeButton.IsEnabled = true;
		}
	}

	/// <summary>打开验证页后的收尾弹窗：用户完成验证后点「我已完成」继续登录/重发验证码。</summary>
	private async Task ShowRiskVerifyFinishDialog(string account, string channel, string? verifyUrl)
	{
		try
		{
			bool hasPassword = !IsPhone(account) && !string.IsNullOrEmpty(PasswordBox.Password);
			ContentDialog dialog = new ContentDialog
			{
				Title = "完成网易安全验证了吗？",
				Content = "在打开的页面完成验证（如向指定手机号发送验证短信）后，点下方按钮继续登录。",
				PrimaryButtonText = (hasPassword ? "我已完成验证，立即重新登录" : "我已完成验证，重新发送验证码"),
				CloseButtonText = "稍后再说",
				DefaultButton = ContentDialogButton.Primary,
				XamlRoot = XamlRoot
			};
			if (await DialogGate.ShowAsync(dialog) == ContentDialogResult.Primary)
			{
				await FinishRiskVerifyAsync(account, channel);
			}
		}
		catch
		{
		}
	}

	/// <summary>上行验证通过后的免验证码直登：ticket → finish → Cookie → 游戏会话 → 绑定落盘。</summary>
	private async Task CompleteMobileTicketLoginAsync(string phone, string ticket)
	{
		SetBusy(busy: true);
		try
		{
			NeteaseLoginResult result = await Task.Run(async delegate
			{
				using NeteaseLogin login = new NeteaseLogin();
				return await login.LoginWithSmsTicketAsync(phone, ticket);
			});
			if (result.Success)
			{
				string bind = AccountStore.BindVerified("netease-mobile", phone, result).Message;
				AccountAutoLoginService.ClearAutoLoginSuspension("netease-mobile", phone);
				ShowInfo(bind, ok: true);
				RefreshAccountList();
				ElsewhereLoginNotice.Clear("netease-mobile", phone);
				_ = ProbeElsewhereLoginAsync("netease-mobile", phone, result.EntityId, result.Token);
				await CaptureRolesAsync(phone, result, "netease-mobile");
			}
			else
			{
				ShowInfo(result.Message, ok: false);
			}
		}
		catch (Exception ex)
		{
			ShowInfo("上行验证直登失败：" + ex.Message, ok: false);
		}
		finally
		{
			SetBusy(busy: false);
		}
	}

	/// <summary>安全验证完成后的继续动作：账密账号自动重新登录（直接拿有效 token），手机号账号单次检查上行验证状态（点一次查一次）。</summary>
	private async Task FinishRiskVerifyAsync(string account, string channel)
	{
		bool hasPassword = !IsPhone(account) && !string.IsNullOrEmpty(PasswordBox.Password);
		if (hasPassword)
		{
			// 输入框里账号+密码仍在：直接走「验证并绑定」完整流程（登录 → 换会话 token → 绑定落盘）
			ShowInfo("正在自动重新登录…", ok: true, "安全验证");
			Verify_Click(VerifyButton, new RoutedEventArgs());
			return;
		}
		// 手机号账号：单次检查（用户定版：不做自动轮询，未通过可再次点击重试）
		await TrySmsUpCheckOnceAsync(account, channel, null);
	}

	private UIElement BuildAccountRow(AccountStore.LocalAccount acc)
	{
		Grid grid = new Grid
		{
			ColumnSpacing = 8.0
		};
		for (int i = 0; i < 6; i++)
		{
			grid.ColumnDefinitions.Add(new ColumnDefinition
			{
				Width = ((i == 0) ? new GridLength(1.0, GridUnitType.Star) : GridLength.Auto)
			});
		}
		TextBlock textBlock = new TextBlock
		{
			Text = AccountUidLabel(acc),
			TextAlignment = TextAlignment.Left,
			VerticalAlignment = VerticalAlignment.Center,
			TextTrimming = TextTrimming.CharacterEllipsis,
			FontWeight = FontWeights.SemiBold,
			IsTextScaleFactorEnabled = false,
			IsTextSelectionEnabled = true
		};
		StackPanel labelPanel = new StackPanel
		{
			Spacing = 2.0,
			VerticalAlignment = VerticalAlignment.Center
		};
		labelPanel.Children.Add(textBlock);
		// 「✓ 验证账号」标记已随验证账号 UI 入口一并移除（用户定版 2026-11-01）
		ElsewhereLoginNotice.Notice elsewhere = ElsewhereLoginNotice.Get(acc.Channel, acc.Account);
		if (elsewhere != null)
		{
			labelPanel.Children.Add(new TextBlock
			{
				Text = "⚠ 疑似别处登录（" + elsewhere.Time.ToString("HH:mm") + "）：" + elsewhere.Reason,
				FontSize = 11.0,
				TextWrapping = TextWrapping.Wrap,
				Foreground = new SolidColorBrush(Colors.Orange)
			});
		}
		Grid.SetColumn(labelPanel, 0);
		grid.Children.Add(labelPanel);
		TextBox remark = new TextBox
		{
			Text = (acc.Remark ?? ""),
			PlaceholderText = "备注",
			FontSize = 12.0,
			MinWidth = 88.0,
			MaxLength = 10,
			VerticalAlignment = VerticalAlignment.Center,
			HorizontalContentAlignment = HorizontalAlignment.Left
		};
		remark.Width = RemarkWidth(acc.Remark ?? "");
		remark.TextChanged += delegate
		{
			remark.Width = RemarkWidth(remark.Text ?? "");
		};
		remark.LostFocus += delegate
		{
			AccountStore.LocalAccount localAccount = AccountStore.All.FirstOrDefault((AccountStore.LocalAccount a) => a == acc);
			if (localAccount != null)
			{
				localAccount.Remark = remark.Text?.Trim() ?? "";
				AccountStore.Save(localAccount);
			}
		};
		Grid.SetColumn(remark, 1);
		grid.Children.Add(remark);
		Button button = new Button
		{
			Content = (acc.IsLoggedIn ? "取消登录" : "登录账号"),
			MinWidth = 96.0,
			VerticalAlignment = VerticalAlignment.Center
		};
		button.Click += async delegate
		{
			AccountStore.LocalAccount cur = AccountStore.All.FirstOrDefault((AccountStore.LocalAccount a) => a == acc);
			if (cur == null)
			{
				RefreshAccountList();
			}
			else
			{
				if (cur.IsLoggedIn)
				{
					AccountStore.SetLoginState(cur.Channel, cur.Account, loggedIn: false);
					ProxyCaptureService.RestartIfRunningForPreset();
					ShowInfo("已取消登录，该账号不再加入代理分配池。", ok: true, "取消登录");
				}
				else
				{
					if (string.IsNullOrWhiteSpace(cur.CookieJson))
					{
						ShowInfo("该账号没有已保存会话，请在上方重新验证绑定。", ok: false, "请先验证");
						return;
					}
					SetBusy(busy: true);
					try
					{
						if (await TryReloginAsync(cur))
						{
							AccountStore.SetLoginState(cur.Channel, cur.Account, loggedIn: true);
							// 手动登录成功：解除该账号的自动登录暂停（手动不受限，成功即说明会话已恢复）
							AccountAutoLoginService.ClearAutoLoginSuspension(cur.Channel, cur.Account);
							ElsewhereLoginNotice.Clear(cur.Channel, cur.Account);
							ProxyCaptureService.RestartIfRunningForPreset();
							ShowInfo("已登录该账号，加入代理分配池。", ok: true, "登录成功");
							_ = ProbeElsewhereLoginAsync(cur.Channel, cur.Account, cur.EntityId, cur.Token);
						}
						else
						{
							ShowInfo("自动登录失败，凭证可能已过期，请在上方重新验证绑定。", ok: false, "登录失败");
						}
					}
					finally
					{
						SetBusy(busy: false);
					}
				}
				RefreshAccountList();
			}
		};
		Grid.SetColumn(button, 2);
		grid.Children.Add(button);
		Button button2 = new Button
		{
			Content = "删除",
			MinWidth = 88.0,
			VerticalAlignment = VerticalAlignment.Center
		};
		button2.Click += delegate
		{
			string deletedChannel = acc.Channel;
			string deletedAccount = acc.Account;
			AccountStore.Remove(acc.Channel, acc.Account);
			// 删号收尾：停掉该账号的机器人监听、撤掉客户端机器人账号、清掉自启动记忆与卡片配置。
			NexusEndpointService.ForgetDeletedAccounts(new[] { (deletedChannel, deletedAccount) });
			ProxyCaptureService.RestartIfRunningForPreset();
			ShowInfo("已删除该账号及其保存的会话，并清理了对应的机器人代理与自启动记录。分组角色与端口记忆已保留，重新绑定同账号可继续使用。", ok: true, "删除账号");
			RefreshAccountList();
		};
		Grid.SetColumn(button2, 3);
		grid.Children.Add(button2);
		// 用户定版（2026-11-01）：账号行不再放「设为验证/取消验证」按钮（程序锁验证账号 UI 入口移除；
		// 本机锁机制现已整体移除，解锁/改密/验证通道不复存在）
		return grid;
	}

	private static double RemarkWidth(string text)
	{
		return Math.Max(88.0, Math.Min(170.0, 40.0 + (double)text.Length * 14.0));
	}

	private void AutoLoginAll_Click(object sender, RoutedEventArgs e)
	{
		List<AccountStore.LocalAccount> list = AccountStore.All.ToList();
		if (list.Count == 0)
		{
			return;
		}
		if (list.Any((AccountStore.LocalAccount a) => a.AutoLogin))
		{
			int num = list.Count((AccountStore.LocalAccount a) => a.AutoLogin);
			AccountAutoLoginService.Cancel();
			AccountStore.SetAutoLoginAll(autoLogin: false);
			LogHelper.Log("[自动登录] 用户关闭自动登录（原开启 " + num + " 个）");
			ShowInfo("已关闭自动登录，账号记录保留。", ok: true, "自动登录");
			RefreshAccountList();
			return;
		}
		AccountStore.SetAutoLoginAll(autoLogin: true);
		LogHelper.Log("[自动登录] 用户开启自动登录（" + list.Count + " 个账号），账密定时保活每 6 小时自动进行");
		ShowInfo("已开启自动登录：保存了账密的账号每 6 小时自动重登一次，进入服务器时按需换取新 token。", ok: true, "自动登录");
		RefreshAccountList();
	}

	/// <summary>
	/// 修复登录环境：备份并重置本机网易设备指纹（设备号/udid/mac/disk），清理绑定旧指纹的会话，
	/// 然后可选立即重新登录全部有账密的账号。对应「登录环境异常 code=32」的本地侧排查手段
	/// （机理来自 404Launcher 删除 device.json 后重新注册设备）。
	/// </summary>
	private async void RepairLoginEnvironment_Click(object sender, RoutedEventArgs e)
	{
		if (_busy)
		{
			ShowInfo("当前正在执行登录操作，请稍后再修复登录环境。", ok: false, "修复登录环境");
			return;
		}
		// 上一次弹窗异常退出时门控可能没还回来，点「修复登录环境」会没反应；先清残留锁。
		DialogGate.ResetStaleGate();
		string state = LoginEnvironmentRepair.DescribeCurrentState();
		ContentDialog confirm = new ContentDialog
		{
			Title = "修复登录环境",
			Content = "将执行以下操作：\n\n"
				+ "1. 备份本机网易设备指纹（" + state + "）到 secure\\env_backup_时间戳\\，可手工回滚；\n"
				+ "2. 重置设备指纹（设备号 / udid / mac / disk），下次登录按干净指纹重新上报；\n"
				+ "3. 清除所有已保存账号的旧会话（Cookie / Token，已绑定旧指纹，换指纹后必然失效）。\n\n"
				+ "账号密码、角色列表、备注与分组端口记忆都会保留，只需重新登录一次。\n\n"
				+ "适用场景：登录报「登录环境异常 / code=32 / login abnormally」。\n"
				+ "注意：频繁重置会被网易视为新设备，可能加重风控，仅在异常时使用。",
			PrimaryButtonText = "备份并修复",
			CloseButtonText = "取消",
			DefaultButton = ContentDialogButton.Close,
			XamlRoot = base.XamlRoot,
			RequestedTheme = (MainWindow.Instance?.AppElementTheme ?? ElementTheme.Default)
		};
		if (await DialogGate.ShowAsync(confirm) != ContentDialogResult.Primary)
		{
			if (_envRepairStatusText != null)
			{
				_envRepairStatusText.Text = "已取消修复登录环境";
			}
			return;
		}
		_busy = true;
		LoginEnvRepairButton.IsEnabled = false;
		if (_envRepairStatusText != null)
		{
			_envRepairStatusText.Text = "正在备份并重置设备指纹…";
		}
		// 修复期间挂起自动重登：后台保活不能在指纹重置/会话清理过程中旧会话写回。
		var suspended = AccountStore.All
			.Where((AccountStore.LocalAccount a) => a.HasCredentials)
			.Select((AccountStore.LocalAccount a) => (a.Channel, a.Account))
			.ToList();
		foreach ((string channel, string account) in suspended)
		{
			AccountAutoLoginService.BeginManualLogin(channel, account);
		}
		try
		{
			LoginEnvironmentRepair.RepairResult result = await Task.Run(delegate
			{
				return LoginEnvironmentRepair.Run(delegate (string line)
				{
					LogHelper.Force(line);
				});
			});
			if (_envRepairStatusText != null)
			{
				_envRepairStatusText.Text = result.Message;
			}
			ShowInfo(result.Message, result.Ok, "修复登录环境");
			RefreshAccountList();
			if (!result.Ok)
			{
				return;
			}
			List<AccountStore.LocalAccount> candidates = AccountStore.All
				.Where((AccountStore.LocalAccount a) => a.HasCredentials)
				.ToList();
			if (candidates.Count == 0)
			{
				return;
			}
			ContentDialog relogin = new ContentDialog
			{
				Title = "重新登录",
				Content = "设备指纹已重置，有 " + candidates.Count + " 个保存了账密的账号需要重新登录才能生成新会话。\n\n现在逐个重新登录吗？（每个间隔约 2 秒，避免并发登录被判异常）",
				PrimaryButtonText = "立即重新登录",
				CloseButtonText = "稍后手动登录",
				DefaultButton = ContentDialogButton.Close,
				XamlRoot = base.XamlRoot,
				RequestedTheme = (MainWindow.Instance?.AppElementTheme ?? ElementTheme.Default)
			};
			if (await DialogGate.ShowAsync(relogin) != ContentDialogResult.Primary)
			{
				return;
			}
			int okCount = 0;
			int failCount = 0;
			foreach (AccountStore.LocalAccount acc in candidates)
			{
				if (_envRepairStatusText != null)
				{
					_envRepairStatusText.Text = "正在重新登录 " + AccountStore.Mask(acc.Account) + " …";
				}
				bool ok = await AccountAutoLoginService.ReloginAsync(acc);
				if (ok)
				{
					okCount++;
				}
				else
				{
					failCount++;
				}
				await Task.Delay(2000);
			}
			string summary = "重新登录完成：成功 " + okCount + " 个"
				+ ((failCount > 0) ? ("，失败 " + failCount + " 个（若仍提示登录环境异常，属网络出口风控，请关闭加速器/VPN 或更换网络后再试）") : "")
				+ "。";
			if (_envRepairStatusText != null)
			{
				_envRepairStatusText.Text = summary;
			}
			ShowInfo(summary, failCount == 0, "修复登录环境");
			RefreshAccountList();
		}
		catch (Exception ex)
		{
			LogHelper.LogError(ex, "[修复登录环境] 界面执行失败");
			ShowInfo("修复失败：" + ex.Message, ok: false, "修复登录环境");
		}
		finally
		{
			foreach ((string channel, string account) in suspended)
			{
				AccountAutoLoginService.EndManualLogin(channel, account);
			}
			_busy = false;
			LoginEnvRepairButton.IsEnabled = true;
		}
	}

	private async void SwitchNodeKeepAlive_Click(object sender, RoutedEventArgs e)
	{
		await RunKeepAliveAsync(byResetFingerprint: false);
	}

	private async void ResetFingerprintKeepAlive_Click(object sender, RoutedEventArgs e)
	{
		await RunKeepAliveAsync(byResetFingerprint: true);
	}

	/// <summary>
	/// 两种保活路径的共用执行：①换节点=保留设备指纹、只清会话（清节点缓存）；
	/// ②重置指纹=重生成设备身份并清会话。两者都逐个重登，间隔 2 秒避免并发触发风控。
	/// </summary>
	private async Task RunKeepAliveAsync(bool byResetFingerprint)
	{
		if (_busy)
		{
			ShowInfo("当前正在执行登录操作，请稍后再试。", ok: false, "脱维护保活");
			return;
		}
		DialogGate.ResetStaleGate();
		string node = SettingsManager.Instance.LoginCoreNode ?? "";
		string nodeLabel = string.IsNullOrWhiteSpace(node) ? "自动" : node;
		string pathName = byResetFingerprint ? "重置设备指纹保活" : "换节点保活";
		ContentDialog confirm = new ContentDialog
		{
			Title = pathName,
			Content = (byResetFingerprint
					? "将备份并重置本机 x19 设备指纹（设备号 / udid / mac / disk），保留当前登录节点（" + nodeLabel + "），并清除所有账号的旧会话。"
					: "将保留本机设备指纹不变，切换到登录节点（" + nodeLabel + "）并清除所有账号的旧会话。")
				+ "\n\n相当于沙盒隔离出的干净环境：账号密码与角色保留，需要逐个重新登录一次。\n\n"
				+ "适用场景：官方启动器进不去、沙盒包住却能进服的「地区维护 / code=32」。",
			PrimaryButtonText = "执行",
			CloseButtonText = "取消",
			DefaultButton = ContentDialogButton.Close,
			XamlRoot = base.XamlRoot,
			RequestedTheme = (MainWindow.Instance?.AppElementTheme ?? ElementTheme.Default)
		};
		if (await DialogGate.ShowAsync(confirm) != ContentDialogResult.Primary)
		{
			if (_keepAliveStatusText != null)
			{
				_keepAliveStatusText.Text = "已取消";
			}
			return;
		}
		_busy = true;
		SwitchNodeKeepAliveButton.IsEnabled = false;
		ResetFingerprintKeepAliveButton.IsEnabled = false;
		if (_keepAliveStatusText != null)
		{
			_keepAliveStatusText.Text = "正在执行保活（" + pathName + "）…";
		}
		var suspended = AccountStore.All
			.Where((AccountStore.LocalAccount a) => a.HasCredentials)
			.Select((AccountStore.LocalAccount a) => (a.Channel, a.Account))
			.ToList();
		foreach ((string channel, string account) in suspended)
		{
			AccountAutoLoginService.BeginManualLogin(channel, account);
		}
		try
		{
			LoginEnvironmentRepair.RepairResult result = await Task.Run(() => byResetFingerprint
				? LoginEnvironmentRepair.ResetFingerprintOnly(LogHelper.Force)
				: LoginEnvironmentRepair.ClearSessionsOnly(LogHelper.Force));
			if (!byResetFingerprint)
			{
				NeteaseLogin.ResetCoreEndpoints();
			}
			if (_keepAliveStatusText != null)
			{
				_keepAliveStatusText.Text = result.Message;
			}
			ShowInfo(result.Message, result.Ok, pathName);
			RefreshAccountList();
			if (!result.Ok)
			{
				return;
			}
			List<AccountStore.LocalAccount> candidates = AccountStore.All
				.Where((AccountStore.LocalAccount a) => a.HasCredentials)
				.ToList();
			int okCount = 0;
			int failCount = 0;
			foreach (AccountStore.LocalAccount acc in candidates)
			{
				if (_keepAliveStatusText != null)
				{
					_keepAliveStatusText.Text = "正在重新登录 " + AccountStore.Mask(acc.Account) + " …";
				}
				if (await AccountAutoLoginService.ReloginAsync(acc))
				{
					okCount++;
				}
				else
				{
					failCount++;
				}
				await Task.Delay(2000);
			}
			string summary = pathName + "完成：成功 " + okCount + " 个"
				+ ((failCount > 0) ? ("，失败 " + failCount + " 个（可换另一个节点或改走另一条路径再试）") : "") + "。";
			if (_keepAliveStatusText != null)
			{
				_keepAliveStatusText.Text = summary;
			}
			ShowInfo(summary, failCount == 0, pathName);
			RefreshAccountList();
		}
		catch (Exception ex)
		{
			LogHelper.LogError(ex, "[" + pathName + "] 执行失败");
			ShowInfo("保活失败：" + ex.Message, ok: false, pathName);
		}
		finally
		{
			foreach ((string channel, string account) in suspended)
			{
				AccountAutoLoginService.EndManualLogin(channel, account);
			}
			_busy = false;
			SwitchNodeKeepAliveButton.IsEnabled = true;
			ResetFingerprintKeepAliveButton.IsEnabled = true;
		}
	}

	private async void DeleteAllSessions_Click(object sender, RoutedEventArgs e)
	{
		List<AccountStore.LocalAccount> accounts = AccountStore.All.Where((AccountStore.LocalAccount a) => !string.IsNullOrWhiteSpace(a.Channel) && !string.IsNullOrWhiteSpace(a.Account)).ToList();
		if (accounts.Count == 0)
		{
			ShowInfo("当前没有已保存的账号会话。", ok: false, "全部删除");
		}
		else
		{
			if (await DialogGate.ShowAsync(new ContentDialog
			{
				Title = "全部删除确认",
				Content = "确定要删除全部 " + accounts.Count + " 个已保存的账号会话吗？将同时删除各账号的登录凭证，且不可恢复。分组角色与端口记忆会保留（重新绑定后可继续使用，启动代理时自动跳过已删账号）。",
				PrimaryButtonText = "全部删除",
				CloseButtonText = "取消",
				DefaultButton = ContentDialogButton.Close,
				XamlRoot = base.XamlRoot,
				RequestedTheme = (MainWindow.Instance?.AppElementTheme ?? ElementTheme.Default)
			}) != ContentDialogResult.Primary)
			{
				return;
			}
			try
			{
				List<(string Channel, string Account)> deleted = accounts
					.Select(a => (a.Channel, a.Account))
					.ToList();
				foreach (AccountStore.LocalAccount item in accounts)
				{
					AccountStore.Remove(item.Channel, item.Account);
				}
				// 全部删号后必须清掉自启动记忆与机器人卡片配置，否则下次启动仍会按旧记录拉代理/机器人。
				NexusEndpointService.ForgetDeletedAccounts(deleted);
				ProxyCaptureService.RestartIfRunningForPreset();
				LogHelper.Log("[账号] 全部删除账号会话: " + accounts.Count + " 个");
				ShowInfo("已删除全部 " + accounts.Count + " 个账号会话及其登录凭证，并清理了对应的机器人代理与自启动记录。分组角色与端口记忆保留。", ok: true, "全部删除");
				RefreshAccountList();
			}
			catch (Exception ex)
			{
				LogHelper.LogError(ex, "全部删除账号会话失败");
				ShowInfo("删除失败：" + ex.Message, ok: false, "全部删除");
			}
		}
	}

	private static async Task<bool> TryReloginAsync(AccountStore.LocalAccount acc)
	{
		NeteaseLogin login = new NeteaseLogin();
		NeteaseLoginResult neteaseLoginResult;
		try
		{
			// 账号绑定页的自动角色刷新只检测会话；建会话会顶掉另一台电脑同账号。
			neteaseLoginResult = await Task.Run(() => login.LoginWithCookieAsync(acc.CookieJson, acc.Channel, createSession: false));
		}
		finally
		{
			if (login != null)
			{
				((IDisposable)login).Dispose();
			}
		}
		if (!neteaseLoginResult.Success)
		{
			LogHelper.Log("[账号] 会话检测失败（未建会话）: " + acc.Channel + " " + acc.Account + " => " + neteaseLoginResult.Message);
			return false;
		}
		if (string.IsNullOrWhiteSpace(acc.EntityId) || string.IsNullOrWhiteSpace(acc.Token))
		{
			LogHelper.Log("[账号] 会话有效但本机无 EntityId/Token，跳过自动角色刷新（未建会话）: " + acc.Account);
			return false;
		}
		neteaseLoginResult.CookieJson = acc.CookieJson;
		if (string.IsNullOrWhiteSpace(neteaseLoginResult.Nickname))
		{
			neteaseLoginResult.Nickname = acc.Nickname;
		}
		neteaseLoginResult.EntityId = acc.EntityId;
		neteaseLoginResult.Token = acc.Token;
		await CaptureRolesAsync(acc.Account, neteaseLoginResult, acc.Channel);
		return true;
	}
}
