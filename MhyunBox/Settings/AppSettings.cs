using System.Collections.Generic;

namespace MhyunBox.Settings;

public class AppSettings
{
	public string LastSyncedRoleName { get; set; } = "";

	public string ThemeMode { get; set; } = "system";

	public string BackgroundPath { get; set; } = "";

	public double BackgroundOpacity { get; set; } = 0.5;

	public double SwingAmplitude { get; set; } = 50.0;

	public string MusicFolder { get; set; } = "";

	public string MusicPath { get; set; } = "";

	public string PlaybackMode { get; set; } = "random";

	public string VideoFolder { get; set; } = "";

	public string MusicSource { get; set; } = "audio";

	public List<string> MusicOrder { get; set; } = new List<string>();

	public List<string> SkippedMusic { get; set; } = new List<string>();

	public double MusicVolume { get; set; } = 0.5;

	public bool MinimizeToTray { get; set; } = true;

	public bool ShowTrayIcon { get; set; } = true;

	public bool CloseKeepsRunning { get; set; } = true;

	public bool AutoPlayOnStartup { get; set; } = true;

	public bool MusicPaused { get; set; }

	public bool AutoStartWithSystem { get; set; }

	public bool AutoStartHiddenWindow { get; set; }

	public bool AutoStartProxyOnStartup { get; set; }

	public bool AutoStartBotOnStartup { get; set; }

	public bool ModCopiedToDesktop { get; set; }

	public string ClientUuidOverride { get; set; } = "";

	public string ProxyPresetName { get; set; } = "元素之诗";

	public int ProxyListenPort { get; set; } = 25565;

	public string LastProxyPresetName { get; set; } = "";

	public List<SavedProxyBinding> LastProxyBindings { get; set; } = new List<SavedProxyBinding>();

	public List<string> LastAutoStartGroupNames { get; set; } = new List<string>();

	public string LastLaunchSource { get; set; } = "";

	public string LastLaunchSummary { get; set; } = "";

	public List<SavedProxyBinding> LastLaunchBindings { get; set; } = new List<SavedProxyBinding>();

	public Dictionary<string, bool> GroupRoleChecked { get; set; } = new Dictionary<string, bool>();

	public int GroupPortBase { get; set; } = 20000;

	public List<SavedProxyBinding> RemovedAccountPortMemory { get; set; } = new List<SavedProxyBinding>();

	public List<ProxyGroup> ProxyGroups { get; set; } = new List<ProxyGroup>();

	public List<NexusEndpointSetting> NexusEndpoints { get; set; } = new List<NexusEndpointSetting>();

	public string MarketAccountKey { get; set; } = "";

	public Dictionary<string, string> MarketAccountKeyByGroup { get; set; } = new Dictionary<string, string>();

	public string ViewAccountKey { get; set; } = "";

	public bool NexusRiskAccepted { get; set; }

	public string DisplayGroupName { get; set; } = "";

	public bool InstancesManagerOpenedOnce { get; set; }

	public List<string> NexusHiddenCards { get; set; } = new List<string>();

	public List<string> NexusBotTombstones { get; set; } = new List<string>();

	public Dictionary<string, int> SessionLimitWarnCount { get; set; } = new Dictionary<string, int>();

	public string ConfigUrl { get; set; } = "";

	public double FontSize { get; set; } = 14.0;

	public bool FontBold { get; set; }

	public Dictionary<string, string> OfficialClientRootByPreset { get; set; } = new Dictionary<string, string>();

	public string OfficialClientRoot { get; set; } = "";

	public bool AutoStartOfficialClient { get; set; }

	public bool SimpleMode { get; set; }

	public List<string> SimpleHiddenPages { get; set; } = new List<string> { "HomePage", "ServerListPage", "SessionLogPage", "InstancesPage", "ClientLaunchPage", "SpeedTestPage", "ShopPage", "ClientUpdatePage" };

	public List<string> NavOrder { get; set; } = new List<string>();

	public string OfficialClientPreset { get; set; } = "";

	public bool CompatNeteaseLauncher { get; set; }

	public string OfficialClientJavaHome { get; set; } = "";

	public string OfficialClientJreSelected { get; set; } = "";

	public int OfficialClientMemoryMb { get; set; }

	public string OfficialClientMemoryMode { get; set; } = "global";

	public int OfficialClientGlobalMemoryMb { get; set; } = 4096;

	public string OfficialClientJvmArgs { get; set; } = "";

	public string QuickCardsLayout { get; set; } = "Groups";

	public List<string> ClientLauncherHiddenPages { get; set; } = new List<string> { "HomePage", "GroupsQuickPage" };

	public bool ShowProxySettingsCard { get; set; }

	public string OfficialClientRoomOverride { get; set; } = "";

	public Dictionary<string, string> OfficialClientDirectByPreset { get; set; } = new Dictionary<string, string>();

	public Dictionary<string, string> OfficialClientVersionByPreset { get; set; } = new Dictionary<string, string>();

	public List<string> AutoStartClientPresets { get; set; } = new List<string>();

	public List<ClientLaunchCard> ClientLaunchCards { get; set; } = new List<ClientLaunchCard>();

	public string OfficialClientRole { get; set; } = "";

	public string PclPath { get; set; } = "";

	public bool PclAutoLaunchGame { get; set; }

	public int PclJoinPort { get; set; }

	public bool AutoStartPcl { get; set; }

	public bool PclInjectCptd { get; set; } = true;

	public string ModSourceDir { get; set; } = "";

	public string DragonCoreTargetDir { get; set; } = "";

	public string PclClientRootDir { get; set; } = "";

	public string ResPkgDownloadDir { get; set; } = "";

