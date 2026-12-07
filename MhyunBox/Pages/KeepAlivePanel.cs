using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MhyunBox.Services;
using MhyunBox.Settings;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace MhyunBox.Pages;

/// <summary>
/// 设置页「脱维护保活（第二种方式）」卡片（代码后置构建，不依赖 XAML 编译）。
/// 调研证实沙盒能进服的净效果是「设备身份 + 会话缓存被隔离重置」而非换出口 IP。
/// 这里给两条独立路径：换登录节点保活 / 重置设备指纹保活，并支持自选各网易登录网关节点，
/// 绕开按环境拒绝的接入点（code=32 假维护）。
/// 原先放在账号绑定页，2026-12-07 按用户要求迁到设置页。
/// </summary>
public sealed class KeepAlivePanel : StackPanel
{
	private ComboBox _nodeCombo;
	private Button _switchNodeButton;
	private Button _resetFpButton;
	private TextBlock _statusText;
	private bool _loadingNodes;
	private bool _busy;

	public KeepAlivePanel()
	{
		Spacing = 10.0;
		Children.Add(new TextBlock
		{
			Text = "脱维护保活（第二种方式）",
			FontWeight = FontWeights.SemiBold
		});
		Children.Add(new TextBlock
		{
			Text = "登录报「地区维护 / code=32」且换网络无效时，说明是当前登录节点或设备指纹被按环境拒绝。"
				+ "沙盒包住官方启动器能进服，本质是重建了设备身份与会话缓存、并换了接入节点。下面两条路径可分别尝试。",
			FontSize = 12.0,
			Opacity = 0.7,
			TextWrapping = TextWrapping.Wrap,
			MaxWidth = 900.0
		});

		_nodeCombo = new ComboBox
		{
			Header = "登录节点（切节点保活前先选这里）",
			MinWidth = 300.0
		};
		ThemeHelper.SolidComboPopup(_nodeCombo);
		foreach (KeyValuePair<string, string> choice in NeteaseLogin.CoreNodeChoices)
		{
			_nodeCombo.Items.Add(new ComboBoxItem
			{
				Content = choice.Key,
				Tag = choice.Value
			});
		}
		_nodeCombo.SelectionChanged += NodeCombo_SelectionChanged;
		Children.Add(_nodeCombo);

		_switchNodeButton = new Button
		{
			Content = "① 换节点保活",
			MinWidth = 132.0,
			Margin = new Thickness(0.0, 2.0, 0.0, 2.0)
		};
		_switchNodeButton.Click += SwitchNode_Click;
		_resetFpButton = new Button
		{
			Content = "② 重置指纹保活",
			MinWidth = 132.0,
			Margin = new Thickness(0.0, 2.0, 0.0, 2.0)
		};
		_resetFpButton.Click += ResetFingerprint_Click;
		StackPanel buttons = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Spacing = 10.0
		};
		buttons.Children.Add(_switchNodeButton);
		buttons.Children.Add(_resetFpButton);
		Children.Add(buttons);

		// 提示文字独立一行放在按钮下方，不再挤在按钮右侧导致沉边/贴边。
		_statusText = new TextBlock
		{
			Text = "①保留设备指纹、只换节点并清会话；②重置设备指纹、保留当前节点。均需重新登录一次。",
			FontSize = 12.0,
			Opacity = 0.7,
			TextWrapping = TextWrapping.Wrap,
			MaxWidth = 900.0
		};
		Children.Add(_statusText);

		LoadSelectedNode();
	}

	private void NodeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
	{
		if (_loadingNodes)
		{
			return;
		}
		string node = (_nodeCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
		AppSettings settings = SettingsManager.Instance;
		settings.LoginCoreNode = node ?? "";
		SettingsManager.Save(settings);
		// 立即清缓存，让下次登录用新节点；无需重启程序。
		NeteaseLogin.ResetCoreEndpoints();
		LogHelper.Log("[保活] 登录节点已切换为：" + (string.IsNullOrWhiteSpace(node) ? "自动" : node));
	}

	private void LoadSelectedNode()
	{
		_loadingNodes = true;
		try
		{
			string node = SettingsManager.Instance.LoginCoreNode ?? "";
			ComboBoxItem match = _nodeCombo.Items.OfType<ComboBoxItem>()
				.FirstOrDefault((ComboBoxItem it) => string.Equals(it.Tag as string, node, StringComparison.OrdinalIgnoreCase));
			_nodeCombo.SelectedItem = match ?? _nodeCombo.Items[0];
		}
		finally
		{
			_loadingNodes = false;
		}
	}

	private async void SwitchNode_Click(object sender, RoutedEventArgs e)
	{
		await RunKeepAliveAsync(byResetFingerprint: false);
	}

	private async void ResetFingerprint_Click(object sender, RoutedEventArgs e)
	{
		await RunKeepAliveAsync(byResetFingerprint: true);
	}

	private void Toast(string message, bool ok, string title)
	{
		MainWindow.Instance?.ShowToast(title + "：" + message, ok);
	}

	/// <summary>
	/// 两种保活路径的共用执行：①换节点=保留设备指纹、只清会话（清节点缓存）；
	/// ②重置指纹=重生成设备身份并清会话。两者都逐个重登，间隔 2 秒避免并发触发风控。
	/// </summary>
	private async Task RunKeepAliveAsync(bool byResetFingerprint)
	{
		if (_busy)
		{
			Toast("当前正在执行登录操作，请稍后再试。", false, "脱维护保活");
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
			XamlRoot = XamlRoot,
			RequestedTheme = (MainWindow.Instance?.AppElementTheme ?? ElementTheme.Default)
		};
		if (await DialogGate.ShowAsync(confirm) != ContentDialogResult.Primary)
		{
			_statusText.Text = "已取消";
			return;
		}
		_busy = true;
		_switchNodeButton.IsEnabled = false;
		_resetFpButton.IsEnabled = false;
		_statusText.Text = "正在执行保活（" + pathName + "）…";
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
			_statusText.Text = result.Message;
			Toast(result.Message, result.Ok, pathName);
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
				_statusText.Text = "正在重新登录 " + AccountStore.Mask(acc.Account) + " …";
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
			_statusText.Text = summary;
			Toast(summary, failCount == 0, pathName);
		}
		catch (Exception ex)
		{
			LogHelper.LogError(ex, "[" + pathName + "] 执行失败");
			Toast("保活失败：" + ex.Message, false, pathName);
		}
		finally
		{
			foreach ((string channel, string account) in suspended)
			{
				AccountAutoLoginService.EndManualLogin(channel, account);
			}
			_busy = false;
			_switchNodeButton.IsEnabled = true;
			_resetFpButton.IsEnabled = true;
		}
	}
}
