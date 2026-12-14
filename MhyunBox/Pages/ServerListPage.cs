using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MhyunBox.Services;
using MhyunBox.Services.BjdProxy;
using MhyunBox.Settings;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;
using Windows.UI;

namespace MhyunBox.Pages;

public sealed partial class ServerListPage : Page
{
	private readonly DispatcherQueue _queue;

	private ComboBox _accountBox = null;

	private TextBox _searchBox = null;

	private Button _refreshBtn = null;

	private Button _moreBtn = null;

	private Button _clearCacheBtn = null;

	private TextBlock _statusText = null;

	private GridView _grid = null;

	private readonly List<NeteaseServerListService.NetGameSummary> _items = new List<NeteaseServerListService.NetGameSummary>();

	private int _offset;

	private const int PageSize = 50;

	private bool _loading;

	private CancellationTokenSource? _cts;

	private int _coverRecovering;

	private static readonly SemaphoreSlim CoverFetchGate = new SemaphoreSlim(4, 4);

	public ServerListPage()
	{
		_queue = DispatcherQueue.GetForCurrentThread();
		BuildUi();
		Loaded += delegate
		{
			RebuildAccountOptions();
			if (_grid.Items.Count == 0)
			{
				LoadCacheIntoGrid();
			}
			else
			{
				ApplyFilter();
			}
			if (_items.Count == 0 && !_loading && SelectedAccount() != null)
			{
				LoadAsync(reset: true);
			}
		};
	}

	private static Brush? ThemeBrush(string key)
	{
		return ThemeHelper.Resolve(key);
	}

