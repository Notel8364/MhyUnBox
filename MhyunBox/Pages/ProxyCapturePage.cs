using System;
using System.CodeDom.Compiler;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using MhyunBox.Services;
using MhyunBox.Services.BjdProxy;
using MhyunBox.Settings;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using WinRT;
using WinRT.Interop;
using WinRT.MhyunBoxVtableClasses;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System;
using Windows.UI;

namespace MhyunBox.Pages;

[WinRTRuntimeClassName("Microsoft.UI.Xaml.IUIElementOverrides")]
public sealed partial class ProxyCapturePage : Page, IComponentConnector
{
	private sealed class SessionItem : INotifyPropertyChanged
	{
		private string _idLabel = "";

		private string _status = "";

		private string _summary = "";

		public long Id;

		public string IdLabel
		{
			get
			{
				return _idLabel;
			}
			set
			{
				if (_idLabel != value)
				{
					_idLabel = value;
					PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("IdLabel"));
				}
			}
		}

		public string Status
		{
			get
			{
				return _status;
			}
			set
			{
				if (_status != value)
				{
					_status = value;
					PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Status"));
				}
			}
		}

		public string Summary
		{
			get
			{
				return _summary;
			}
			set
			{
				if (_summary != value)
				{
					_summary = value;
					PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Summary"));
				}
			}
		}

