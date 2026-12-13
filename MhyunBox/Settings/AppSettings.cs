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

	public string QuickCardsLayout { get; set; } = "Both";

	public List<string> ClientLauncherHiddenPages { get; set; } = new List<string>();

	public bool ShowProxySettingsCard { get; set; } = true;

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
}
