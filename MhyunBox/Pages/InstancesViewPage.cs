using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Foundation;
using Windows.UI;

namespace MhyunBox.Pages;

public sealed partial class InstancesViewPage : Page
{
	private sealed class LiveRefs
	{
		public TextBlock Stats = new TextBlock();

		public TextBlock Event = new TextBlock();

		public TextBlock Error = new TextBlock();

		public TextBlock Status = new TextBlock();

		public TextBlock Chat = new TextBlock();

		public Border StatusBadge = new Border();

		public bool Listening;

		public bool SawChat;

		public bool Advanced;
	}

	private readonly DispatcherQueue _queue;

	private readonly DispatcherTimer _timer;

	private StackPanel _tiles = new StackPanel
	{
		Spacing = 10.0
	};

	private TextBlock _summary = new TextBlock();

	private TextBlock _summaryDetail = new TextBlock();

	private TextBlock _serverSummary = new TextBlock();

	private CheckBox? _advancedCheck;

	private string _signature = "";

	private readonly HashSet<string> _collapsedGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private readonly HashSet<string> _sectionAnimating = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private bool _entryHandled;

	private CheckBox? _autoStartCheck;

	private CheckBox? _autoAllCheck;

	private CheckBox? _logAllCheck;

	private readonly HashSet<int> _logExpanded = new HashSet<int>();

	private bool _muteSavedRefresh;

	private ComboBox? _marketCombo;

	private string _roleComboSignature = "";

	private string _marketGroupSignature = "\u0002";

	private string _marketKeyOnOpen = "";

	private bool _fillingRoleCombo;

	private string _gameDir = "";

	private FrameworkElement? _contentScroll;

	private Border? _lockPanel;

	private ComboBox? _groupCombo;

	private bool _groupComboSyncing;

	private string _groupSignature = "";

	private string _groupListSignature = "";

	private string _groupItemsSignature = "";

	private bool _groupApplyQueued;

	private readonly Dictionary<int, List<LiveRefs>> _live = new Dictionary<int, List<LiveRefs>>();

	private readonly Dictionary<int, List<CheckBox>> _headChecks = new Dictionary<int, List<CheckBox>>();

	private Button? _selectAllButton;

	private readonly HashSet<int> _checkedPorts = new HashSet<int>();

	private List<NexusEndpointService.Endpoint> _lastVisible = new List<NexusEndpointService.Endpoint>();

	private const int ChatFreshSeconds = 10;

	private bool _batchRunning;

	public InstancesViewPage()
	{
		_queue = DispatcherQueue.GetForCurrentThread();
		Content = BuildShell();
		_timer = new DispatcherTimer
		{
			Interval = TimeSpan.FromSeconds(2.0)
		};
		_timer.Tick += (object? _, object _) =>
		{
			Refresh();
		};
		Loaded += async (object _, RoutedEventArgs _) =>
		{
			_timer.Start();
			SettingsManager.Saved += OnSettingsSaved;
			Refresh();
			await HandleEntryAsync();
		};
		Unloaded += (object _, RoutedEventArgs _) =>
		{
			_timer.Stop();
			SettingsManager.Saved -= OnSettingsSaved;
		};
		Refresh();
	}

	private void FillGroupCombo(ComboBox? combo, List<ProxyGroup> groups, string current, ref string itemsSignature)
	{
		if (combo == null)
		{
			return;
		}
		string signature = "全部组\u0001" + string.Join("\u0001", groups.Select((ProxyGroup g) => g.Name));
		if (!string.Equals(itemsSignature, signature, StringComparison.Ordinal) || combo.Items.Count == 0)
		{
			combo.Items.Clear();
			combo.Items.Add(new ComboBoxItem
			{
				Content = "全部组",
				Tag = ""
			});
			foreach (ProxyGroup group in groups)
			{
				combo.Items.Add(new ComboBoxItem
				{
					Content = group.Name,
					Tag = group.Name
				});
			}
			itemsSignature = signature;
		}
		int index = 0;
		for (int i = 0; i < combo.Items.Count; i++)
		{
			string tag = ((combo.Items[i] as ComboBoxItem)?.Tag as string) ?? "";
			if (string.Equals(tag, current, StringComparison.OrdinalIgnoreCase))
			{
				index = i;
				break;
			}
		}
		if (combo.SelectedIndex != index)
		{
			combo.SelectedIndex = index;
		}
	}

	private void OnSettingsSaved(AppSettings settings)
	{
		if (!_batchRunning && !_muteSavedRefresh)
		{
			_signature = "";
			_queue.TryEnqueue(Refresh);
		}
	}

	private void SaveSettingsQuiet()
	{
		_muteSavedRefresh = true;
		try
		{
			SettingsManager.Save(SettingsManager.Instance);
		}
		finally
		{
			_muteSavedRefresh = false;
		}
	}

	private void ApplyAdvancedVisibility()
	{
		bool on = SettingsManager.Instance.ShowAdvancedSessionInfo;
		if (_summaryDetail != null)
		{
			_summaryDetail.Visibility = ((!on) ? Visibility.Collapsed : Visibility.Visible);
		}
		if (_serverSummary != null)
		{
			_serverSummary.Visibility = Visibility.Collapsed;
		}
	}

	private static string BuildServerSummary(List<NexusEndpointService.Endpoint> visible, Dictionary<int, ProxyCaptureService.TrafficInfo> traffic)
	{
		List<string> order = new List<string>();
		Dictionary<string, int> connected = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
		foreach (NexusEndpointService.Endpoint e in visible)
		{
			string name = ServerPresets.All.FirstOrDefault((ServerPreset p) => !string.IsNullOrWhiteSpace(p.Host) && string.Equals(p.Host, e.Host, StringComparison.OrdinalIgnoreCase))?.Name ?? "";
			if (string.IsNullOrWhiteSpace(name))
			{
				name = (e.ServerHint ?? "").Trim();
			}
			if (string.IsNullOrWhiteSpace(name))
			{
				name = (string.IsNullOrWhiteSpace(e.Host) ? "未知服务器" : e.Host);
			}
			if (!connected.ContainsKey(name))
			{
				connected[name] = 0;
				order.Add(name);
			}
			if (traffic.TryGetValue(e.ListenPort, out var t) && t.Sessions > 0)
			{
				connected[name]++;
			}
		}
		if (order.Count == 0)
		{
			return "";
		}
		return string.Join(" | ", order.Select((string n) => connected[n] + " " + n));
	}

	private static string BuildSummaryLine(List<NexusEndpointService.Endpoint> cards, Dictionary<int, ProxyCaptureService.TrafficInfo> traffic, int connected)
	{
		string servers = BuildServerSummary(cards, traffic);
		string total = connected + "/" + cards.Count + " 已进服";
		return (servers.Length == 0) ? total : (servers + " | " + total);
	}

	private async Task HandleEntryAsync()
	{
		if (!_entryHandled)
		{
			_entryHandled = true;
			if (SettingsManager.Instance.NexusRiskAccepted)
			{
				ApplyLockState(accepted: true);
			}
			else
			{
				await ShowAgreementAsync(force: false);
			}
		}
	}

	private async Task<bool> ShowAgreementAsync(bool force)
	{
		if (!force && SettingsManager.Instance.NexusRiskAccepted)
		{
			return true;
		}
		if (XamlRoot == null)
		{
			return false;
		}
		ContentDialog dialog = new ContentDialog
		{
			Title = "使用会话多开 / 机器人号代理",
			Content = NexusNotice.BuildAgreementContent(),
			PrimaryButtonText = "我已了解，继续",
			CloseButtonText = "暂不使用",
			DefaultButton = ContentDialogButton.Primary,
			XamlRoot = XamlRoot
		};
		if (await DialogGate.ShowAsync(dialog) != ContentDialogResult.Primary)
		{
			ApplyLockState(accepted: false);
			return false;
		}
		AppSettings cfg = SettingsManager.Instance;
		cfg.NexusRiskAccepted = true;
		SettingsManager.Save(cfg);
		ApplyLockState(accepted: true);
		_signature = "";
		Refresh();
		return true;
	}

	private void ApplyLockState(bool accepted)
	{
		if (_contentScroll != null)
		{
			_contentScroll.Visibility = ((!accepted) ? Visibility.Collapsed : Visibility.Visible);
		}
		if (_lockPanel != null)
		{
			_lockPanel.Visibility = (accepted ? Visibility.Collapsed : Visibility.Visible);
		}
		if (!accepted)
		{
			_summary.Text = "尚未同意使用前提协议：右侧内容页已隐藏。";
		}
	}

	private Border BuildLockPanel()
	{
		StackPanel panel = new StackPanel
		{
			Spacing = 10.0,
			HorizontalAlignment = HorizontalAlignment.Center,
			VerticalAlignment = VerticalAlignment.Center,
			MaxWidth = 560.0
		};
		panel.Children.Add(new TextBlock
		{
			Text = "使用前提协议未同意",
			FontSize = 20.0,
			FontWeight = FontWeights.SemiBold,
			TextAlignment = TextAlignment.Center
		});
		panel.Children.Add(new TextBlock
		{
			Text = "会话多开与机器人号代理需要先阅读并同意使用前提。同意后才会显示角色卡片。",
			FontSize = 13.0,
			Opacity = 0.72,
			TextWrapping = TextWrapping.Wrap,
			TextAlignment = TextAlignment.Center
		});
		Button agree = Button("阅读并同意使用前提", () =>
		{
			ShowAgreementAsync(force: true);
		});
		agree.HorizontalAlignment = HorizontalAlignment.Center;
		panel.Children.Add(agree);
		return new Border
		{
			CornerRadius = new CornerRadius(10.0),
			BorderThickness = new Thickness(1.0),
			BorderBrush = new SolidColorBrush(Color.FromArgb(40, 128, 128, 128)),
			Background = CardBrush(),
			Padding = new Thickness(24.0),
			MinHeight = 260.0,
			Visibility = Visibility.Collapsed,
			Child = panel
		};
	}

