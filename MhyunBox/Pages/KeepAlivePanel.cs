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
/// 设置页「账号登录环境」卡片（代码后置构建，不依赖 XAML 编译）。
/// 集中放置与登录环境相关的入口：兼容网易 / 代理流模式开关、登录节点自选、
/// 换节点保活 / 重置指纹保活 / 修复登录环境按钮。
/// 从账号绑定页迁来并重新排版（2026-12-07）。
/// </summary>
public sealed partial class KeepAlivePanel : StackPanel
{
	private ComboBox _nodeCombo;
	private ToggleSwitch _compatSwitch;
	private Button _switchNodeButton;
	private Button _resetFpButton;
	private Button _repairButton;
	private TextBlock _statusText;
	private bool _loadingNodes;
	private bool _busy;

	public KeepAlivePanel()
	{
		Spacing = 10.0;
		LogHelper.Force("[登录环境修复] 卡片构建开始");
		Children.Add(new TextBlock
		{
			Text = "登录环境修复",
			FontWeight = FontWeights.SemiBold
		});

		// 兼容网易开关 + 代理流模式开关（从账号绑定页迁来，同款横排）。
		_compatSwitch = new ToggleSwitch
		{
			OnContent = "兼容网易",
			OffContent = "不兼容网易",
			IsOn = SettingsManager.Instance.CompatNeteaseLauncher,
			Margin = new Thickness(0.0, 2.0, 0.0, 0.0)
		};
		ToolTipService.SetToolTip(_compatSwitch,
			"开启后 MhyunBox 不再自动重登/保活/重建会话（这些操作会顶掉官方启动器的同账号会话），"
			+ "只复用已保存的会话；需要换会话时请手动重新登录。"
			+ "关闭则回到脱盒自主模式：会话被顶时自动重登抢回，优先级高于官方启动器。");
		_compatSwitch.Toggled += CompatSwitch_Toggled;
		StackPanel switchRow = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Spacing = 24.0,
			Margin = new Thickness(0.0, 2.0, 0.0, 0.0)
		};
		switchRow.Children.Add(_compatSwitch);
		try
		{
			switchRow.Children.Add(SettingsPage.CreateProxyModeSelector(withHeader: false));
		}
		catch (Exception exMode)
		{
			LogHelper.DebugError(exMode, "[登录环境] 代理流模式开关构建失败");
		}
		// 2026-12-13：按用户要求加回"1.12.2 指纹"开关（图3 键位）。
		// 语义限定：仅对布吉岛 1.21.11 客户端的 join 指纹生效（BuildJoinProfile 的
		// BjdFingerprint1211 分支），1.12.2 机器人（失落世界/元素之诗）不受影响。
		ToggleSwitch fpSwitch = new ToggleSwitch
		{
			OnContent = "1.12.2 指纹开",
			OffContent = "1.12.2 指纹",
			IsOn = SettingsManager.Instance.BjdFingerprint1211,
			Margin = new Thickness(0.0, 2.0, 0.0, 0.0)
		};
		ToolTipService.SetToolTip(fpSwitch,
			"开启后，布吉岛 1.21.11 客户端的 join 指纹改用官方 1.21.11 真值（内存抓包实证）；\n"
			+ "关闭则沿用 1.12.2 历史指纹。该开关只影响布吉岛 1.21.11 客户端，不对 1.12.2 机器人生效。");
		fpSwitch.Toggled += (_, _) =>
		{
			SettingsManager.Instance.BjdFingerprint1211 = fpSwitch.IsOn;
			SettingsManager.Save(SettingsManager.Instance);
			LogHelper.Log("[登录环境] 布吉岛 1.21.11 指纹拟真 = " + fpSwitch.IsOn);
		};
		switchRow.Children.Add(fpSwitch);

		Children.Add(switchRow);

		// 原因（用户确认）：1.12.2 那套历史指纹值对布吉岛 1.21.11 没有意义 ——
		// 1.21.11 的 join 报文需要 GameVersion=1.21.11 / DatFileMd5 / BootstrapMd5 全部对齐官方真值，
		// 旧的 1.12.2 指纹只适用于 1.12.2 时代的失落世界/元素之诗，对布吉岛必然产生
		// 「Auth fail」/「会话校验失败」。保留开关只会让人误关。
		// 现在：布吉岛（BjdGate.GameId 命中）**强制**走 1.21.11 真值，其它预设维持原样，
		// 由 NeteaseAuthBridge.BuildJoinProfile 内部按预设判定，不再依赖设置项。
		//
		// 设置项 AppSettings.BjdFingerprint1211 仅为向后兼容保留（旧 settings.json 里可能有），
		// 不再出现在 UI，也不再被业务读取。