	private void BuildUi()
	{
		ScrollViewer root = new ScrollViewer
		{
			VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
			Padding = new Thickness(24.0, 16.0, 24.0, 24.0)
		};
		StackPanel panel = new StackPanel
		{
			Spacing = 14.0,
			MaxWidth = 1160.0,
			HorizontalAlignment = HorizontalAlignment.Stretch
		};
		panel.Children.Add(new StackPanel
		{
			Spacing = 2.0,
			Children = 
			{
				(UIElement)new TextBlock
				{
					Text = "服务器列表",
					FontSize = 22.0,
					FontWeight = FontWeights.SemiBold
				},
				(UIElement)new TextBlock
				{
					Text = "自动发现网易入口下账号可用的全部服务器；点选卡片解析进入地址后，可一键添加为服务器预设。",
					FontSize = 12.0,
					Opacity = 0.7,
					TextWrapping = TextWrapping.Wrap
				}
			}
		});
		panel.Children.Add(BuildControlCard());
		_grid = new GridView
		{
			IsItemClickEnabled = false,
			SelectionMode = ListViewSelectionMode.None,
			Padding = new Thickness(0.0),
			Margin = new Thickness(0.0, 0.0, 0.0, 8.0)
		};
		panel.Children.Add(_grid);
		Grid bottom = new Grid();
		bottom.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = new GridLength(1.0, GridUnitType.Star)
		});
		bottom.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = GridLength.Auto
		});
		bottom.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = GridLength.Auto
		});
		_statusText = new TextBlock
		{
			FontSize = 12.0,
			Opacity = 0.7,
			VerticalAlignment = VerticalAlignment.Center,
			TextWrapping = TextWrapping.Wrap
		};
		Grid.SetColumn(_statusText, 0);
		_moreBtn = new Button
		{
			Content = "加载更多",
			Padding = new Thickness(18.0, 8.0, 18.0, 8.0),
			Margin = new Thickness(0.0, 0.0, 8.0, 0.0),
			Visibility = Visibility.Collapsed
		};
		_moreBtn.Click += More_Click;
		Grid.SetColumn(_moreBtn, 1);
		_clearCacheBtn = new Button
		{
			Content = "清空缓存",
			Padding = new Thickness(18.0, 8.0, 18.0, 8.0)
		};
		_clearCacheBtn.Click += ClearCache_Click;
		Grid.SetColumn(_clearCacheBtn, 2);
		bottom.Children.Add(_statusText);
		bottom.Children.Add(_moreBtn);
		bottom.Children.Add(_clearCacheBtn);
		panel.Children.Add(bottom);
		root.Content = panel;
		Content = root;
	}

	private FrameworkElement BuildControlCard()
	{
		_accountBox = new ComboBox
		{
			MinWidth = 220.0,
			PlaceholderText = "选择网易账号",
			FontSize = 13.0
		};
		ThemeHelper.SolidComboPopup(_accountBox);
		_accountBox.SelectionChanged += delegate
		{
			if (_items.Count > 0)
			{
				ApplyFilter();
			}
		};
		_refreshBtn = new Button
		{
			Content = "加载服务器列表",
			Padding = new Thickness(18.0, 8.0, 18.0, 8.0),
			FontSize = 13.0
		};
		_refreshBtn.Click += Refresh_Click;
		_searchBox = new TextBox
		{
			PlaceholderText = "搜索服务器名 / 服务器号",
			MinWidth = 230.0,
			FontSize = 13.0
		};
		_searchBox.TextChanged += delegate
		{
			ApplyFilter();
		};
		StackPanel row = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Spacing = 10.0
		};
		row.Children.Add(_accountBox);
		row.Children.Add(_refreshBtn);
		row.Children.Add(_searchBox);
		StackPanel card = new StackPanel
		{
			Spacing = 8.0
		};
		card.Children.Add(row);
		return new Border
		{
			Background = ThemeBrush("CardBackgroundFillColorDefaultBrush"),
			BorderBrush = ThemeBrush("CardStrokeColorDefaultBrush"),
			BorderThickness = new Thickness(1.0),
			CornerRadius = new CornerRadius(12.0),
			Padding = new Thickness(16.0, 12.0, 16.0, 12.0),
			Child = card
		};
	}

	private void RebuildAccountOptions()
	{
		try
		{
			_accountBox.Items.Clear();
			List<AccountStore.LocalAccount> accounts = AccountStore.All.Where((AccountStore.LocalAccount localAccount) => (!string.IsNullOrWhiteSpace(localAccount.EntityId) && !string.IsNullOrWhiteSpace(localAccount.Token)) || !string.IsNullOrWhiteSpace(localAccount.CookieJson)).ToList();
			if (accounts.Count == 0)
			{
				_statusText.Text = "尚未绑定网易账号：请先到「账号绑定」页登录后再加载服务器列表。";
				return;
			}
			AccountStore.LocalAccount current = AccountStore.Current;
			int selectIndex = -1;
			for (int i = 0; i < accounts.Count; i++)
			{
				AccountStore.LocalAccount a = accounts[i];
				_accountBox.Items.Add(new ComboBoxItem
				{
					Content = AccountLabel(a),
					Tag = a
				});
				if (current != null && string.Equals(a.Channel, current.Channel, StringComparison.Ordinal) && string.Equals(a.Account, current.Account, StringComparison.Ordinal))
				{
					selectIndex = i;
				}
			}
			_accountBox.SelectedIndex = ((selectIndex >= 0) ? selectIndex : 0);
		}
		catch (Exception ex)
		{
			LogHelper.DebugError(ex, "[服务器列表] 账号列表构建失败");
		}
	}

	private static string AccountLabel(AccountStore.LocalAccount a)
	{
		string text = (string.IsNullOrWhiteSpace(a.Nickname) ? (a.Account ?? "") : a.Nickname);
		return "[" + a.Channel + "] " + text;
	}

	private AccountStore.LocalAccount? SelectedAccount()
	{
		return (_accountBox.SelectedItem as ComboBoxItem)?.Tag as AccountStore.LocalAccount;
	}

	private async Task<AccountStore.LocalAccount?> RecoverSessionAsync(AccountStore.LocalAccount stale)
	{
		try
		{
			if (SettingsManager.Instance.CompatNeteaseLauncher)
			{
				LogHelper.Log("[会话恢复] code=22 会话被顶，但兼容网易发烧启动器已开启，不自动重登（避免顶回官方会话）");
				MainWindow.Instance?.ShowToast("会话被其他登录占用（兼容模式已让出优先级）。可到账号绑定页手动重登，或关闭该模式后自动抢回。", false);
				return null;
			}
			LogHelper.Log($"[会话恢复] code=22 会话被顶，自动重登 {stale.Channel}/{AccountStore.Mask(stale.Account)}…");
			MainWindow.Instance?.ShowToast("检测到会话被其他登录顶掉（官方启动器在线？），正在自动重登…", false);
			bool ok = await AccountAutoLoginService.ReloginAsync(stale);
			AccountStore.ReloadFromStore();
			RebuildAccountOptions();
			if (!ok)
			{
				LogHelper.Log("[会话恢复] 自动重登失败: " + AccountAutoLoginService.LastReloginMessage);
				return null;
			}
			AccountStore.LocalAccount fresh = AccountStore.All.FirstOrDefault((AccountStore.LocalAccount a) => string.Equals(a.Channel, stale.Channel, StringComparison.Ordinal) && string.Equals(a.Account, stale.Account, StringComparison.Ordinal));
			if (fresh != null)
			{
				LogHelper.Log($"[会话恢复] 自动重登成功，新 token 长度 {fresh.Token.Length}，EntityId {fresh.EntityId}");
			}
			return fresh;
		}
		catch (Exception ex)
		{
			Exception ex2 = ex;
			LogHelper.Log("[会话恢复] 自动重登异常: " + ex2.Message);
			return null;
		}
	}

	private async Task HandleCoverSessionKickedAsync()
	{
		if (Interlocked.Exchange(ref _coverRecovering, 1) == 1)
		{
			return;
		}
		try
		{
			AccountStore.LocalAccount acc = SelectedAccount();
			if (acc != null && await RecoverSessionAsync(acc) != null)
			{
				ApplyFilter();
			}
		}
		catch (Exception ex)
		{
			Exception ex2 = ex;
			LogHelper.Log("[会话恢复] 封面重试异常: " + ex2.Message);
		}
		finally
		{
			Interlocked.Exchange(ref _coverRecovering, 0);
		}
	}

	private void LoadCacheIntoGrid()
	{
		List<NeteaseServerListService.NetGameSummary> cache = NeteaseServerListService.LoadCache();
		if (cache.Count > 0)
		{
			_items.Clear();
			_items.AddRange(cache);
			_offset = _items.Count;
			ApplyFilter();
			_statusText.Text = "已加载本地缓存 " + cache.Count + " 个服务器（点击「加载服务器列表」获取最新）。";
		}
	}

	private async void Refresh_Click(object sender, RoutedEventArgs e)
	{
		await LoadAsync(reset: true);
	}

	private async void More_Click(object sender, RoutedEventArgs e)
	{
		await LoadAsync(reset: false);
	}

	private async Task LoadAsync(bool reset)
	{
		if (_loading)
		{
			return;
		}
		AccountStore.LocalAccount account = SelectedAccount();
		if (account == null)
		{
			MainWindow.Instance?.ShowToast("请先选择已登录的网易账号（或到「账号绑定」页登录）", false);
			return;
		}
		_cts?.Cancel();
		_cts = new CancellationTokenSource();
		CancellationToken ct = _cts.Token;
		_loading = true;
		_refreshBtn.IsEnabled = false;
		_moreBtn.IsEnabled = false;
		int offset = ((!reset) ? _offset : 0);
		SetStatus(reset ? "正在加载服务器列表…" : "正在加载更多…");
		try
		{
			List<NeteaseServerListService.NetGameSummary> list;
			try
			{
				list = await NeteaseServerListService.ListServersAsync(account.EntityId, account.Token, offset, 50, null, ct);
			}
			catch (NeteaseRoleService.NeteaseSessionKickedException ex)
			{
				SetStatus("会话被其他登录顶掉，正在自动重登…");
				AccountStore.LocalAccount fresh = await RecoverSessionAsync(account);
				if (fresh == null)
				{
					SetStatus("会话失效且自动重登失败：" + ex.Message + "。请到「账号绑定」页重新登录该账号（并退出官方启动器）。");
					return;
				}
				account = fresh;
				list = await NeteaseServerListService.ListServersAsync(account.EntityId, account.Token, offset, 50, null, ct);
			}
			if (reset)
			{
				_items.Clear();
			}
			int added = 0;
			foreach (NeteaseServerListService.NetGameSummary item in list)
			{
				if (!_items.Any((NeteaseServerListService.NetGameSummary x) => string.Equals(x.EntityId, item.EntityId, StringComparison.Ordinal)))
				{
					_items.Add(item);
					added++;
				}
			}
			_offset = offset + list.Count;
			NeteaseServerListService.SaveCache(_items);
			ApplyFilter();
			SetStatus("共 " + _items.Count + " 个服务器（本次新增 " + added + "）。点选卡片解析地址并添加预设。");
			_moreBtn.Visibility = ((list.Count < 50) ? Visibility.Collapsed : Visibility.Visible);
			MainWindow.Instance?.ShowToast("服务器列表加载成功，共 " + _items.Count + " 个", true);
		}
		catch (OperationCanceledException)
		{
		}
		catch (Exception ex3)
		{
			Exception ex4 = ex3;
			SetStatus("加载失败：" + ex4.Message);
			MainWindow.Instance?.ShowToast("服务器列表加载失败：" + ex4.Message, false);
		}
		finally
		{
			_loading = false;
			_refreshBtn.IsEnabled = true;
			_moreBtn.IsEnabled = true;
		}
	}

	private void ClearCache_Click(object sender, RoutedEventArgs e)
	{
		_items.Clear();
		_offset = 0;
		_grid.Items.Clear();
		NeteaseServerListService.SaveCache(_items);
		SetStatus("缓存已清空。");
	}

	private void ApplyFilter()
	{
		string keyword = _searchBox?.Text?.Trim() ?? "";
		List<NeteaseServerListService.NetGameSummary> list = _items;
		if (!string.IsNullOrWhiteSpace(keyword))
		{
			list = list.Where((NeteaseServerListService.NetGameSummary s) => s.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase) || s.EntityId.Contains(keyword, StringComparison.OrdinalIgnoreCase)).ToList();
		}
		_grid.Items.Clear();
		foreach (NeteaseServerListService.NetGameSummary item in list)
		{
			_grid.Items.Add(BuildCard(item));
		}
		if (list.Count == 0)
		{
			SetStatus(string.IsNullOrWhiteSpace(keyword) ? "暂无数据，请点击「加载服务器列表」。" : ("无匹配 \"" + keyword + "\" 的服务器。"));
		}
	}

	private void SetStatus(string text)
	{
		if (_statusText != null)
		{
			_statusText.Text = text;
		}
	}

	private static async Task LoadCardImageAsync(Image image, Border host, string url)
	{
		try
		{
			byte[] data = await NeteaseServerListService.DownloadImageAsync(url);
			if (data == null || data.Length == 0)
			{
				return;
			}
			BitmapImage bitmap = new BitmapImage
			{
				DecodePixelWidth = 480
			};
			using MemoryStream ms = new MemoryStream(data);
			await bitmap.SetSourceAsync(ms.AsRandomAccessStream());
			if (host.Parent == null || (object)host.Child != image)
			{
				return;
			}
			image.Source = bitmap;
			image.Opacity = 1.0;
		}
		catch
		{
		}
	}

	private async Task LoadCoverLazyAsync(Image image, Border host, NeteaseServerListService.NetGameSummary item)
	{
		try
		{
			await Task.Yield();
			AccountStore.LocalAccount account = SelectedAccount();
			if (account == null)
			{
				LogHelper.Log("[服务器列表] 封面懒加载跳过 item=" + item.EntityId + "（当前未选择账号）");
				return;
			}
			if (host.Parent == null || (object)host.Child != image)
			{
				LogHelper.Log("[服务器列表] 封面懒加载跳过 item=" + item.EntityId + "（卡片已回收）");
				return;
			}
			await CoverFetchGate.WaitAsync();
			string url;
			try
			{
				url = await NeteaseServerListService.GetCoverUrlAsync(account.EntityId, account.Token, item.EntityId);
			}
			catch (NeteaseRoleService.NeteaseSessionKickedException)
			{
				HandleCoverSessionKickedAsync();
				return;
			}
			finally
			{
				CoverFetchGate.Release();
			}
			if (string.IsNullOrWhiteSpace(url))
			{
				LogHelper.Log("[服务器列表] 封面懒加载未取到图 item=" + item.EntityId);
			}
			else if (!(host.Parent == null) && (object)host.Child == image)
			{
				item.CoverUrl = url;
				await LoadCardImageAsync(image, host, url);
				NeteaseServerListService.SaveCache(_items);
			}
		}
		catch (Exception ex2)
		{
			Exception ex3 = ex2;
			LogHelper.Log("[服务器列表] 封面懒加载异常 item=" + item.EntityId + " => " + ex3.Message);
		}
	}

	private FrameworkElement BuildCard(NeteaseServerListService.NetGameSummary item)
	{
		long gameId = ParseGameId(item.EntityId);
		bool added = ServerPresets.ContainsGameId(gameId);
		StackPanel content = new StackPanel
		{
			Spacing = 8.0
		};
		Border imageBorder = new Border
		{
			Height = 104.0,
			CornerRadius = new CornerRadius(10.0),
			Background = (ThemeBrush("ControlFillColorDefaultBrush") ?? new SolidColorBrush(Color.FromArgb(24, 128, 128, 128))),
			Clip = new RectangleGeometry
			{
				Rect = new Rect(0.0, 0.0, 1000.0, 104.0)
			},
			Child = new TextBlock
			{
				Text = (((item.Name ?? "?").Length > 0) ? item.Name.Substring(0, 1) : "?"),
				FontSize = 32.0,
				FontWeight = FontWeights.SemiBold,
				HorizontalAlignment = HorizontalAlignment.Center,
				VerticalAlignment = VerticalAlignment.Center,
				Opacity = 0.5
			}
		};
		if (!string.IsNullOrWhiteSpace(item.CoverUrl) || !string.IsNullOrWhiteSpace(item.TitleImageUrl))
		{
			try
			{
				Image image = (Image)(imageBorder.Child = new Image
				{
					Stretch = Stretch.UniformToFill,
					HorizontalAlignment = HorizontalAlignment.Stretch,
					VerticalAlignment = VerticalAlignment.Center
				});
				string url = ((!string.IsNullOrWhiteSpace(item.TitleImageUrl)) ? item.TitleImageUrl : item.CoverUrl);
				if (!string.IsNullOrWhiteSpace(url))
				{
					LoadCardImageAsync(image, imageBorder, url);
				}
				else
				{
					LoadCoverLazyAsync(image, imageBorder, item);
				}
			}
			catch
			{
			}
		}
		else
		{
			try
			{
				Image image2 = (Image)(imageBorder.Child = new Image
				{
					Stretch = Stretch.UniformToFill,
					HorizontalAlignment = HorizontalAlignment.Stretch,
					VerticalAlignment = VerticalAlignment.Center,
					Opacity = 0.0
				});
				LoadCoverLazyAsync(image2, imageBorder, item);
			}
			catch
			{
			}
		}
		content.Children.Add(imageBorder);
		content.Children.Add(new TextBlock
		{
			Text = (item.Name ?? "未命名服务器"),
			FontSize = 14.0,
			FontWeight = FontWeights.SemiBold,
			TextTrimming = TextTrimming.CharacterEllipsis,
			TextWrapping = TextWrapping.Wrap,
			MaxLines = 2
		});
		StackPanel meta = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Spacing = 8.0
		};
		meta.Children.Add(new TextBlock
		{
			Text = "号 " + item.EntityId,
			FontSize = 11.0,
			Opacity = 0.65,
			FontFamily = new FontFamily("Consolas")
		});
		meta.Children.Add(new TextBlock
		{
			Text = "· 在线 " + (string.IsNullOrWhiteSpace(item.OnlineCount) ? "0" : item.OnlineCount),
			FontSize = 11.0,
			Opacity = 0.65
		});
		content.Children.Add(meta);
		Border badge = new Border
		{
			CornerRadius = new CornerRadius(8.0),
			Padding = new Thickness(8.0, 2.0, 8.0, 2.0),
			HorizontalAlignment = HorizontalAlignment.Left,
			Background = new SolidColorBrush(added ? Color.FromArgb(38, 56, 158, 13) : Color.FromArgb(28, 150, 150, 150)),
			Child = new TextBlock
			{
				Text = (added ? "✓ 已添加为预设" : "未添加"),
				FontSize = 11.0,
				FontWeight = FontWeights.SemiBold,
				Foreground = new SolidColorBrush(added ? Color.FromArgb(byte.MaxValue, 56, 158, 13) : Color.FromArgb(byte.MaxValue, 150, 150, 150))
			}
		};
		content.Children.Add(badge);
		ServerPreset existingPreset = null;
		if (added)
		{
			foreach (ServerPreset p in ServerPresets.All)
			{
				if (p.GameId == gameId)
				{
					existingPreset = p;
					break;
				}
			}
		}
		bool builtin = existingPreset != null && ServerPresets.IsBuiltin(existingPreset);
		Button actionBtn = new Button
		{
			Content = ((!added) ? "＋ 添加为服务器预设" : (builtin ? "内置预设（不可移除）" : "移除服务器预设")),
			FontSize = 12.5,
			FontWeight = FontWeights.SemiBold,
			Padding = new Thickness(10.0, 7.0, 10.0, 7.0),
			HorizontalAlignment = HorizontalAlignment.Stretch,
			HorizontalContentAlignment = HorizontalAlignment.Center,
			MinWidth = 0.0,
			IsEnabled = !builtin
		};
		Button element = actionBtn;
		string value;
		if (added)
		{
			value = (builtin ? "内置默认预设不可删除" : "从预设列表中移除该服务器，之后可重新添加");
		}
		else
		{
			value = "解析进入地址并添加为服务器预设，之后可在代理启动页直接选用";
		}
		ToolTipService.SetToolTip(element, value);
		HyperlinkButton detailBtn = new HyperlinkButton
		{
			Content = "查看详情 / 简介",
			FontSize = 11.5,
			Padding = new Thickness(2.0),
			MinWidth = 0.0,
			MinHeight = 0.0,
			HorizontalAlignment = HorizontalAlignment.Center
		};
		Button rolesBtn = new Button
		{
			Content = "\ud83d\udc65 角色管理",
			FontSize = 12.0,
			FontWeight = FontWeights.SemiBold,
			Padding = new Thickness(10.0, 6.0, 10.0, 6.0),
			HorizontalAlignment = HorizontalAlignment.Stretch,
			HorizontalContentAlignment = HorizontalAlignment.Center,
			MinWidth = 0.0
		};
		ToolTipService.SetToolTip(rolesBtn, "查看该账号在此服务器的角色列表，可创建、删除（30 天冷静期）或撤回删除角色");
		Border card = new Border
		{
			Background = ThemeBrush("CardBackgroundFillColorDefaultBrush"),
			BorderBrush = ThemeBrush("CardStrokeColorDefaultBrush"),
			BorderThickness = new Thickness(1.0),
			CornerRadius = new CornerRadius(14.0),
			Padding = new Thickness(12.0),
			Width = 232.0,
			Tag = item,
			Child = content
		};
		actionBtn.Click += async delegate
		{
			actionBtn.IsEnabled = false;
			try
			{
				if (added)
				{
					await RemovePresetAsync(item, gameId, card);
				}
				else
				{
					await AddPresetAsync(item, gameId, actionBtn);
				}
			}
			finally
			{
				actionBtn.IsEnabled = !builtin;
			}
		};
		detailBtn.Click += async delegate
		{
			await ShowDetailAsync(item);
		};
		rolesBtn.Click += async delegate
		{
			await ShowRolesDialogAsync(item);
		};
		StackPanel actions = new StackPanel
		{
			Spacing = 4.0
		};
		actions.Children.Add(actionBtn);
		actions.Children.Add(rolesBtn);
		actions.Children.Add(detailBtn);
		content.Children.Add(actions);
		return card;
	}

	private async Task AddPresetAsync(NeteaseServerListService.NetGameSummary item, long gameId, Button actionBtn)
	{
		AccountStore.LocalAccount account = SelectedAccount();
		if (account == null)
		{
			MainWindow.Instance?.ShowToast("请先在上方选择一个已登录的网易账号（或到「账号绑定」页登录）", false);
			return;
		}
		string original = (actionBtn.Content as string) ?? "";
		actionBtn.Content = "解析地址中…";
		SetStatus("正在解析「" + item.Name + "」的进入地址…");
		NeteaseServerListService.ServerAddressInfo info;
		try
		{
			info = await NeteaseServerListService.ResolveAddressAsync(account.EntityId, account.Token, item.EntityId);
		}
		catch (Exception ex)
		{
			actionBtn.Content = original;
			SetStatus("解析失败：" + ex.Message);
			MainWindow.Instance?.ShowToast("解析进入地址失败：" + ex.Message, false);
			return;
		}
		actionBtn.Content = original;
		if (!info.Ok)
		{
			SetStatus("「" + item.Name + "」" + info.Message);
			MainWindow.Instance?.ShowToast("无法添加「" + item.Name + "」：" + info.Message, false);
			return;
		}
		bool flag = BjdGate.IsBjd(gameId);
		bool flag2 = flag;
		if (flag2)
		{
			flag2 = !(await ShowBjdAgreementAsync());
		}
		if (flag2)
		{
			SetStatus("已取消添加（未通过责任协议书）");
			return;
		}
		ServerPreset preset = ServerPresets.RegisterDiscovered(item.Name, info.Ip, info.Port, gameId);
		if (preset == null)
		{
			MainWindow.Instance?.ShowToast("该服务器已在预设列表中", false);
		}
		else
		{
			MainWindow.Instance?.ShowToast("已添加「" + preset.Name + "」(" + preset.Host + ":" + preset.Port + ")，可在代理启动页选择", true);
			SetStatus("已添加预设：" + preset.Name + " " + preset.Host + ":" + preset.Port);
		}
		ApplyFilter();
	}

	private async Task<bool> ShowBjdAgreementAsync()
	{
		TextBox input = new TextBox
		{
			PlaceholderText = "在此输入：我保证与接受且自愿承担风险",
			AcceptsReturn = false
		};
		StackPanel body = new StackPanel
		{
			Spacing = 8.0,
			MinWidth = 400.0
		};
		body.Children.Add(new TextBlock
		{
			Text = "添加此服务器游玩时我保证以下几点:",
			FontSize = 14.0,
			FontWeight = FontWeights.SemiBold,
			TextWrapping = TextWrapping.Wrap
		});
		string[] clauses = new string[6] { "1.坚决拥护MhyUnBox，不二次售卖，煽动舆情等", "2.不以此额外制作外挂，利用漏洞等去损害他人利益以及破坏他人正常游玩体验", "3.使用此产品进入此服务器后同意服务器协议且保证绝不利用外挂，注入等方式去满足私欲而去破坏他人体验", "4.以上内容如遭到个人财产及作者被告对于事件大小均由自主承担所有费用与风险和过程(以下输入框写入:'我保证与接受且自愿承担风险')，在此不接受任何反驳以及游戏相关问题", "5.风险自担：因使用本工具导致的账号封禁、数据丢失、财产损失等一切后果由使用者自行承担，与作者无关", "6.授权可撤销：违反以上任一条款即视为自动放弃本工具的使用授权，作者有权拒绝提供任何支持与更新" };
		string[] array = clauses;
		foreach (string clause in array)
		{
			body.Children.Add(new TextBlock
			{
				Text = clause,
				FontSize = 13.0,
				TextWrapping = TextWrapping.Wrap
			});
		}
		RichTextBlock subtitle = new RichTextBlock
		{
			FontSize = 18.0,
			FontWeight = FontWeights.SemiBold,
			TextWrapping = TextWrapping.Wrap,
			Margin = new Thickness(0.0, 4.0, 0.0, 0.0)
		};
		TextBlock subtitleHint = new TextBlock
		{
			FontSize = 12.5,
			TextWrapping = TextWrapping.Wrap,
			Opacity = 0.85
		};
		body.Children.Add(new TextBlock
		{
			Text = "字幕核对（逐字显示，打错字会标红）",
			FontSize = 12.0,
			Opacity = 0.7
		});
		body.Children.Add(subtitle);
		body.Children.Add(subtitleHint);
		body.Children.Add(input);
		ContentDialog dialog = new ContentDialog
		{
			Title = "责任协议书",
			Content = body,
			PrimaryButtonText = "确认",
			CloseButtonText = "取消",
			IsPrimaryButtonEnabled = false,
			XamlRoot = XamlRoot
		};
		input.TextChanged += delegate
		{
			RefreshAgreementSubtitle();
		};
		RefreshAgreementSubtitle();
		bool agreed = await DialogGate.ShowAsync(dialog) == ContentDialogResult.Primary;
		if (agreed)
		{
			LogHelper.Log("[责任协议书] " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " | v11.0.7 | 用户已同意布吉岛责任协议书（确认文本校验通过）");
		}
		return agreed;
		void RefreshAgreementSubtitle()
		{
			string typed = input.Text ?? "";
			subtitle.Blocks.Clear();
			Paragraph paragraph = new Paragraph();
			int firstWrong = -1;
			for (int j = 0; j < "我保证与接受且自愿承担风险".Length; j++)
			{
				char expect = "我保证与接受且自愿承担风险"[j];
				bool has = j < typed.Length;
				char actual = (has ? typed[j] : '\0');
				bool ok = has && actual == expect;
				if (has && !ok && firstWrong < 0)
				{
					firstWrong = j;
				}
				Run run = new Run
				{
					Text = expect.ToString(),
					Foreground = new SolidColorBrush(ok ? Color.FromArgb(byte.MaxValue, 56, 158, 13) : (has ? Color.FromArgb(byte.MaxValue, 196, 43, 28) : Color.FromArgb(byte.MaxValue, 150, 150, 150)))
				};
				paragraph.Inlines.Add(run);
			}
			if (typed.Length > "我保证与接受且自愿承担风险".Length)
			{
				paragraph.Inlines.Add(new Run
				{
					Text = "〔多输入：" + typed.Substring("我保证与接受且自愿承担风险".Length) + "〕",
					Foreground = new SolidColorBrush(Color.FromArgb(byte.MaxValue, 196, 43, 28))
				});
			}
			subtitle.Blocks.Add(paragraph);
			if (typed.Length == 0)
			{
				subtitleHint.Text = "请按上面的文字逐字输入，输入到哪一位就核对到哪一位。";
				subtitleHint.Foreground = new SolidColorBrush(Color.FromArgb(byte.MaxValue, 150, 150, 150));
			}
			else if (firstWrong >= 0)
			{
				subtitleHint.Text = "打错字：第 " + (firstWrong + 1) + " 个字应为「" + "我保证与接受且自愿承担风险"[firstWrong] + "」，你输入的是「" + typed[firstWrong] + "」。";
				subtitleHint.Foreground = new SolidColorBrush(Color.FromArgb(byte.MaxValue, 196, 43, 28));
			}
			else if (typed.Length < "我保证与接受且自愿承担风险".Length)
			{
				subtitleHint.Text = "已输入 " + typed.Length + "/" + "我保证与接受且自愿承担风险".Length + " 个字，还差 " + ("我保证与接受且自愿承担风险".Length - typed.Length) + " 个。";
				subtitleHint.Foreground = new SolidColorBrush(Color.FromArgb(byte.MaxValue, 210, 150, 20));
			}
			else
			{
				subtitleHint.Text = "✓ 逐字校验通过，可以点「确认」。";
				subtitleHint.Foreground = new SolidColorBrush(Color.FromArgb(byte.MaxValue, 56, 158, 13));
			}
			dialog.IsPrimaryButtonEnabled = string.Equals(typed.Trim(), "我保证与接受且自愿承担风险", StringComparison.Ordinal);
		}
	}

	private async Task RemovePresetAsync(NeteaseServerListService.NetGameSummary item, long gameId, FrameworkElement card)
	{
		ServerPreset preset = null;
		foreach (ServerPreset p in ServerPresets.All)
		{
			if (p.GameId == gameId)
			{
				preset = p;
				break;
			}
		}
		if (preset == null)
		{
			ApplyFilter();
			return;
		}
		if (ServerPresets.IsBuiltin(preset))
		{
			MainWindow.Instance?.ShowToast("这是内置默认预设，不可删除", false);
			return;
		}
		StackPanel body = new StackPanel
		{
			Spacing = 8.0,
			MinWidth = 340.0
		};
		body.Children.Add(new TextBlock
		{
			Text = "确定移除服务器预设「" + preset.Name + "」？",
			FontSize = 14.0,
			FontWeight = FontWeights.SemiBold,
			TextWrapping = TextWrapping.Wrap
		});
		body.Children.Add(new TextBlock
		{
			Text = preset.Host + ":" + preset.Port,
			FontSize = 13.0,
			FontFamily = new FontFamily("Consolas"),
			Opacity = 0.8
		});
		body.Children.Add(new TextBlock
		{
			Text = "移除后该服务器不再出现在「代理启动 / 快速启动 / 更新客户端」的预设列表中，之后可从本列表重新添加。",
			FontSize = 12.0,
			Opacity = 0.7,
			TextWrapping = TextWrapping.Wrap
		});
		ContentDialog dialog = new ContentDialog
		{
			Title = "移除服务器预设",
			Content = body,
			PrimaryButtonText = "移除",
			CloseButtonText = "取消",
			DefaultButton = ContentDialogButton.Close,
			XamlRoot = XamlRoot,
			RequestedTheme = (MainWindow.Instance?.AppElementTheme ?? ElementTheme.Default)
		};
		if (await DialogGate.ShowAsync(dialog) == ContentDialogResult.Primary)
		{
			if (ServerPresets.Remove(preset))
			{
				MainWindow.Instance?.ShowToast("已移除预设「" + preset.Name + "」", true);
				ApplyFilter();
			}
			else
			{
				MainWindow.Instance?.ShowToast("移除失败，请重试", false);
			}
		}
	}

	private async Task SyncRolesToStoreAsync(AccountStore.LocalAccount account, NeteaseServerListService.NetGameSummary item)
	{
		try
		{
			List<NeteaseRoleService.RoleInfo> roles = await NeteaseRoleService.QueryRolesAsync(account.EntityId, account.Token, item.EntityId);
			if (roles.Count == 0)
			{
				long listGid = ParseGameId(item.EntityId);
				string itemName = (item.Name ?? "").Trim();
				foreach (ServerPreset p in ServerPresets.All)
				{
					if (p.IsPending || p.GameId <= 0 || p.GameId == listGid || (p.Name ?? "").Trim().Length == 0 || itemName.Length == 0)
					{
						continue;
					}
					string pn = p.Name.Trim();
					if (itemName.Contains(pn, StringComparison.OrdinalIgnoreCase) || pn.Contains(itemName, StringComparison.OrdinalIgnoreCase))
					{
						roles = await NeteaseRoleService.QueryRolesAsync(account.EntityId, account.Token, p.GameId.ToString());
						if (roles.Count > 0)
						{
							LogHelper.Log($"[角色同步] 列表条目 {item.EntityId} 无角色，改用同名预设「{p.Name}」GameId={p.GameId} 的角色集");
							break;
						}
					}
				}
			}
			long gameId = ParseGameId(item.EntityId);
			string key = item.Name ?? "";
			ServerPreset preset = ServerPresets.All.FirstOrDefault((ServerPreset serverPreset) => serverPreset.GameId == gameId && !serverPreset.IsPending);
			if (preset != null && !string.IsNullOrWhiteSpace(preset.Name))
			{
				key = preset.Name;
			}
			if (!string.IsNullOrWhiteSpace(key))
			{
				Dictionary<string, List<string>> serverRoles = new Dictionary<string, List<string>>(StringComparer.Ordinal) { [key] = (from r in roles
					select r.Name into n
					where !string.IsNullOrWhiteSpace(n)
					select n).ToList() };
				AccountStore.UpdateRoles(account.Channel, account.Account, serverRoles, replace: true);
				LogHelper.Log($"[角色同步] 服务器「{key}」最新角色({roles.Count}个)已回写账号树: " + string.Join(" / ", serverRoles[key]));
			}
		}
		catch (Exception ex)
		{
			Exception ex2 = ex;
			LogHelper.Log("[角色同步] 回写账号树失败（不影响角色操作本身）: " + ex2.Message);
		}
	}

	private async Task ShowRolesDialogAsync(NeteaseServerListService.NetGameSummary item)
	{
		AccountStore.LocalAccount account = SelectedAccount();
		if (account == null)
		{
			MainWindow.Instance?.ShowToast("请先在上方选择已登录的网易账号", false);
			return;
		}
		string gameId = item.EntityId;
		TextBlock status = new TextBlock
		{
			FontSize = 12.0,
			Opacity = 0.75,
			TextWrapping = TextWrapping.Wrap,
			Text = "正在加载角色列表…"
		};
		TextBlock summary = new TextBlock
		{
			FontSize = 12.0,
			Opacity = 0.7,
			TextWrapping = TextWrapping.Wrap,
			Text = "账号 [" + AccountLabel(account) + "] · 服务器号 " + gameId
		};
		ListView roleList = new ListView
		{
			SelectionMode = ListViewSelectionMode.Single,
			MaxHeight = 240.0,
			MinHeight = 60.0
		};
		TextBox nameBox = new TextBox
		{
			PlaceholderText = "输入新角色名（2-16 个字符）",
			MaxLength = 16,
			FontSize = 13.0
		};
		TextBlock confirmText = new TextBlock
		{
			FontSize = 13.0,
			FontWeight = FontWeights.SemiBold,
			TextWrapping = TextWrapping.Wrap
		};
		Button confirmCreateBtn = new Button
		{
			Content = "✓ 确认创建",
			FontSize = 12.5,
			Padding = new Thickness(12.0, 6.0, 12.0, 6.0)
		};
		Button cancelCreateBtn = new Button
		{
			Content = "返回",
			FontSize = 12.5,
			Padding = new Thickness(12.0, 6.0, 12.0, 6.0)
		};
		StackPanel confirmRow = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Spacing = 8.0,
			Visibility = Visibility.Collapsed
		};
		confirmRow.Children.Add(confirmText);
		confirmRow.Children.Add(confirmCreateBtn);
		confirmRow.Children.Add(cancelCreateBtn);
		Button doCreateBtn = new Button
		{
			Content = "✓ 下一步",
			FontSize = 12.5,
			Padding = new Thickness(12.0, 6.0, 12.0, 6.0)
		};
		Button backCreateBtn = new Button
		{
			Content = "取消",
			FontSize = 12.5,
			Padding = new Thickness(12.0, 6.0, 12.0, 6.0)
		};
		StackPanel createRow = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Spacing = 8.0,
			Visibility = Visibility.Collapsed
		};
		createRow.Children.Add(nameBox);
		createRow.Children.Add(doCreateBtn);
		createRow.Children.Add(backCreateBtn);
		Button createBtn = new Button
		{
			Content = "＋ 创建角色",
			FontSize = 12.5,
			Padding = new Thickness(12.0, 7.0, 12.0, 7.0)
		};
		Button deleteBtn = new Button
		{
			Content = "删除所选",
			FontSize = 12.5,
			Padding = new Thickness(12.0, 7.0, 12.0, 7.0)
		};
		Button restoreBtn = new Button
		{
			Content = "撤回删除",
			FontSize = 12.5,
			Padding = new Thickness(12.0, 7.0, 12.0, 7.0)
		};
		Button refreshBtn = new Button
		{
			Content = "刷新",
			FontSize = 12.5,
			Padding = new Thickness(12.0, 7.0, 12.0, 7.0)
		};
		StackPanel actionRow = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Spacing = 8.0
		};
		actionRow.Children.Add(createBtn);
		actionRow.Children.Add(deleteBtn);
		actionRow.Children.Add(restoreBtn);
		actionRow.Children.Add(refreshBtn);
		StackPanel body = new StackPanel
		{
			Spacing = 10.0,
			MinWidth = 420.0
		};
		body.Children.Add(summary);
		body.Children.Add(status);
		ScrollViewer listScroller = new ScrollViewer
		{
			MaxHeight = 260.0,
			VerticalScrollBarVisibility = ScrollBarVisibility.Auto
		};
		listScroller.Content = roleList;
		body.Children.Add(listScroller);
		body.Children.Add(actionRow);
		body.Children.Add(createRow);
		body.Children.Add(confirmRow);
		ContentDialog dialog = new ContentDialog
		{
			Title = "角色管理 · " + item.Name,
			Content = body,
			CloseButtonText = "关闭",
			XamlRoot = XamlRoot,
			RequestedTheme = (MainWindow.Instance?.AppElementTheme ?? ElementTheme.Default)
		};
		refreshBtn.Click += async delegate
		{
			await LoadRolesAsync();
		};
		createBtn.Click += delegate
		{
			nameBox.Text = "";
			ShowMainActions(show: false);
			confirmText.Text = "";
			nameBox.Focus(FocusState.Programmatic);
		};
		backCreateBtn.Click += delegate
		{
			ShowMainActions(show: true);
		};
		doCreateBtn.Click += delegate
		{
			string text = nameBox.Text.Trim();
			if (text.Length < 2)
			{
				status.Text = "角色名太短（至少 2 个字符）。";
			}
			else
			{
				createRow.Visibility = Visibility.Collapsed;
				confirmText.Text = "⚠ 确定在服务器「" + item.Name + "」创建角色「" + text + "」吗？（每个服务器的角色数量有限，请确认名称无误）";
				confirmRow.Visibility = Visibility.Visible;
			}
		};
		cancelCreateBtn.Click += delegate
		{
			ShowMainActions(show: true);
		};
		confirmCreateBtn.Click += async delegate
		{
			string name = nameBox.Text.Trim();
			confirmCreateBtn.IsEnabled = false;
			cancelCreateBtn.IsEnabled = false;
			status.Text = "正在创建角色「" + name + "」…";
			try
			{
				var (ok, message, _) = await NeteaseRoleService.CreateRoleAsync(account.EntityId, account.Token, gameId, name);
				status.Text = message;
				MainWindow.Instance?.ShowToast(message, ok);
				if (ok)
				{
					await SyncRolesToStoreAsync(account, item);
				}
			}
			catch (NeteaseRoleService.NeteaseSessionKickedException ex)
			{
				status.Text = "会话被其他登录顶掉，正在自动重登…";
				AccountStore.LocalAccount fresh = await RecoverSessionAsync(account);
				if (fresh != null)
				{
					account = fresh;
					(bool Ok, string Message, string? EntityId) retry = await NeteaseRoleService.CreateRoleAsync(account.EntityId, account.Token, gameId, name);
					status.Text = retry.Message;
					MainWindow.Instance?.ShowToast(retry.Message, retry.Ok);
					if (retry.Ok)
					{
						await SyncRolesToStoreAsync(account, item);
					}
				}
				else
				{
					status.Text = "创建失败：会话失效且自动重登失败（" + ex.Message + "）。请到「账号绑定」页重新登录该账号。";
				}
			}
			catch (Exception ex2)
			{
				Exception ex3 = ex2;
				status.Text = "创建异常：" + ex3.Message;
			}
			finally
			{
				confirmCreateBtn.IsEnabled = true;
				cancelCreateBtn.IsEnabled = true;
				ShowMainActions(show: true);
			}
			await LoadRolesAsync();
		};
		deleteBtn.Click += async delegate
		{
			NeteaseRoleService.RoleInfo role = SelectedRole();
			if (role == null)
			{
				status.Text = "请先在列表中选中一个角色再删除。";
			}
			else if (role.IsPendingDelete)
			{
				status.Text = "角色「" + role.Name + "」已处于删除冷静期，无需重复删除（可直接撤回）。";
			}
			else
			{
				deleteBtn.IsEnabled = false;
				status.Text = "正在删除角色「" + role.Name + "」…";
				try
				{
					var (ok, message) = await NeteaseRoleService.DeleteRoleAsync(account.EntityId, account.Token, role.EntityId);
					status.Text = message + "（30 天冷静期后正式删除，期间可撤回）";
					MainWindow.Instance?.ShowToast(message, ok);
					if (ok)
					{
						await SyncRolesToStoreAsync(account, item);
					}
				}
				catch (NeteaseRoleService.NeteaseSessionKickedException ex)
				{
					status.Text = "会话被其他登录顶掉，正在自动重登…";
					AccountStore.LocalAccount fresh = await RecoverSessionAsync(account);
					if (fresh != null)
					{
						account = fresh;
						(bool Ok, string Message) retry = await NeteaseRoleService.DeleteRoleAsync(account.EntityId, account.Token, role.EntityId);
						status.Text = retry.Message + "（30 天冷静期后正式删除，期间可撤回）";
						MainWindow.Instance?.ShowToast(retry.Message, retry.Ok);
						if (retry.Ok)
						{
							await SyncRolesToStoreAsync(account, item);
						}
					}
					else
					{
						status.Text = "删除失败：会话失效且自动重登失败（" + ex.Message + "）。请到「账号绑定」页重新登录该账号。";
					}
				}
				catch (Exception ex2)
				{
					Exception ex3 = ex2;
					status.Text = "删除异常：" + ex3.Message;
				}
				finally
				{
					deleteBtn.IsEnabled = true;
				}
				await LoadRolesAsync();
			}
		};
		restoreBtn.Click += async delegate
		{
			NeteaseRoleService.RoleInfo role = SelectedRole();
			if (role == null)
			{
				status.Text = "请先在列表中选中一个角色再撤回删除。";
			}
			else if (!role.IsPendingDelete)
			{
				status.Text = "角色「" + role.Name + "」不在删除冷静期内，无需撤回。";
			}
			else
			{
				restoreBtn.IsEnabled = false;
				status.Text = "正在撤回删除角色「" + role.Name + "」…";
				try
				{
					var (ok, message) = await NeteaseRoleService.CancelDeleteRoleAsync(account.EntityId, account.Token, role.EntityId);
					status.Text = message;
					MainWindow.Instance?.ShowToast(message, ok);
					if (ok)
					{
						await SyncRolesToStoreAsync(account, item);
					}
				}
				catch (NeteaseRoleService.NeteaseSessionKickedException ex)
				{
					status.Text = "会话被其他登录顶掉，正在自动重登…";
					AccountStore.LocalAccount fresh = await RecoverSessionAsync(account);
					if (fresh != null)
					{
						account = fresh;
						(bool Ok, string Message) retry = await NeteaseRoleService.CancelDeleteRoleAsync(account.EntityId, account.Token, role.EntityId);
						status.Text = retry.Message;
						MainWindow.Instance?.ShowToast(retry.Message, retry.Ok);
						if (retry.Ok)
						{
							await SyncRolesToStoreAsync(account, item);
						}
					}
					else
					{
						status.Text = "撤回失败：会话失效且自动重登失败（" + ex.Message + "）。请到「账号绑定」页重新登录该账号。";
					}
				}
				catch (Exception ex2)
				{
					Exception ex3 = ex2;
					status.Text = "撤回异常：" + ex3.Message;
				}
				finally
				{
					restoreBtn.IsEnabled = true;
				}
				await LoadRolesAsync();
			}
		};
		dialog.Closed += delegate
		{
			ApplyFilter();
		};
		Task load = LoadRolesAsync();
		await DialogGate.ShowAsync(dialog);
		await load;
		async Task LoadRolesAsync()
		{
			status.Text = "正在加载角色列表…";
			try
			{
				List<NeteaseRoleService.RoleInfo> roles = await NeteaseRoleService.QueryRolesAsync(account.EntityId, account.Token, gameId);
				string sourceNote = "";
				if (roles.Count == 0)
				{
					long listGid = ParseGameId(gameId);
					string itemName = (item.Name ?? "").Trim();
					foreach (ServerPreset p in ServerPresets.All)
					{
						if (!p.IsPending && p.GameId > 0 && p.GameId != listGid)
						{
							string pn = (p.Name ?? "").Trim();
							if (pn.Length != 0 && itemName.Length != 0 && (itemName.Contains(pn, StringComparison.OrdinalIgnoreCase) || pn.Contains(itemName, StringComparison.OrdinalIgnoreCase)))
							{
								LogHelper.Log($"[角色管理] 列表条目 {gameId} 无角色，尝试同名预设「{p.Name}」GameId={p.GameId}");
								foreach (NeteaseRoleService.RoleInfo r in await NeteaseRoleService.QueryRolesAsync(account.EntityId, account.Token, p.GameId.ToString()))
								{
									if (!roles.Any((NeteaseRoleService.RoleInfo x) => x.EntityId == r.EntityId))
									{
										roles.Add(r);
									}
								}
								if (roles.Count > 0)
								{
									sourceNote = "（角色来自同名服务器条目 " + p.GameId + "）";
									break;
								}
							}
						}
					}
				}
				roleList.Items.Clear();
				if (roles.Count == 0)
				{
					status.Text = "该账号在此服务器还没有角色，点「创建角色」新建一个。";
					return;
				}
				foreach (NeteaseRoleService.RoleInfo role in roles)
				{
					roleList.Items.Add(new StackPanel
					{
						Orientation = Orientation.Horizontal,
						Spacing = 8.0,
						Tag = role,
						Children = 
						{
							(UIElement)new TextBlock
							{
								Text = (role.IsPendingDelete ? ("\ud83d\uddd1 " + role.Name) : ("\ud83d\udc64 " + role.Name)),
								FontSize = 13.5,
								FontWeight = FontWeights.SemiBold
							},
							(UIElement)new TextBlock
							{
								Text = (role.IsPendingDelete ? "删除中·冷静期内可撤回" : ""),
								FontSize = 11.5,
								Opacity = 0.65,
								VerticalAlignment = VerticalAlignment.Center
							},
							(UIElement)new TextBlock
							{
								Text = "  id " + role.EntityId,
								FontSize = 11.0,
								Opacity = 0.5,
								FontFamily = new FontFamily("Consolas"),
								VerticalAlignment = VerticalAlignment.Center
							}
						}
					});
				}
				status.Text = "共 " + roles.Count + " 个角色" + sourceNote + "。删除为 30 天冷静期软删除，冷静期内可随时撤回。";
			}
			catch (OperationCanceledException)
			{
			}
			catch (NeteaseRoleService.NeteaseSessionKickedException ex2)
			{
				status.Text = "会话被其他登录顶掉（" + ex2.Message + "），正在自动重登…";
				AccountStore.LocalAccount fresh = await RecoverSessionAsync(account);
				if (fresh != null)
				{
					account = fresh;
					await LoadRolesAsync();
					return;
				}
				status.Text = "会话失效且自动重登失败：" + ex2.Message + "。请到「账号绑定」页重新登录该账号（并退出官方启动器）。";
			}
			catch (Exception ex3)
			{
				Exception ex4 = ex3;
				status.Text = "角色列表加载失败：" + ex4.Message;
			}
		}
		NeteaseRoleService.RoleInfo? SelectedRole()
		{
			return (roleList.SelectedItem as StackPanel)?.Tag as NeteaseRoleService.RoleInfo;
		}
		void ShowMainActions(bool show)
		{
			actionRow.Visibility = ((!show) ? Visibility.Collapsed : Visibility.Visible);
			createRow.Visibility = (show ? Visibility.Collapsed : Visibility.Visible);
			confirmRow.Visibility = Visibility.Collapsed;
		}
	}

	private static long ParseGameId(string entityId)
	{
		long v;
		return long.TryParse(entityId, out v) ? v : 0;
	}

	private async Task ShowDetailAsync(NeteaseServerListService.NetGameSummary item)
	{
		long gameId = ParseGameId(item.EntityId);
		AccountStore.LocalAccount account = SelectedAccount();
		if (account == null)
		{
			MainWindow.Instance?.ShowToast("请先选择已登录的网易账号", false);
			return;
		}
		SetStatus("正在解析「" + item.Name + "」的进入地址…");
		NeteaseServerListService.ServerAddressInfo info = await NeteaseServerListService.ResolveAddressAsync(account.EntityId, account.Token, item.EntityId);
		SetStatus(info.Ok ? ("「" + item.Name + "」进入地址：" + info.HostPort) : ("「" + item.Name + "」" + info.Message));
		StackPanel body = new StackPanel
		{
			Spacing = 8.0,
			MinWidth = 360.0
		};
		body.Children.Add(new TextBlock
		{
			Text = "服务器号：" + item.EntityId,
			FontSize = 12.0,
			Opacity = 0.8
		});
		if (info.Ok)
		{
			body.Children.Add(new TextBlock
			{
				Text = info.HostPort,
				FontSize = 20.0,
				FontWeight = FontWeights.SemiBold,
				FontFamily = new FontFamily("Consolas")
			});
			string meta = "";
			if (info.InWhitelist)
			{
				meta += "· 需要白名单 ";
			}
			if (info.GameStatus > 0)
			{
				meta = meta + "· 状态码 " + info.GameStatus + " ";
			}
			if (!string.IsNullOrWhiteSpace(meta))
			{
				body.Children.Add(new TextBlock
				{
					Text = meta.Trim(),
					FontSize = 12.0,
					Opacity = 0.8
				});
			}
		}
		else
		{
			body.Children.Add(new TextBlock
			{
				Text = info.Message,
				FontSize = 13.0,
				Foreground = new SolidColorBrush(Color.FromArgb(byte.MaxValue, 196, 43, 28))
			});
		}
		if (!string.IsNullOrWhiteSpace(item.BriefSummary))
		{
			body.Children.Add(new TextBlock
			{
				Text = item.BriefSummary,
				FontSize = 12.0,
				Opacity = 0.75,
				TextWrapping = TextWrapping.Wrap,
				MaxHeight = 90.0
			});
		}
		if (!string.IsNullOrWhiteSpace(info.Announcement))
		{
			ScrollViewer annScroller = new ScrollViewer
			{
				MaxHeight = 120.0,
				VerticalScrollBarVisibility = ScrollBarVisibility.Auto
			};
			annScroller.Content = new TextBlock
			{
				Text = info.Announcement,
				FontSize = 12.0,
				Opacity = 0.75,
				TextWrapping = TextWrapping.Wrap
			};
			body.Children.Add(annScroller);
		}
		body.Children.Add(new TextBlock
		{
			Text = "添加后可在「代理启动 / 快速启动」页像内置服务器一样选用。",
			FontSize = 11.0,
			Opacity = 0.6,
			TextWrapping = TextWrapping.Wrap
		});
		ContentDialog dialog = new ContentDialog
		{
			Title = item.Name,
			Content = body,
			CloseButtonText = "关闭",
			XamlRoot = XamlRoot
		};
		if (info.Ok && !ServerPresets.ContainsGameId(gameId))
		{
			dialog.PrimaryButtonText = "添加为服务器预设";
			dialog.PrimaryButtonCommand = null;
		}
		if (await DialogGate.ShowAsync(dialog) != ContentDialogResult.Primary || !info.Ok)
		{
			return;
		}
		bool flag = BjdGate.IsBjd(gameId);
		bool flag2 = flag;
		if (flag2)
		{
			flag2 = !(await ShowBjdAgreementAsync());
		}
		if (!flag2)
		{
			ServerPreset preset = ServerPresets.RegisterDiscovered(item.Name, info.Ip, info.Port, gameId);
			if (preset != null)
			{
				MainWindow.Instance?.ShowToast("已添加「" + preset.Name + "」(" + preset.Host + ":" + preset.Port + ")，可在代理启动页选择", true);
				ApplyFilter();
			}
			else
			{
				MainWindow.Instance?.ShowToast("该服务器已在预设列表中", false);
			}
		}
	}
}