	private Grid BuildShell()
	{
		Grid root = new Grid
		{
			Padding = new Thickness(18.0, 10.0, 14.0, 10.0),
			RowSpacing = 8.0
		};
		root.RowDefinitions.Add(new RowDefinition
		{
			Height = GridLength.Auto
		});
		root.RowDefinitions.Add(new RowDefinition
		{
			Height = GridLength.Auto
		});
		root.RowDefinitions.Add(new RowDefinition
		{
			Height = new GridLength(1.0, GridUnitType.Star)
		});
		Grid header = new Grid
		{
			RowSpacing = 8.0
		};
		header.RowDefinitions.Add(new RowDefinition
		{
			Height = GridLength.Auto
		});
		header.RowDefinitions.Add(new RowDefinition
		{
			Height = GridLength.Auto
		});
		Grid topRow = new Grid();
		topRow.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = new GridLength(1.0, GridUnitType.Star)
		});
		topRow.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = GridLength.Auto
		});
		Border spacer = new Border
		{
			Height = 1.0
		};
		Grid.SetColumn(spacer, 0);
		topRow.Children.Add(spacer);
		StackPanel batchBar = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Spacing = 10.0,
			VerticalAlignment = VerticalAlignment.Center
		};
		StackPanel actions = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Spacing = 12.0,
			VerticalAlignment = VerticalAlignment.Center
		};
		StackPanel checks = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Spacing = 14.0,
			VerticalAlignment = VerticalAlignment.Center
		};
		_autoStartCheck = new CheckBox
		{
			Content = "自启动机器人",
			FontSize = 13.0,
			IsChecked = SettingsManager.Instance.AutoStartBotOnStartup,
			VerticalAlignment = VerticalAlignment.Center
		};
		_autoStartCheck.Click += (object _, RoutedEventArgs _) =>
		{
			AppSettings instance = SettingsManager.Instance;
			instance.AutoStartBotOnStartup = (_autoStartCheck?.IsChecked == true);
			SaveSettingsQuiet();
			int num = 0;
			if (!instance.AutoStartBotOnStartup)
			{
				try
				{
					num = NexusEndpointService.ClearAllBotProxyCards();
				}
				catch (Exception ex)
				{
					LogHelper.Log("[实例多开] 关闭自启动时清理游戏内代理卡片失败：" + ex.Message);
				}
			}
			LogHelper.Log("[实例多开] 程序启动时自动机器人代理 = " + instance.AutoStartBotOnStartup + (instance.AutoStartBotOnStartup ? "（按每张卡片的「自启动」勾选恢复）" : ("（已关闭，并清理游戏内代理卡片 " + num + " 条）")));
			MainWindow.Instance?.ShowToast(instance.AutoStartBotOnStartup ? "已开启：程序启动时按卡片「自启动」勾选恢复机器人" : ("已关闭：下次启动不自动恢复机器人" + ((num > 0) ? ("，已清理游戏内代理卡片 " + num + " 条") : "")), true);
			Refresh();
		};
		_selectAllButton = new Button
		{
			Content = "全选角色",
			FontSize = 13.0,
			MinHeight = 0.0,
			Padding = new Thickness(12.0, 4.0, 12.0, 4.0),
			VerticalAlignment = VerticalAlignment.Center
		};
		ToolTipService.SetToolTip(_selectAllButton, "全选当前显示的角色卡片；已全选时再点一次取消全选");
		_selectAllButton.Click += (object _, RoutedEventArgs _) =>
		{
			bool flag = _lastVisible.Count > 0 && _lastVisible.All((NexusEndpointService.Endpoint e) => _checkedPorts.Contains(e.ListenPort));
			bool flag2 = !flag;
			_checkedPorts.Clear();
			if (flag2)
			{
				foreach (NexusEndpointService.Endpoint current in _lastVisible)
				{
					_checkedPorts.Add(current.ListenPort);
				}
			}
			foreach (CheckBox current2 in _headChecks.Values.SelectMany((List<CheckBox> v) => v))
			{
				current2.IsChecked = flag2;
			}
			SyncSelectAllCheckState();
		};
		checks.Children.Add(_selectAllButton);
		_autoAllCheck = new CheckBox
		{
			Content = "自启动全选",
			FontSize = 13.0,
			VerticalAlignment = VerticalAlignment.Center
		};
		ToolTipService.SetToolTip(_autoAllCheck, "一键勾选/取消当前所有卡片的「自启动」");
		_autoAllCheck.Click += (object _, RoutedEventArgs _) =>
		{
			SetAutoStartForAllVisible(_autoAllCheck?.IsChecked == true);
		};
		checks.Children.Add(_autoAllCheck);
		checks.Children.Add(_autoStartCheck);
		_logAllCheck = new CheckBox
		{
			Content = "全显日志",
			FontSize = 13.0,
			VerticalAlignment = VerticalAlignment.Center
		};
		ToolTipService.SetToolTip(_logAllCheck, "展开所有卡片的日志区；再点一次全部收起");
		_logAllCheck.Click += (object _, RoutedEventArgs _) =>
		{
			ToggleAllLogs(_logAllCheck?.IsChecked == true);
		};
		checks.Children.Add(_logAllCheck);
		_advancedCheck = new CheckBox
		{
			Content = "高级信息",
			FontSize = 13.0,
			IsChecked = SettingsManager.Instance.ShowAdvancedSessionInfo,
			VerticalAlignment = VerticalAlignment.Center
		};
		ToolTipService.SetToolTip(_advancedCheck, "显示监听数量、上下行流量包与各服务器已进服数量");
		_advancedCheck.Click += (object _, RoutedEventArgs _) =>
		{
			SettingsManager.Instance.ShowAdvancedSessionInfo = (_advancedCheck?.IsChecked == true);
			SaveSettingsQuiet();
			ApplyAdvancedVisibility();
			Refresh();
		};
		checks.Children.Add(_advancedCheck);
		batchBar.Children.Add(SmallButton("批量启动", () =>
		{
			BatchStartStop(start: true, restart: false);
		}));
		batchBar.Children.Add(SmallButton("批量停止", () =>
		{
			BatchStartStop(start: false, restart: false);
		}));
		batchBar.Children.Add(SmallButton("批量重启", () =>
		{
			BatchStartStop(start: false, restart: true);
		}));
		if (NexusEndpointService.ResolveHostVersionDir("").Length > 0)
		{
			batchBar.Children.Add(SmallButton("启动挂号版", () =>
			{
				LaunchHostClientAsync();
			}));
		}
		actions.Children.Add(new TextBlock
		{
			Text = "行情角色",
			FontSize = 12.5,
			Opacity = 0.75,
			VerticalAlignment = VerticalAlignment.Center
		});
		_marketCombo = new ComboBox
		{
			FontSize = 12.0,
			MinWidth = 150.0,
			VerticalAlignment = VerticalAlignment.Center,
			PlaceholderText = "不指定"
		};
		_marketCombo.DropDownOpened += (object? _, object _) =>
		{
			_marketKeyOnOpen = ((_marketCombo?.SelectedItem as ComboBoxItem)?.Tag as string) ?? "";
		};
		_marketCombo.DropDownClosed += (object? _, object _) =>
		{
			if (!_fillingRoleCombo)
			{
				string a = ((_marketCombo?.SelectedItem as ComboBoxItem)?.Tag as string) ?? "";
				if (!string.Equals(a, _marketKeyOnOpen, StringComparison.OrdinalIgnoreCase))
				{
					OnMarketComboChanged();
				}
			}
		};
		ApplyOpaqueDropDown(_marketCombo);
		actions.Children.Add(_marketCombo);
		actions.Children.Add(new TextBlock
		{
			Text = "显示组",
			FontSize = 12.5,
			Opacity = 0.75,
			VerticalAlignment = VerticalAlignment.Center
		});
		_groupCombo = new ComboBox
		{
			FontSize = 12.0,
			MinWidth = 130.0,
			VerticalAlignment = VerticalAlignment.Center
		};
		_groupCombo.SelectionChanged += (object _, SelectionChangedEventArgs _) =>
		{
			OnDisplayGroupChanged();
		};
		ApplyOpaqueDropDown(_groupCombo);
		actions.Children.Add(_groupCombo);
		RefreshGroupCombo();
		Grid.SetColumn(actions, 1);
		topRow.Children.Add(actions);
		Grid.SetColumn(batchBar, 0);
		topRow.Children.Add(batchBar);
		Grid.SetRow(topRow, 0);
		header.Children.Add(topRow);
		StackPanel toolbar = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Spacing = 10.0,
			HorizontalAlignment = HorizontalAlignment.Right,
			VerticalAlignment = VerticalAlignment.Center
		};
		toolbar.Children.Add(Button("刷新角色卡片", () =>
		{
			RefreshGroupCombo();
			_roleComboSignature = "";
			_signature = "";
			Refresh();
			MainWindow.Instance?.ShowToast("已刷新角色卡片");
		}));
		toolbar.Children.Add(Button("模组复制到桌面", () =>
		{
			string text = ModExporter.CopyToDesktop(overwrite: true);
			MainWindow.Instance?.ShowToast(text, text.StartsWith("已复制", StringComparison.Ordinal));
		}));
		Grid secondRow = new Grid();
		secondRow.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = new GridLength(1.0, GridUnitType.Star)
		});
		secondRow.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = GridLength.Auto
		});
		Grid.SetColumn(checks, 0);
		secondRow.Children.Add(checks);
		Grid.SetColumn(toolbar, 1);
		secondRow.Children.Add(toolbar);
		Grid.SetRow(secondRow, 1);
		header.Children.Add(secondRow);
		Grid.SetRow(header, 0);
		root.Children.Add(header);
		_summary = new TextBlock
		{
			Text = "正在读取角色端口…",
			FontSize = 13.0,
			Opacity = 0.9,
			TextWrapping = TextWrapping.Wrap
		};
		_summaryDetail = new TextBlock
		{
			FontSize = 12.5,
			Opacity = 0.7,
			TextWrapping = TextWrapping.Wrap,
			Visibility = Visibility.Collapsed
		};
		_serverSummary = new TextBlock
		{
			FontSize = 12.5,
			Opacity = 0.7,
			TextWrapping = TextWrapping.Wrap,
			Visibility = Visibility.Collapsed
		};
		StackPanel summaryPanel = new StackPanel
		{
			Spacing = 2.0
		};
		summaryPanel.Children.Add(_summary);
		summaryPanel.Children.Add(_summaryDetail);
		summaryPanel.Children.Add(_serverSummary);
		Grid.SetRow(summaryPanel, 1);
		root.Children.Add(summaryPanel);
		_tiles = new StackPanel
		{
			Spacing = 10.0,
			Margin = new Thickness(0.0, 2.0, 0.0, 0.0)
		};
		_contentScroll = new ScrollViewer
		{
			Content = _tiles,
			VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
			VerticalScrollMode = ScrollMode.Enabled,
			HorizontalScrollMode = ScrollMode.Disabled,
			HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
		};
		Grid.SetRow(_contentScroll, 2);
		root.Children.Add(_contentScroll);
		_lockPanel = BuildLockPanel();
		Grid.SetRow(_lockPanel, 2);
		root.Children.Add(_lockPanel);
		ApplyLockState(SettingsManager.Instance.NexusRiskAccepted);
		return root;
	}

	private void RefreshGroupCombo()
	{
		if (_groupCombo == null)
		{
			return;
		}
		try
		{
			List<ProxyGroup> groups = (SettingsManager.Instance.ProxyGroups ?? new List<ProxyGroup>()).Where((ProxyGroup g) => !string.IsNullOrWhiteSpace(g.Name)).ToList();
			string current = SettingsManager.Instance.DisplayGroupName ?? "";
			string signature = "全部组\u0001" + string.Join("\u0001", groups.Select((ProxyGroup g) => g.Name));
			_groupComboSyncing = true;
			try
			{
				FillGroupCombo(_groupCombo, groups, current, ref _groupItemsSignature);
			}
			finally
			{
				_groupComboSyncing = false;
			}
		}
		catch (Exception ex)
		{
			_groupComboSyncing = false;
			LogHelper.Log("[实例多开] 刷新显示组下拉失败：" + ex.Message);
		}
	}

	private void OnDisplayGroupChanged()
	{
		if (!_groupComboSyncing && !_groupApplyQueued)
		{
			_groupApplyQueued = true;
			if (!_queue.TryEnqueue(() =>
			{
				_groupApplyQueued = false;
				ApplyDisplayGroup();
			}))
			{
				_groupApplyQueued = false;
			}
		}
	}

	private void ApplyDisplayGroup()
	{
		try
		{
			string name = ((_groupCombo?.SelectedItem as ComboBoxItem)?.Tag as string) ?? "";
			AppSettings cfg = SettingsManager.Instance;
			if (!string.Equals(cfg.DisplayGroupName ?? "", name, StringComparison.OrdinalIgnoreCase))
			{
				cfg.DisplayGroupName = name;
				SettingsManager.Save(cfg);
			}
			_signature = "";
			Refresh();
			NexusEndpointService.SyncClientAccountsToDisplayGroup();
			MainWindow.Instance?.ShowToast(string.IsNullOrWhiteSpace(name) ? "实例多开：显示全部组" : ("实例多开：显示组 " + name));
		}
		catch (Exception ex)
		{
			LogHelper.Log("[实例多开] 切换显示组失败：" + ex.Message);
			MainWindow.Instance?.ShowToast("切换显示组失败：" + ex.Message, false);
		}
	}

	private static HashSet<string> GroupRoleKeys(ProxyGroup group)
	{
		return new HashSet<string>(GroupRoleKeysInOrder(group), StringComparer.OrdinalIgnoreCase);
	}

	private static List<string> GroupRoleKeysInOrder(ProxyGroup group)
	{
		List<string> keys = new List<string>();
		int index = 0;
		foreach (ProxyGroupRole role in group.Roles ?? new List<ProxyGroupRole>())
		{
			int port;
			if (role.ListenPort > 0)
			{
				port = role.ListenPort;
			}
			else
			{
				port = ((group.BasePort > 0) ? (group.BasePort + index) : (20000 + index));
			}
			string server = (string.IsNullOrWhiteSpace(role.ServerName) ? group.ServerName : role.ServerName);
			string host = server ?? "";
			int serverPort = 25565;
			int colon = host.LastIndexOf(':');
			if (colon > 0 && int.TryParse(host.Substring(colon + 1), out var parsed))
			{
				serverPort = parsed;
				host = host.Substring(0, colon);
			}
			keys.Add(role.Account + "@" + host + ":" + serverPort);
			index++;
		}
		return keys;
	}

	private void Refresh()
	{
		try
		{
			bool accepted = SettingsManager.Instance.NexusRiskAccepted;
			ApplyLockState(accepted);
			if (!accepted)
			{
				return;
			}
			string gameDir = (_gameDir = NexusEndpointService.ResolveGameDir());
			if (_autoStartCheck != null)
			{
				bool auto = SettingsManager.Instance.AutoStartBotOnStartup;
				if (_autoStartCheck.IsChecked != auto)
				{
					_autoStartCheck.IsChecked = auto;
				}
			}
			string groupName = SettingsManager.Instance.DisplayGroupName ?? "";
			string groupListSignature = string.Join(",", (SettingsManager.Instance.ProxyGroups ?? new List<ProxyGroup>()).Select((ProxyGroup g) => g.Name));
			if (string.Equals(_groupSignature, groupName, StringComparison.OrdinalIgnoreCase) && string.Equals(_groupListSignature, groupListSignature, StringComparison.Ordinal))
			{
				ComboBox? groupCombo = _groupCombo;
				if ((object)groupCombo == null || groupCombo.Items.Count != 0)
				{
					goto IL_014c;
				}
			}
			_groupSignature = groupName;
			_groupListSignature = groupListSignature;
			RefreshGroupCombo();
			goto IL_014c;
			IL_014c:
			List<NexusEndpointService.Endpoint> endpoints = (string.IsNullOrWhiteSpace(gameDir) ? new List<NexusEndpointService.Endpoint>() : NexusEndpointService.Load(gameDir));
			List<NexusEndpointService.Endpoint> all = (from e in endpoints
				where e.ListenPort > 0
				orderby e.ListenPort
				select e).ToList();
			if (all.Count == 0)
			{
				all = endpoints.OrderBy((NexusEndpointService.Endpoint e) => e.ListenPort).ToList();
			}
			EnsureMarketRoleForGroup(groupName, endpoints);
			SyncRoleCombos(groupName, endpoints);
			IReadOnlyList<ProxyCaptureService.ActiveBindingInfo> active = ProxyCaptureService.ActiveBindingsSnapshot();
			HashSet<int> listeningPorts = new HashSet<int>(active.Select((ProxyCaptureService.ActiveBindingInfo b) => b.ListenPort));
			List<NexusEndpointService.Endpoint> visible = OrderForDisplay(FilterEndpointsForGroup(all, groupName));
			Dictionary<int, ProxyCaptureService.TrafficInfo> traffic = (from t in ProxyCaptureService.TrafficSnapshot()
				group t by t.ListenPort).ToDictionary((IGrouping<int, ProxyCaptureService.TrafficInfo> g) => g.Key, (IGrouping<int, ProxyCaptureService.TrafficInfo> g) => g.First());
			List<NexusEndpointService.Endpoint> visibleDistinct = (from e in visible
				group e by e.ListenPort into g
				select g.First()).ToList();
			int listening = visibleDistinct.Count((NexusEndpointService.Endpoint e) => listeningPorts.Contains(e.ListenPort));
			int connected = visibleDistinct.Count((NexusEndpointService.Endpoint e) => IsConnected(traffic, e.ListenPort));
			long upBytes = traffic.Values.Sum((ProxyCaptureService.TrafficInfo t) => t.UpBytes);
			long downBytes = traffic.Values.Sum((ProxyCaptureService.TrafficInfo t) => t.DownBytes);
			long upPackets = traffic.Values.Sum((ProxyCaptureService.TrafficInfo t) => t.UpPackets);
			long downPackets = traffic.Values.Sum((ProxyCaptureService.TrafficInfo t) => t.DownPackets);
			string groupHint = (string.IsNullOrWhiteSpace(groupName) ? "" : ("（显示组：" + groupName + "）"));
			_summary.Text = ((visibleDistinct.Count == 0) ? (groupHint + "未启动机器人：没有匹配的角色端口，请到「快速启动」给角色分配 127.0.0.1 端口并勾选启用。") : BuildSummaryLine(visibleDistinct, traffic, connected));
			int disabledCount = visibleDistinct.Count((NexusEndpointService.Endpoint e) => !e.Enabled);
			_summaryDetail.Text = "监听 " + listening + "/" + visibleDistinct.Count + "｜上行 " + FormatBytes(upBytes) + " / " + upPackets + " 包｜下行 " + FormatBytes(downBytes) + " / " + downPackets + " 包" + ((disabledCount > 0) ? ("｜已停用 " + disabledCount + " 张") : "") + groupHint;
			_serverSummary.Text = "";
			ApplyAdvancedVisibility();
			string signature = groupName + "|" + SettingsManager.Instance.ShowAdvancedSessionInfo + "|" + string.Join("|", visible.Select((NexusEndpointService.Endpoint e) => e.Key + "#" + e.ListenPort + "#" + e.Enabled + "#" + listeningPorts.Contains(e.ListenPort)));
			SyncAutoAllCheckState();
			SyncLogAllCheckState();
			if (signature == _signature && _tiles.Children.Count > 0)
			{
				UpdateLive(traffic, listeningPorts);
				return;
			}
			_signature = signature;
			RebuildTiles(visible, active);
			UpdateLive(traffic, listeningPorts);
			SyncAutoAllCheckState();
			SyncLogAllCheckState();
		}
		catch (Exception ex)
		{
			_summary.Text = "读取角色端口失败：" + ex.Message;
		}
	}

	private void SyncRoleCombos(string groupName, List<NexusEndpointService.Endpoint> endpoints)
	{
		ComboBox? marketCombo = _marketCombo;
		if ((object)marketCombo == null || !marketCombo.IsDropDownOpen)
		{
			List<NexusEndpointService.Endpoint> pool = FilterEndpointsForGroup(endpoints, groupName);
			string signature = groupName + "|" + string.Join("|", from e in pool.OrderBy((NexusEndpointService.Endpoint e) => e.Key, StringComparer.OrdinalIgnoreCase)
				select e.Key + "#" + e.ListenPort + "#" + e.RoleName);
			if (!(signature == _roleComboSignature))
			{
				_roleComboSignature = signature;
				FillRoleCombo(_marketCombo, pool, SettingsManager.Instance.MarketAccountKey);
			}
		}
	}

	private static List<NexusEndpointService.Endpoint> FilterEndpointsForGroup(List<NexusEndpointService.Endpoint> endpoints, string groupName)
	{
		if (string.IsNullOrWhiteSpace(groupName))
		{
			return endpoints;
		}
		ProxyGroup group = (SettingsManager.Instance.ProxyGroups ?? new List<ProxyGroup>()).FirstOrDefault((ProxyGroup g) => string.Equals(g.Name, groupName, StringComparison.OrdinalIgnoreCase));
		if (group == null)
		{
			return new List<NexusEndpointService.Endpoint>();
		}
		HashSet<string> keys = GroupRoleKeys(group);
		return endpoints.Where((NexusEndpointService.Endpoint e) => keys.Contains(e.Key)).ToList();
	}

	private void EnsureMarketRoleForGroup(string groupName, List<NexusEndpointService.Endpoint> endpoints)
	{
		if (string.Equals(_marketGroupSignature, groupName, StringComparison.OrdinalIgnoreCase))
		{
			return;
		}
		bool firstSync = _marketGroupSignature == "\u0002";
		_marketGroupSignature = groupName;
		AppSettings cfg = SettingsManager.Instance;
		AppSettings appSettings = cfg;
		if (appSettings.MarketAccountKeyByGroup == null)
		{
			Dictionary<string, string> dictionary = (appSettings.MarketAccountKeyByGroup = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
		}
		List<NexusEndpointService.Endpoint> pool = FilterEndpointsForGroup(endpoints, groupName);
		bool changed = false;
		string key;
		if (!string.IsNullOrWhiteSpace(groupName))
		{
			if (cfg.MarketAccountKeyByGroup.TryGetValue(groupName, out var remembered))
			{
				if (string.IsNullOrWhiteSpace(remembered))
				{
					key = "";
				}
				else
				{
					key = (pool.Any((NexusEndpointService.Endpoint e) => string.Equals(e.Key, remembered, StringComparison.OrdinalIgnoreCase)) ? remembered : PickGroupMarketRole(pool, groupName));
				}
			}
			else
			{
				key = ((!firstSync || !pool.Any((NexusEndpointService.Endpoint e) => string.Equals(e.Key, cfg.MarketAccountKey ?? "", StringComparison.OrdinalIgnoreCase))) ? PickGroupMarketRole(pool, groupName) : (cfg.MarketAccountKey ?? ""));
			}
			if (pool.Count > 0 && !string.Equals(cfg.MarketAccountKeyByGroup.TryGetValue(groupName, out var stored) ? stored : "\u0002", key, StringComparison.OrdinalIgnoreCase))
			{
				cfg.MarketAccountKeyByGroup[groupName] = key;
				changed = true;
			}
		}
		else
		{
			key = (pool.Any((NexusEndpointService.Endpoint e) => string.Equals(e.Key, cfg.MarketAccountKey ?? "", StringComparison.OrdinalIgnoreCase)) ? (cfg.MarketAccountKey ?? "") : "");
		}
		if (!string.Equals(cfg.MarketAccountKey ?? "", key, StringComparison.OrdinalIgnoreCase))
		{
			cfg.MarketAccountKey = key;
			changed = true;
		}
		if (!changed)
		{
			return;
		}
		SettingsManager.Save(cfg);
		LogHelper.Log("[实例多开] 行情角色跟随显示组 → " + (string.IsNullOrWhiteSpace(groupName) ? "全部组" : groupName) + "：" + (string.IsNullOrWhiteSpace(key) ? "不指定" : key));
		try
		{
			string dir = (string.IsNullOrWhiteSpace(_gameDir) ? NexusEndpointService.ResolveGameDir() : _gameDir);
			if (!string.IsNullOrWhiteSpace(dir))
			{
				NexusEndpointService.ApplyRoleFiles(NexusEndpointService.Load(dir), (from b in ProxyCaptureService.ActiveBindingsSnapshot()
					select b.ListenPort).ToList());
			}
		}
		catch (Exception ex)
		{
			LogHelper.Log("[实例多开] 应用行情角色失败：" + ex.Message);
		}
	}

	private static string PickGroupMarketRole(List<NexusEndpointService.Endpoint> pool, string groupName)
	{
		ProxyGroup group = (SettingsManager.Instance.ProxyGroups ?? new List<ProxyGroup>()).FirstOrDefault((ProxyGroup g) => string.Equals(g.Name, groupName, StringComparison.OrdinalIgnoreCase));
		if (group != null)
		{
			foreach (string key in GroupRoleKeysInOrder(group))
			{
				NexusEndpointService.Endpoint match = pool.FirstOrDefault((NexusEndpointService.Endpoint e) => string.Equals(e.Key, key, StringComparison.OrdinalIgnoreCase));
				if (match != null && match.Enabled && match.ListenPort > 0)
				{
					return match.Key;
				}
			}
		}
		return (pool.FirstOrDefault((NexusEndpointService.Endpoint e) => e.Enabled && e.ListenPort > 0) ?? pool.FirstOrDefault())?.Key ?? "";
	}

	private void FillRoleCombo(ComboBox? combo, List<NexusEndpointService.Endpoint> endpoints, string selectedKey)
	{
		if (combo == null)
		{
			return;
		}
		List<(string, string)> desired = new List<(string, string)> { ("（不指定）", "") };
		foreach (NexusEndpointService.Endpoint e in endpoints)
		{
			string name = (string.IsNullOrWhiteSpace(e.RoleName) ? e.User : e.RoleName);
			desired.Add((name + " · " + e.ListenPort, e.Key));
		}
		bool same = combo.Items.Count == desired.Count;
		if (same)
		{
			for (int i = 0; i < desired.Count; i++)
			{
				if (!(combo.Items[i] is ComboBoxItem item) || !string.Equals((item.Tag as string) ?? "", desired[i].Item2, StringComparison.OrdinalIgnoreCase) || !string.Equals(item.Content?.ToString() ?? "", desired[i].Item1, StringComparison.Ordinal))
				{
					same = false;
					break;
				}
			}
		}
		if (!same)
		{
			_fillingRoleCombo = true;
			try
			{
				combo.Items.Clear();
				foreach (var d in desired)
				{
					ItemCollection items = combo.Items;
					ComboBoxItem comboBoxItem = new ComboBoxItem();
					(comboBoxItem.Content, comboBoxItem.Tag) = d;
					items.Add(comboBoxItem);
				}
			}
			finally
			{
				_fillingRoleCombo = false;
			}
		}
		int selected = 0;
		for (int j = 1; j < desired.Count; j++)
		{
			if (!string.IsNullOrWhiteSpace(selectedKey) && string.Equals(desired[j].Item2, selectedKey, StringComparison.OrdinalIgnoreCase))
			{
				selected = j;
				break;
			}
		}
		if (combo.SelectedIndex != selected)
		{
			combo.SelectedIndex = selected;
		}
	}

	private void OnMarketComboChanged()
	{
		string key = ((_marketCombo?.SelectedItem as ComboBoxItem)?.Tag as string) ?? "";
		AppSettings cfg = SettingsManager.Instance;
		cfg.MarketAccountKey = key;
		string groupName = cfg.DisplayGroupName ?? "";
		if (!string.IsNullOrWhiteSpace(groupName))
		{
			AppSettings appSettings = cfg;
			if (appSettings.MarketAccountKeyByGroup == null)
			{
				Dictionary<string, string> dictionary = (appSettings.MarketAccountKeyByGroup = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
			}
			cfg.MarketAccountKeyByGroup[groupName] = key;
		}
		SettingsManager.Save(cfg);
		LogHelper.Log("[实例多开] 行情角色" + (string.IsNullOrWhiteSpace(groupName) ? "" : ("（组 " + groupName + "）")) + " = " + (string.IsNullOrWhiteSpace(key) ? "不指定" : key));
		try
		{
			string dir = (string.IsNullOrWhiteSpace(_gameDir) ? NexusEndpointService.ResolveGameDir() : _gameDir);
			if (!string.IsNullOrWhiteSpace(dir))
			{
				NexusEndpointService.ApplyRoleFiles(NexusEndpointService.Load(dir), (from b in ProxyCaptureService.ActiveBindingsSnapshot()
					select b.ListenPort).ToList());
			}
		}
		catch (Exception ex)
		{
			LogHelper.Log("[实例多开] 应用角色设置失败：" + ex.Message);
		}
	}

	private void RebuildTiles(List<NexusEndpointService.Endpoint> endpoints, IReadOnlyList<ProxyCaptureService.ActiveBindingInfo> active)
	{
		_tiles.Children.Clear();
		_live.Clear();
		_headChecks.Clear();
		_lastVisible = endpoints.ToList();
		_logExpanded.RemoveWhere((int port) => endpoints.All((NexusEndpointService.Endpoint x) => x.ListenPort != port));
		_checkedPorts.RemoveWhere((int port) => endpoints.All((NexusEndpointService.Endpoint x) => x.ListenPort != port));
		FillPane(_tiles, endpoints, active);
		SyncSelectAllCheckState();
	}

	private void SyncSelectAllCheckState()
	{
		if (!(_selectAllButton == null))
		{
			string text = ((_lastVisible.Count > 0 && _lastVisible.All((NexusEndpointService.Endpoint e) => _checkedPorts.Contains(e.ListenPort))) ? "取消全选" : "全选角色");
			if (!string.Equals(_selectAllButton.Content as string, text, StringComparison.Ordinal))
			{
				_selectAllButton.Content = text;
			}
		}
	}

	private void FillPane(StackPanel panel, List<NexusEndpointService.Endpoint> endpoints, IReadOnlyList<ProxyCaptureService.ActiveBindingInfo> active)
	{
		if (endpoints.Count == 0)
		{
			Border empty = new Border
			{
				CornerRadius = new CornerRadius(10.0),
				BorderThickness = new Thickness(1.0),
				BorderBrush = new SolidColorBrush(Color.FromArgb(40, 128, 128, 128)),
				Background = CardBrush(),
				MinHeight = 96.0,
				Child = new TextBlock
				{
					Text = "暂无角色卡片\n\n在「快速启动」里给角色分配本地端口并勾选启用后，这里会按服务器分组生成机器人代理卡片。",
					FontSize = 13.0,
					Opacity = 0.65,
					TextAlignment = TextAlignment.Center,
					TextWrapping = TextWrapping.Wrap,
					HorizontalAlignment = HorizontalAlignment.Center,
					VerticalAlignment = VerticalAlignment.Center
				}
			};
			panel.Children.Add(empty);
			return;
		}
		foreach (IGrouping<string, NexusEndpointService.Endpoint> section in endpoints.GroupBy(ServerGroupName))
		{
			panel.Children.Add(BuildServerSection(section.Key, section.ToList(), active));
		}
	}

	private static string ServerGroupName(NexusEndpointService.Endpoint e)
	{
		string name = (e.ServerHint ?? "").Trim();
		if (name.Length == 0)
		{
			name = StripPort(e.ServerKey);
		}
		return (name.Length == 0) ? "未知服务器" : name;
	}

	private FrameworkElement BuildServerSection(string server, List<NexusEndpointService.Endpoint> list, IReadOnlyList<ProxyCaptureService.ActiveBindingInfo> active)
	{
		StackPanel root = new StackPanel
		{
			Spacing = 6.0
		};
		bool collapsed = _collapsedGroups.Contains(server);
		int columns = ((list.Count <= 1) ? 1 : ((list.Count <= 4) ? 2 : 3));
		int rows = (int)Math.Ceiling((double)list.Count / (double)columns);
		Grid grid = new Grid
		{
			ColumnSpacing = 10.0,
			RowSpacing = 10.0
		};
		for (int i = 0; i < columns; i++)
		{
			grid.ColumnDefinitions.Add(new ColumnDefinition
			{
				Width = new GridLength(1.0, GridUnitType.Star)
			});
		}
		for (int j = 0; j < rows; j++)
		{
			grid.RowDefinitions.Add(new RowDefinition
			{
				Height = GridLength.Auto
			});
		}
		for (int k = 0; k < list.Count; k++)
		{
			NexusEndpointService.Endpoint e = list[k];
			FrameworkElement tile = BuildTile(e, active.Any((ProxyCaptureService.ActiveBindingInfo b) => b.ListenPort == e.ListenPort));
			tile.Tag = e.ListenPort;
			Grid.SetRow(tile, k / columns);
			Grid.SetColumn(tile, k % columns);
			grid.Children.Add(tile);
		}
		grid.Visibility = (collapsed ? Visibility.Collapsed : Visibility.Visible);
		TextBlock chevron = new TextBlock
		{
			Text = (collapsed ? "▸" : "▾"),
			FontSize = 12.0,
			Opacity = 0.85,
			VerticalAlignment = VerticalAlignment.Center,
			Width = 14.0
		};
		TextBlock nameText = new TextBlock
		{
			Text = server,
			FontSize = 13.0,
			FontWeight = FontWeights.SemiBold,
			VerticalAlignment = VerticalAlignment.Center,
			TextTrimming = TextTrimming.CharacterEllipsis
		};
		TextBlock countText = new TextBlock
		{
			Text = list.Count + " 个角色",
			FontSize = 11.5,
			Opacity = 0.62,
			VerticalAlignment = VerticalAlignment.Center
		};
		Grid headGrid = new Grid();
		headGrid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = GridLength.Auto
		});
		headGrid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = new GridLength(1.0, GridUnitType.Star)
		});
		headGrid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = GridLength.Auto
		});
		Grid.SetColumn(chevron, 0);
		headGrid.Children.Add(chevron);
		Grid.SetColumn(nameText, 1);
		nameText.Margin = new Thickness(6.0, 0.0, 0.0, 0.0);
		headGrid.Children.Add(nameText);
		Grid.SetColumn(countText, 2);
		headGrid.Children.Add(countText);
		Border header = new Border
		{
			CornerRadius = new CornerRadius(8.0),
			BorderThickness = new Thickness(1.0),
			BorderBrush = new SolidColorBrush(Color.FromArgb(28, 128, 128, 128)),
			Background = SectionHeaderBrush(),
			Padding = new Thickness(10.0, 5.0, 10.0, 5.0),
			MinHeight = 30.0,
			Child = headGrid
		};
		ToolTipService.SetToolTip(header, collapsed ? ("点一下展开「" + server + "」的角色卡片") : ("点一下收起「" + server + "」的角色卡片"));
		header.Tapped += (object _, TappedRoutedEventArgs _) =>
		{
			ToggleSection(server, grid, chevron, header);
		};
		root.Children.Add(header);
		root.Children.Add(grid);
		if (!collapsed)
		{
			AnimateCardsIn(grid);
		}
		return root;
	}

	private void ToggleSection(string server, FrameworkElement content, TextBlock chevron, Border header)
	{
		if (_sectionAnimating.Contains(server))
		{
			return;
		}
		_sectionAnimating.Add(server);
		bool expand = content.Visibility != Visibility.Visible;
		Storyboard story = new Storyboard();
		if (expand)
		{
			_collapsedGroups.Remove(server);
			content.Visibility = Visibility.Visible;
			content.Opacity = 0.0;
			content.MaxHeight = double.PositiveInfinity;
			double width = ((_tiles.ActualWidth > 40.0) ? (_tiles.ActualWidth - 8.0) : 640.0);
			content.Measure(new Size(width, double.PositiveInfinity));
			double target = content.DesiredSize.Height;
			if (double.IsNaN(target) || double.IsInfinity(target) || target <= 0.0)
			{
				target = 220.0;
			}
			content.MaxHeight = 0.0;
			AddSectionAnimation(story, content, "MaxHeight", 0.0, target, 240, EasingMode.EaseOut);
			AddSectionAnimation(story, content, "Opacity", 0.0, 1.0, 200, EasingMode.EaseOut);
			story.Completed += (object? _, object _) =>
			{
				content.MaxHeight = double.PositiveInfinity;
				content.Opacity = 1.0;
			};
			chevron.Text = "▾";
		}
		else
		{
			_collapsedGroups.Add(server);
			double from = ((content.ActualHeight > 0.0) ? content.ActualHeight : 0.0);
			content.MaxHeight = from;
			AddSectionAnimation(story, content, "MaxHeight", from, 0.0, 200, EasingMode.EaseIn);
			AddSectionAnimation(story, content, "Opacity", 1.0, 0.0, 160, EasingMode.EaseIn);
			story.Completed += (object? _, object _) =>
			{
				content.Visibility = Visibility.Collapsed;
				content.MaxHeight = double.PositiveInfinity;
				content.Opacity = 1.0;
			};
			chevron.Text = "▸";
		}
		ToolTipService.SetToolTip(header, expand ? ("点一下收起「" + server + "」的角色卡片") : ("点一下展开「" + server + "」的角色卡片"));
		story.Begin();
		Task.Delay(280).ContinueWith((Task _) => _queue.TryEnqueue(() =>
		{
			_sectionAnimating.Remove(server);
		}));
	}

	private static void AddSectionAnimation(Storyboard story, DependencyObject target, string property, double from, double to, int ms, EasingMode mode)
	{
		DoubleAnimation anim = new DoubleAnimation
		{
			From = from,
			To = to,
			Duration = new Duration(TimeSpan.FromMilliseconds(ms)),
			EasingFunction = new CubicEase
			{
				EasingMode = mode
			}
		};
		Storyboard.SetTarget(anim, target);
		Storyboard.SetTargetProperty(anim, property);
		story.Children.Add(anim);
	}

	private static void AnimateCardsIn(Panel grid)
	{
		foreach (UIElement child in grid.Children)
		{
			if (child is FrameworkElement fe)
			{
				TranslateTransform transform = (TranslateTransform)(fe.RenderTransform = new TranslateTransform
				{
					Y = 10.0
				});
				fe.Opacity = 0.0;
				Storyboard story = new Storyboard();
				AddTileAnimation(story, transform, "Y", 10.0, 200);
				DoubleAnimation fade = new DoubleAnimation
				{
					From = 0.0,
					To = 1.0,
					Duration = new Duration(TimeSpan.FromMilliseconds(180.0)),
					EasingFunction = new CubicEase
					{
						EasingMode = EasingMode.EaseOut
					}
				};
				Storyboard.SetTarget(fade, fe);
				Storyboard.SetTargetProperty(fade, "Opacity");
				story.Children.Add(fade);
				story.Begin();
			}
		}
	}

	private static List<NexusEndpointService.Endpoint> OrderForDisplay(List<NexusEndpointService.Endpoint> visible)
	{
		return (from g in visible.GroupBy(ServerGroupName)
			orderby g.Count() descending
			select g).ThenBy((IGrouping<string, NexusEndpointService.Endpoint> g) => g.Key, StringComparer.OrdinalIgnoreCase).SelectMany((IGrouping<string, NexusEndpointService.Endpoint> g) => g.OrderBy((NexusEndpointService.Endpoint e) => e.ListenPort)).ToList();
	}

	private static void AddTileAnimation(Storyboard story, DependencyObject target, string property, double from, int ms)
	{
		DoubleAnimation anim = new DoubleAnimation
		{
			From = from,
			To = 0.0,
			Duration = new Duration(TimeSpan.FromMilliseconds(ms)),
			EasingFunction = new CubicEase
			{
				EasingMode = EasingMode.EaseOut
			}
		};
		Storyboard.SetTarget(anim, target);
		Storyboard.SetTargetProperty(anim, property);
		story.Children.Add(anim);
	}

	private FrameworkElement BuildTile(NexusEndpointService.Endpoint e, bool listening)
	{
		Border border = new Border
		{
			CornerRadius = new CornerRadius(10.0),
			BorderThickness = new Thickness(1.0),
			BorderBrush = new SolidColorBrush(Color.FromArgb(40, 128, 128, 128)),
			Background = CardBrush(),
			Padding = new Thickness(12.0),
			MinHeight = (SettingsManager.Instance.ShowAdvancedSessionInfo ? 168 : 132)
		};
		Grid grid = new Grid
		{
			RowSpacing = 6.0
		};
		grid.RowDefinitions.Add(new RowDefinition
		{
			Height = GridLength.Auto
		});
		grid.RowDefinitions.Add(new RowDefinition
		{
			Height = GridLength.Auto
		});
		grid.RowDefinitions.Add(new RowDefinition
		{
			Height = GridLength.Auto
		});
		grid.RowDefinitions.Add(new RowDefinition
		{
			Height = GridLength.Auto
		});
		grid.RowDefinitions.Add(new RowDefinition
		{
			Height = new GridLength(1.0, GridUnitType.Star)
		});
		grid.RowDefinitions.Add(new RowDefinition
		{
			Height = GridLength.Auto
		});
		Grid head = new Grid();
		head.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = GridLength.Auto
		});
		head.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = new GridLength(1.0, GridUnitType.Star)
		});
		head.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = GridLength.Auto
		});
		head.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = GridLength.Auto
		});
		CheckBox pick = new CheckBox
		{
			IsChecked = _checkedPorts.Contains(e.ListenPort),
			MinWidth = 0.0,
			Padding = new Thickness(0.0),
			Margin = new Thickness(0.0, 0.0, 6.0, 0.0),
			VerticalAlignment = VerticalAlignment.Center
		};
		ToolTipService.SetToolTip(pick, "勾选后可批量启动 / 停止 / 重启 / 自启动");
		pick.Click += (object _, RoutedEventArgs _) =>
		{
			if (pick.IsChecked == true)
			{
				_checkedPorts.Add(e.ListenPort);
			}
			else
			{
				_checkedPorts.Remove(e.ListenPort);
			}
			SyncSelectAllCheckState();
		};
		if (!_headChecks.TryGetValue(e.ListenPort, out var pickList))
		{
			pickList = new List<CheckBox>();
			_headChecks[e.ListenPort] = pickList;
		}
		pickList.Add(pick);
		head.Children.Add(pick);
		TextBlock titleText = new TextBlock
		{
			Text = CardTitle(e),
			FontSize = 15.0,
			FontWeight = FontWeights.SemiBold,
			TextTrimming = TextTrimming.CharacterEllipsis,
			VerticalAlignment = VerticalAlignment.Center
		};
		Grid.SetColumn(titleText, 1);
		head.Children.Add(titleText);
		TextBlock badgeText = new TextBlock
		{
			Text = (listening ? "监听中" : ""),
			FontSize = 11.0,
			VerticalAlignment = VerticalAlignment.Center
		};
		Border state = new Border
		{
			CornerRadius = new CornerRadius(10.0),
			Padding = new Thickness(9.0, 3.0, 9.0, 3.0),
			Background = new SolidColorBrush(Color.FromArgb(60, 40, 170, 90)),
			Child = badgeText,
			VerticalAlignment = VerticalAlignment.Center,
			HorizontalAlignment = HorizontalAlignment.Right,
			Visibility = ((!listening) ? Visibility.Collapsed : Visibility.Visible)
		};
		Grid.SetColumn(state, 3);
		head.Children.Add(state);
		grid.Children.Add(head);
		TextBlock line1 = new TextBlock
		{
			Text = "实例 " + ClientDisplayName(e),
			FontSize = 12.0,
			Opacity = 0.7,
			TextTrimming = TextTrimming.CharacterEllipsis
		};
		string d = NexusEndpointService.ClientDirOf(e);
		ToolTipService.SetToolTip(line1, "机器人账号写在 " + ((d != null && d.Length > 0) ? d : "未识别客户端"));
		Grid.SetRow(line1, 1);
		grid.Children.Add(line1);
		TextBlock stats = new TextBlock
		{
			Text = "↑ 发送 0 B / 0 包\u3000↓ 接收 0 B / 0 包",
			FontSize = 11.5,
			Opacity = 0.72,
			TextTrimming = TextTrimming.CharacterEllipsis,
			FontFamily = new FontFamily("Consolas")
		};
		stats.Visibility = ((!SettingsManager.Instance.ShowAdvancedSessionInfo) ? Visibility.Collapsed : Visibility.Visible);
		Grid.SetRow(stats, 2);
		grid.Children.Add(stats);
		TextBlock errorText = new TextBlock
		{
			Text = "",
			FontSize = 11.5,
			Opacity = 0.85,
			Foreground = new SolidColorBrush(Color.FromArgb(byte.MaxValue, 220, 90, 80)),
			TextWrapping = TextWrapping.Wrap,
			MaxLines = 2,
			TextTrimming = TextTrimming.CharacterEllipsis,
			Visibility = Visibility.Collapsed
		};
		Grid.SetRow(errorText, 3);
		grid.Children.Add(errorText);
		TextBlock chatText = new TextBlock
		{
			Text = "等待聊天栏内容…",
			FontSize = 11.0,
			FontFamily = new FontFamily("Consolas"),
			Opacity = 0.78,
			TextWrapping = TextWrapping.Wrap,
			MaxLines = 6,
			TextTrimming = TextTrimming.CharacterEllipsis,
			HorizontalAlignment = HorizontalAlignment.Stretch,
			Visibility = Visibility.Collapsed
		};
		TextBlock eventText = new TextBlock
		{
			Text = "最近事件：等待代理数据…",
			FontSize = 11.5,
			Opacity = 0.6,
			TextWrapping = TextWrapping.Wrap,
			MaxLines = 2,
			TextTrimming = TextTrimming.CharacterEllipsis
		};
		Border preview = new Border
		{
			CornerRadius = new CornerRadius(6.0),
			Margin = new Thickness(0.0, 4.0, 0.0, 0.0),
			Padding = new Thickness(10.0, 8.0, 10.0, 8.0),
			Background = PreviewBrush(),
			Visibility = ((!_logExpanded.Contains(e.ListenPort)) ? Visibility.Collapsed : Visibility.Visible),
			Child = new StackPanel
			{
				HorizontalAlignment = HorizontalAlignment.Stretch,
				VerticalAlignment = VerticalAlignment.Center,
				Spacing = 6.0,
				Children = 
				{
					(UIElement)new TextBlock
					{
						Text = "实例视角 · 端口 " + e.ListenPort + " · 聊天栏",
						FontSize = 14.0,
						FontWeight = FontWeights.SemiBold,
						TextAlignment = TextAlignment.Center
					},
					(UIElement)chatText,
					(UIElement)eventText
				}
			}
		};
		Grid.SetRow(preview, 4);
		grid.Children.Add(preview);
		bool logOpen = _logExpanded.Contains(e.ListenPort);
		Button logToggle = new Button
		{
			Content = "日志 " + (logOpen ? "▴" : "▾"),
			FontSize = 11.0,
			MinHeight = 0.0,
			Padding = new Thickness(8.0, 2.0, 8.0, 2.0)
		};
		logToggle.Click += (object _, RoutedEventArgs _) =>
		{
			bool flag = preview.Visibility != Visibility.Visible;
			preview.Visibility = ((!flag) ? Visibility.Collapsed : Visibility.Visible);
			if (flag)
			{
				_logExpanded.Add(e.ListenPort);
			}
			else
			{
				_logExpanded.Remove(e.ListenPort);
			}
			logToggle.Content = "日志 " + (flag ? "▴" : "▾");
			SyncLogAllCheckState();
		};
		logToggle.FontSize = 11.0;
		logToggle.MinHeight = 0.0;
		logToggle.Padding = new Thickness(8.0, 2.0, 8.0, 2.0);
		logToggle.Margin = new Thickness(0.0, 0.0, 8.0, 0.0);
		logToggle.HorizontalAlignment = HorizontalAlignment.Right;
		logToggle.VerticalAlignment = VerticalAlignment.Center;
		Grid.SetColumn(logToggle, 2);
		head.Children.Add(logToggle);
		StackPanel actions = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Spacing = 6.0,
			Margin = new Thickness(0.0, 2.0, 0.0, 0.0)
		};
		bool listeningNow = listening;
		actions.Children.Add(SmallButton(listeningNow ? "停止" : "启动", () =>
		{
			if (listeningNow)
			{
				StopProxy(e);
			}
			else
			{
				StartProxy(e);
			}
		}));
		Button restartButton = SmallButton("重启", () =>
		{
			StartProxy(e);
		});
		restartButton.IsEnabled = listeningNow;
		ToolTipService.SetToolTip(restartButton, listeningNow ? "重启该机器人代理" : "机器人未启动，无法重启");
		actions.Children.Add(restartButton);
		actions.Children.Add(SmallButton("删除", () =>
		{
			DeleteCard(e);
		}));
		CheckBox autoStartCheck = new CheckBox
		{
			Content = "自启动",
			FontSize = 12.0,
			IsChecked = e.AutoStart,
			VerticalAlignment = VerticalAlignment.Center
		};
		ToolTipService.SetToolTip(autoStartCheck, "勾选后，程序启动且「自动启动机器人」总开关打开时，会自动为此角色恢复机器人代理");
		autoStartCheck.Click += (object _, RoutedEventArgs _) =>
		{
			bool valueOrDefault = autoStartCheck.IsChecked == true;
			_muteSavedRefresh = true;
			try
			{
				NexusEndpointService.SetCardAutoStart(e, valueOrDefault);
			}
			finally
			{
				_muteSavedRefresh = false;
			}
			e.AutoStart = valueOrDefault;
			SyncAutoAllCheckState();
			MainWindow.Instance?.ShowToast((valueOrDefault ? "已勾选自启动：" : "已取消自启动：") + (string.IsNullOrWhiteSpace(e.RoleName) ? e.User : e.RoleName) + (valueOrDefault ? "（下次启动程序时自动挂此机器人）" : "（下次启动程序不再自动挂此机器人）"));
		};
		actions.Children.Add(autoStartCheck);
		Grid.SetRow(actions, 5);
		grid.Children.Add(actions);
		if (!_live.TryGetValue(e.ListenPort, out var refsList))
		{
			refsList = new List<LiveRefs>();
			_live[e.ListenPort] = refsList;
		}
		refsList.Add(new LiveRefs
		{
			Stats = stats,
			Event = eventText,
			Error = errorText,
			Status = badgeText,
			Chat = chatText,
			StatusBadge = state,
			Listening = listening,
			Advanced = SettingsManager.Instance.ShowAdvancedSessionInfo
		});
		border.Child = grid;
		return border;
	}

	private async Task LaunchHostClientAsync()
	{
		try
		{
			string dir = NexusEndpointService.ResolveHostVersionDirForDisplay();
			if (dir.Length == 0)
			{
				MainWindow.Instance?.ShowToast("未找到挂号版客户端目录", false);
				return;
			}
			if (NexusEndpointService.IsHostClientRunning(dir))
			{
				MainWindow.Instance?.ShowToast("挂号版已在运行");
				return;
			}
			OfficialClientLaunchResult r = await Task.Run(() => NexusEndpointService.LaunchHostClient(""));
			MainWindow.Instance?.ShowToast(r.Ok ? "已启动挂号版，机器人会自动进服" : ("启动挂号版失败：" + r.Message), r.Ok);
		}
		catch (Exception ex)
		{
			Exception ex2 = ex;
			LogHelper.Log("[实例多开] 启动挂号版失败：" + ex2.Message);
			MainWindow.Instance?.ShowToast("启动挂号版失败：" + ex2.Message, false);
		}
	}

	private void StartProxy(NexusEndpointService.Endpoint e, bool batch = false)
	{
		string name = (string.IsNullOrWhiteSpace(e.RoleName) ? e.User : e.RoleName);
		try
		{
			if (string.IsNullOrWhiteSpace(_gameDir))
			{
				_gameDir = NexusEndpointService.ResolveGameDir();
			}
			if (string.IsNullOrWhiteSpace(_gameDir))
			{
				LogHelper.Log("[实例多开] 启动机器人失败：未识别到客户端目录（" + e.Key + "）");
				if (!batch)
				{
					_summary.Text = "未识别到客户端目录，无法启动机器人。请先在 PCL 区绑定启动器路径。";
					MainWindow.Instance?.ShowToast("启动机器人失败：未识别到客户端目录", false);
				}
				return;
			}
			if (ProxyCaptureService.ActiveBindingsSnapshot().Any((ProxyCaptureService.ActiveBindingInfo b) => b.ListenPort == e.ListenPort))
			{
				ProxyCaptureService.StopNexusBinding(e.ListenPort);
			}
			if (!batch)
			{
				_summary.Text = "正在启动机器人：" + name + " → 127.0.0.1:" + e.ListenPort + "…";
			}
			AppSettings cfg = SettingsManager.Instance;
			string cardKey = e.CardKey;
			NexusEndpointSetting item = cfg.NexusEndpoints.FirstOrDefault((NexusEndpointSetting x) => string.Equals(NexusEndpointService.CardKeyOf(x), cardKey, StringComparison.OrdinalIgnoreCase));
			bool changed = false;
			if (item == null)
			{
				cfg.NexusEndpoints.Add(new NexusEndpointSetting
				{
					Key = e.Key,
					RoleName = (e.RoleName ?? ""),
					ListenPort = e.ListenPort,
					Enabled = true
				});
				changed = true;
			}
			else if (!item.Enabled || item.ListenPort != e.ListenPort)
			{
				item.Enabled = true;
				item.ListenPort = e.ListenPort;
				changed = true;
			}
			if (cfg.NexusHiddenCards != null && cfg.NexusHiddenCards.RemoveAll((string x) => string.Equals(x, cardKey, StringComparison.OrdinalIgnoreCase) || (string.IsNullOrWhiteSpace(e.RoleName) && string.Equals(x, e.Key, StringComparison.OrdinalIgnoreCase))) > 0)
			{
				changed = true;
			}
			if (changed)
			{
				SettingsManager.Save(cfg);
			}
			bool isBot = string.Equals(e.Group, "机器人代理", StringComparison.OrdinalIgnoreCase);
			string hostHint = "";
			if (isBot)
			{
				string botUser = (string.IsNullOrWhiteSpace(e.RoleName) ? e.User : e.RoleName);
				NexusEndpointService.ClearCardTombstone(e);
				NexusEndpointService.EnsureBotAccount(e.ServerHint, botUser, e.ListenPort, "机器人代理", e.CardKey, NexusEndpointService.ClientDirOf(e));
				string hostDir = NexusEndpointService.ResolveHostVersionDir(e.ServerHint);
				if (hostDir.Length > 0 && !NexusEndpointService.IsHostClientRunning(hostDir))
				{
					hostHint = "；宿主挂号版未运行，启动后自动进服";
				}
				int sessions = NexusEndpointService.CountBotSessions(NexusEndpointService.Load(_gameDir), NexusEndpointService.ClientDirOf(e));
				NexusEndpointService.WarnSessionLimitIfNeeded(NexusEndpointService.ClientDirOf(e), sessions);
			}
			int started = NexusEndpointService.StartMembers(_gameDir, new string[1] { e.CardKey });
			bool listening = ProxyCaptureService.ActiveBindingsSnapshot().Any((ProxyCaptureService.ActiveBindingInfo b) => b.ListenPort == e.ListenPort);
			LogHelper.Log("[实例多开] 卡片启动机器人 " + e.Key + " → 127.0.0.1:" + e.ListenPort + "：已提交 " + started + " 条，监听=" + listening + "，当前监听 " + ProxyCaptureService.ActiveBindingsSnapshot().Count + " 个端口" + (isBot ? "，机器人账号已写入客户端" : ""));
			if (listening)
			{
				LogHelper.Log("[实例多开] 已启动：" + name + " · 127.0.0.1:" + e.ListenPort);
				if (!batch)
				{
					_summary.Text = "已启动机器人：" + name + " · 127.0.0.1:" + e.ListenPort + hostHint;
					MainWindow.Instance?.ShowToast((hostHint.Length == 0) ? ("已启动机器人：" + name + " · 127.0.0.1:" + e.ListenPort) : "机器人账号已写入；宿主挂号版未运行，启动挂号版后会自动进服", hostHint.Length == 0);
				}
			}
			else
			{
				string error = "启动失败：127.0.0.1:" + e.ListenPort + " 未建立监听（端口可能被占用，或该角色不在元素之诗/失落世界的机器人花名册内）";
				LogHelper.Log("[实例多开] " + error + "，key=" + e.Key);
				if (!batch)
				{
					_summary.Text = error;
					MainWindow.Instance?.ShowToast(error, false);
				}
			}
			if (!batch)
			{
				_signature = "";
				Refresh();
			}
		}
		catch (Exception ex)
		{
			LogHelper.Log("[实例多开] 卡片启动机器人异常：" + ex.Message);
			if (!batch)
			{
				_summary.Text = "启动机器人失败：" + ex.Message;
				MainWindow.Instance?.ShowToast("启动机器人失败：" + ex.Message, false);
			}
		}
	}

	private void StopProxy(NexusEndpointService.Endpoint e, bool batch = false, bool releaseForRestart = false)
	{
		string name = (string.IsNullOrWhiteSpace(e.RoleName) ? e.User : e.RoleName);
		try
		{
			string botUser = (string.IsNullOrWhiteSpace(e.RoleName) ? e.User : e.RoleName);
			bool isBot = string.Equals(e.Group, "机器人代理", StringComparison.OrdinalIgnoreCase);
			bool stopped = (isBot ? ProxyCaptureService.StopNexusBinding(e.ListenPort) : ProxyCaptureService.StopPort(e.ListenPort));
			if (isBot)
			{
				if (!stopped)
				{
					stopped = ProxyCaptureService.DropNexusSessions(e.ListenPort, botUser) > 0;
				}
				// 2026-12-13 恢复 12/8 修复：停止兜底不限重启路径——复用侧按同角色放行，
				// 停止侧也必须同语义，否则 binding tag 非 nexus- 时点停止永远 stopped=False。
				if (!stopped && ProxyCaptureService.StopBindingForRole(e.ListenPort, botUser))
				{
					stopped = true;
					LogHelper.Log("[实例多开] 重启前释放端口 " + e.ListenPort + " 上的占位代理（角色 " + botUser + "）");
				}
				NexusEndpointService.RemoveBotAccountFromAllClients(botUser, e.ListenPort);
				if (!releaseForRestart)
				{
					NexusEndpointService.SetCardEnabled(e, enabled: false);
				}
			}
			LogHelper.Log("[实例多开] 卡片停止机器人 " + e.Key + " → 127.0.0.1:" + e.ListenPort + "：stopped=" + stopped);
			if (!batch)
			{
				_summary.Text = (stopped ? ("已停止机器人：" + name + " · 127.0.0.1:" + e.ListenPort) : ("没有可停止的机器人监听：" + name + " · 127.0.0.1:" + e.ListenPort));
				MainWindow.Instance?.ShowToast(stopped ? ("已停止机器人：" + name) : "该端口没有机器人在监听（脱盒代理不受影响）");
				_signature = "";
				Refresh();
			}
		}
		catch (Exception ex)
		{
			LogHelper.Log("[实例多开] 卡片停止机器人异常：" + ex.Message);
			if (!batch)
			{
				MainWindow.Instance?.ShowToast("停止机器人失败：" + ex.Message, false);
			}
		}
	}

	private void DeleteCard(NexusEndpointService.Endpoint e)
	{
		try
		{
			string cardKey = e.CardKey;
			string roleName = e.RoleName ?? "";
			if (string.Equals(e.Group, "机器人代理", StringComparison.OrdinalIgnoreCase))
			{
				ProxyCaptureService.StopNexusBinding(e.ListenPort);
			}
			else
			{
				ProxyCaptureService.StopPort(e.ListenPort);
			}
			AppSettings cfg = SettingsManager.Instance;
			cfg.NexusEndpoints.RemoveAll((NexusEndpointSetting x) => string.Equals(NexusEndpointService.CardKeyOf(x), cardKey, StringComparison.OrdinalIgnoreCase) || (string.IsNullOrWhiteSpace(roleName) && string.Equals(x.Key, e.Key, StringComparison.OrdinalIgnoreCase) && (x.ListenPort == e.ListenPort || x.ListenPort <= 0)));
			if (cfg.NexusHiddenCards == null)
			{
				cfg.NexusHiddenCards = new List<string>();
			}
			cfg.NexusHiddenCards.RemoveAll((string x) => string.IsNullOrWhiteSpace(roleName) && string.Equals(x, e.Key, StringComparison.OrdinalIgnoreCase));
			if (!cfg.NexusHiddenCards.Any((string x) => string.Equals(x, cardKey, StringComparison.OrdinalIgnoreCase)))
			{
				cfg.NexusHiddenCards.Add(cardKey);
			}
			NexusEndpointService.AddCardTombstone(e);
			int rolesRemoved = NexusEndpointService.RemoveQuickStartRole(e);
			if (string.Equals(e.Group, "机器人代理", StringComparison.OrdinalIgnoreCase))
			{
				string botUser = (string.IsNullOrWhiteSpace(roleName) ? e.User : roleName);
				NexusEndpointService.RemoveBotAccountFromAllClients(botUser, e.ListenPort);
			}
			SettingsManager.Save(cfg);
			LogHelper.Log("[实例多开] 已删除卡片：" + cardKey + "（联动删除快速启动角色 " + rolesRemoved + " 个）");
			MainWindow.Instance?.ShowToast("已删除卡片：" + (string.IsNullOrWhiteSpace(roleName) ? e.User : roleName) + ((rolesRemoved > 0) ? "，快速启动角色已同步删除" : ""));
			_signature = "";
			Refresh();
		}
		catch (Exception ex)
		{
			LogHelper.Log("[实例多开] 删除卡片异常：" + ex.Message);
		}
	}

	private void UpdateLive(Dictionary<int, ProxyCaptureService.TrafficInfo> traffic, HashSet<int> listeningPorts)
	{
		foreach (KeyValuePair<int, List<LiveRefs>> pair in _live)
		{
			bool listening = listeningPorts.Contains(pair.Key);
			traffic.TryGetValue(pair.Key, out var t);
			bool connected = IsConnected(traffic, pair.Key);
			foreach (LiveRefs refs in pair.Value)
			{
				refs.Listening = listening;
				if (t != null)
				{
					refs.Stats.Text = "↑ 发送 " + FormatBytes(t.UpBytes) + " / " + t.UpPackets + " 包\u3000↓ 接收 " + FormatBytes(t.DownBytes) + " / " + t.DownPackets + " 包\u3000画面 " + t.ScreenPackets + " 包";
					refs.Event.Text = (string.IsNullOrWhiteSpace(t.LastEvent) ? "最近事件：等待代理数据…" : ("最近事件：" + t.LastEvent));
					if (t.ChatLines != null && t.ChatLines.Length != 0)
					{
						int start = Math.Max(0, t.ChatLines.Length - 6);
						refs.Chat.Text = string.Join("\n", t.ChatLines.Skip(start));
						refs.SawChat = true;
					}
					else
					{
						refs.Chat.Text = "等待聊天栏内容…";
					}
					refs.Stats.Opacity = ((t.Sessions > 0) ? 0.9 : 0.72);
					if (refs.Advanced && !string.IsNullOrWhiteSpace(t.LastError))
					{
						refs.Error.Text = "最近错误：" + t.LastError;
						refs.Error.Visibility = Visibility.Visible;
					}
					else
					{
						refs.Error.Visibility = Visibility.Collapsed;
					}
				}
				else
				{
					refs.Stats.Text = "↑ 发送 0 B / 0 包\u3000↓ 接收 0 B / 0 包";
					refs.Event.Text = "最近事件：等待代理数据…";
					refs.Chat.Text = "等待聊天栏内容…";
					refs.Stats.Opacity = 0.72;
					refs.Error.Visibility = Visibility.Collapsed;
				}
				UpdateStatusBadge(refs, t?.Status, connected);
			}
		}
	}

	private static bool IsConnected(Dictionary<int, ProxyCaptureService.TrafficInfo> traffic, int port)
	{
		if (!traffic.TryGetValue(port, out var t) || t.Sessions <= 0)
		{
			return false;
		}
		if (t.LastChatUtc == default(DateTime))
		{
			return false;
		}
		return (DateTime.UtcNow - t.LastChatUtc).TotalSeconds <= 10.0;
	}

	private static void UpdateStatusBadge(LiveRefs refs, string? status, bool connected)
	{
		if (!refs.Listening)
		{
			refs.StatusBadge.Visibility = Visibility.Collapsed;
		}
		else if (connected)
		{
			refs.Status.Text = "已进服";
			refs.StatusBadge.Background = new SolidColorBrush(Color.FromArgb(70, 40, 130, 200));
			refs.StatusBadge.Visibility = Visibility.Visible;
		}
		else if (!string.IsNullOrEmpty(status) && status.StartsWith("进入子服", StringComparison.Ordinal))
		{
			refs.Status.Text = "进入子服";
			refs.StatusBadge.Background = new SolidColorBrush(Color.FromArgb(70, 40, 130, 200));
			refs.StatusBadge.Visibility = Visibility.Visible;
		}
		else
		{
			refs.Status.Text = "监听中";
			refs.StatusBadge.Background = new SolidColorBrush(Color.FromArgb(70, 40, 170, 90));
			refs.StatusBadge.Visibility = Visibility.Visible;
		}
	}

	private static string ClientDisplayName(NexusEndpointService.Endpoint e)
	{
		string dir = NexusEndpointService.ClientDirOf(e);
		if (string.IsNullOrWhiteSpace(dir))
		{
			return "未识别客户端";
		}
		string name = Path.GetFileName(dir) ?? "";
		return (name.Length == 0) ? dir : name;
	}

	private static string CardTitle(NexusEndpointService.Endpoint e)
	{
		string role = (string.IsNullOrWhiteSpace(e.RoleName) ? e.User : e.RoleName);
		string server = StripPort(e.ServerKey);
		if (string.IsNullOrWhiteSpace(server) || string.Equals(server, role, StringComparison.OrdinalIgnoreCase))
		{
			return role;
		}
		return role + " · " + server;
	}

	private List<NexusEndpointService.Endpoint> SelectedEndpoints()
	{
		return _lastVisible.Where((NexusEndpointService.Endpoint e) => _checkedPorts.Contains(e.ListenPort)).ToList();
	}

	private async void BatchStartStop(bool start, bool restart)
	{
		if (_batchRunning)
		{
			MainWindow.Instance?.ShowToast("批量操作正在进行，请稍候", false);
			return;
		}
		List<NexusEndpointService.Endpoint> picked = SelectedEndpoints();
		if (picked.Count == 0)
		{
			MainWindow.Instance?.ShowToast("请先勾选要操作的卡片", false);
			return;
		}
		_batchRunning = true;
		NexusEndpointService.BatchMode = true;
		string verb;
		if (restart)
		{
			verb = "重启";
		}
		else
		{
			verb = (start ? "启动" : "停止");
		}
		try
		{
			_summary.Text = "正在" + verb + " " + picked.Count + " 个机器人…";
			List<int> ports = picked.Select((NexusEndpointService.Endpoint x) => x.ListenPort).ToList();
			string[] parts = (await Task.Run(() =>
			{
				int num = 0;
				if (restart || !start)
				{
					foreach (NexusEndpointService.Endpoint current in picked)
					{
						StopProxy(current, batch: true, restart);
					}
					WaitPortsReleased(ports, 1500);
				}
				if (restart | start)
				{
					foreach (NexusEndpointService.Endpoint e in picked)
					{
						StartProxy(e, batch: true);
						if (ProxyCaptureService.ActiveBindingsSnapshot().Any((ProxyCaptureService.ActiveBindingInfo b) => b.ListenPort == e.ListenPort))
						{
							num++;
						}
					}
				}
				else
				{
					num = picked.Count;
				}
				NexusEndpointService.ApplyRoleFilesNow(_gameDir);
				return num + "|" + picked.Count;
			})).Split('|');
			int done = (int.TryParse(parts[0], out var d) ? d : 0);
			int total = (int.TryParse(parts[1], out var t) ? t : picked.Count);
			_signature = "";
			Refresh();
			bool allOk = done == total;
			_summary.Text = "已" + verb + " " + done + "/" + total + " 个机器人" + (allOk ? "" : "（未建立监听的卡片见日志/错误提示）");
			MainWindow.Instance?.ShowToast("已" + verb + " " + done + "/" + total + " 个机器人", allOk);
		}
		catch (Exception ex)
		{
			Exception ex2 = ex;
			LogHelper.Log("[实例多开] 批量" + verb + "失败：" + ex2.Message);
			MainWindow.Instance?.ShowToast("批量" + verb + "失败：" + ex2.Message, false);
		}
		finally
		{
			NexusEndpointService.BatchMode = false;
			_batchRunning = false;
			NexusEndpointService.FlushPendingElementPoetryWarn();
		}
	}

	private static void WaitPortsReleased(IReadOnlyList<int> ports, int timeoutMs)
	{
		long deadline = Environment.TickCount64 + timeoutMs;
		while (Environment.TickCount64 < deadline && ProxyCaptureService.ActiveBindingsSnapshot().Any((ProxyCaptureService.ActiveBindingInfo b) => ports.Contains(b.ListenPort)))
		{
			Thread.Sleep(50);
		}
	}

	private void SetAutoStartForAllVisible(bool on)
	{
		List<NexusEndpointService.Endpoint> list = _lastVisible;
		if (list.Count == 0)
		{
			MainWindow.Instance?.ShowToast("当前没有可操作的卡片", false);
			return;
		}
		ApplyAutoStart(list, on);
		MainWindow.Instance?.ShowToast((on ? "已为全部 " : "已取消全部 ") + list.Count + " 个机器人设置自启动", true);
	}

	private void ApplyAutoStart(List<NexusEndpointService.Endpoint> targets, bool on)
	{
		_muteSavedRefresh = true;
		try
		{
			foreach (NexusEndpointService.Endpoint e in targets)
			{
				NexusEndpointService.SetCardAutoStart(e, on);
				e.AutoStart = on;
			}
			SettingsManager.Save(SettingsManager.Instance);
		}
		finally
		{
			_muteSavedRefresh = false;
		}
		_signature = "";
		Refresh();
	}

	private void ToggleAllLogs(bool on)
	{
		List<NexusEndpointService.Endpoint> list = _lastVisible;
		if (list.Count == 0)
		{
			return;
		}
		bool expand = on;
		if (expand && list.All((NexusEndpointService.Endpoint endpoint) => _logExpanded.Contains(endpoint.ListenPort)))
		{
			expand = false;
		}
		if (expand)
		{
			foreach (NexusEndpointService.Endpoint e in list)
			{
				_logExpanded.Add(e.ListenPort);
			}
		}
		else
		{
			foreach (NexusEndpointService.Endpoint e2 in list)
			{
				_logExpanded.Remove(e2.ListenPort);
			}
		}
		_signature = "";
		Refresh();
		SyncLogAllCheckState();
	}

	private void SyncLogAllCheckState()
	{
		if (!(_logAllCheck == null))
		{
			bool all = _lastVisible.Count > 0 && _lastVisible.All((NexusEndpointService.Endpoint e) => _logExpanded.Contains(e.ListenPort));
			if (_logAllCheck.IsChecked != all)
			{
				_logAllCheck.IsChecked = all;
			}
		}
	}

	private void SyncAutoAllCheckState()
	{
		if (!(_autoAllCheck == null))
		{
			bool all = _lastVisible.Count > 0 && _lastVisible.All((NexusEndpointService.Endpoint e) => e.AutoStart);
			if (_autoAllCheck.IsChecked != all)
			{
				_autoAllCheck.IsChecked = all;
			}
		}
	}

	private static string StripPort(string server)
	{
		if (string.IsNullOrWhiteSpace(server))
		{
			return "";
		}
		string value = server.Trim();
		int colon = value.LastIndexOf(':');
		if (colon > 0 && colon < value.Length - 1 && int.TryParse(value.Substring(colon + 1), out var _))
		{
			value = value.Substring(0, colon);
		}
		return value;
	}

	private static string FormatBytes(long bytes)
	{
		if (bytes < 1024)
		{
			return bytes + " B";
		}
		double kb = (double)bytes / 1024.0;
		if (kb < 1024.0)
		{
			return kb.ToString("0.0") + " KB";
		}
		double mb = kb / 1024.0;
		if (mb < 1024.0)
		{
			return mb.ToString("0.00") + " MB";
		}
		return (mb / 1024.0).ToString("0.00") + " GB";
	}

	private static void ApplyOpaqueDropDown(ComboBox combo)
	{
		Color bg;
		if (ThemeHelper.IsBlack)
		{
			bg = Color.FromArgb(byte.MaxValue, 24, 24, 24);
		}
		else
		{
			bg = ((Application.Current.RequestedTheme == ApplicationTheme.Dark) ? Color.FromArgb(byte.MaxValue, 44, 44, 44) : Color.FromArgb(byte.MaxValue, 249, 249, 249));
		}
		Color border;
		if (ThemeHelper.IsBlack)
		{
			border = Color.FromArgb(byte.MaxValue, 56, 56, 56);
		}
		else
		{
			border = ((Application.Current.RequestedTheme == ApplicationTheme.Dark) ? Color.FromArgb(byte.MaxValue, 80, 80, 80) : Color.FromArgb(byte.MaxValue, 214, 214, 214));
		}
		combo.Resources["ComboBoxDropDownBackground"] = new SolidColorBrush(bg);
		combo.Resources["ComboBoxDropDownBorderBrush"] = new SolidColorBrush(border);
	}

	private static Brush CardBrush()
	{
		Color c;
		if (ThemeHelper.IsBlack)
		{
			c = Color.FromArgb(byte.MaxValue, 12, 12, 12);
		}
		else
		{
			c = ((Application.Current.RequestedTheme == ApplicationTheme.Dark) ? Color.FromArgb(byte.MaxValue, 32, 32, 32) : Color.FromArgb(byte.MaxValue, 250, 250, 250));
		}
		return new SolidColorBrush(c);
	}

	private static Brush SectionHeaderBrush()
	{
		Color c;
		if (ThemeHelper.IsBlack)
		{
			c = Color.FromArgb(byte.MaxValue, 26, 26, 26);
		}
		else
		{
			c = ((Application.Current.RequestedTheme == ApplicationTheme.Dark) ? Color.FromArgb(byte.MaxValue, 46, 46, 46) : Color.FromArgb(byte.MaxValue, 240, 240, 240));
		}
		return new SolidColorBrush(c);
	}

	private static Brush PreviewBrush()
	{
		LinearGradientBrush brush = new LinearGradientBrush
		{
			StartPoint = new Point(0f, 0f),
			EndPoint = new Point(1f, 1f)
		};
		bool dark = ThemeHelper.IsBlack || Application.Current.RequestedTheme == ApplicationTheme.Dark;
		brush.GradientStops.Add(new GradientStop
		{
			Color = (dark ? Color.FromArgb(byte.MaxValue, 16, 22, 28) : Color.FromArgb(byte.MaxValue, 226, 233, 240)),
			Offset = 0.0
		});
		brush.GradientStops.Add(new GradientStop
		{
			Color = (dark ? Color.FromArgb(byte.MaxValue, 26, 38, 48) : Color.FromArgb(byte.MaxValue, 208, 219, 230)),
			Offset = 1.0
		});
		return brush;
	}

	private static Button Button(string text, Action onClick)
	{
		Button button = new Button
		{
			Content = text,
			FontSize = 13.0,
			Padding = new Thickness(12.0, 6.0, 12.0, 6.0)
		};
		button.Click += (object _, RoutedEventArgs _) =>
		{
			try
			{
				onClick();
			}
			catch
			{
			}
		};
		return button;
	}

	private static Button SmallButton(string text, Action onClick)
	{
		Button button = new Button
		{
			Content = text,
			FontSize = 12.0,
			Padding = new Thickness(10.0, 4.0, 10.0, 4.0)
		};
		button.Click += (object _, RoutedEventArgs _) =>
		{
			try
			{
				onClick();
			}
			catch
			{
			}
		};
		return button;
	}
}