		// 登录节点自选
		_nodeCombo = new ComboBox
		{
			Header = "登录节点",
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

		// 三个操作按钮横排。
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
		_repairButton = new Button
		{
			Content = "修复登录环境",
			MinWidth = 132.0,
			Margin = new Thickness(0.0, 2.0, 0.0, 2.0)
		};
		_repairButton.Click += Repair_Click;
		StackPanel buttons = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Spacing = 10.0
		};
		buttons.Children.Add(_switchNodeButton);
		buttons.Children.Add(_resetFpButton);
		buttons.Children.Add(_repairButton);
		Children.Add(buttons);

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
		LogHelper.Force("[登录环境修复] 卡片构建完成（开关/节点/按钮/状态行全部就绪）");
	}

	private void CompatSwitch_Toggled(object sender, RoutedEventArgs e)
	{
		try
		{
			AppSettings settings = SettingsManager.Instance;
			settings.CompatNeteaseLauncher = _compatSwitch.IsOn;
			SettingsManager.Save(settings);
			if (_compatSwitch.IsOn)
			{
				NeteaseAuthBridge.ResetCompatCode10Relog();
			}
			LogHelper.Log("[登录环境] 兼容网易启动器 => " + (_compatSwitch.IsOn ? "开（让出会话优先级）" : "关（脱盒自主模式）"));
			Toast(_compatSwitch.IsOn ? "已开启兼容模式：不再自动重建会话，官方启动器不会被顶" : "已关闭兼容模式：脱盒自主模式，会话被顶时自动重登抢回", true, "兼容网易");
		}
		catch (Exception ex)
		{
			LogHelper.LogError(ex, "[登录环境] 切换兼容模式失败");
		}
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
		NeteaseLogin.ResetCoreEndpoints();
		LogHelper.Log("[登录环境] 登录节点已切换为：" + (string.IsNullOrWhiteSpace(node) ? "自动" : node));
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

	private async void Repair_Click(object sender, RoutedEventArgs e)
	{
		if (_busy)
		{
			Toast("当前正在执行登录操作，请稍后再试。", false, "修复登录环境");
			return;
		}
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
			XamlRoot = XamlRoot,
			RequestedTheme = (MainWindow.Instance?.AppElementTheme ?? ElementTheme.Default)
		};
		if (await DialogGate.ShowAsync(confirm) != ContentDialogResult.Primary)
		{
			_statusText.Text = "已取消修复登录环境";
			return;
		}
		LoginEnvironmentRepair.RepairResult result = await Task.Run(() => LoginEnvironmentRepair.Run(LogHelper.Force));
		NeteaseLogin.ResetCoreEndpoints();
		await RunRepairCoreAsync(result, "修复登录环境");
	}

	private void Toast(string message, bool ok, string title)
	{
		MainWindow.Instance?.ShowToast(title + "：" + message, ok);
	}

	/// <summary>
	/// 修复类操作共用收尾：挂起自动登录 → 逐个重登 → 恢复，避免旧会话写回。
	/// </summary>
	private async Task RunRepairCoreAsync(LoginEnvironmentRepair.RepairResult result, string pathName)
	{
		_busy = true;
		SetButtonsEnabled(false);
		_statusText.Text = result.Message;
		Toast(result.Message, result.Ok, pathName);
		if (!result.Ok)
		{
			_busy = false;
			SetButtonsEnabled(true);
			return;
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
			SetButtonsEnabled(true);
		}
	}

	private void SetButtonsEnabled(bool enabled)
	{
		_switchNodeButton.IsEnabled = enabled;
		_resetFpButton.IsEnabled = enabled;
		_repairButton.IsEnabled = enabled;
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
		LoginEnvironmentRepair.RepairResult result = await Task.Run(() => byResetFingerprint
			? LoginEnvironmentRepair.ResetFingerprintOnly(LogHelper.Force)
			: LoginEnvironmentRepair.ClearSessionsOnly(LogHelper.Force));
		if (!byResetFingerprint)
		{
			NeteaseLogin.ResetCoreEndpoints();
		}
		await RunRepairCoreAsync(result, pathName);
	}
}