		public event PropertyChangedEventHandler? PropertyChanged;
	}

	private sealed class StatusCardItem
	{
		public string Header { get; set; } = "";

		public List<StatusRowItem> Rows { get; } = new List<StatusRowItem>();
	}

	private sealed class RoleStartTag
	{
		public AccountStore.LocalAccount? Account;

		public int AccountIndex = -1;

		public string? RoleName;

		public string? TargetHost;

		public int TargetPort;
	}

	private Microsoft.UI.Dispatching.DispatcherQueue _queue;

	private readonly List<SessionItem> _items = new List<SessionItem>();

	private const int MaxTailChars = 20000;

	private string _fallbackHost = "";

	private int _fallbackPort;

	private readonly List<RadioButton> _presetRadios = new List<RadioButton>();

	private bool _portsClosing;

	private PointerEventHandler? _statusWheelHandler;

	private const double WheelStepPixels = 48.0;

	private bool _statusUiReady;

	private Microsoft.UI.Dispatching.DispatcherQueueTimer? _statusRefreshTimer;

	private static readonly string[] OneClickFlavor = new string[5] { "万事俱备，只欠开玩，冲鸭！", "代理已就位，接下来交给你的手速啦～", "一切准备妥当，去游戏里大杀四方吧！", "搞定收工，剩下的就是快乐！", "线路已通，快乐起航，玩得尽兴！" };

	private static readonly nint HWND_TOPMOST = new IntPtr(-1);

	private const uint SWP_NOSIZE = 1u;

	private const uint SWP_NOMOVE = 2u;

	private const uint SWP_SHOWWINDOW = 64u;

	private bool _suppressPclOption;

	private TextBox? _targetAddressBox;

	private bool _suppressTargetChanged;

	[GeneratedCode("Microsoft.UI.Xaml.Markup.Compiler", " 3.0.0.2509")]
	private Grid PortsOverlayHost;

	[GeneratedCode("Microsoft.UI.Xaml.Markup.Compiler", " 3.0.0.2509")]
	private StackPanel ProxyRoot;

	[GeneratedCode("Microsoft.UI.Xaml.Markup.Compiler", " 3.0.0.2509")]
	private TextBlock ActivationHint;

	[GeneratedCode("Microsoft.UI.Xaml.Markup.Compiler", " 3.0.0.2509")]
	private Button GoHomeButton;

	[GeneratedCode("Microsoft.UI.Xaml.Markup.Compiler", " 3.0.0.2509")]
	private TextBlock AutoStartHint;

	[GeneratedCode("Microsoft.UI.Xaml.Markup.Compiler", " 3.0.0.2509")]
	private Grid ProxyCardGrid;

	[GeneratedCode("Microsoft.UI.Xaml.Markup.Compiler", " 3.0.0.2509")]
	private Border ControlCard;

	[GeneratedCode("Microsoft.UI.Xaml.Markup.Compiler", " 3.0.0.2509")]
	private StackPanel StatusSection;

	[GeneratedCode("Microsoft.UI.Xaml.Markup.Compiler", " 3.0.0.2509")]
	private StackPanel PclSection;

	[GeneratedCode("Microsoft.UI.Xaml.Markup.Compiler", " 3.0.0.2509")]
	private StackPanel SessionSection;

	[GeneratedCode("Microsoft.UI.Xaml.Markup.Compiler", " 3.0.0.2509")]
	private StackPanel LogSection;

	[GeneratedCode("Microsoft.UI.Xaml.Markup.Compiler", " 3.0.0.2509")]
	private ListView SessionList;

	[GeneratedCode("Microsoft.UI.Xaml.Markup.Compiler", " 3.0.0.2509")]
	private TextBlock PclPathHint;

	[GeneratedCode("Microsoft.UI.Xaml.Markup.Compiler", " 3.0.0.2509")]
	private CheckBox PclAutoLaunchCheck;

	[GeneratedCode("Microsoft.UI.Xaml.Markup.Compiler", " 3.0.0.2509")]
	private CheckBox PclAutoStartCheck;

	private CheckBox PclInjectCptdCheck;

	[GeneratedCode("Microsoft.UI.Xaml.Markup.Compiler", " 3.0.0.2509")]
	private Button PclMoreLinkButton;

	[GeneratedCode("Microsoft.UI.Xaml.Markup.Compiler", " 3.0.0.2509")]
	private Button PclCopyCptdButton;

	private Button PclLaunchButton;

	[GeneratedCode("Microsoft.UI.Xaml.Markup.Compiler", " 3.0.0.2509")]
	private TextBox PclPathBox;

	[GeneratedCode("Microsoft.UI.Xaml.Markup.Compiler", " 3.0.0.2509")]
	private Button PclFindButton;

	private Button PclVersionsButton;

	[GeneratedCode("Microsoft.UI.Xaml.Markup.Compiler", " 3.0.0.2509")]
	private ScrollViewer StatusCardsScroller;

	[GeneratedCode("Microsoft.UI.Xaml.Markup.Compiler", " 3.0.0.2509")]
	private ItemsControl StatusCardsList;

	[GeneratedCode("Microsoft.UI.Xaml.Markup.Compiler", " 3.0.0.2509")]
	private TextBlock StatusEmptyHint;

	[GeneratedCode("Microsoft.UI.Xaml.Markup.Compiler", " 3.0.0.2509")]
	private ListView PresetListView;

	[GeneratedCode("Microsoft.UI.Xaml.Markup.Compiler", " 3.0.0.2509")]
	private Button ViewSolutionButton;

	[GeneratedCode("Microsoft.UI.Xaml.Markup.Compiler", " 3.0.0.2509")]
	private Button RestartButton;

	[GeneratedCode("Microsoft.UI.Xaml.Markup.Compiler", " 3.0.0.2509")]
	private Button StopAllButton;

	[GeneratedCode("Microsoft.UI.Xaml.Markup.Compiler", " 3.0.0.2509")]
	private TextBox ListenPortBox;

	[GeneratedCode("Microsoft.UI.Xaml.Markup.Compiler", " 3.0.0.2509")]
	private Button StartButton;

	[GeneratedCode("Microsoft.UI.Xaml.Markup.Compiler", " 3.0.0.2509")]
	private Button StopButton;

	[GeneratedCode("Microsoft.UI.Xaml.Markup.Compiler", " 3.0.0.2509")]
	private Button OneClickStartButton;

	private Border _bjdSection;

	private Button _bjdInjectButton;

	private Button _bjdReInjectButton;

	private TextBlock _bjdStatusText;

	private TextBlock _bjdHintText;

	private Button _bjdLogButton;

	private bool _bjdBusy;

	private Microsoft.UI.Dispatching.DispatcherQueueTimer? _bjdTimer;

	private string _bjdLastAction = "";

	public ProxyCapturePage()
	{
		InitializeComponent();
		RemoveDisconnectHintBanner();
		RemoveSessionAndLogSections();
		RemoveObsoleteButtons();
		RearrangeProxyButtons();
		RebuildPresetChips();
		BuildTrapButton();
		PclPathBox.TextChanged += PclPath_TextChanged;
		Unloaded += OnUnloaded;
		Loaded += OnLoaded;
		Loaded += (_, _) => RearrangeProxyButtons();
		BuildTargetAddressBox();
		BuildClientLauncherSection();
	}

	private void RemoveObsoleteButtons()
	{
		string[] obsolete = new string[5] { "CleanLogsButton", "ClearSessionsButton", "RestartButton", "OpenTutorialButton", "ViewSolutionButton" };
		string[] array = obsolete;
		foreach (string name in array)
		{
			try
			{
				if (XamlScope.Find(this, name) is FrameworkElement btn)
				{
					if (btn.Parent is StackPanel row && row.Children.Count == 1 && row.Parent is Panel host)
					{
						host.Children.Remove(row);
					}
					else
					{
						btn.Visibility = Visibility.Collapsed;
					}
				}
			}
			catch (Exception ex)
			{
				LogHelper.DebugError(ex, "[代理启动] 移除按钮失败：" + name);
			}
		}
	}

	private void RearrangeProxyButtons()
	{
		try
		{
			// 2026-12-13 定版：只把「打开抓取目录」放到「一键启动」后面同一行；
			// 「停止全部代理」单独放第二行（用户要求，避免一行过挤和右边框沉边）。
			if (!(XamlScope.Find(this, "OneClickStartButton") is FrameworkElement oneClick))
			{
				oneClick = XamlScope.Find(this, "StopButton") as FrameworkElement;
			}
			if (!(oneClick?.Parent is Panel firstRow))
			{
				return;
			}
			FrameworkElement stopAll = XamlScope.Find(this, "StopAllButton") as FrameworkElement;
			FrameworkElement captureDir = XamlScope.Find(this, "OpenCaptureDirButton") as FrameworkElement;
			if (stopAll == null || captureDir == null)
			{
				return;
			}
			int baseIndex = firstRow.Children.IndexOf(oneClick);
			if (baseIndex < 0)
			{
				baseIndex = firstRow.Children.Count;
			}
			// 打开抓取目录 → 一键启动后
			if ((object)captureDir.Parent != firstRow || firstRow.Children.IndexOf(captureDir) != baseIndex + 1)
			{
				MoveTo(firstRow, captureDir, baseIndex + 1);
			}
			// 停止全部代理 → 独立第二行
			Panel host = firstRow.Parent as Panel;
			if (host == null)
			{
				return;
			}
			int rowIndex = host.Children.IndexOf(firstRow);
			if ((object)stopAll.Parent != host)
			{
				if (stopAll.Parent is Panel oldParent)
				{
					oldParent.Children.Remove(stopAll);
				}
				StackPanel secondRow = new StackPanel
				{
					Orientation = Orientation.Horizontal,
					Spacing = 20.0,
					Margin = new Thickness(0.0, 6.0, 0.0, 0.0)
				};
				host.Children.Insert(Math.Min(rowIndex + 1, host.Children.Count), secondRow);
				secondRow.Children.Add(stopAll);
			}
		}
		catch (Exception ex)
		{
			LogHelper.DebugError(ex, "[代理启动] 按钮重排失败");
		}
		static void MoveTo(Panel host, FrameworkElement el, int index)
		{
			if (el.Parent is Panel oldParent)
			{
				oldParent.Children.Remove(el);
			}
			host.Children.Insert(Math.Min(index, host.Children.Count), el);
		}
	}

	private void CleanEmptyButtonRows(Panel? host)
	{
		if (host == null)
		{
			return;
		}
		foreach (StackPanel row in host.Children.OfType<StackPanel>().ToList())
		{
			if (string.IsNullOrEmpty(row.Name) && row.Children.Count == 0)
			{
				host.Children.Remove(row);
			}
		}
	}

	private void RemoveSessionAndLogSections()
	{
		try
		{
			ProxyCardGrid.Children.Remove(SessionSection);
			ProxyCardGrid.Children.Remove(LogSection);
			SessionSection.Visibility = Visibility.Collapsed;
			LogSection.Visibility = Visibility.Collapsed;
			LogHelper.Log("[代理启动] 会话/日志区块已移出代理页（改由日志页按调试模式显示）");
		}
		catch (Exception ex)
		{
			LogHelper.DebugError(ex, "[代理启动] 移除会话/日志区块失败");
		}
	}

	private void BuildTrapButton()
	{
		try
		{
			Button button = new Button
			{
				Name = "GenshinTrapButton",
				Content = "千！万！不！要！点！",
				HorizontalAlignment = HorizontalAlignment.Stretch,
				HorizontalContentAlignment = HorizontalAlignment.Center,
				Background = new SolidColorBrush(Color.FromArgb(byte.MaxValue, byte.MaxValue, 45, 45)),
				Foreground = new SolidColorBrush(Colors.White),
				FontWeight = FontWeights.Bold,
				FontSize = 16.0,
				Padding = new Thickness(0.0, 12.0, 0.0, 12.0),
				Margin = new Thickness(0.0, 8.0, 0.0, 0.0),
				CornerRadius = new CornerRadius(8.0)
			};
			button.Click += GenshinTrap_Click;
			ProxyRoot.Children.Add(button);
		}
		catch (Exception ex)
		{
			LogHelper.DebugError(ex, "[代理启动] 恶搞按钮构建失败");
		}
	}

	private void GenshinTrap_Click(object sender, RoutedEventArgs e)
	{
		try
		{
			Process.Start(new ProcessStartInfo("https://ys.mihoyo.com/")
			{
				UseShellExecute = true
			});
		}
		catch (Exception ex)
		{
			LogHelper.LogError(ex, "打开原神官网失败");
			MainWindow.Instance?.ShowToast("打开官网失败：" + ex.Message);
		}
	}

	private void BuildTargetAddressBox()
	{
		try
		{
			StackPanel stackPanel = ControlCard?.Child as StackPanel;
			if (!(stackPanel == null))
			{
				StackPanel stackPanel2 = new StackPanel
				{
					Orientation = Orientation.Horizontal,
					Spacing = 8.0
				};
				stackPanel2.Children.Add(new TextBlock
				{
					Text = "目标地址",
					VerticalAlignment = VerticalAlignment.Center,
					Opacity = 0.8
				});
				_suppressTargetChanged = true;
				_targetAddressBox = new TextBox
				{
					Width = 320.0,
					VerticalAlignment = VerticalAlignment.Center,
					PlaceholderText = "目标服务器地址（格式 host:port，留空使用所选预设默认）",
					Text = (SettingsManager.Instance.ProxyTargetOverride ?? "")
				};
				_suppressTargetChanged = false;
				_targetAddressBox.TextChanged += TargetAddressBox_TextChanged;
				stackPanel2.Children.Add(_targetAddressBox);
				stackPanel.Children.Add(stackPanel2);
				try
				{
					stackPanel.Children.Add(SettingsPage.CreateProxyModeSelector());
				}
				catch (Exception ex)
				{
					LogHelper.DebugError(ex, "[代理启动] 代理模式切换构建失败");
				}
				UpdateTargetPlaceholder();
				LogHelper.Log("[代理启动] 已添加目标服务器地址输入框");
			}
		}
		catch (Exception ex2)
		{
			LogHelper.DebugError(ex2, "[代理启动] 添加目标地址输入框失败");
		}
	}

	private void TargetAddressBox_TextChanged(object sender, TextChangedEventArgs e)
	{
		if (_suppressTargetChanged)
		{
			return;
		}
		try
		{
			string text = _targetAddressBox?.Text?.Trim() ?? "";
			AppSettings instance = SettingsManager.Instance;
			if (!string.Equals(instance.ProxyTargetOverride ?? "", text, StringComparison.Ordinal))
			{
				instance.ProxyTargetOverride = text;
				SettingsManager.Save(instance);
			}
		}
		catch (Exception ex)
		{
			LogHelper.DebugError(ex, "[代理启动] 保存目标地址失败");
		}
	}

	private void BuildClientLauncherSection()
	{
		try
		{
			if (XamlScope.Find(this, "ProxyCardGrid") is Panel cardGrid && cardGrid.Children.Contains(PclSection) && ProxyRoot != null && !ProxyRoot.Children.Contains(PclSection))
			{
				cardGrid.Children.Remove(PclSection);
				int gi = ProxyRoot.Children.IndexOf(cardGrid);
				ProxyRoot.Children.Insert((gi >= 0) ? (gi + 1) : ProxyRoot.Children.Count, PclSection);
				LogHelper.Log("[代理启动] PCL 启动器块已从端口卡网格分出，独立置于其下方");
			}
			if (!(XamlScope.Find(this, "StatusSection") is StackPanel status))
			{
				return;
			}
			for (int i = status.Children.Count - 1; i >= 0; i--)
			{
				if (status.Children[i] is TextBlock { Text: var text })
				{
					if (text == null)
					{
						text = "";
					}
					if (text.StartsWith("角色端口栏", StringComparison.Ordinal))
					{
						status.Children.RemoveAt(i);
					}
				}
			}
		}
		catch (Exception ex)
		{
			LogHelper.DebugError(ex, "[代理启动] PCL 区块整理失败");
		}
	}

	private void UpdateBjdSectionVisibility()
	{
		try
		{
			if (!(_bjdSection == null))
			{
				_bjdSection.Visibility = Visibility.Visible;
				if (_bjdHintText != null)
				{
					bool selectedIsBjd = BjdGate.IsBjd(SelectedPreset());
					_bjdHintText.Text = "把 A 已登录的会话共享给 B，不用第二个账号。⚠ 必须先用 A 进入布吉岛服务器（看到游戏世界）再点注入：若 A 还没进服，payload 会挂起游戏主线程等待 B，画面会卡死，且按 DEL 也解不开。" + (selectedIsBjd ? "" : "\n（本区块常驻：注入目标固定为「布吉岛·新玩法上线」，与上面选中的服务器预设无关。）");
				}
				SyncBjdStatus();
			}
		}
		catch (Exception ex)
		{
			LogHelper.DebugError(ex, "[布吉岛代理] 更新区块可见性失败");
		}
	}

	private void OnBjdStateChanged()
	{
		_queue?.TryEnqueue(SyncBjdStatus);
	}

	private void SyncBjdStatus()
	{
		try
		{
			if (_bjdStatusText == null)
			{
				return;
			}
			BjdProxyService.AdoptExistingSession();
			BjdProxyService.Refresh();
			string actionLine = (string.IsNullOrWhiteSpace(_bjdLastAction) ? "" : (Environment.NewLine + "上次操作：" + _bjdLastAction));
			if (BjdProxyService.IsActive)
			{
				string pid = ((BjdProxyService.ActivePid > 0) ? ("（A 客户端 pid " + BjdProxyService.ActivePid + "）") : "");
				if (BjdProxyService.IsGameFrozen)
				{
					_bjdStatusText.Text = "状态：⚠ 已注入，但游戏主线程被挂起（画面卡住）· 让 B 连 127.0.0.1:" + BjdProxyService.ActivePort + " 即可恢复；按 DEL 无效" + pid;
				}
				else
				{
					_bjdStatusText.Text = "状态：运行中（未阻塞游戏）· 端口 127.0.0.1:" + BjdProxyService.ActivePort + pid;
				}
				if (BjdProxyService.BConnected)
				{
					TextBlock bjdStatusText = _bjdStatusText;
					bjdStatusText.Text = bjdStatusText.Text + Environment.NewLine + "B：已接入";
				}
				else
				{
					TextBlock bjdStatusText2 = _bjdStatusText;
					bjdStatusText2.Text = bjdStatusText2.Text + Environment.NewLine + "B：TCP 已连接，但尚未到达 PLAY —— 当前仍是握手未完成状态；不要重复注入。检查第二个客户端是否卡在“正在连接至服务器”，若出现 ServerboundHelloPacket / 12 bytes extra 异常，请重启两个客户端后重试";
				}
				int aConn = BjdProxyService.AConnectionCount;
				if (BjdProxyService.CapturedLiveSession && aConn > 0)
				{
					TextBlock bjdStatusText3 = _bjdStatusText;
					bjdStatusText3.Text = bjdStatusText3.Text + Environment.NewLine + "⚠ 检测到 A 已重新建连 " + aConn + " 次：payload 会在新连接上重挂 Relay，实测可能触发 Forge 重复注册（Duplicate handler name: forge:vanilla_filter）、进服失败或服务端反作弊验证超时。建议重启客户端后按流程重来。";
				}
				_bjdStatusText.Text += actionLine;
				if (_bjdInjectButton != null)
				{
					_bjdInjectButton.Content = "复制 B 连接地址（已在运行）";
				}
				if (_bjdReInjectButton != null)
				{
					_bjdReInjectButton.IsEnabled = false;
				}
			}
			else
			{
				string last = (string.IsNullOrWhiteSpace(BjdProxyService.LastMessage) ? "" : ("。" + BjdProxyService.LastMessage));
				_bjdStatusText.Text = "状态：未运行" + last + actionLine;
				if (_bjdInjectButton != null)
				{
					_bjdInjectButton.Content = "注入布吉岛代理";
				}
				if (_bjdReInjectButton != null)
				{
					_bjdReInjectButton.IsEnabled = false;
				}
			}
			if (_bjdLogButton != null)
			{
				_bjdLogButton.IsEnabled = BjdPayloadLog.CurrentPath != null;
			}
		}
		catch (Exception ex)
		{
			LogHelper.DebugError(ex, "[布吉岛代理] 刷新状态失败");
		}
	}

	private void UpdateTargetPlaceholder()
	{
		try
		{
			if (_targetAddressBox != null)
			{
				_targetAddressBox.PlaceholderText = ((string.IsNullOrWhiteSpace(_fallbackHost) || _fallbackPort <= 0) ? "目标服务器地址（格式 host:port，留空使用所选预设默认）" : (_fallbackHost + ":" + _fallbackPort + "（留空使用此预设默认）"));
			}
		}
		catch
		{
		}
	}

	private void RemoveDisconnectHintBanner()
	{
		try
		{
			int num = 0;
			for (int num2 = ProxyRoot.Children.Count - 1; num2 >= 0; num2--)
			{
				if (ProxyRoot.Children[num2] is Border { Child: TextBlock { Text: not null } child } && child.Text.StartsWith("提示：如遇代理断连", StringComparison.Ordinal))
				{
					ProxyRoot.Children.RemoveAt(num2);
					num++;
				}
			}
			LogHelper.Debug("[代理启动] 断连提示横幅已移除 " + num + " 个");
		}
		catch (Exception ex)
		{
			LogHelper.DebugError(ex, "[代理启动] 断连提示横幅清理失败");
		}
	}

	private void RebuildPresetChips()
	{
		try
		{
			_presetRadios.Clear();
			PresetListView.Items.Clear();
			PresetListView.Visibility = Visibility.Collapsed;
			StackPanel stackPanel = new StackPanel
			{
				Orientation = Orientation.Horizontal,
				Spacing = 12.0
			};
			foreach (ServerPreset item in ServerPresets.All)
			{
				RadioButton radioButton = new RadioButton
				{
					Content = item.Name,
					Tag = item.Name,
					GroupName = "preset",
					MinWidth = 196.0,
					MinHeight = 52.0,
					Padding = new Thickness(16.0, 10.0, 16.0, 10.0),
					Margin = new Thickness(0.0, 0.0, 12.0, 6.0),
					VerticalContentAlignment = VerticalAlignment.Center,
					HorizontalContentAlignment = HorizontalAlignment.Stretch
				};
				radioButton.Checked += Preset_Checked;
				_presetRadios.Add(radioButton);
				stackPanel.Children.Add(radioButton);
			}
			if (ControlCard.Child is Panel panel)
			{
				ScrollViewer presetScroller = new ScrollViewer
				{
					Content = stackPanel,
					HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
					HorizontalScrollMode = ScrollMode.Enabled,
					VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
					VerticalScrollMode = ScrollMode.Disabled,
					HorizontalAlignment = HorizontalAlignment.Stretch,
					Padding = new Thickness(0.0, 0.0, 0.0, 4.0)
				};
				int num = panel.Children.IndexOf(PresetListView);
				panel.Children.Insert((num < 0) ? panel.Children.Count : num, presetScroller);
				LogHelper.Debug("[代理启动] 预设胶囊已插入控制卡（横向滑栏, 位置=" + num + ", 预设数=" + _presetRadios.Count + "）");
			}
			else
			{
				ControlCard.Child = stackPanel;
				LogHelper.Debug("[代理启动] 预设胶囊替换控制卡内容（原内容=" + (ControlCard.Child?.GetType().Name ?? "null") + "）");
			}
		}
		catch (Exception ex)
		{
			LogHelper.DebugError(ex, "[代理启动] 服务器预设构建失败");
		}
	}

	private void Page_SizeChanged(object sender, SizeChangedEventArgs e)
	{
		RelayoutProxy(e.NewSize.Width);
	}

	private void RelayoutProxy(double width)
	{
		bool flag = width >= 1200.0;
		ProxyRoot.HorizontalAlignment = (flag ? HorizontalAlignment.Center : HorizontalAlignment.Left);
		ProxyRoot.MaxWidth = (flag ? 1180 : 900);
		ProxyCardGrid.RowDefinitions.Clear();
		ProxyCardGrid.ColumnDefinitions.Clear();
		if (flag)
		{
			ProxyCardGrid.ColumnDefinitions.Add(new ColumnDefinition());
			ProxyCardGrid.ColumnDefinitions.Add(new ColumnDefinition());
			ProxyCardGrid.RowDefinitions.Add(new RowDefinition());
			ProxyCardGrid.RowDefinitions.Add(new RowDefinition());
			SetCell(ControlCard, 0, 0, 2);
			SetCell(StatusSection, 1, 0, 2);
		}
		else
		{
			ProxyCardGrid.ColumnDefinitions.Add(new ColumnDefinition());
			ProxyCardGrid.RowDefinitions.Add(new RowDefinition());
			ProxyCardGrid.RowDefinitions.Add(new RowDefinition());
			SetCell(ControlCard, 0, 0, 1);
			SetCell(StatusSection, 1, 0, 1);
		}
	}

	private static void SetCell(FrameworkElement element, int row, int column, int span)
	{
		Grid.SetRow(element, row);
		Grid.SetColumn(element, column);
		Grid.SetColumnSpan(element, span);
	}

	private void OnLoaded(object sender, RoutedEventArgs e)
	{
		try
		{
			KeyDown += PageRoot_KeyDown;
			_queue = DispatcherQueue;
			StartBjdStatusTimer();
			RestorePresetSelection();
			ApplySelectedPreset();
			if (SettingsManager.Instance.ProxyListenPort > 0)
			{
				ListenPortBox.Text = SettingsManager.Instance.ProxyListenPort.ToString();
			}
			ProxyCaptureService.StateChanged += OnStateChanged;
			ProxyCaptureService.SessionOpened += OnSessionOpened;
			ProxyCaptureService.SessionClosed += OnSessionClosed;
			ElsewhereLoginNotice.Changed += OnElsewhereChanged;
			ActivationService.StateChanged += OnActivationChanged;
			ProxyCaptureService.AllowLanBindings = SettingsManager.Instance.AllowLanListen;
			RefreshSessionList();
			SyncUiState();
			InitPclUi();
			_statusUiReady = true;
			StartStatusRefreshTimer();
			if (_statusWheelHandler == null)
			{
				_statusWheelHandler = (object s, PointerRoutedEventArgs e2) =>
				{
					if (!(((e2.OriginalSource is DependencyObject source) ? FindScrollableScroller(source, StatusCardsScroller) : null) != null))
					{
						int mouseWheelDelta = e2.GetCurrentPoint(StatusCardsScroller).Properties.MouseWheelDelta;
						if (mouseWheelDelta != 0)
						{
							double num = 48.0 * (0.0 - (double)mouseWheelDelta / 120.0);
							double num2 = StatusCardsScroller.HorizontalOffset + num;
							double scrollableWidth = StatusCardsScroller.ScrollableWidth;
							if (num2 < 0.0)
							{
								num2 = 0.0;
							}
							else if (scrollableWidth > 0.0 && num2 > scrollableWidth)
							{
								num2 = scrollableWidth;
							}
							StatusCardsScroller.ChangeView(num2, null, null, disableAnimation: true);
							e2.Handled = true;
						}
					}
				};
			}
			StatusCardsScroller.AddHandler(UIElement.PointerWheelChangedEvent, _statusWheelHandler, handledEventsToo: true);
			RelayoutProxy(ActualWidth);
		}
		catch (Exception ex)
		{
			LogHelper.LogError(ex, "代理抓包页加载失败");
		}
	}

	private void OnUnloaded(object sender, RoutedEventArgs e)
	{
		ProxyCaptureService.StateChanged -= OnStateChanged;
		ProxyCaptureService.SessionOpened -= OnSessionOpened;
		ProxyCaptureService.SessionClosed -= OnSessionClosed;
		ElsewhereLoginNotice.Changed -= OnElsewhereChanged;
		ActivationService.StateChanged -= OnActivationChanged;
		BjdProxyService.StateChanged -= OnBjdStateChanged;
		KeyDown -= PageRoot_KeyDown;
		if (_statusWheelHandler != null)
		{
			StatusCardsScroller.RemoveHandler(UIElement.PointerWheelChangedEvent, _statusWheelHandler);
			_statusWheelHandler = null;
		}
		if (_statusRefreshTimer != null)
		{
			_statusRefreshTimer.Stop();
			_statusRefreshTimer = null;
		}
		if (_bjdTimer != null)
		{
			_bjdTimer.Stop();
			_bjdTimer = null;
		}
	}

	private void StartBjdStatusTimer()
	{
		try
		{
			if (_bjdTimer != null)
			{
				_bjdTimer.Stop();
			}
			if (_queue == null)
			{
				return;
			}
			_bjdTimer = _queue.CreateTimer();
			_bjdTimer.Interval = TimeSpan.FromSeconds(2.0);
			_bjdTimer.Tick += delegate
			{
				if (!_bjdBusy && !(_bjdSection == null) && _bjdSection.Visibility == Visibility.Visible)
				{
					SyncBjdStatus();
				}
			};
			_bjdTimer.Start();
		}
		catch (Exception ex)
		{
			LogHelper.DebugError(ex, "[布吉岛代理] 启动状态定时器失败");
		}
	}

	private void OnActivationChanged()
	{
		_queue.TryEnqueue(UpdateActivationGate);
	}

	private void UpdateActivationGate()
	{
		bool isActivated = ActivationService.IsActivated;
		StartButton.IsEnabled = isActivated;
		if (ActivationHint != null)
		{
			ActivationHint.Text = "";
			ActivationHint.Visibility = Visibility.Collapsed;
		}
		if (GoHomeButton != null)
		{
			GoHomeButton.Visibility = (isActivated ? Visibility.Collapsed : Visibility.Visible);
		}
	}

	private void GoHome_Click(object sender, RoutedEventArgs e)
	{
		MainWindow.Instance?.NavigateTo("HomePage");
	}

	private void OnStateChanged(bool running)
	{
		_queue.TryEnqueue(SyncUiState);
	}

	private void OnElsewhereChanged()
	{
		_queue?.TryEnqueue(SyncUiState);
	}

	private void SyncUiState()
	{
		bool isRunning = ProxyCaptureService.IsRunning;
		string text = SelectedPreset()?.Name ?? "";
		List<string> runningPresets = RunningPresetNamesInOrder();
		StopButton.IsEnabled = isRunning && runningPresets.Contains(text);
		StopAllButton.IsEnabled = isRunning;
		StartButton.Content = ((isRunning && !ShouldAllowStartAnother()) ? "查看端口" : "启动代理");
		UpdatePresetRunningLabels();
		UpdateActivationGate();
		UpdateStatus();
		RefreshStatusCards();
	}

	private void UpdatePresetRunningLabels()
	{
		foreach (RadioButton presetRadio in _presetRadios)
		{
			SetPresetRunningLabel(presetRadio);
		}
	}

	private static void SetPresetRunningLabel(RadioButton button)
	{
		string text = (button.Tag as string) ?? "";
		bool flag = !string.IsNullOrWhiteSpace(text) && ProxyCaptureService.IsRunning && RunningPresetNamesInOrder().Contains(text);
		button.Content = text + (flag ? "（运行中）" : "");
	}

	private bool ShouldAllowStartAnother()
	{
		if (!ProxyCaptureService.IsRunning)
		{
			return false;
		}
		string text = SelectedPreset()?.Name ?? "";
		if (!string.IsNullOrWhiteSpace(text))
		{
			return !RunningPresetNamesInOrder().Contains(text);
		}
		return false;
	}

	private void OnProxyStarted()
	{
		string text = SelectedPreset()?.Name ?? "";
		AppendTail($"[{DateTime.Now:HH:mm:ss.fff}] 已开启「{text}」服务器的代理（端口自动向上递增）\n");
		SyncUiState();
	}

	private void OnSessionOpened(ProxyCaptureService.SessionInfo info)
	{
		_queue.TryEnqueue(() =>
		{
			_items.Add(new SessionItem
			{
				IdLabel = $"S{info.Id:000}",
				Status = info.Status,
				Summary = $"{info.Client} -> {info.Target}  起于 {info.Started:HH:mm:ss}",
				Id = info.Id
			});
			SessionList.ItemsSource = _items.ToArray();
			AppendTail($"[{DateTime.Now:HH:mm:ss.fff}] 会话 S{info.Id:000} 开启 {info.Client} -> {info.Target} 日志: {ProxyCaptureService.SessionLogLabel(info.LogPath)}\n");
		});
	}

	private void OnSessionClosed(ProxyCaptureService.SessionInfo info)
	{
		_queue.TryEnqueue(() =>
		{
			SessionItem sessionItem = _items.FirstOrDefault((SessionItem i) => i.Id == info.Id);
			if (sessionItem != null)
			{
				sessionItem.Status = info.Status;
				sessionItem.Summary = $"{info.Client} -> {info.Target}  ↑{info.UpBytes}B ↓{info.DownBytes}B  {info.Started:HH:mm:ss}~{info.Ended:HH:mm:ss} 日志: {ProxyCaptureService.SessionLogLabel(info.LogPath)}";
			}
			SessionList.ItemsSource = _items.ToArray();
			AppendTail($"[{DateTime.Now:HH:mm:ss.fff}] 会话 S{info.Id:000} 关闭  ↑{info.UpBytes}B ↓{info.DownBytes}B\n");
		});
	}

	private void RefreshSessionList()
	{
		_items.Clear();
		foreach (ProxyCaptureService.SessionInfo item in ProxyCaptureService.SessionsSnapshot())
		{
			_items.Add(new SessionItem
			{
				IdLabel = $"S{item.Id:000}",
				Status = item.Status,
				Summary = $"{item.Client} -> {item.Target}  ↑{item.UpBytes}B ↓{item.DownBytes}B  {item.Started:HH:mm:ss} 日志: {ProxyCaptureService.SessionLogLabel(item.LogPath)}",
				Id = item.Id
			});
		}
		SessionList.ItemsSource = _items.ToArray();
	}

	private void UpdateStatus()
	{
		if (ProxyCaptureService.IsRunning)
		{
			if (!string.IsNullOrEmpty(_fallbackHost))
			{
				_ = $"{_fallbackHost}:{_fallbackPort}（回环地址时回退）";
			}
			string text = string.Join(", ", ProxyCaptureService.ActivePorts.Select((int p) => $"127.0.0.1:{p}"));
			if (ProxyCaptureService.AllowLanBindings)
			{
				List<string> lanIps = GetLanIps();
				if (lanIps.Count > 0)
				{
					text = text + "   局域网: " + string.Join(" 或 ", lanIps.Select((string ip) => string.Join(", ", ProxyCaptureService.ActivePorts.Select((int p) => $"{ip}:{p}"))));
				}
			}
			if (RunningPresetNamesInOrder().Count != 0)
			{
				_ = " | 服务器: " + string.Join("、", RunningPresetNamesInOrder());
			}
		}
		AutoStartHint.Text = "";
		AutoStartHint.Visibility = Visibility.Collapsed;
	}

	private static List<string> GetLanIps()
	{
		List<string> list = new List<string>();
		try
		{
			IPAddress[] hostAddresses = Dns.GetHostAddresses(Dns.GetHostName());
			IPAddress[] array = hostAddresses;
			IPAddress[] array2 = array;
			foreach (IPAddress iPAddress in array2)
			{
				if (iPAddress.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(iPAddress))
				{
					list.Add(iPAddress.ToString());
				}
			}
		}
		catch
		{
		}
		return list;
	}

	private void AppendTail(string text)
	{
		LogHelper.Log("[代理页] " + (text ?? "").TrimEnd());
	}

	private ServerPreset? SelectedPreset()
	{
		string text = _presetRadios.FirstOrDefault((RadioButton r) => r.IsChecked == true)?.Tag as string;
		if (!string.IsNullOrWhiteSpace(text))
		{
			return ServerPresets.Find(text);
		}
		return null;
	}

	private void ApplySelectedPreset()
	{
		ServerPreset serverPreset = SelectedPreset();
		if (serverPreset == null || serverPreset.IsPending)
		{
			_fallbackHost = "";
			_fallbackPort = 0;
		}
		else
		{
			_fallbackHost = serverPreset.Host;
			_fallbackPort = serverPreset.Port;
		}
		UpdateTargetPlaceholder();
		UpdateBjdSectionVisibility();
	}

	private void RestorePresetSelection()
	{
		string saved = SettingsManager.Instance.ProxyPresetName?.Trim() ?? "";
		RadioButton radioButton = _presetRadios.FirstOrDefault((RadioButton r) => string.Equals(r.Tag as string, saved, StringComparison.Ordinal));
		if ((object)radioButton == null)
		{
			radioButton = _presetRadios.FirstOrDefault();
		}
		if (!(radioButton == null))
		{
			radioButton.IsChecked = true;
		}
	}

	private void Preset_Checked(object sender, RoutedEventArgs e)
	{
		ApplySelectedPreset();
		if (sender is RadioButton { Tag: string tag } && !string.IsNullOrWhiteSpace(tag))
		{
			AppSettings instance = SettingsManager.Instance;
			instance.ProxyPresetName = tag;
			SettingsManager.Save(instance);
		}
		SyncUiState();
	}

	private async void StartButton_Click(object sender, RoutedEventArgs e)
	{
		// 2026-12-13：卡顿定位计时
		System.Diagnostics.Stopwatch swAll = System.Diagnostics.Stopwatch.StartNew();
		bool flag = ShouldAllowStartAnother();
		if (!ProxyCaptureService.IsRunning | flag)
		{
			await OpenProxyStartAsync();
			LogHelper.Log("[卡顿定位] 点启动代理→弹窗流程总耗时 " + swAll.ElapsedMilliseconds + "ms");
		}
		else
		{
			ShowPortsDialog();
		}
	}

	private async void RestartButton_Click(object sender, RoutedEventArgs e)
	{
		ServerPreset serverPreset = SelectedPreset();
		if (serverPreset == null)
		{
			return;
		}
		if (!ActivationService.IsActivated)
		{
			AppendTail("状态: 未激活，代理重启不可用\n");
			return;
		}
		bool flag = ProxyCaptureService.IsRunning && RunningPresetNamesInOrder().Contains(serverPreset.Name);
		if (flag)
		{
			AppendTail($"[{DateTime.Now:HH:mm:ss.fff}] 重启「{serverPreset.Name}」：当前代理保持运行，确认启动新批次后再切换（取消则维持原状）\n");
		}
		await OpenProxyStartAsync(flag);
	}

	private async Task OpenProxyStartAsync(bool stopOnStart = false)
	{
		if (!ActivationService.IsActivated)
		{
			AppendTail("状态: 未激活，代理启动不可用\n");
			return;
		}
		if (AccountStore.All.Count == 0)
		{
			if (await new ContentDialog
			{
				Title = "请先登录账号",
				Content = "启动代理需要先绑定网易账号（用于角色认证）。\n是否前往「账号绑定」页登录？",
				PrimaryButtonText = "前往登录",
				CloseButtonText = "取消",
				DefaultButton = ContentDialogButton.Primary,
				RequestedTheme = (MainWindow.Instance?.AppElementTheme ?? ElementTheme.Default),
				XamlRoot = XamlRoot
			}.ShowAsync() == ContentDialogResult.Primary)
			{
				MainWindow.Instance?.NavigateTo("LoginPage");
			}
			return;
		}
		if (!int.TryParse(ListenPortBox.Text.Trim(), out var result) || result < 1 || result > 65535)
		{
			AppendTail("状态: 监听端口无效\n");
			return;
		}
		if (!ProxyCaptureService.HasEarliestRecord())
		{
			SettingsManager.Instance.ProxyListenPort = result;
			SettingsManager.Save(SettingsManager.Instance);
		}
		ApplySelectedPreset();
		System.Diagnostics.Stopwatch swDlg = System.Diagnostics.Stopwatch.StartNew();
		ProxyStartDialog dialog = new ProxyStartDialog(presetName: SelectedPreset()?.Name, basePort: result, targetHost: _fallbackHost, targetPort: _fallbackPort, stopOnStart: stopOnStart)
		{
			XamlRoot = XamlRoot
		};
		LogHelper.Log("[卡顿定位] ProxyStartDialog 构造耗时 " + swDlg.ElapsedMilliseconds + "ms");
		bool started = false;
		dialog.ProxyStarted += () =>
		{
			started = true;
		};
		dialog.ProxyStarted += OnProxyStarted;
		await DialogGate.ShowAsync(dialog);
		UpdateStatus();
		if (started && dialog.AutoLaunchPcl)
		{
			await HandleAutoPclAsync();
		}
	}

	private async void StopButton_Click(object sender, RoutedEventArgs e)
	{
		ServerPreset preset = SelectedPreset();
		if (preset == null || string.IsNullOrWhiteSpace(preset.Host))
		{
			AppendTail($"[{DateTime.Now:HH:mm:ss.fff}] 未选择服务器预设，无法停止\n");
			return;
		}
		List<int> targetPorts = (from b in ProxyCaptureService.ActiveBindingsSnapshot()
			where string.Equals(b.TargetHost, preset.Host, StringComparison.OrdinalIgnoreCase)
			select b.ListenPort).ToList();
		int stopped = await Task.Run(() => ProxyCaptureService.StopTargetProxies(preset.Host));
		int cards = NexusEndpointService.DisableBotCardsForPorts(targetPorts);
		AppendTail($"[{DateTime.Now:HH:mm:ss.fff}] 已停止「{preset.Name}」全部代理（{stopped} 个监听" + ((cards > 0) ? $"，含 {cards} 个机器人代理（其卡片已停用，重新启动请到会话多开页）" : "") + "）\n");
		SyncUiState();
	}

	private void StopAllButton_Click(object sender, RoutedEventArgs e)
	{
		List<int> allPorts = (from b in ProxyCaptureService.ActiveBindingsSnapshot()
			select b.ListenPort).ToList();
		int stopped = ProxyCaptureService.StopAllProxies();
		int cards = NexusEndpointService.DisableBotCardsForPorts(allPorts);
		int clearedCards = NexusEndpointService.ClearAllBotProxyCards();
		AppendTail($"[{DateTime.Now:HH:mm:ss.fff}] 已停止全部代理（{stopped} 个监听" + ((cards > 0) ? $"，含 {cards} 个机器人代理（其卡片已停用，重新启动请到会话多开页）" : "") + ((clearedCards > 0) ? $"，已清理游戏内代理卡片 {clearedCards} 条" : "") + "）\n");
		SyncUiState();
	}

	private void StartStatusRefreshTimer()
	{
		if (_statusRefreshTimer != null)
		{
			_statusRefreshTimer.Stop();
		}
		_statusRefreshTimer = _queue.CreateTimer();
		_statusRefreshTimer.Interval = TimeSpan.FromMilliseconds(600.0);
		_statusRefreshTimer.Tick += delegate
		{
			if (_statusUiReady)
			{
				RefreshStatusCards();
				if (StatusCardsList.ItemsSource != null)
				{
					_statusRefreshTimer?.Stop();
				}
			}
		};
		_statusRefreshTimer.Start();
	}

	private void RefreshStatusCards()
	{
		if (!_statusUiReady)
		{
			return;
		}
		try
		{
			PopulateStatusCards();
		}
		catch (Exception ex)
		{
			LogHelper.LogError(ex, "刷新角色端口栏失败");
		}
	}

	private void PopulateStatusCards()
	{
		List<ProxyCaptureService.ActiveBindingInfo> activeBindings = ProxyCaptureService.ActiveBindingsSnapshot().ToList();
		List<FrameworkElement> list = new List<FrameworkElement>();
		List<AccountStore.LocalAccount> accounts = AccountStore.All.ToList();
		List<string> presetNames = ServerPresets.All.Select((ServerPreset p) => p.Name).ToList();
		foreach (AccountStore.LocalAccount account in accounts)
		{
			int accountIndex = accounts.IndexOf(account);
			StackPanel card = new StackPanel
			{
				Spacing = 6.0
			};
			card.Children.Add(new TextBlock
			{
				Text = "■ " + AccountLabel(accountIndex) + "（" + account.Channel + "）" + ((ElsewhereLoginNotice.Get(account.Channel, account.Account) != null) ? "（⚠ 别处登录）" : ""),
				FontSize = 13.5,
				FontWeight = FontWeights.Bold,
				Opacity = 0.95
			});
			bool anyRole = false;
			List<string> serverKeys = new List<string>();
			ServerPreset activePreset = SelectedPreset();
			if (account.ServerRoles != null)
			{
				if (activePreset != null)
				{
					if (account.ServerRoles.TryGetValue(activePreset.Name, out var pre) && pre != null && pre.Count > 0)
					{
						serverKeys.Add(activePreset.Name);
					}
				}
				else
				{
					foreach (string presetName in presetNames)
					{
						if (account.ServerRoles.TryGetValue(presetName, out var pre2) && pre2 != null && pre2.Count > 0)
						{
							serverKeys.Add(presetName);
						}
					}
				}
			}
			foreach (string serverKey in serverKeys)
			{
				List<string> roles = ((account.ServerRoles != null && account.ServerRoles.TryGetValue(serverKey, out var value) && value != null) ? value.Where((string r) => !string.IsNullOrWhiteSpace(r)).Distinct().OrderBy((string r) => r, StringComparer.Ordinal)
					.ToList() : new List<string>());
				if (roles.Count == 0)
				{
					continue;
				}
				ServerPreset serverPreset = ServerPresets.Find(serverKey);
				card.Children.Add(new TextBlock
				{
					Text = "◆ " + serverKey + ((serverPreset == null) ? "" : $"（{serverPreset.Host}:{serverPreset.Port}）"),
					FontSize = 13.0,
					FontWeight = FontWeights.SemiBold,
					Opacity = 0.9,
					Margin = new Thickness(14.0, 4.0, 0.0, 0.0)
				});
				foreach (string role in roles)
				{
					string targetHost;
					int targetPort;
					if (serverPreset != null)
					{
						targetHost = serverPreset.Host;
						targetPort = serverPreset.Port;
					}
					else
					{
						ServerPreset current = SelectedPreset();
						targetHost = current?.Host ?? _fallbackHost;
						targetPort = ((current != null && current.Port > 0) ? current.Port : _fallbackPort);
					}
					ProxyCaptureService.ActiveBindingInfo activeBinding = activeBindings.FirstOrDefault((ProxyCaptureService.ActiveBindingInfo b) =>
					{
						if (b.AuthAccountIndex != accountIndex || !string.Equals(b.LoginName, role, StringComparison.Ordinal))
						{
							return false;
						}
						return string.Equals(b.TargetHost ?? "", targetHost ?? "", StringComparison.OrdinalIgnoreCase) && b.TargetPort == targetPort;
					});
					Grid grid = new Grid
					{
						ColumnSpacing = 8.0,
						Margin = new Thickness(14.0, 0.0, 0.0, 0.0)
					};
					grid.ColumnDefinitions.Add(new ColumnDefinition
					{
						Width = new GridLength(1.0, GridUnitType.Star)
					});
					grid.ColumnDefinitions.Add(new ColumnDefinition
					{
						Width = GridLength.Auto
					});
					grid.ColumnDefinitions.Add(new ColumnDefinition
					{
						Width = GridLength.Auto
					});
					grid.ColumnDefinitions.Add(new ColumnDefinition
					{
						Width = GridLength.Auto
					});
					TextBlock roleText = new TextBlock
					{
						Text = role,
						VerticalAlignment = VerticalAlignment.Center,
						FontSize = 12.5,
						TextTrimming = TextTrimming.CharacterEllipsis
					};
					Grid.SetColumn(roleText, 0);
					grid.Children.Add(roleText);
					TextBlock portText = new TextBlock
					{
						Text = ((activeBinding != null) ? ("127.0.0.1:" + activeBinding.ListenPort) : "未启动"),
						VerticalAlignment = VerticalAlignment.Center,
						FontSize = 12.0,
						Opacity = ((activeBinding != null) ? 0.95 : 0.55)
					};
					Grid.SetColumn(portText, 1);
					grid.Children.Add(portText);
					Button startButton = new Button
					{
						Content = ((activeBinding != null) ? "停止" : "启动"),
						FontSize = 12.0,
						Padding = new Thickness(12.0, 3.0, 12.0, 3.0),
						MinHeight = 0.0,
						VerticalAlignment = VerticalAlignment.Center
					};
					if (activeBinding != null)
					{
						startButton.Tag = activeBinding;
						startButton.Click += StopRoleProxy_Click;
					}
					else
					{
						startButton.Tag = new RoleStartTag
						{
							Account = account,
							AccountIndex = accountIndex,
							RoleName = role,
							TargetHost = targetHost,
							TargetPort = targetPort
						};
						startButton.Click += StartRoleProxy_Click;
					}
					Grid.SetColumn(startButton, 2);
					grid.Children.Add(startButton);
					if (activeBinding != null)
					{
						Button copyButton = new Button
						{
							Content = "复制",
							FontSize = 12.0,
							Padding = new Thickness(10.0, 3.0, 10.0, 3.0),
							MinHeight = 0.0,
							VerticalAlignment = VerticalAlignment.Center
						};
						copyButton.Tag = activeBinding;
						copyButton.Click += CopyRoleAddress_Click;
						Grid.SetColumn(copyButton, 3);
						grid.Children.Add(copyButton);
					}
					card.Children.Add(grid);
					anyRole = true;
				}
			}
			if (!anyRole)
			{
				card.Children.Add(new TextBlock
				{
					Text = "暂无角色（请在「账号绑定」页刷新角色）",
					FontSize = 12.0,
					Opacity = 0.7,
					TextWrapping = TextWrapping.Wrap
				});
			}
			string groupServer = SelectedPreset()?.Name ?? serverKeys.FirstOrDefault();
			Button groupButton = new Button
			{
				Content = "分组…",
				FontSize = 12.0,
				Padding = new Thickness(10.0, 3.0, 10.0, 3.0),
				MinHeight = 0.0,
				HorizontalAlignment = HorizontalAlignment.Stretch,
				Margin = new Thickness(0.0, 6.0, 0.0, 0.0)
			};
			groupButton.Tag = new Tuple<AccountStore.LocalAccount, string>(account, groupServer);
			groupButton.Click += AccountGroup_Click;
			card.Children.Add(groupButton);
			list.Add(new Border
			{
				Background = (ThemeBrush("CardBackgroundFillColorSecondaryBrush") ?? ThemeBrush("CardBackgroundFillColorDefaultBrush")),
				BorderBrush = ThemeBrush("CardStrokeColorDefaultBrush"),
				BorderThickness = new Thickness(1.0),
				CornerRadius = new CornerRadius(10.0),
				Padding = new Thickness(12.0, 10.0, 12.0, 10.0),
				Margin = new Thickness(0.0, 0.0, 0.0, 10.0),
				MinWidth = 340.0,
				Child = card
			});
		}
		StatusCardsList.ItemTemplate = null;
		StatusCardsList.ItemsSource = list;
		StatusEmptyHint.Text = "暂无账号：请先在「账号绑定」页登录账号并刷新角色";
		StatusEmptyHint.Visibility = ((list.Count > 0) ? Visibility.Collapsed : Visibility.Visible);
	}

	private async void StartRoleProxy_Click(object sender, RoutedEventArgs e)
	{
		try
		{
			if (!(sender is FrameworkElement { Tag: RoleStartTag { Account: not null } roleStartTag }))
			{
				return;
			}
			if (!ActivationService.IsActivated)
			{
				MainWindow.Instance?.ShowToast("未激活，代理启动不可用", false);
				return;
			}
			string targetHost = roleStartTag.TargetHost;
			int targetPort = roleStartTag.TargetPort;
			if (string.IsNullOrWhiteSpace(targetHost) || targetPort <= 0)
			{
				ServerPreset current = SelectedPreset();
				targetHost = current?.Host ?? _fallbackHost;
				targetPort = ((current != null && current.Port > 0) ? current.Port : _fallbackPort);
			}
			if (string.IsNullOrWhiteSpace(targetHost) || targetPort <= 0)
			{
				MainWindow.Instance?.ShowToast("无法确定目标服务器，请先选择服务器预设", false);
				return;
			}
			int num = SettingsManager.Instance.ProxyListenPort;
			if (num < 1 || num > 65535)
			{
				num = 25565;
			}
			int listenPort = ProxyCaptureService.NextFreePort(num);
			if (listenPort < 1)
			{
				MainWindow.Instance?.ShowToast("没有可用监听端口", false);
				return;
			}
			List<ProxyCaptureService.ProxyBinding> list = new List<ProxyCaptureService.ProxyBinding>
			{
				new ProxyCaptureService.ProxyBinding
				{
					ListenPort = listenPort,
					LoginName = roleStartTag.RoleName,
					TargetHost = targetHost,
					TargetPort = targetPort,
					AuthAccountIndex = roleStartTag.AccountIndex
				}
			};
			ProxyCaptureService.TargetFromHandshake = true;
			// 2026-12-13：绑定/监听创建移到线程池，避免 UI 线程同步阻塞造成“未响应”卡顿。
			await Task.Run(() => ProxyCaptureService.StartBatch(list, targetHost, targetPort));
			if (!ProxyCaptureService.IsRunning)
			{
				MainWindow.Instance?.ShowToast("代理启动失败（端口可能被占用）", false);
				return;
			}
			ServerPreset serverPreset = ServerPresets.Find(targetHost);
			if (!ProxyCaptureService.HasEarliestRecord())
			{
				ProxyStarter.RememberStarted(serverPreset, list);
			}
			ProxyStarter.RememberLastLaunch("角色启动", ((serverPreset != null) ? serverPreset.Name : targetHost) + " 角色「" + (roleStartTag.RoleName ?? "默认") + "」共 1 个角色端口");
			MainWindow.Instance?.ShowToast("已启动「" + (roleStartTag.RoleName ?? "默认") + "」代理入口：127.0.0.1:" + listenPort, true);
			SyncUiState();
			RefreshStatusCards();
		}
		catch (Exception ex)
		{
			LogHelper.LogError(ex, "单角色启动代理失败");
		}
	}

	private void StopRoleProxy_Click(object sender, RoutedEventArgs e)
	{
		try
		{
			if (sender is FrameworkElement { Tag: ProxyCaptureService.ActiveBindingInfo { ListenPort: >=1 } binding })
			{
				bool ok = ProxyCaptureService.StopPort(binding.ListenPort);
				int cards = (ok ? NexusEndpointService.DisableBotCardsForPorts(new int[1] { binding.ListenPort }) : 0);
				MainWindow.Instance?.ShowToast(ok ? ("已停止 127.0.0.1:" + binding.ListenPort + ((cards > 0) ? "（机器人卡片已停用）" : "")) : ("127.0.0.1:" + binding.ListenPort + " 没有可停止的代理"), ok);
				SyncUiState();
				RefreshStatusCards();
			}
		}
		catch (Exception ex)
		{
			LogHelper.LogError(ex, "停止单角色代理失败");
		}
	}

	private void CopyRoleAddress_Click(object sender, RoutedEventArgs e)
	{
		try
		{
			if (sender is FrameworkElement { Tag: ProxyCaptureService.ActiveBindingInfo { ListenPort: >=1 } binding })
			{
				string text = "127.0.0.1:" + binding.ListenPort;
				DataPackage dataPackage = new DataPackage();
				dataPackage.SetText(text);
				Clipboard.SetContent(dataPackage);
				MainWindow.Instance?.ShowToast("已复制代理入口 " + text, true);
			}
		}
		catch (Exception ex)
		{
			LogHelper.LogError(ex, "复制代理地址失败");
		}
	}

	private async void AccountGroup_Click(object sender, RoutedEventArgs e)
	{
		try
		{
			Tuple<AccountStore.LocalAccount?, string?> tuple = default;
			int num;
			if (sender is FrameworkElement { Tag: var tag })
			{
				tuple = tag as Tuple<AccountStore.LocalAccount, string>;
				if (tuple != null)
				{
					num = ((tuple.Item1 == null) ? 1 : 0);
					goto IL_0070;
				}
			}
			num = 1;
			goto IL_0070;
			IL_0070:
			if (num != 0)
			{
				return;
			}
			AccountStore.LocalAccount localAccount = tuple.Item1;
			string text = tuple.Item2;
			List<string> list = new List<string>();
			if (!string.IsNullOrWhiteSpace(text) && localAccount.ServerRoles != null && localAccount.ServerRoles.TryGetValue(text, out var value) && value != null)
			{
				list.AddRange(value);
			}
			foreach (ProxyCaptureService.ActiveBindingInfo item in ProxyCaptureService.ActiveBindingsSnapshot())
			{
				if (item.AuthAccountIndex >= 0 && item.AuthAccountIndex < AccountStore.All.Count && string.Equals(AccountStore.All[item.AuthAccountIndex].Account, localAccount.Account, StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(item.LoginName) && !list.Contains(item.LoginName))
				{
					list.Add(item.LoginName);
				}
			}
			if (list.Count == 0)
			{
				MainWindow.Instance?.ShowToast("该账号在当前服务器下暂无角色", false);
				return;
			}
			AppSettings appSettings = SettingsManager.Instance;
			List<ProxyGroup> list2 = appSettings.ProxyGroups ?? new List<ProxyGroup>();
			ComboBox comboBox = new ComboBox
			{
				Header = "加入分组",
				MinWidth = 220.0,
				HorizontalAlignment = HorizontalAlignment.Stretch
			};
			ThemeHelper.SolidComboPopup(comboBox);
			foreach (ProxyGroup item2 in list2)
			{
				comboBox.Items.Add(item2.Name);
			}
			comboBox.Items.Add("＋ 新建分组…");
			comboBox.SelectedIndex = ((list2.Count <= 0) ? list2.Count : 0);
			TextBox textBox = new TextBox
			{
				Header = "新分组名称（选择新建时生效）",
				PlaceholderText = "输入分组名称"
			};
			StackPanel stackPanel = new StackPanel
			{
				Spacing = 6.0
			};
			Dictionary<string, CheckBox> dictionary = new Dictionary<string, CheckBox>();
			foreach (string item3 in list)
			{
				CheckBox checkBox = (dictionary[item3] = new CheckBox
				{
					Content = item3,
					IsChecked = false
				});
				stackPanel.Children.Add(checkBox);
			}
			StackPanel stackPanel2 = new StackPanel
			{
				Spacing = 10.0,
				MinWidth = 380.0
			};
			stackPanel2.Children.Add(comboBox);
			stackPanel2.Children.Add(textBox);
			stackPanel2.Children.Add(new TextBlock
			{
				Text = "选择要加入该分组的角色（仅当前账号下的角色）：",
				FontSize = 12.5,
				Opacity = 0.8
			});
			stackPanel2.Children.Add(new ScrollViewer
			{
				MaxHeight = 260.0,
				Content = stackPanel,
				VerticalScrollBarVisibility = ScrollBarVisibility.Auto
			});
			ContentDialog contentDialog = new ContentDialog
			{
				Title = "账号角色分组",
				Content = stackPanel2,
				PrimaryButtonText = "保存",
				CloseButtonText = "取消",
				DefaultButton = ContentDialogButton.Primary,
				RequestedTheme = (MainWindow.Instance?.AppElementTheme ?? ElementTheme.Default),
				XamlRoot = XamlRoot
			};
			if (await DialogGate.ShowAsync(contentDialog) != ContentDialogResult.Primary)
			{
				return;
			}
			appSettings = SettingsManager.Instance;
			AppSettings appSettings2 = appSettings;
			if (appSettings2.ProxyGroups == null)
			{
				appSettings2.ProxyGroups = new List<ProxyGroup>();
			}
			ProxyGroup proxyGroup;
			if (comboBox.SelectedIndex >= list2.Count || string.IsNullOrWhiteSpace(comboBox.SelectedItem as string))
			{
				string text2 = textBox.Text.Trim();
				if (string.IsNullOrEmpty(text2))
				{
					text2 = "新分组" + DateTime.Now.ToString("MMdd-HHmmss");
				}
				proxyGroup = appSettings.ProxyGroups.FirstOrDefault((ProxyGroup g) => string.Equals(g.Name, text2, StringComparison.Ordinal));
				if (proxyGroup == null)
				{
					proxyGroup = new ProxyGroup
					{
						Name = text2,
						ServerName = (text ?? "")
					};
					appSettings.ProxyGroups.Add(proxyGroup);
				}
			}
			else
			{
				proxyGroup = appSettings.ProxyGroups[Math.Max(0, comboBox.SelectedIndex)];
			}
			int num2 = Math.Max(20000, appSettings.GroupPortBase);
			int num3 = 0;
			foreach (string item4 in list)
			{
				if (dictionary[item4].IsChecked == true && !proxyGroup.Roles.Any((ProxyGroupRole r) => string.Equals(r.Channel, localAccount.Channel, StringComparison.Ordinal) && string.Equals(r.Account, localAccount.Account, StringComparison.Ordinal) && string.Equals(r.RoleName, item4, StringComparison.Ordinal) && string.Equals(r.ServerName, text ?? "", StringComparison.Ordinal)))
				{
					int num4 = ProxyCaptureService.NextFreePort(num2);
					if (num4 < 1)
					{
						num4 = num2;
					}
					num2 = num4 + 1;
					proxyGroup.Roles.Add(new ProxyGroupRole
					{
						Channel = (localAccount.Channel ?? ""),
						Account = (localAccount.Account ?? ""),
						RoleName = item4,
						ServerName = (text ?? ""),
						ListenPort = num4
					});
					num3++;
				}
			}
			SettingsManager.Save(appSettings);
			MainWindow.Instance?.ShowToast((num3 > 0) ? $"已把 {num3} 个角色加入分组「{proxyGroup.Name}」" : "所选角色已在分组中", false);
		}
		catch (Exception ex)
		{
			Exception ex2 = ex;
			LogHelper.LogError(ex2, "账号角色分组失败");
		}
	}

	private void ShowPortsDialog()
	{
		try
		{
			ShowPortsDialogCore();
		}
		catch (Exception ex)
		{
			LogHelper.LogError(ex, "查看端口弹窗打开失败");
			MainWindow.Instance?.ShowToast("查看端口打开失败：" + ex.Message, false);
		}
	}

	private void ShowPortsDialogCore()
	{
		List<ProxyCaptureService.ActiveBindingInfo> list = ProxyCaptureService.ActiveBindingsSnapshot().ToList();
		if (list.Count == 0)
		{
			UpdateStatus();
			MainWindow.Instance?.ShowToast("当前没有运行中的角色端口", false);
			return;
		}
		StackPanel stackPanel = new StackPanel
		{
			Spacing = 10.0,
			MinWidth = 420.0
		};
		StackPanel rowsRoot = new StackPanel
		{
			Spacing = 10.0
		};
		foreach (IGrouping<string, ProxyCaptureService.ActiveBindingInfo> item in GroupBindingsByServer(list))
		{
			ServerPreset serverPreset = (string.IsNullOrWhiteSpace(item.Key) ? null : ServerPresets.Find(item.Key));
			rowsRoot.Children.Add(new TextBlock
			{
				Text = "◆ " + (string.IsNullOrWhiteSpace(item.Key) ? "未知服务器" : (item.Key + ((serverPreset == null) ? "" : $"（{serverPreset.Host}:{serverPreset.Port}）"))),
				FontSize = 13.5,
				FontWeight = FontWeights.SemiBold,
				Opacity = 0.95
			});
			foreach (IGrouping<int, ProxyCaptureService.ActiveBindingInfo> item2 in from b in item
				group b by b.AuthAccountIndex)
			{
				rowsRoot.Children.Add(new TextBlock
				{
					Text = "■ " + AccountLabel(item2.Key),
					FontSize = 12.5,
					FontWeight = FontWeights.SemiBold,
					Opacity = 0.9,
					Margin = new Thickness(14.0, 0.0, 0.0, 0.0)
				});
				foreach (ProxyCaptureService.ActiveBindingInfo binding in item2)
				{
					string address = "127.0.0.1:" + binding.ListenPort;
					string label = (string.IsNullOrWhiteSpace(binding.LoginName) ? "默认" : binding.LoginName);
					rowsRoot.Children.Add(BuildPortRow(label, address));
				}
			}
		}
		ScrollViewer scrollViewer = new ScrollViewer
		{
			Content = rowsRoot,
			MaxHeight = 440.0,
			VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
			Padding = new Thickness(0.0, 4.0, 4.0, 4.0)
		};
		stackPanel.Children.Add(scrollViewer);
		stackPanel.Children.Add(new TextBlock
		{
			Text = "抓取目录：" + ProxyCaptureService.CaptureDir,
			Opacity = 0.75,
			FontSize = 12.0,
			TextWrapping = TextWrapping.Wrap
		});
		ContentDialog contentDialog = new ContentDialog
		{
			Title = "查看端口",
			RequestedTheme = (MainWindow.Instance?.AppElementTheme ?? ElementTheme.Default),
			XamlRoot = XamlRoot,
			// 2026-12-13：背景图片模式下弹窗不能跟着透明——按明暗主题给实色背景，
			// 同时补一圈边框消除右边框"沉边"。
			Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(ThemeHelper.IsDark
				? Windows.UI.Color.FromArgb(255, 32, 32, 36)
				: Windows.UI.Color.FromArgb(255, 248, 248, 250)),
			BorderThickness = new Thickness(1.0),
			BorderBrush = new Microsoft.UI.Xaml.Media.SolidColorBrush(ThemeHelper.IsDark
				? Windows.UI.Color.FromArgb(255, 90, 90, 100)
				: Windows.UI.Color.FromArgb(255, 210, 210, 218))
		};
		Button button2 = new Button
		{
			Content = "关闭",
			MinHeight = 36.0,
			HorizontalAlignment = HorizontalAlignment.Stretch,
			Margin = new Thickness(0.0, 4.0, 0.0, 0.0)
		};
		button2.Click += delegate
		{
			contentDialog.Hide();
		};
		stackPanel.Children.Add(button2);
		contentDialog.Content = stackPanel;
		DialogGate.ShowAsync(contentDialog);
	}

	private FrameworkElement BuildPortRow(string label, string address)
	{
		Grid grid = new Grid
		{
			ColumnSpacing = 8.0,
			Margin = new Thickness(14.0, 0.0, 0.0, 0.0)
		};
		grid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = new GridLength(1.0, GridUnitType.Star)
		});
		grid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = GridLength.Auto
		});
		grid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = GridLength.Auto
		});
		TextBlock textBlock = new TextBlock
		{
			Text = label,
			FontSize = 13.0,
			FontWeight = FontWeights.SemiBold,
			VerticalAlignment = VerticalAlignment.Center,
			TextTrimming = TextTrimming.CharacterEllipsis
		};
		Border border = new Border
		{
			Background = (ThemeBrush("ControlFillColorSecondaryBrush") ?? ThemeBrush("CardBackgroundFillColorSecondaryBrush")),
			BorderBrush = (ThemeBrush("ControlStrokeColorDefaultBrush") ?? ThemeBrush("CardStrokeColorDefaultBrush")),
			BorderThickness = new Thickness(1.0),
			CornerRadius = new CornerRadius(4.0),
			Padding = new Thickness(10.0, 4.0, 10.0, 4.0),
			Child = new TextBlock
			{
				Text = address,
				FontSize = 13.0,
				FontFamily = new FontFamily("Consolas"),
				VerticalAlignment = VerticalAlignment.Center
			}
		};
		Button button = new Button
		{
			Content = "复制",
			MinWidth = 64.0,
			MinHeight = 32.0,
			Tag = address
		};
		button.Click += async (object s, RoutedEventArgs e) =>
		{
			Button button2 = s as Button;
			string text = default;
			int num;
			if ((object)button2 != null)
			{
				object tag = button2.Tag;
				text = tag as string;
				num = ((text != null) ? 1 : 0);
			}
			else
			{
				num = 0;
			}
			if (num != 0)
			{
				try
				{
					DataPackage dataPackage = new DataPackage();
					dataPackage.SetText(text);
					Clipboard.SetContent(dataPackage);
					Clipboard.Flush();
					button2.Content = "已复制";
					await Task.Delay(1500);
					button2.Content = "复制";
				}
				catch (Exception ex)
				{
					LogHelper.LogError(ex, "复制端口失败");
				}
			}
		};
		Grid.SetColumn(textBlock, 0);
		Grid.SetColumn(border, 1);
		Grid.SetColumn(button, 2);
		grid.Children.Add(textBlock);
		grid.Children.Add(border);
		grid.Children.Add(button);
		return grid;
	}

	private void ClosePortsPanel()
	{
		if (!_portsClosing && PortsOverlayHost.Visibility == Visibility.Visible)
		{
			_portsClosing = true;
			TimeSpan duration = TimeSpan.FromMilliseconds(160.0);
			Storyboard storyboard = new Storyboard();
			AddPortsAnimation(storyboard, "Opacity", 1.0, 0.0, duration);
			AddPortsAnimation(storyboard, "(UIElement.RenderTransform).(CompositeTransform.ScaleX)", 1.0, 0.94, duration);
			AddPortsAnimation(storyboard, "(UIElement.RenderTransform).(CompositeTransform.ScaleY)", 1.0, 0.94, duration);
			storyboard.Completed += delegate
			{
				PortsOverlayHost.Children.Clear();
				PortsOverlayHost.Visibility = Visibility.Collapsed;
				PortsOverlayHost.RenderTransform = null;
				PortsOverlayHost.Opacity = 1.0;
				_portsClosing = false;
			};
			storyboard.Begin();
		}
	}

	private void AddPortsAnimation(Storyboard storyboard, string property, double from, double to, TimeSpan duration)
	{
		DoubleAnimation doubleAnimation = new DoubleAnimation
		{
			From = from,
			To = to,
			Duration = duration,
			EnableDependentAnimation = true
		};
		Storyboard.SetTarget(doubleAnimation, PortsOverlayHost);
		Storyboard.SetTargetProperty(doubleAnimation, property);
		storyboard.Children.Add(doubleAnimation);
	}

	private void PageRoot_KeyDown(object sender, KeyRoutedEventArgs e)
	{
		if (e.Key == VirtualKey.Escape && PortsOverlayHost.Visibility == Visibility.Visible)
		{
			ClosePortsPanel();
			e.Handled = true;
		}
	}

	private static ScrollViewer? FindScrollableScroller(DependencyObject source, DependencyObject boundary)
	{
		DependencyObject dependencyObject = source;
		while (dependencyObject != null && dependencyObject != boundary)
		{
			if (dependencyObject is ScrollViewer { ScrollableHeight: >0.0 } scrollViewer)
			{
				return scrollViewer;
			}
			dependencyObject = VisualTreeHelper.GetParent(dependencyObject);
		}
		return null;
	}

	private static IEnumerable<IGrouping<string, ProxyCaptureService.ActiveBindingInfo>> GroupBindingsByServer(List<ProxyCaptureService.ActiveBindingInfo> bindings)
	{
		return bindings.GroupBy((ProxyCaptureService.ActiveBindingInfo b) =>
		{
			object obj;
			if (!string.IsNullOrWhiteSpace(b.TargetHost))
			{
				obj = ServerPresets.All.FirstOrDefault((ServerPreset p) => string.Equals(p.Host, b.TargetHost, StringComparison.OrdinalIgnoreCase))?.Name;
				if (obj == null)
				{
					return b.TargetHost;
				}
			}
			else
			{
				obj = "";
			}
			return (string)obj;
		});
	}

	private static List<string> RunningPresetNamesInOrder()
	{
		List<string> list = new List<string>();
		foreach (ProxyCaptureService.ActiveBindingInfo b in ProxyCaptureService.ActiveBindingsSnapshot())
		{
			if (!string.IsNullOrWhiteSpace(b.TargetHost))
			{
				string text = ServerPresets.All.FirstOrDefault((ServerPreset p) => string.Equals(p.Host, b.TargetHost, StringComparison.OrdinalIgnoreCase))?.Name ?? "";
				if (!string.IsNullOrWhiteSpace(text) && !list.Contains(text))
				{
					list.Add(text);
				}
			}
		}
		return list;
	}

	private static string AccountLabel(int accountIndex)
	{
		IReadOnlyList<AccountStore.LocalAccount> all = AccountStore.All;
		if (accountIndex < 0 || accountIndex >= all.Count)
		{
			return "(默认)";
		}
		AccountStore.LocalAccount localAccount = all[accountIndex];
		if (!string.IsNullOrWhiteSpace(localAccount.Nickname))
		{
			return localAccount.Nickname;
		}
		return localAccount.Account ?? "";
	}

	private void OpenCaptureDir_Click(object sender, RoutedEventArgs e)
	{
		try
		{
			Directory.CreateDirectory(ProxyCaptureService.CaptureDir);
			Process.Start(new ProcessStartInfo("explorer.exe", ProxyCaptureService.CaptureDir)
			{
				UseShellExecute = true
			});
		}
		catch (Exception ex)
		{
			LogHelper.LogError(ex, "打开抓取目录失败");
		}
	}

	private void ClearSessions_Click(object sender, RoutedEventArgs e)
	{
		_items.Clear();
		SessionList.ItemsSource = null;
	}

	private async void CleanLogs_Click(object sender, RoutedEventArgs e)
	{
		int num = LogCleanup.CleanNow();
		await new ContentDialog
		{
			Title = "清理日志",
			Content = ((num > 0) ? $"已清理 {num} 个日志文件(保留今天的应用日志)" : "没有可清理的日志"),
			CloseButtonText = "确定",
			XamlRoot = XamlRoot,
			RequestedTheme = (MainWindow.Instance?.AppElementTheme ?? ElementTheme.Default)
		}.ShowAsync();
	}

	private void InitPclUi()
	{
		ReconcilePclSection();
		AddPclCptdToggle();
		string text = ResolvePclPath();
		PclPathBox.Text = text;
		_suppressPclOption = true;
		PclAutoLaunchCheck.IsChecked = SettingsManager.Instance.PclAutoLaunchGame;
		PclAutoStartCheck.IsChecked = SettingsManager.Instance.AutoStartPcl;
		if (PclInjectCptdCheck != null)
		{
			PclInjectCptdCheck.IsChecked = SettingsManager.Instance.PclInjectCptd;
		}
		_suppressPclOption = false;
		UpdatePclUiState();
		UpdatePclHint(text);
	}

	private string ResolvePclPath()
	{
		string text = SettingsManager.Instance.PclPath?.Trim() ?? "";
		if (!string.IsNullOrWhiteSpace(text) && File.Exists(text))
		{
			return text;
		}
		if (File.Exists("G:\\PCL\\PCL2.exe"))
		{
			return "G:\\PCL\\PCL2.exe";
		}
		List<string> list = FindPclCandidatesFast();
		if (list.Count > 0)
		{
			return list[0];
		}
		return "";
	}

	private static List<string> FindPclCandidatesFast()
	{
		return PclLocator.FindPclCandidatesFast();
	}

	private void UpdatePclHint(string path)
	{
		if (string.IsNullOrWhiteSpace(path))
		{
			PclPathHint.Text = "未找到 PCL 启动器，可手动填写路径、点击「浏览…」选择，或点击「查找此电脑上的PCL」自动搜索。";
			return;
		}
		string text = FindModsFolder(path);
		List<string> list = FindMinecraftVersions(path);
		string text2 = ((list.Count > 0) ? ("游戏版本：" + string.Join("、", list.Take(12)) + ((list.Count > 12) ? (" 等" + list.Count + " 个") : "")) : "未检测到游戏版本（请确认 .minecraft 文件夹与 PCL 启动器在同一目录）");
		ClientDetection clientDetection = ModInjectService.DetectClient(path);
		string text3 = (clientDetection.Matched ? ("已识别：" + clientDetection.VersionDir + "（模组 " + clientDetection.Rule.SourceFileName + " -> " + clientDetection.Rule.TargetFileName + " 就绪）") : ("模组注入：" + clientDetection.Detail));
		string text4 = (SettingsManager.Instance.PclInjectCptd ? "MhyCPTD 注入：开启" : "MhyCPTD 注入：关闭（客户端内已停用）");
		PclPathHint.Text = "启动器：" + path + (string.IsNullOrEmpty(text) ? "" : ("\nMod 文件夹：" + text)) + "\n" + text2 + "\n" + text3 + "\n" + text4;
	}

	private void PclPath_TextChanged(object sender, TextChangedEventArgs e)
	{
		UpdatePclUiState();
		UpdatePclHint(PclPathBox.Text.Trim());
	}

	private void UpdatePclUiState()
	{
		bool isEnabled = File.Exists(PclPathBox.Text.Trim());
		PclAutoLaunchCheck.IsEnabled = isEnabled;
		PclAutoStartCheck.IsEnabled = isEnabled;
		if (PclInjectCptdCheck != null)
		{
			PclInjectCptdCheck.IsEnabled = isEnabled;
		}
		Button launch = (XamlScope.Find(this, "PclGameLaunchButton") as Button) ?? PclLaunchButton;
		if (launch != null)
		{
			launch.IsEnabled = isEnabled;
		}
	}

	private void PclOption_Changed(object sender, RoutedEventArgs e)
	{
		if (!_suppressPclOption)
		{
			AppSettings instance = SettingsManager.Instance;
			bool flag = instance.PclInjectCptd;
			instance.PclAutoLaunchGame = PclAutoLaunchCheck.IsChecked == true;
			instance.AutoStartPcl = PclAutoStartCheck.IsChecked == true;
			instance.PclInjectCptd = (PclInjectCptdCheck?.IsChecked == true);
			SettingsManager.Save(instance);
			if (instance.PclInjectCptd != flag)
			{
				ApplyCptdToggleAsync();
			}
		}
	}

	private void PortBox_LostFocus(object sender, RoutedEventArgs e)
	{
		if (!(sender is TextBox textBox))
		{
			return;
		}
		string text = textBox.Text.Trim();
		if (text.Length != 0 && int.TryParse(text, out var result))
		{
			int num = Math.Clamp(result, 1, 65535);
			if (num != result)
			{
				textBox.Text = num.ToString();
			}
		}
	}

	private int CurrentDirectConnectPort()
	{
		int pclJoinPort = SettingsManager.Instance.PclJoinPort;
		if (pclJoinPort >= 1 && pclJoinPort <= 65535)
		{
			return pclJoinPort;
		}
		int listenPort = ProxyCaptureService.ListenPort;
		if (listenPort >= 1 && listenPort <= 65535)
		{
			return listenPort;
		}
		int proxyListenPort = SettingsManager.Instance.ProxyListenPort;
		if (proxyListenPort < 1 || proxyListenPort > 65535)
		{
			return 25565;
		}
		return proxyListenPort;
	}

	private void PclMoreLink_Click(object sender, RoutedEventArgs e)
	{
		try
		{
			using Process p = new Process
			{
				StartInfo = new ProcessStartInfo
				{
					FileName = "https://elementsystem.xyz/downloads/",
					UseShellExecute = true
				}
			};
			p.Start();
			LogHelper.Log("[PCL] 已打开更多显示模组下载页：https://elementsystem.xyz/downloads/");
		}
		catch (Exception ex)
		{
			LogHelper.LogError(ex, "[PCL] 打开模组下载页失败");
			MainWindow.Instance?.ShowToast("打开链接失败：" + ex.Message);
		}
	}

	private void PclCopyCptd_Click(object sender, RoutedEventArgs e)
	{
		try
		{
			string mods = ModInjectService.ModsDirectory();
			string src = Directory.GetFiles(mods, "MhyCPTD-*.jar").OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault() ?? "";
			if (src.Length == 0 || !File.Exists(src))
			{
				MainWindow.Instance?.ShowToast("未找到内置 CPTD 模组（程序 Mods 目录无 MhyCPTD-*.jar）");
				return;
			}
			string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
			string dest = Path.Combine(desktop, Path.GetFileName(src));
			File.Copy(src, dest, overwrite: true);
			LogHelper.Log("[PCL] 内置 CPTD 已复制到桌面：" + dest);
			MainWindow.Instance?.ShowToast("已复制到桌面：" + Path.GetFileName(src) + "，请自行放入客户端 mods 文件夹", true);
		}
		catch (Exception ex)
		{
			LogHelper.LogError(ex, "[PCL] 复制内置 CPTD 到桌面失败");
			MainWindow.Instance?.ShowToast("复制到桌面失败：" + ex.Message);
		}
	}

	private async Task TryAutoInjectAsync()
	{
		string path = PclPathBox.Text.Trim();
		var (injectResultKind, text) = await Task.Run(() => ModInjectService.InjectAll(path, SettingsManager.Instance.PclInjectCptd));
		LogHelper.Log("[模组注入] " + text);
		switch (injectResultKind)
		{
		case InjectResultKind.Injected:
		case InjectResultKind.AlreadyLatest:
			MainWindow.Instance?.ShowToast(text);
			break;
		case InjectResultKind.Failed:
			MainWindow.Instance?.ShowToast(text);
			break;
		}
	}

	private void ReconcilePclSection()
	{
		try
		{
			if (XamlScope.Find(this, "LanListenCheck") is FrameworkElement lan)
			{
				(lan.Parent as Panel)?.Children.Remove(lan);
			}
			if (XamlScope.Find(this, "PclJoinPortBox") is FrameworkElement { Parent: Panel portRow } portBox)
			{
				if (portRow.Parent is Panel portHost)
				{
					portHost.Children.Remove(portRow);
				}
				else
				{
					portRow.Children.Remove(portBox);
				}
			}
			TextBlock title = FindTextBlockByText(PclSection, "PCL 启动器");
			if (title != null)
			{
				title.Text = "我的世界实例启动器";
			}
			if (PclFindButton != null && string.Equals(PclFindButton.Content as string, "查找此电脑上的PCL", StringComparison.Ordinal))
			{
				PclFindButton.Content = "查找我的世界启动器";
			}
			if (PclAutoStartCheck != null && string.Equals(PclAutoStartCheck.Content as string, "自启动选中PCL", StringComparison.Ordinal))
			{
				PclAutoStartCheck.Content = "自启动";
			}
			if (PclPathBox != null && string.Equals(PclPathBox.PlaceholderText, "PCL 启动器路径，如 G:\\PCL\\PCL2.exe", StringComparison.Ordinal))
			{
				PclPathBox.PlaceholderText = "启动器路径，如 G:\\PCL\\PCL2.exe";
			}
			EnsureVersionsButton();
			Panel btnRowHost = null;
			int btnRowIndex = -1;
			Panel oldRow = null;
			if (XamlScope.Find(this, "PclMoreLinkButton") is FrameworkElement { Parent: Panel { Parent: Panel moreHost } moreRow })
			{
				btnRowHost = moreHost;
				btnRowIndex = moreHost.Children.IndexOf(moreRow);
				oldRow = moreRow;
			}
			else if (XamlScope.Find(this, "PclGameLaunchButton") is FrameworkElement { Parent: Panel { Parent: Panel gHost } gRow })
			{
				btnRowHost = gHost;
				btnRowIndex = gHost.Children.IndexOf(gRow);
				oldRow = gRow;
			}
			if (btnRowHost != null && btnRowIndex >= 0)
			{
				Button launch = XamlScope.Find(this, "PclGameLaunchButton") as Button;
				if (launch == null)
				{
					launch = PclLaunchButton ?? (PclLaunchButton = CreatePclActionButton("启动启动器", PclGameLaunch_Click));
				}
				PclLaunchButton = launch;
				Button moreLink = XamlScope.Find(this, "PclMoreLinkButton") as Button;
				if (moreLink == null)
				{
					moreLink = PclMoreLinkButton ?? (PclMoreLinkButton = CreatePclActionButton("打开链接", PclMoreLink_Click));
				}
				PclMoreLinkButton = moreLink;
				Button copyCptd = XamlScope.Find(this, "PclCopyCptdButton") as Button;
				if (copyCptd == null)
				{
					copyCptd = PclCopyCptdButton ?? (PclCopyCptdButton = CreatePclActionButton("复制到桌面", PclCopyCptd_Click));
				}
				PclCopyCptdButton = copyCptd;
				launch.Content = "启动启动器";
				launch.IsEnabled = File.Exists(PclPathBox.Text.Trim());
				launch.Click -= PclGameLaunch_Click;
				launch.Click += PclGameLaunch_Click;
				moreLink.Click -= PclMoreLink_Click;
				moreLink.Click += PclMoreLink_Click;
				copyCptd.Click -= PclCopyCptd_Click;
				copyCptd.Click += PclCopyCptd_Click;
				Button[] array = new Button[3] { launch, moreLink, copyCptd };
				foreach (Button b in array)
				{
					if (b.Parent is Panel oldParent)
					{
						oldParent.Children.Remove(b);
					}
				}
				if (oldRow != null)
				{
					btnRowHost.Children.Remove(oldRow);
				}
				StackPanel newRow = new StackPanel
				{
					Orientation = Orientation.Horizontal,
					Spacing = 8.0
				};
				newRow.Children.Add(launch);
				newRow.Children.Add(moreLink);
				newRow.Children.Add(copyCptd);
				btnRowHost.Children.Insert(Math.Min(btnRowIndex, btnRowHost.Children.Count), newRow);
			}
			LogHelper.Log("[PCL] 区块版式已重建（标题=我的世界实例启动器；含启动启动器/打开链接/复制到桌面）");
		}
		catch (Exception ex)
		{
			LogHelper.LogError(ex, "[PCL] 区块版式重建失败");
		}
	}

	private void PclGameLaunch_Click(object sender, RoutedEventArgs e)
	{
		LaunchPclProcess();
	}

	private void EnsureVersionsButton()
	{
		try
		{
			Button btn = (XamlScope.Find(this, "PclVersionsButton") as Button) ?? PclVersionsButton;
			if (btn == null)
			{
				btn = CreatePclActionButton("打开版本文件夹", PclVersions_Click);
				btn.Name = "PclVersionsButton";
				PclVersionsButton = btn;
				FrameworkElement mods = XamlScope.Find(this, "PclModsButton") as FrameworkElement;
				if (mods?.Parent is Panel row)
				{
					int idx = row.Children.IndexOf(mods);
					row.Children.Insert(Math.Min(idx + 1, row.Children.Count), btn);
				}
				else if (PclPathBox?.Parent is Panel pathRow)
				{
					int idx2 = pathRow.Children.IndexOf(PclPathBox);
					pathRow.Children.Insert(Math.Min(idx2 + 3, pathRow.Children.Count), btn);
				}
			}
			else
			{
				PclVersionsButton = btn;
			}
			btn.Click -= PclVersions_Click;
			btn.Click += PclVersions_Click;
		}
		catch (Exception ex)
		{
			LogHelper.DebugError(ex, "[PCL] 补建打开版本文件夹按钮失败");
		}
	}

	private void PclVersions_Click(object sender, RoutedEventArgs e)
	{
		string pclPath = PclPathBox.Text.Trim();
		if (!File.Exists(pclPath))
		{
			MainWindow.Instance?.ShowToast("请先选中有效的启动器程序");
			return;
		}
		try
		{
			string baseDir = Path.GetDirectoryName(pclPath) ?? "";
			string versions = null;
			string[] array = new string[4]
			{
				Path.Combine(baseDir, ".minecraft", "versions"),
				Path.Combine(baseDir, ".minecraft", "version"),
				Path.Combine(baseDir, "versions"),
				Path.Combine(baseDir, "version")
			};
			foreach (string candidate in array)
			{
				if (Directory.Exists(candidate))
				{
					versions = candidate;
					break;
				}
			}
			if (versions == null)
			{
				MainWindow.Instance?.ShowToast("未找到版本文件夹（versions / version）");
				return;
			}
			Process.Start(new ProcessStartInfo("explorer.exe", versions)
			{
				UseShellExecute = true
			});
			LogHelper.Log("[PCL] 打开版本文件夹：" + versions);
		}
		catch (Exception ex)
		{
			LogHelper.LogError(ex, "打开版本文件夹失败");
			MainWindow.Instance?.ShowToast("打开版本文件夹失败：" + ex.Message);
		}
	}

	private static TextBlock? FindTextBlockByText(object node, string text, int depth = 0)
	{
		if (node == null || depth > 32)
		{
			return null;
		}
		if (node is TextBlock tb && string.Equals(tb.Text, text, StringComparison.Ordinal))
		{
			return tb;
		}
		if (node is Panel panel)
		{
			foreach (UIElement child in panel.Children)
			{
				TextBlock found = FindTextBlockByText(child, text, depth + 1);
				if (found != null)
				{
					return found;
				}
			}
		}
		else
		{
			if (node is Border border)
			{
				return FindTextBlockByText(border.Child, text, depth + 1);
			}
			if (node is ContentControl cc)
			{
				return FindTextBlockByText(cc.Content, text, depth + 1);
			}
		}
		return null;
	}

	private static Button CreatePclActionButton(string text, RoutedEventHandler onClick)
	{
		Button b = new Button
		{
			Content = text
		};
		b.Click += onClick;
		return b;
	}

	private void AddPclCptdToggle()
	{
		if (!(PclInjectCptdCheck != null) && PclAutoStartCheck?.Parent is Panel { Parent: Panel section } row)
		{
			PclInjectCptdCheck = new CheckBox
			{
				Content = "注入 MhyCPTD 模组（关闭时自动禁用）",
				Margin = PclAutoStartCheck.Margin,
				IsChecked = SettingsManager.Instance.PclInjectCptd
			};
			StackPanel cptdRow = new StackPanel
			{
				Orientation = Orientation.Horizontal,
				Spacing = 16.0,
				Margin = row.Margin
			};
			cptdRow.Children.Add(PclInjectCptdCheck);
			section.Children.Insert(section.Children.IndexOf(row) + 1, cptdRow);
			PclInjectCptdCheck.Checked += PclOption_Changed;
			PclInjectCptdCheck.Unchecked += PclOption_Changed;
		}
	}

	private async Task ApplyCptdToggleAsync()
	{
		string path = PclPathBox.Text.Trim();
		if (!File.Exists(path))
		{
			return;
		}
		bool injectCptd = SettingsManager.Instance.PclInjectCptd;
		try
		{
			string text = (await Task.Run(() => ModInjectService.InjectAll(path, injectCptd))).Item2;
			LogHelper.Log("[模组注入] CPTD 开关切换为" + (injectCptd ? "启用" : "禁用") + "：" + text);
			MainWindow.Instance?.ShowToast((injectCptd ? "已启用 MhyCPTD 注入" : "已禁用 MhyCPTD（模组已停用）") + "：" + text);
			UpdatePclHint(path);
		}
		catch (Exception ex)
		{
			LogHelper.LogError(ex, "[模组注入] CPTD 开关切换应用失败");
			MainWindow.Instance?.ShowToast("CPTD 开关应用失败：" + ex.Message);
		}
	}

	private bool WriteDirectConnectAddress()
	{
		string pclExePath = PclPathBox.Text.Trim();
		int port = CurrentDirectConnectPort();
		int.TryParse(ListenPortBox.Text.Trim(), out var result);
		IReadOnlyList<ProxyCaptureService.ActiveBindingInfo> readOnlyList = ProxyCaptureService.ActiveBindingsSnapshot();
		if (readOnlyList.Count > 0 && port == result && readOnlyList.All((ProxyCaptureService.ActiveBindingInfo b) => b.ListenPort != port))
		{
			port = readOnlyList[0].ListenPort;
		}
		port = Math.Clamp(port, 1, 65535);
		AppSettings instance = SettingsManager.Instance;
		instance.PclJoinPort = port;
		SettingsManager.Save(instance);
		string text = "127.0.0.1:" + port;
		string text2 = PclLauncherService.WriteServerAddress(pclExePath, text, out var written);
		LogHelper.Log("[PCL] " + text2);
		MainWindow.Instance?.ShowToast(written ? ("已写入直连服务器 " + text) : ("直连写入失败：" + text2));
		return written;
	}

	private void LaunchPclProcess()
	{
		string text = PclPathBox.Text.Trim();
		string jvmMsg = PclLauncherService.WriteJvmArgs(text, out var _);
		LogHelper.Log("[PCL] " + jvmMsg);
		if (!PclLauncherService.Launch(text))
		{
			MainWindow.Instance?.ShowToast("启动 PCL 失败：" + text);
		}
	}

	private static string FindModsFolder(string pclExePath)
	{
		try
		{
			string text = Path.Combine(Path.GetDirectoryName(pclExePath) ?? "", ".minecraft");
			if (!Directory.Exists(text))
			{
				return "";
			}
			string text2 = "";
			string path = Path.Combine(text, "PCL.ini");
			if (File.Exists(path))
			{
				string[] array = File.ReadAllLines(path);
				string[] array2 = array;
				string[] array3 = array2;
				foreach (string text3 in array3)
				{
					if (text3.StartsWith("Version:"))
					{
						text2 = text3.Substring("Version:".Length).Trim();
						break;
					}
				}
			}
			if (string.IsNullOrWhiteSpace(text2))
			{
				text2 = "1.12.2-Forge_UO";
			}
			string text4 = Path.Combine(text, "versions", text2, "mods");
			return Directory.Exists(text4) ? text4 : Path.Combine(text, "versions");
		}
		catch
		{
			return "";
		}
	}

	private void SavePclPath()
	{
		AppSettings instance = SettingsManager.Instance;
		instance.PclPath = PclPathBox.Text.Trim();
		SettingsManager.Save(instance);
	}

	private void PclMods_Click(object sender, RoutedEventArgs e)
	{
		string text = PclPathBox.Text.Trim();
		if (!File.Exists(text))
		{
			MainWindow.Instance?.ShowToast("未找到 PCL 启动器：" + text);
			return;
		}
		SavePclPath();
		string text2 = FindModsFolder(text);
		if (string.IsNullOrEmpty(text2))
		{
			MainWindow.Instance?.ShowToast("未找到 PCL 的 .minecraft 目录");
			return;
		}
		try
		{
			Directory.CreateDirectory(text2);
			Process.Start(new ProcessStartInfo("explorer.exe", text2)
			{
				UseShellExecute = true
			});
		}
		catch (Exception ex)
		{
			LogHelper.LogError(ex, "打开 PCL Mod 文件夹失败");
			MainWindow.Instance?.ShowToast("打开 Mod 文件夹失败：" + ex.Message);
		}
	}

	private static Brush? ThemeBrush(string key)
	{
		return ThemeHelper.Resolve(key);
	}

	private static List<string> FindPclLaunchers()
	{
		List<string> list = new List<string>();
		DriveInfo[] drives = DriveInfo.GetDrives();
		DriveInfo[] array = drives;
		DriveInfo[] array2 = array;
		foreach (DriveInfo driveInfo in array2)
		{
			if (driveInfo.IsReady && (driveInfo.DriveType == DriveType.Fixed || driveInfo.DriveType == DriveType.Removable))
			{
				try
				{
					ScanFolderForPcl(new DirectoryInfo(driveInfo.RootDirectory.FullName), 0, list);
				}
				catch
				{
				}
			}
		}
		return list.Distinct().ToList();
	}

	private static void ScanFolderForPcl(DirectoryInfo dir, int depth, List<string> result)
	{
		if (depth > 5)
		{
			return;
		}
		try
		{
			foreach (DirectoryInfo item in dir.EnumerateDirectories())
			{
				string name = item.Name;
				if (!name.Equals("Windows", StringComparison.OrdinalIgnoreCase) && !name.Equals("$Recycle.Bin", StringComparison.OrdinalIgnoreCase) && !name.Equals("System Volume Information", StringComparison.OrdinalIgnoreCase) && !name.StartsWith(".git", StringComparison.OrdinalIgnoreCase))
				{
					try
					{
						ScanFolderForPcl(item, depth + 1, result);
					}
					catch
					{
					}
				}
			}
			foreach (FileInfo item2 in dir.EnumerateFiles("*.exe"))
			{
				if (item2.Name.StartsWith("PCL", StringComparison.OrdinalIgnoreCase))
				{
					result.Add(item2.FullName);
				}
			}
		}
		catch
		{
		}
	}

	private static List<string> FindMinecraftVersions(string pclPath)
	{
		List<string> list = new List<string>();
		try
		{
			string path = Path.Combine(Path.Combine(Path.GetDirectoryName(pclPath) ?? "", ".minecraft"), "versions");
			if (Directory.Exists(path))
			{
				foreach (DirectoryInfo item in new DirectoryInfo(path).EnumerateDirectories())
				{
					list.Add(item.Name);
				}
				list.Sort(StringComparer.Ordinal);
			}
		}
		catch
		{
		}
		return list;
	}

	private async void PclFind_Click(object sender, RoutedEventArgs e)
	{
		PclFindButton.IsEnabled = false;
		PclFindButton.Content = "查找中…";
		try
		{
			switch (await PickPclLauncherAsync())
			{
			case -1:
				MainWindow.Instance?.ShowToast("未在本机找到 PCL 启动器，请手动点击「浏览…」选择");
				break;
			case 1:
				MainWindow.Instance?.ShowToast("已选择 PCL：" + PclPathBox.Text.Trim());
				break;
			}
		}
		finally
		{
			PclFindButton.IsEnabled = true;
			PclFindButton.Content = "查找此电脑上的PCL";
		}
	}

	private async Task<int> PickPclLauncherAsync()
	{
		List<string> found = await Task.Run(() => FindPclLaunchers());
		if (found.Count == 0)
		{
			return -1;
		}
		List<string> list = new List<string>();
		foreach (string item in found)
		{
			List<string> list2 = FindMinecraftVersions(item);
			string text = item;
			if (list2.Count > 0)
			{
				text = text + "    [游戏版本: " + string.Join("、", list2.Take(8)) + ((list2.Count > 8) ? "…" : "") + "]";
			}
			list.Add(text);
		}
		ListView list3 = new ListView
		{
			ItemsSource = list,
			SelectionMode = ListViewSelectionMode.Single,
			MaxHeight = 360.0,
			MinWidth = 520.0,
			Background = ThemeHelper.ListSurface()
		};
		if (await new ContentDialog
		{
			Title = "选择 PCL 启动器（已在本机找到 " + found.Count + " 个）",
			Content = list3,
			PrimaryButtonText = "使用所选 PCL",
			CloseButtonText = "取消",
			DefaultButton = ContentDialogButton.Primary,
			RequestedTheme = (MainWindow.Instance?.AppElementTheme ?? ElementTheme.Default),
			XamlRoot = XamlRoot
		}.ShowAsync() == ContentDialogResult.Primary && list3.SelectedIndex >= 0 && list3.SelectedIndex < found.Count)
		{
			PclPathBox.Text = found[list3.SelectedIndex];
			SavePclPath();
			UpdatePclUiState();
			UpdatePclHint(PclPathBox.Text.Trim());
			await TryAutoInjectAsync();
			return 1;
		}
		return 0;
	}

	private async void OneClickStart_Click(object sender, RoutedEventArgs e)
	{
		if (!ActivationService.IsActivated)
		{
			AppendTail("状态: 未激活，一键启动不可用\n");
			return;
		}
		if (AccountStore.All.Count == 0)
		{
			if (await new ContentDialog
			{
				Title = "请先登录账号",
				Content = "一键启动前需要先绑定账号（用于角色认证）。\n是否前往「账号绑定」页登录？",
				PrimaryButtonText = "前往登录",
				CloseButtonText = "取消",
				DefaultButton = ContentDialogButton.Primary,
				RequestedTheme = (MainWindow.Instance?.AppElementTheme ?? ElementTheme.Default),
				XamlRoot = XamlRoot
			}.ShowAsync() == ContentDialogResult.Primary)
			{
				MainWindow.Instance?.NavigateTo("LoginPage");
			}
			return;
		}
		if (!int.TryParse(ListenPortBox.Text.Trim(), out var port) || port < 1 || port > 65535)
		{
			AppendTail("状态: 监听端口无效\n");
			return;
		}
		if (!ProxyCaptureService.HasEarliestRecord())
		{
			SettingsManager.Instance.ProxyListenPort = port;
			SettingsManager.Save(SettingsManager.Instance);
		}
		ApplySelectedPreset();
		MenuFlyout menuFlyout = new MenuFlyout();
		foreach (ServerPreset item in ServerPresets.All)
		{
			MenuFlyoutItem menuFlyoutItem2 = new MenuFlyoutItem
			{
				Text = (item.IsPending ? (item.Name + "（暂不可用）") : (item.Name + "（" + item.Host + ":" + item.Port + "）")),
				IsEnabled = !item.IsPending
			};
			ServerPreset captured = item;
			menuFlyoutItem2.Click += async delegate
			{
				await OneClickStartWithPresetAsync(captured, port);
			};
			menuFlyout.Items.Add(menuFlyoutItem2);
		}
		menuFlyout.ShowAt((sender as FrameworkElement) ?? OneClickStartButton ?? StartButton);
	}

	private async Task OneClickStartWithPresetAsync(ServerPreset preset, int port)
	{
		RadioButton radioButton = _presetRadios.FirstOrDefault((RadioButton r) => string.Equals(r.Tag as string, preset.Name, StringComparison.Ordinal));
		if (radioButton != null && radioButton.IsChecked != true)
		{
			radioButton.IsChecked = true;
		}
		ApplySelectedPreset();
		if (preset.IsPending)
		{
			AppendTail("状态: 该服务器暂不可用\n");
			return;
		}
		bool started = false;
		ProxyStartDialog dialog = new ProxyStartDialog(port, preset.Host, preset.Port, preset.Name, stopOnStart: false, enableAutoPcl: true)
		{
			XamlRoot = XamlRoot
		};
		dialog.ProxyStarted += () =>
		{
			started = true;
		};
		dialog.ProxyStarted += OnProxyStarted;
		await DialogGate.ShowAsync(dialog);
		UpdateStatus();
		if (started && dialog.AutoLaunchPcl)
		{
			await HandleAutoPclAsync();
		}
	}

	private async Task HandleAutoPclAsync()
	{
		string text = PclPathBox.Text.Trim();
		if (string.IsNullOrWhiteSpace(text) || !File.Exists(text))
		{
			switch (await PickPclLauncherAsync())
			{
			case -1:
				MainWindow.Instance?.ShowToast("未找到 PCL 启动器，已跳过自动启动（可稍后点「启动PCL我的世界」）");
				await ShowOneClickDoneDialog("没找到 PCL，先手动开游戏吧～");
				return;
			case 0:
				await ShowOneClickDoneDialog("你没选 PCL，先去游戏里手动填 127.0.0.1:端口 吧～");
				return;
			}
		}
		if (!WriteDirectConnectAddress())
		{
			await ShowOneClickDoneDialog("直连地址写入失败，请检查 PCL 的 .minecraft 目录～");
			return;
		}
		await TryAutoInjectAsync();
		LaunchPclProcess();
		await BringPclToFrontAsync();
		await ShowOneClickDoneDialog("PCL 已就位并自动置顶，进游戏前记得填 127.0.0.1:端口，玩得开心！");
	}

	private async Task BringPclToFrontAsync()
	{
		await Task.Run(() =>
		{
			try
			{
				for (int i = 0; i < 25; i++)
				{
					Thread.Sleep(300);
					try
					{
						Process[] processes = Process.GetProcesses();
						Process[] array = processes;
						Process[] array2 = array;
						foreach (Process process in array2)
						{
							if (process.ProcessName.StartsWith("PCL", StringComparison.OrdinalIgnoreCase) && process.MainWindowHandle != IntPtr.Zero)
							{
								SetWindowPos(process.MainWindowHandle, HWND_TOPMOST, 0, 0, 0, 0, 67u);
								SetForegroundWindow(process.MainWindowHandle);
								return;
							}
						}
					}
					catch
					{
					}
				}
			}
			catch
			{
			}
		});
	}

	private async Task ShowOneClickDoneDialog(string message)
	{
		await new ContentDialog
		{
			Title = "一键启动完成",
			Content = message + "\n\n" + OneClickFlavor[Random.Shared.Next(OneClickFlavor.Length)],
			CloseButtonText = "好的",
			RequestedTheme = (MainWindow.Instance?.AppElementTheme ?? ElementTheme.Default),
			XamlRoot = XamlRoot
		}.ShowAsync();
	}

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool SetWindowPos(nint hWnd, nint hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool SetForegroundWindow(nint hWnd);

	private async void PclBrowse_Click(object sender, RoutedEventArgs e)
	{
		FileOpenPicker fileOpenPicker = new FileOpenPicker
		{
			FileTypeFilter = { ".exe" }
		};
		InitializeWithWindow.Initialize(fileOpenPicker, WindowNative.GetWindowHandle(MainWindow.Instance));
		StorageFile storageFile = await fileOpenPicker.PickSingleFileAsync();
		if (storageFile != null)
		{
			PclPathBox.Text = storageFile.Path;
			SavePclPath();
			UpdatePclHint(storageFile.Path);
			await TryAutoInjectAsync();
		}
	}

	[GeneratedCode("Microsoft.UI.Xaml.Markup.Compiler", " 3.0.0.2509")]
	[DebuggerNonUserCode]
	public IComponentConnector GetBindingConnector(int connectionId, object target)
	{
		return null;
	}

	[GeneratedCode("Microsoft.UI.Xaml.Markup.Compiler", " 3.0.0.2509")]
	[DebuggerNonUserCode]
	public void InitializeComponent()
	{
		Uri resourceLocator = new Uri("ms-appx:///Pages/ProxyCapturePage.xaml");
		Application.LoadComponent(this, resourceLocator, ComponentResourceLocation.Application);
		XamlScope.Bind(this);
		XamlScope.Wire(XamlScope.Find(this, "ClearSessionsButton"), "Click", this, "ClearSessions_Click");
		XamlScope.Wire(XamlScope.Find(this, "StopButton"), "Click", this, "StopButton_Click");
		XamlScope.Wire(XamlScope.Find(this, "CleanLogsButton"), "Click", this, "CleanLogs_Click");
		XamlScope.Wire(this, "SizeChanged", this, "Page_SizeChanged");
		XamlScope.Wire(XamlScope.Find(this, "GoHomeButton"), "Click", this, "GoHome_Click");
		XamlScope.Wire(XamlScope.Find(this, "StartButton"), "Click", this, "StartButton_Click");
		XamlScope.Wire(XamlScope.Find(this, "PclMoreLinkButton"), "Click", this, "PclMoreLink_Click");
		XamlScope.Wire(XamlScope.Find(this, "PclFindButton"), "Click", this, "PclFind_Click");
		XamlScope.Wire(XamlScope.Find(this, "OpenCaptureDirButton"), "Click", this, "OpenCaptureDir_Click");
		XamlScope.Wire(XamlScope.Find(this, "OneClickStartButton"), "Click", this, "OneClickStart_Click");
		XamlScope.Wire(XamlScope.Find(this, "PclBrowseButton"), "Click", this, "PclBrowse_Click");
		XamlScope.Wire(XamlScope.Find(this, "PclCopyCptdButton"), "Click", this, "PclCopyCptd_Click");
		XamlScope.Wire(XamlScope.Find(this, "StopAllButton"), "Click", this, "StopAllButton_Click");
		XamlScope.Wire(XamlScope.Find(this, "PclModsButton"), "Click", this, "PclMods_Click");
		XamlScope.Wire(XamlScope.Find(this, "ListenPortBox"), "LostFocus", this, "PortBox_LostFocus");
		XamlScope.Wire(XamlScope.Find(this, "RestartButton"), "Click", this, "RestartButton_Click");
		XamlScope.Wire(XamlScope.Find(this, "PclAutoLaunchCheck"), "Checked", this, "PclOption_Changed");
		XamlScope.Wire(XamlScope.Find(this, "PclAutoLaunchCheck"), "Unchecked", this, "PclOption_Changed");
		XamlScope.Wire(XamlScope.Find(this, "PclAutoStartCheck"), "Checked", this, "PclOption_Changed");
		XamlScope.Wire(XamlScope.Find(this, "PclAutoStartCheck"), "Unchecked", this, "PclOption_Changed");
	}

	[GeneratedCode("Microsoft.UI.Xaml.Markup.Compiler", " 3.0.0.2509")]
	[DebuggerNonUserCode]
	public void Connect(int connectionId, object target)
	{
	}
}