	public string LastResPkgUrl { get; set; } = "";

	public bool AutoCleanupEnabled { get; set; } = true;

	public int RedundantBackupKeepDays { get; set; } = 3;

	public bool AllowLanListen { get; set; }

	public string AutoStartFolder { get; set; } = "";

	public List<string> AutoStartNapCatFiles { get; set; } = new List<string>();

	public bool AutoStartFired { get; set; }

	public bool AutoStartHidden { get; set; }

	public bool GuardAutoScan { get; set; } = true;

	public string ProxyMode { get; set; } = "normal";

	public bool DebugMode { get; set; }

	public bool DetectGameProcesses { get; set; } = true;

	public string ProxyTargetOverride { get; set; } = "";

	public string CrcSaltUrl { get; set; } = "";

	public string CrcSalt { get; set; } = "";

	public string AlaneSaltUrl { get; set; } = "http://191.40.41.220/api/crc_salt.txt";

	public string Auth404BaseUrl { get; set; } = "https://404.xthdx.wiki";

	public string Auth404BackupUrl { get; set; } = "http://39.105.154.212:6669";

	public string Auth404Token { get; set; } = "";

	public string Auth404Username { get; set; } = "";

	public string Auth404HwidMode { get; set; } = "real";

	public string Auth404FixedHwid { get; set; } = "";

	public string LastGoodCrcSalt { get; set; } = "";

	public string OfficialLauncherPath { get; set; } = "";

	public string SaltBlacklist { get; set; } = "";

	public string FeverPlatformPath { get; set; } = "";

	public string LastGoodLauncherVersion { get; set; } = "";

	public bool NeteaseUseSystemProxy { get; set; } = true;

	public bool EnableCredentialRefresh { get; set; }

	public int CredentialRefreshMinutes { get; set; } = 360;

	public int CookieRefreshMinutes { get; set; } = 60;

	public long AutoStartBootTick64 { get; set; }

	public bool GameDetectedThisBoot { get; set; }

	public string BuildCheckPromptDate { get; set; } = "";

	public bool DllUpdatePromptEnabled { get; set; } = true;

	public int ElementPoetryWarnCount { get; set; }

	public bool ShowAdvancedSessionInfo { get; set; }

	public bool ShowNexusNoticesOnStartup { get; set; }
	// ===== 2026-12-13 从 12/8 快照移植：布吉岛指纹/登录节点/设备指纹保活相关设置 =====
		/// 机理：code=32「地区维护」并非真维护，是命中的接入节点按本机环境拒绝；
	/// 手动指定另一接入节点可绕开，对齐沙盒换节点后能进服的效果。
	/// </summary>
	public string LoginCoreNode { get; set; } = "";
		/// BootstrapMd5=1.21.11.jar 的 MD5（1C752FEE…，launchwrapper 语义实证下的主 jar 候选）。
	/// 关（默认）= 沿用 1.12.2 指纹（历史可用，未知服务端是否强校验时保守不动）。
	/// </summary>
	public bool BjdFingerprint1211 { get; set; }

	// ===== 2026-12-11 白端指纹对齐（hosts + 单端口分发）的持久化配置 =====
		/// （与官方启动器完全一致），并用 hosts 劫持把域名指到本机分发器。
	/// 默认 true：这是「正常对局匹配」的必要条件，关掉会退回下发 127.0.0.1:&lt;角色端口&gt; 的旧行为。
	/// </summary>
	public bool BjdWhiteFingerprint { get; set; } = true;
		/// 2026-12-11 白端新号抓包实证：2 = 正常对局（1799 回执 ret=0, gameid=2）；0 = 黑屋/挂号场景。
	/// 持久化为可配置项，服务端调整时无需重新编译。
	/// </summary>
	public int BjdPlayGameId { get; set; } = 2;
		/// 关闭后仍会下发 pc.bjdmc.net:25565，但客户端会连到真实服务器（不走本地代理），
	/// 角色改写能力会失效 —— 仅在排障时使用。
	/// </summary>
	public bool BjdAutoHostsRedirect { get; set; } = true;
		/// 程序退出时是否还原 hosts。默认 true：避免残留项影响其它程序。
	/// 若为 false，hosts 中的 pc.bjdmc.net 会一直指向 127.0.0.1（下次启动若未开分发器会导致无法连服）。
	/// </summary>
	public bool BjdRestoreHostsOnExit { get; set; } = true;
		/// <summary>
	/// 上次成功分流到的角色名（诊断用，记录白端指纹对齐链路最近一次生效的角色）。
	/// </summary>
	public string BjdLastRoutedRole { get; set; } = "";
		/// <summary>上次白端指纹对齐生效的时间戳（ISO8601，诊断用）。</summary>
	public string BjdLastFingerprintAt { get; set; } = "";
		/// <summary>客户端更新安装完成后自动删除下载的资源包（默认关闭，勾选后才会在安装完成时移入回收站）。</summary>
	public bool AutoDeleteResPkgAfterInstall { get; set; }

	/// <summary>v11.1.3 新默认值（快速启动默认角色组/隐藏代理设置卡、客户端配置卡默认不在首页与快速启动显示）是否已迁移到旧设置文件。</summary>
	public bool DefaultsV1113Applied { get; set; }

	/// <summary>v11.1.3「安装完成后自动删除下载的资源包」默认关闭是否已落到旧设置文件（旧设置若勾选过，先统一重置为未勾选一次）。</summary>
	public bool AutoDeleteResPkgDefaultOffApplied { get; set; }

	/// <summary>旧版 Cookie 级保活间隔（分钟）；保活机制已改为账密重登，此字段不再读取。</summary>
}
