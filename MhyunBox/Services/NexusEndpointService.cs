using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MhyunBox.Pages;
using MhyunBox.Settings;
using Microsoft.UI.Xaml.Controls;

namespace MhyunBox.Services;

public static class NexusEndpointService
{
	public sealed class Endpoint
	{
		public string User = "";

		public string Host = "";

		public int Port = 25565;

		public int ListenPort;

		public bool Enabled = true;

		public bool AutoReconnect;

		public bool AutoStart;

		public string Group = "默认";

		public string Note = "";

		public bool LastOnline;

		public string RoleName = "";

		public string ServerHint = "";

		public string ClientDir = "";

		public string Key => User + "@" + Host + ":" + Port;

		public string ServerKey => Host + ":" + Port;

		public string ListenAddress => "127.0.0.1:" + ListenPort;

		public string CardKey => string.IsNullOrWhiteSpace(RoleName) ? Key : (Key + "#" + RoleName);
	}

	public const int SessionLimitPerClient = 10;

	private static readonly object HostProcessLock = new object();

	private static string _hostProcessDir = "";

	private static bool _hostProcessRunning;

	private static DateTime _hostProcessCheckedAt = DateTime.MinValue;

	private static readonly Dictionary<string, DateTime> WrittenBotAccounts = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

	private static readonly Dictionary<string, int> MissingBotStrikes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

	private static string _lastAlignmentSignature = "";

	private const int ElementPoetryWarnAt = 5;

	private const int ElementPoetryWarnLimit = 3;

	public static volatile bool BatchMode;

	private static int _pendingWarnCount;

	public static string CardKeyOf(NexusEndpointSetting s)
	{
		return (s != null && !string.IsNullOrWhiteSpace(s.RoleName)) ? (s.Key + "#" + s.RoleName) : (s?.Key ?? "");
	}

	public static string ClientDirOf(Endpoint e)
	{
		if (e == null)
		{
			return "";
		}
		if (!string.IsNullOrWhiteSpace(e.ClientDir) && Directory.Exists(e.ClientDir))
		{
			return e.ClientDir;
		}
		return ResolveClientDir(e.ServerHint);
	}

	private static string TombstoneOfCard(string cardKey)
	{
		return "card#" + (cardKey ?? "").Trim().ToLowerInvariant();
	}

	private static string TombstoneOfAccount(string clientDir, string user, int listenPort)
	{
		return "acct#" + (Path.GetFileName(clientDir) ?? "").Trim().ToLowerInvariant() + "|" + (user ?? "").Trim().ToLowerInvariant() + "@" + listenPort;
	}

	private static bool HasTombstone(string key)
	{
		if (string.IsNullOrWhiteSpace(key))
		{
			return false;
		}
		List<string> list = SettingsManager.Instance.NexusBotTombstones ?? new List<string>();
		return list.Any((string x) => string.Equals(x, key, StringComparison.OrdinalIgnoreCase));
	}

	public static bool IsBotTombstoned(string cardKey, string clientDir = "", string user = "", int listenPort = 0)
	{
		if (!string.IsNullOrWhiteSpace(cardKey) && HasTombstone(TombstoneOfCard(cardKey)))
		{
			return true;
		}
		return listenPort > 0 && !string.IsNullOrWhiteSpace(clientDir) && HasTombstone(TombstoneOfAccount(clientDir, user, listenPort));
	}

	private static void AddTombstone(string key)
	{
		if (!string.IsNullOrWhiteSpace(key))
		{
			AppSettings cfg = SettingsManager.Instance;
			AppSettings appSettings = cfg;
			if (appSettings.NexusBotTombstones == null)
			{
				List<string> list = (appSettings.NexusBotTombstones = new List<string>());
			}
			if (!cfg.NexusBotTombstones.Any((string x) => string.Equals(x, key, StringComparison.OrdinalIgnoreCase)))
			{
				cfg.NexusBotTombstones.Add(key);
				SettingsManager.Save(cfg);
			}
		}
	}

	public static void AddCardTombstone(Endpoint e)
	{
		if (e != null)
		{
			AddTombstone(TombstoneOfCard(e.CardKey));
			string dir = ClientDirOf(e);
			string user = (string.IsNullOrWhiteSpace(e.RoleName) ? e.User : e.RoleName);
			if (!string.IsNullOrWhiteSpace(dir) && e.ListenPort > 0)
			{
				AddTombstone(TombstoneOfAccount(dir, user, e.ListenPort));
			}
		}
	}

	public static void ClearCardTombstone(Endpoint e, string clientDir = "")
	{
		if (e == null)
		{
			return;
		}
		AppSettings cfg = SettingsManager.Instance;
		List<string> list = cfg.NexusBotTombstones;
		if (list != null && list.Count != 0)
		{
			string card = TombstoneOfCard(e.CardKey);
			string dir = (string.IsNullOrWhiteSpace(clientDir) ? ClientDirOf(e) : clientDir);
			string user = (string.IsNullOrWhiteSpace(e.RoleName) ? e.User : e.RoleName);
			string acct = ((e.ListenPort > 0) ? TombstoneOfAccount(dir, user, e.ListenPort) : "");
			int removed = list.RemoveAll((string x) => string.Equals(x, card, StringComparison.OrdinalIgnoreCase) || (!string.IsNullOrEmpty(acct) && x.StartsWith("acct#", StringComparison.OrdinalIgnoreCase) && string.Equals(x, acct, StringComparison.OrdinalIgnoreCase)));
			if (removed > 0)
			{
				SettingsManager.Save(cfg);
				LogHelper.Log("[实例多开] 已清除卡片墓碑：" + e.CardKey + "（用户显式启动）");
			}
		}
	}

	public static List<string> EnumerateClientDirs()
	{
		List<string> list = new List<string>();
		try
		{
			string pcl = (SettingsManager.Instance.PclPath ?? "").Trim();
			if (string.IsNullOrWhiteSpace(pcl))
			{
				return list;
			}
			string versions = Path.Combine(Path.GetDirectoryName(pcl) ?? "", ".minecraft", "versions");
			if (!Directory.Exists(versions))
			{
				return list;
			}
			foreach (string dir in Directory.EnumerateDirectories(versions))
			{
				if (IsClientDir(dir))
				{
					list.Add(dir);
					continue;
				}
				foreach (string sub in Directory.EnumerateDirectories(dir))
				{
					if (IsClientDir(sub))
					{
						list.Add(sub);
					}
				}
			}
		}
		catch
		{
		}
		return list;
	}

	private static bool IsClientDir(string dir)
	{
		try
		{
			if (IsBackupDir(dir))
			{
				return false;
			}
			return Directory.Exists(Path.Combine(dir, "mods")) || File.Exists(Path.Combine(dir, "config", "mythosnexus.json"));
		}
		catch
		{
			return false;
		}
	}

	private static bool IsBackupDir(string dir)
	{
		string name = Path.GetFileName(dir) ?? "";
		if (name.Length == 0)
		{
			return false;
		}
		return name.Contains(".bak", StringComparison.OrdinalIgnoreCase) || name.EndsWith("-bak", StringComparison.OrdinalIgnoreCase) || name.Contains("备份", StringComparison.Ordinal) || name.Contains("副本", StringComparison.Ordinal) || name.Contains("backup", StringComparison.OrdinalIgnoreCase);
	}

	public static string ResolveGameDir(string? preferredVersion = null)
	{
		try
		{
			List<string> dirs = EnumerateClientDirs();
			string pick = null;
			if (!string.IsNullOrWhiteSpace(preferredVersion))
			{
				pick = dirs.FirstOrDefault((string v) => Path.GetFileName(v).Contains(preferredVersion, StringComparison.OrdinalIgnoreCase));
			}
			if (pick == null)
			{
				pick = dirs.FirstOrDefault((string v) => Path.GetFileName(v).Contains("挂号版", StringComparison.OrdinalIgnoreCase)) ?? dirs.FirstOrDefault((string v) => File.Exists(Path.Combine(v, "config", "mythosnexus.json"))) ?? dirs.FirstOrDefault((string v) =>
				{
					string path = Path.Combine(v, "mods");
					return Directory.Exists(path) && Directory.GetFiles(path, "Mythos-Nexus-*.jar").Length != 0;
				}) ?? dirs.FirstOrDefault((string v) => Path.GetFileName(v).Contains("失落世界", StringComparison.OrdinalIgnoreCase));
			}
			return pick ?? "";
		}
		catch
		{
			return "";
		}
	}

	public static string ResolveClientDir(string serverHint)
	{
		try
		{
			List<string> dirs = EnumerateClientDirs();
			string hint = (string.IsNullOrWhiteSpace(serverHint) ? null : InferServerHint(serverHint));
			string keyword;
			if (hint == null)
			{
				keyword = null;
			}
			else if (hint.Contains("元素"))
			{
				keyword = "元素";
			}
			else
			{
				keyword = (hint.Contains("失落") ? "失落" : hint);
			}
			List<string> guahao = dirs.Where((string v) => Path.GetFileName(v).Contains("挂号版", StringComparison.OrdinalIgnoreCase)).ToList();
			string pick = null;
			if (!string.IsNullOrWhiteSpace(keyword))
			{
				pick = guahao.FirstOrDefault((string v) => Path.GetFileName(v).Contains(keyword, StringComparison.OrdinalIgnoreCase));
			}
			if (pick == null)
			{
				pick = guahao.FirstOrDefault();
			}
			if (pick == null)
			{
				return "";
			}
			Directory.CreateDirectory(Path.Combine(pick, "config"));
			return pick;
		}
		catch
		{
			return "";
		}
	}

	public static string ResolveHostVersionDir(string serverHint)
	{
		try
		{
			string dir = ResolveClientDir(serverHint);
			return (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir)) ? dir : "";
		}
		catch
		{
			return "";
		}
	}

	public static string ResolveHostVersionDirForDisplay()
	{
		try
		{
			string gameDir = ResolveGameDir();
			if (!string.IsNullOrWhiteSpace(gameDir))
			{
				List<Endpoint> all = Load(gameDir);
				HashSet<int> active = new HashSet<int>(from b in ProxyCaptureService.ActiveBindingsSnapshot()
					select b.ListenPort);
				foreach (Endpoint e in all)
				{
					if (IsBotGroup(e) && e.ListenPort > 0 && active.Contains(e.ListenPort))
					{
						string activeDir = ResolveHostVersionDir(e.ServerHint);
						if (activeDir.Length > 0)
						{
							return activeDir;
						}
					}
				}
				HashSet<string> scope = DisplayScopeCardKeys();
				foreach (Endpoint e2 in all)
				{
					if (e2.Enabled && IsBotGroup(e2) && e2.ListenPort > 0 && (scope == null || scope.Contains(e2.Key)))
					{
						string enabledDir = ResolveHostVersionDir(e2.ServerHint);
						if (enabledDir.Length > 0)
						{
							return enabledDir;
						}
					}
				}
			}
		}
		catch
		{
		}
		return ResolveHostVersionDir("");
	}

	public static bool IsHostClientRunning(string versionDir)
	{
		if (string.IsNullOrWhiteSpace(versionDir))
		{
			return false;
		}
		lock (HostProcessLock)
		{
			if (string.Equals(_hostProcessDir, versionDir, StringComparison.OrdinalIgnoreCase) && (DateTime.Now - _hostProcessCheckedAt).TotalSeconds < 5.0)
			{
				return _hostProcessRunning;
			}
		}
		bool running = false;
		try
		{
			string name = Path.GetFileName(versionDir.TrimEnd('\\', '/'));
			string script = "$n='" + name.Replace("'", "''") + "'; @(Get-CimInstance Win32_Process -Filter \"Name='javaw.exe' OR Name='java.exe'\" | Where-Object { $_.CommandLine -and $_.CommandLine.Contains($n) }).Count";
			ProcessStartInfo psi = new ProcessStartInfo("powershell.exe")
			{
				RedirectStandardOutput = true,
				RedirectStandardError = true,
				UseShellExecute = false,
				CreateNoWindow = true
			};
			psi.ArgumentList.Add("-NoProfile");
			psi.ArgumentList.Add("-NonInteractive");
			psi.ArgumentList.Add("-WindowStyle");
			psi.ArgumentList.Add("Hidden");
			psi.ArgumentList.Add("-Command");
			psi.ArgumentList.Add(script);
			using Process proc = Process.Start(psi);
			if (proc != null)
			{
				string output = proc.StandardOutput.ReadToEnd();
				if (!proc.WaitForExit(3000))
				{
					try
					{
						proc.Kill();
					}
					catch
					{
					}
				}
				running = output.Trim().Length > 0 && output.Trim() != "0";
			}
		}
		catch
		{
			running = false;
		}
		lock (HostProcessLock)
		{
			_hostProcessDir = versionDir;
			_hostProcessRunning = running;
			_hostProcessCheckedAt = DateTime.Now;
		}
		return running;
	}

	public static OfficialClientLaunchResult LaunchHostClient(string serverHint)
	{
		OfficialClientLaunchResult result = new OfficialClientLaunchResult();
		string dir = (string.IsNullOrWhiteSpace(serverHint) ? ResolveHostVersionDirForDisplay() : ResolveHostVersionDir(serverHint));
		if (dir.Length == 0)
		{
			result.Message = "未找到挂号版客户端目录（versions\\*挂号版）";
			return result;
		}
		if (IsHostClientRunning(dir))
		{
			result.Ok = true;
			result.Message = "挂号版已在运行";
			return result;
		}
		int memMb = 2000;
		string extraJvm = "";
		try
		{
			memMb = RoleLauncherPanel.ResolveMemoryMb();
			extraJvm = RoleLauncherPanel.ResolveJvmArgs();
		}
		catch
		{
		}
		result = OfficialClientLauncher.Launch(0, null, -1, dir, consoleJava: false, null, 1, 0, 0L, null, null, null, "-Xmx" + memMb + "M", extraJvm);
		LogHelper.Log("[实例多开] 启动宿主挂号版：" + Path.GetFileName(dir) + " → " + result.Message);
		return result;
	}

	private static List<string> EnumerateMarketClientDirs()
	{
		List<string> list = new List<string>();
		try
		{
			foreach (string dir in EnumerateClientDirs())
			{
				if (string.Equals(new DirectoryInfo(dir).Parent?.Name, "versions", StringComparison.OrdinalIgnoreCase) && Path.GetFileName(dir).IndexOf("挂号版", StringComparison.OrdinalIgnoreCase) >= 0)
				{
					string mods = Path.Combine(dir, "mods");
					if ((Directory.Exists(Path.Combine(dir, "market-prices")) || (Directory.Exists(mods) && Directory.GetFiles(mods, "*交易行行情*.jar").Length != 0)) && !list.Contains(dir, StringComparer.OrdinalIgnoreCase))
					{
						list.Add(dir);
					}
				}
			}
		}
		catch
		{
		}
		return list;
	}

	public static List<string> ResolveMarketClientDirs(Endpoint market)
	{
		List<string> hits = new List<string>();
		if (market == null)
		{
			return hits;
		}
		try
		{
			string owner = (string.IsNullOrWhiteSpace(market.RoleName) ? market.User : market.RoleName);
			foreach (string dir in EnumerateMarketClientDirs())
			{
				NexusConfigService.Snapshot snap = NexusConfigService.Load(dir);
				if (snap.Accounts.Any((NexusConfigService.Account a) => string.Equals(a.User, owner, StringComparison.OrdinalIgnoreCase) || string.Equals(a.User, market.User, StringComparison.OrdinalIgnoreCase) || (market.ListenPort > 0 && a.Port == market.ListenPort && string.Equals(a.Host, "127.0.0.1", StringComparison.OrdinalIgnoreCase))))
				{
					hits.Add(dir);
				}
			}
			if (hits.Count == 0)
			{
				string fallback = ResolveClientDir(market.ServerHint);
				if (!string.IsNullOrWhiteSpace(fallback))
				{
					hits.Add(fallback);
				}
			}
		}
		catch (Exception ex)
		{
			LogHelper.DebugError(ex, "[行情角色] 定位行情客户端失败");
		}
		return hits;
	}

	public static bool EnsureBotAccount(string serverHint, string user, int listenPort, string group = "机器人代理", string? cardKey = null, string? clientDir = null)
	{
		string dir = (string.IsNullOrWhiteSpace(clientDir) ? ResolveClientDir(serverHint) : clientDir);
		if (string.IsNullOrWhiteSpace(dir) || string.IsNullOrWhiteSpace(user) || listenPort <= 0)
		{
			return false;
		}
		if (IsBotTombstoned(cardKey ?? "", dir, user, listenPort))
		{
			LogHelper.Log("[实例多开] 跳过已删除的机器人卡片（墓碑）：" + user + "@127.0.0.1:" + listenPort + (string.IsNullOrWhiteSpace(cardKey) ? "" : (" 卡片=" + cardKey)));
			return false;
		}
		try
		{
			NexusConfigService.WriteBotAccount(dir, user, listenPort, group, "MhyunBox 机器人号代理");
			MarkBotAccountWritten(dir, user, listenPort);
			HashSet<int> keep = CollectKnownPorts(listenPort);
			foreach (string otherDir in EnumerateClientDirs())
			{
				if (!string.Equals(otherDir, dir, StringComparison.OrdinalIgnoreCase) && NexusConfigService.UpdateLocalAccountPort(otherDir, user, listenPort, keep))
				{
					LogHelper.Log("[端口自适配] 客户端账号端口已更新：" + Path.GetFileName(otherDir) + " " + user + " → 127.0.0.1:" + listenPort);
				}
			}
			LogHelper.Log("[实例多开] 机器人账号已写入客户端：" + user + "@127.0.0.1:" + listenPort + " → " + Path.GetFileName(dir) + "\\config\\mythosnexus.json（启动游戏后自动进服）");
			return true;
		}
		catch (Exception ex)
		{
			LogHelper.Log("[实例多开] 写入机器人账号失败（" + user + "）：" + ex.Message);
			return false;
		}
	}

	private static string BotAccountSlot(string clientDir, string user, int listenPort)
	{
		return (Path.GetFileName(clientDir) ?? "").Trim().ToLowerInvariant() + "|" + (user ?? "").Trim().ToLowerInvariant() + "@" + listenPort;
	}

	private static void MarkBotAccountWritten(string clientDir, string user, int listenPort)
	{
		lock (WrittenBotAccounts)
		{
			WrittenBotAccounts[BotAccountSlot(clientDir, user, listenPort)] = DateTime.Now;
			MissingBotStrikes.Remove(BotAccountSlot(clientDir, user, listenPort));
		}
	}

	private static bool WasBotAccountWritten(Endpoint e)
	{
		if (e == null || e.ListenPort <= 0)
		{
			return false;
		}
		string user = (string.IsNullOrWhiteSpace(e.RoleName) ? e.User : e.RoleName);
		if (string.IsNullOrWhiteSpace(user))
		{
			return false;
		}
		lock (WrittenBotAccounts)
		{
			return WrittenBotAccounts.ContainsKey(BotAccountSlot(ClientDirOf(e), user, e.ListenPort));
		}
	}

	private static void EnsureMissingBotAccounts(List<Endpoint> all)
	{
		try
		{
			int added = 0;
			foreach (IGrouping<string, Endpoint> group in from e2 in all
				where e2.Enabled && IsBotGroup(e2) && e2.ListenPort > 0 && InDisplayScope(e2) && HasUsableAccount(e2)
				group e2 by ClientDirOf(e2))
			{
				string dir = group.Key;
				if (string.IsNullOrWhiteSpace(dir))
				{
					continue;
				}
				HashSet<string> have = new HashSet<string>(NexusConfigService.Load(dir).Accounts.Select((NexusConfigService.Account a) => a.Key), StringComparer.OrdinalIgnoreCase);
				foreach (Endpoint e in group)
				{
					string user = (string.IsNullOrWhiteSpace(e.RoleName) ? e.User : e.RoleName);
					if (!string.IsNullOrWhiteSpace(user) && !have.Contains(user + "@127.0.0.1:" + e.ListenPort) && EnsureBotAccount(e.ServerHint, user, e.ListenPort, "机器人代理", e.CardKey, ClientDirOf(e)))
					{
						added++;
					}
				}
			}
			if (added > 0)
			{
				LogHelper.Log("[实例多开] 启动补齐机器人账号：" + added + " 个（卡片有、客户端里缺的）");
			}
		}
		catch (Exception ex)
		{
			LogHelper.Log("[实例多开] 补齐机器人账号失败：" + ex.Message);
		}
	}

	private static HashSet<int> CollectKnownPorts(int extra)
	{
		HashSet<int> set = new HashSet<int> { extra };
		try
		{
			foreach (ProxyGroup group in SettingsManager.Instance.ProxyGroups ?? new List<ProxyGroup>())
			{
				foreach (ProxyGroupRole role in group.Roles ?? new List<ProxyGroupRole>())
				{
					if (role.ListenPort > 0)
					{
						set.Add(role.ListenPort);
					}
				}
			}
			foreach (ProxyCaptureService.ActiveBindingInfo b in ProxyCaptureService.ActiveBindingsSnapshot())
			{
				if (b.ListenPort > 0)
				{
					set.Add(b.ListenPort);
				}
			}
		}
		catch
		{
		}
		return set;
	}

	public static void RemoveBotAccount(string serverHint, string user, int listenPort, string? clientDir = null)
	{
		string dir = (string.IsNullOrWhiteSpace(clientDir) ? ResolveClientDir(serverHint) : clientDir);
		if (string.IsNullOrWhiteSpace(dir) || string.IsNullOrWhiteSpace(user) || listenPort <= 0)
		{
			return;
		}
		try
		{
			NexusConfigService.RemoveAccount(dir, user + "@127.0.0.1:" + listenPort);
			lock (WrittenBotAccounts)
			{
				WrittenBotAccounts.Remove(BotAccountSlot(dir, user, listenPort));
				MissingBotStrikes.Remove(BotAccountSlot(dir, user, listenPort));
			}
			LogHelper.Log("[实例多开] 已移除客户端机器人账号：" + user + "@127.0.0.1:" + listenPort + " → " + Path.GetFileName(dir));
		}
		catch (Exception ex)
		{
			LogHelper.Log("[实例多开] 移除机器人账号失败（" + user + "）：" + ex.Message);
		}
	}

	public static void RemoveBotAccountFromAllClients(string user, int listenPort)
	{
		string u = (user ?? "").Trim();
		if (string.IsNullOrWhiteSpace(u) || listenPort <= 0)
		{
			return;
		}
		foreach (string dir in EnumerateClientDirs())
		{
			try
			{
				NexusConfigService.RemoveAccount(dir, u + "@127.0.0.1:" + listenPort);
				lock (WrittenBotAccounts)
				{
					WrittenBotAccounts.Remove(BotAccountSlot(dir, u, listenPort));
					MissingBotStrikes.Remove(BotAccountSlot(dir, u, listenPort));
				}
			}
			catch (Exception ex)
			{
				LogHelper.Log("[实例多开] 从客户端移除机器人账号失败（" + Path.GetFileName(dir) + "）：" + ex.Message);
			}
		}
	}

	public static int DetectUserDeletedBots()
	{
		List<KeyValuePair<string, DateTime>> snapshot;
		lock (WrittenBotAccounts)
		{
			if (WrittenBotAccounts.Count == 0)
			{
				return 0;
			}
			snapshot = WrittenBotAccounts.ToList();
		}
		int confirmed = 0;
		foreach (IGrouping<string, KeyValuePair<string, DateTime>> group in from p in snapshot
			group p by p.Key.Split('|')[0])
		{
			string dirName = group.Key;
			string dir = EnumerateClientDirs().FirstOrDefault((string d) => string.Equals((Path.GetFileName(d) ?? "").ToLowerInvariant(), dirName, StringComparison.OrdinalIgnoreCase)) ?? "";
			if (string.IsNullOrWhiteSpace(dir))
			{
				continue;
			}
			string cfgPath = Path.Combine(dir, "config", "mythosnexus.json");
			if (!File.Exists(cfgPath))
			{
				continue;
			}
			DateTime writeTime;
			try
			{
				writeTime = File.GetLastWriteTime(cfgPath);
			}
			catch
			{
				continue;
			}
			HashSet<string> have;
			try
			{
				have = new HashSet<string>(NexusConfigService.Load(dir).Accounts.Select((NexusConfigService.Account a) => a.Key), StringComparer.OrdinalIgnoreCase);
			}
			catch
			{
				continue;
			}
			foreach (KeyValuePair<string, DateTime> pair in group)
			{
				string[] parts = pair.Key.Split('|');
				if (parts.Length < 2)
				{
					continue;
				}
				string account = parts[1];
				if (have.Contains(account))
				{
					lock (WrittenBotAccounts)
					{
						MissingBotStrikes.Remove(pair.Key);
					}
				}
				else
				{
					if (writeTime <= pair.Value.AddSeconds(1.0))
					{
						continue;
					}
					int strikes;
					lock (WrittenBotAccounts)
					{
						MissingBotStrikes.TryGetValue(pair.Key, out strikes);
						strikes++;
						MissingBotStrikes[pair.Key] = strikes;
					}
					if (strikes >= 2)
					{
						int at = account.LastIndexOf('@');
						int colon = account.LastIndexOf(':');
						if (at > 0 && colon > at && int.TryParse(account.Substring(colon + 1), out var port))
						{
							string user = account.Substring(0, at);
							ForgetDeletedBot(dir, user, port);
							confirmed++;
						}
					}
				}
			}
		}
		if (confirmed > 0)
		{
			LogHelper.Log("[实例多开] 检测到用户在游戏内删除了 " + confirmed + " 个机器人账号，已同步删除对应卡片并打墓碑");
		}
		return confirmed;
	}

	private static void ForgetDeletedBot(string clientDir, string user, int listenPort)
	{
		try
		{
			ProxyCaptureService.StopNexusBinding(listenPort);
			lock (WrittenBotAccounts)
			{
				WrittenBotAccounts.Remove(BotAccountSlot(clientDir, user, listenPort));
				MissingBotStrikes.Remove(BotAccountSlot(clientDir, user, listenPort));
			}
			AddTombstone(TombstoneOfAccount(clientDir, user, listenPort));
			string gameDir = ResolveGameDir();
			List<Endpoint> all = (string.IsNullOrWhiteSpace(gameDir) ? new List<Endpoint>() : Load(gameDir));
			Endpoint target = all.FirstOrDefault((Endpoint e) => e.ListenPort == listenPort && string.Equals(ClientDirOf(e), clientDir, StringComparison.OrdinalIgnoreCase));
			AppSettings cfg = SettingsManager.Instance;
			if (target != null)
			{
				AddTombstone(TombstoneOfCard(target.CardKey));
				AppSettings appSettings = cfg;
				if (appSettings.NexusHiddenCards == null)
				{
					List<string> list = (appSettings.NexusHiddenCards = new List<string>());
				}
				if (!cfg.NexusHiddenCards.Any((string x) => string.Equals(x, target.CardKey, StringComparison.OrdinalIgnoreCase)))
				{
					cfg.NexusHiddenCards.Add(target.CardKey);
				}
				cfg.NexusEndpoints.RemoveAll((NexusEndpointSetting x) => string.Equals(CardKeyOf(x), target.CardKey, StringComparison.OrdinalIgnoreCase) || (string.IsNullOrWhiteSpace(target.RoleName) && string.Equals(x.Key, target.Key, StringComparison.OrdinalIgnoreCase) && (x.ListenPort == target.ListenPort || x.ListenPort <= 0)));
				RemoveQuickStartRole(target);
				SettingsManager.Save(cfg);
				LogHelper.Log("[实例多开] 游戏内已删除机器人：" + target.CardKey + "（客户端 " + Path.GetFileName(clientDir) + "）→ 卡片同步删除");
			}
			else
			{
				cfg.NexusEndpoints.RemoveAll((NexusEndpointSetting x) => x.ListenPort == listenPort && string.Equals(x.Key.Split('@')[0], user, StringComparison.OrdinalIgnoreCase));
				SettingsManager.Save(cfg);
				LogHelper.Log("[实例多开] 游戏内已删除机器人账号：" + user + "@127.0.0.1:" + listenPort + "，脱盒侧无对应卡片");
			}
		}
		catch (Exception ex)
		{
			LogHelper.Log("[实例多开] 同步删除游戏内已删机器人失败：" + ex.Message);
		}
	}

	public static void SetCardEnabled(Endpoint e, bool enabled)
	{
		if (e == null || string.IsNullOrWhiteSpace(e.Key))
		{
			return;
		}
		try
		{
			AppSettings cfg = SettingsManager.Instance;
			NexusEndpointSetting item = cfg.NexusEndpoints.FirstOrDefault((NexusEndpointSetting x) => string.Equals(CardKeyOf(x), e.CardKey, StringComparison.OrdinalIgnoreCase));
			if (item == null)
			{
				item = new NexusEndpointSetting
				{
					Key = e.Key,
					RoleName = (e.RoleName ?? ""),
					ListenPort = e.ListenPort,
					AutoStart = e.AutoStart
				};
				cfg.NexusEndpoints.Add(item);
			}
			item.Enabled = enabled;
			if (e.ListenPort > 0)
			{
				item.ListenPort = e.ListenPort;
			}
			e.Enabled = enabled;
			SettingsManager.Save(cfg);
			LogHelper.Log("[实例多开] 卡片" + (enabled ? "启用" : "停用") + "：" + e.CardKey);
		}
		catch (Exception ex)
		{
			LogHelper.Log("[实例多开] 写卡片启用状态失败：" + ex.Message);
		}
	}

	public static HashSet<string>? DisplayScopeCardKeys()
	{
		string groupName = SettingsManager.Instance.DisplayGroupName ?? "";
		if (string.IsNullOrWhiteSpace(groupName))
		{
			return null;
		}
		ProxyGroup group = (SettingsManager.Instance.ProxyGroups ?? new List<ProxyGroup>()).FirstOrDefault((ProxyGroup g) => string.Equals(g.Name, groupName, StringComparison.OrdinalIgnoreCase));
		if (group == null)
		{
			return null;
		}
		HashSet<string> keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (ProxyGroupRole role in group.Roles ?? new List<ProxyGroupRole>())
		{
			if (role != null && !string.IsNullOrWhiteSpace(role.Account))
			{
				keys.Add(KeyOf(role, group));
			}
		}
		return keys;
	}

	public static bool InDisplayScope(Endpoint e)
	{
		HashSet<string> scope = DisplayScopeCardKeys();
		return scope == null || (e != null && scope.Contains(e.Key));
	}

	public static void SyncClientAccountsToDisplayGroup()
	{
		try
		{
			string gameDir = ResolveGameDir();
			if (string.IsNullOrWhiteSpace(gameDir))
			{
				return;
			}
			List<Endpoint> all = Load(gameDir);
			HashSet<string> scope = DisplayScopeCardKeys();
			bool masterOn = SettingsManager.Instance.AutoStartBotOnStartup;
			IReadOnlyList<ProxyCaptureService.ActiveBindingInfo> active = ProxyCaptureService.ActiveBindingsSnapshot();
			int added = 0;
			int removed = 0;
			foreach (IGrouping<string, Endpoint> grp in all.Where((Endpoint endpoint) => endpoint.Enabled && IsBotGroup(endpoint) && endpoint.ListenPort > 0).GroupBy((Endpoint e2) => ClientDirOf(e2), StringComparer.OrdinalIgnoreCase))
			{
				string dir = grp.Key;
				if (string.IsNullOrWhiteSpace(dir))
				{
					continue;
				}
				HashSet<string> have;
				try
				{
					have = new HashSet<string>(NexusConfigService.Load(dir).Accounts.Select((NexusConfigService.Account a) => a.Key), StringComparer.OrdinalIgnoreCase);
				}
				catch
				{
					continue;
				}
				foreach (Endpoint e in grp)
				{
					string user = (string.IsNullOrWhiteSpace(e.RoleName) ? e.User : e.RoleName);
					string account = user + "@127.0.0.1:" + e.ListenPort;
					if (scope == null || scope.Contains(e.Key))
					{
						bool live = active.Any((ProxyCaptureService.ActiveBindingInfo b) => b.ListenPort == e.ListenPort && (b.Tag ?? "").StartsWith("nexus-", StringComparison.OrdinalIgnoreCase));
						if ((masterOn | live) && HasUsableAccount(e) && !have.Contains(account) && EnsureBotAccount(e.ServerHint, user, e.ListenPort, "机器人代理", e.CardKey, dir))
						{
							added++;
						}
					}
					else if (have.Contains(account))
					{
						NexusConfigService.RemoveAccount(dir, account);
						lock (WrittenBotAccounts)
						{
							WrittenBotAccounts.Remove(BotAccountSlot(dir, user, e.ListenPort));
							MissingBotStrikes.Remove(BotAccountSlot(dir, user, e.ListenPort));
						}
						removed++;
						LogHelper.Log("[实例多开] 显示组外机器人已撤下客户端：" + user + "@127.0.0.1:" + e.ListenPort + " → " + Path.GetFileName(dir));
					}
				}
			}
			if (added > 0 || removed > 0)
			{
				LogHelper.Log("[实例多开] 按显示组对齐客户端机器人账号：补写 " + added + "，撤下 " + removed);
			}
		}
		catch (Exception ex)
		{
			LogHelper.Log("[实例多开] 按显示组对齐客户端账号失败：" + ex.Message);
		}
	}

	public static int CountBotSessions(List<Endpoint> all, string clientDir)
	{
		if (all == null || string.IsNullOrWhiteSpace(clientDir))
		{
			return 0;
		}
		return all.Count((Endpoint e) => e.Enabled && IsBotGroup(e) && e.ListenPort > 0 && string.Equals(ClientDirOf(e), clientDir, StringComparison.OrdinalIgnoreCase));
	}

	public static int ApplySessionOverflow(List<Endpoint> all)
	{
		try
		{
			if (all == null || all.Count == 0)
			{
				return 0;
			}
			if (!SettingsManager.Instance.AutoStartBotOnStartup)
			{
				return 0;
			}
			int moved = 0;
			List<IGrouping<string, Endpoint>> groups = all.Where((Endpoint endpoint) => endpoint.Enabled && IsBotGroup(endpoint) && endpoint.ListenPort > 0 && InDisplayScope(endpoint) && HasUsableAccount(endpoint)).GroupBy((Endpoint e2) => ClientDirOf(e2), StringComparer.OrdinalIgnoreCase).ToList();
			foreach (IGrouping<string, Endpoint> group in groups)
			{
				string dir = group.Key;
				if (string.IsNullOrWhiteSpace(dir) || group.Count() <= 10)
				{
					continue;
				}
				List<Endpoint> overflow = group.OrderBy((Endpoint endpoint) => endpoint.ListenPort).Skip(10).ToList();
				LogHelper.Log("[会话上限] " + Path.GetFileName(dir) + " 已有 " + group.Count() + " 个会话（上限 " + 10 + "），多余 " + overflow.Count + " 个准备过渡");
				bool overflowed = false;
				foreach (Endpoint e in overflow)
				{
					string alt = FindOverflowClientDir(all, e, dir);
					if (!string.IsNullOrWhiteSpace(alt))
					{
						string user = (string.IsNullOrWhiteSpace(e.RoleName) ? e.User : e.RoleName);
						string account = user + "@127.0.0.1:" + e.ListenPort;
						NexusConfigService.RemoveAccount(dir, account);
						lock (WrittenBotAccounts)
						{
							WrittenBotAccounts.Remove(BotAccountSlot(dir, user, e.ListenPort));
							MissingBotStrikes.Remove(BotAccountSlot(dir, user, e.ListenPort));
						}
						PersistEndpointClientDir(e, alt);
						e.ClientDir = alt;
						EnsureBotAccount(e.ServerHint, user, e.ListenPort, "机器人代理", e.CardKey, alt);
						moved++;
						overflowed = true;
						LogHelper.Log("[会话上限] 已过渡「" + user + "」127.0.0.1:" + e.ListenPort + "：" + Path.GetFileName(dir) + " → " + Path.GetFileName(alt));
					}
				}
				WarnSessionLimit(dir, group.Count(), overflowed);
				if (!overflowed)
				{
					LogHelper.Log("[会话上限] " + Path.GetFileName(dir) + " 没有第二个同服客户端可过渡；请在 PCL 里再复制一份同名挂号版实例，程序会自动把超出的会话分过去");
				}
			}
			return moved;
		}
		catch (Exception ex)
		{
			LogHelper.Log("[会话上限] 过渡失败：" + ex.Message);
			return 0;
		}
	}

	private static string? FindOverflowClientDir(List<Endpoint> all, Endpoint e, string excludeDir)
	{
		string name = Path.GetFileName(excludeDir) ?? "";
		string keyword;
		if (name.Contains("元素", StringComparison.Ordinal))
		{
			keyword = "元素";
		}
		else
		{
			keyword = (name.Contains("失落", StringComparison.Ordinal) ? "失落" : "");
		}
		if (keyword.Length == 0)
		{
			return null;
		}
		foreach (string dir in EnumerateClientDirs())
		{
			if (string.Equals(dir, excludeDir, StringComparison.OrdinalIgnoreCase) || Path.GetFileName(dir).IndexOf(keyword, StringComparison.OrdinalIgnoreCase) < 0 || CountBotSessions(all, dir) >= 10)
			{
				continue;
			}
			return dir;
		}
		return null;
	}

	private static void PersistEndpointClientDir(Endpoint e, string clientDir)
	{
		try
		{
			AppSettings cfg = SettingsManager.Instance;
			NexusEndpointSetting item = cfg.NexusEndpoints.FirstOrDefault((NexusEndpointSetting x) => string.Equals(CardKeyOf(x), e.CardKey, StringComparison.OrdinalIgnoreCase));
			if (item == null)
			{
				item = new NexusEndpointSetting
				{
					Key = e.Key,
					RoleName = (e.RoleName ?? ""),
					ListenPort = e.ListenPort,
					Enabled = e.Enabled,
					AutoStart = e.AutoStart
				};
				cfg.NexusEndpoints.Add(item);
			}
			if (!string.Equals(item.ClientDir ?? "", clientDir, StringComparison.OrdinalIgnoreCase))
			{
				item.ClientDir = clientDir;
				SettingsManager.Save(cfg);
			}
		}
		catch (Exception ex)
		{
			LogHelper.Log("[会话上限] 记录过渡客户端失败：" + ex.Message);
		}
	}

	public static void WarnSessionLimitIfNeeded(string clientDir, int count)
	{
		if (count > 10)
		{
			WarnSessionLimit(clientDir, count, overflowed: false);
		}
	}

	private static void WarnSessionLimit(string clientDir, int count, bool overflowed)
	{
		try
		{
			AppSettings cfg = SettingsManager.Instance;
			AppSettings appSettings = cfg;
			if (appSettings.SessionLimitWarnCount == null)
			{
				Dictionary<string, int> dictionary = (appSettings.SessionLimitWarnCount = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));
			}
			string key = Path.GetFileName(clientDir) ?? clientDir;
			cfg.SessionLimitWarnCount.TryGetValue(key, out var shown);
			if (shown < 3)
			{
				cfg.SessionLimitWarnCount[key] = shown + 1;
				SettingsManager.Save(cfg);
				ShowSessionLimitWarn(key, count, overflowed);
			}
		}
		catch (Exception ex)
		{
			LogHelper.Log("[会话上限] 提醒失败：" + ex.Message);
		}
	}

	private static void ShowSessionLimitWarn(string clientName, int count, bool overflowed)
	{
		try
		{
			MainWindow win = MainWindow.Instance;
			if (win == null)
			{
				return;
			}
			win.DispatcherQueue.TryEnqueue(async () =>
			{
				try
				{
					if (!(win.Content?.XamlRoot == null))
					{
						ContentDialog dialog = new ContentDialog
						{
							Title = "单客户端会话已达上限",
							Content = NexusNotice.BuildSessionLimitContent(clientName, count, overflowed),
							PrimaryButtonText = "知道了",
							DefaultButton = ContentDialogButton.Primary,
							XamlRoot = win.Content.XamlRoot
						};
						await DialogGate.ShowAsync(dialog);
					}
				}
				catch (Exception ex2)
				{
					Exception ex3 = ex2;
					LogHelper.Log("[会话上限] 弹窗失败：" + ex3.Message);
				}
			});
		}
		catch (Exception ex)
		{
			LogHelper.Log("[会话上限] 弹窗失败：" + ex.Message);
		}
	}

	public static List<Endpoint> Load(string gameDir)
	{
		List<Endpoint> list = new List<Endpoint>();
		SanitizeSavedEndpoints();
		Dictionary<string, NexusEndpointSetting> saved = new Dictionary<string, NexusEndpointSetting>(StringComparer.OrdinalIgnoreCase);
		foreach (NexusEndpointSetting item in SettingsManager.Instance.NexusEndpoints ?? new List<NexusEndpointSetting>())
		{
			if (item != null && !string.IsNullOrWhiteSpace(item.Key))
			{
				string ck = CardKeyOf(item);
				if (!saved.ContainsKey(ck))
				{
					saved[ck] = item;
				}
			}
		}
		int basePort = ((SettingsManager.Instance.GroupPortBase > 0) ? SettingsManager.Instance.GroupPortBase : 20000);
		int next = basePort;
		HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (var item2 in LoadAllAccounts(gameDir))
		{
			NexusConfigService.Account a = item2.Account;
			string hint = item2.Hint;
			if (IsPlaceholderHost(a.Host))
			{
				continue;
			}
			Endpoint e = new Endpoint
			{
				User = a.User,
				Host = a.Host,
				Port = a.Port,
				AutoReconnect = a.AutoReconnect,
				Group = (string.IsNullOrWhiteSpace(a.Group) ? "默认" : a.Group),
				Note = a.Note,
				LastOnline = a.LastOnline,
				ServerHint = hint
			};
			if (!seen.Add(e.Key))
			{
				continue;
			}
			if (!saved.TryGetValue(e.Key, out var s))
			{
				s = saved.Values.FirstOrDefault((NexusEndpointSetting v) => string.Equals(v.Key, e.Key, StringComparison.OrdinalIgnoreCase));
			}
			if (s != null)
			{
				e.ListenPort = s.ListenPort;
				e.Enabled = s.Enabled;
			}
			else
			{
				e.Enabled = false;
			}
			if (e.ListenPort <= 0)
			{
				for (; list.Any((Endpoint x) => x.ListenPort == next); next++)
				{
				}
				e.ListenPort = next++;
			}
			list.Add(e);
		}
		foreach (NexusEndpointSetting savedItem in saved.Values)
		{
			string itemCardKey = CardKeyOf(savedItem);
			Endpoint sameBase = list.FirstOrDefault((Endpoint x) => string.Equals(x.Key, savedItem.Key, StringComparison.OrdinalIgnoreCase) && (string.IsNullOrWhiteSpace(x.RoleName) || string.Equals(x.RoleName, savedItem.RoleName, StringComparison.OrdinalIgnoreCase)));
			string user;
			string host;
			int port;
			if (sameBase != null)
			{
				if (string.IsNullOrWhiteSpace(sameBase.RoleName) && !string.IsNullOrWhiteSpace(savedItem.RoleName))
				{
					sameBase.RoleName = savedItem.RoleName;
				}
				if (sameBase.ListenPort <= 0 && savedItem.ListenPort > 0)
				{
					sameBase.ListenPort = savedItem.ListenPort;
				}
				sameBase.Enabled = savedItem.Enabled;
				sameBase.AutoStart = savedItem.AutoStart;
				if (string.IsNullOrWhiteSpace(sameBase.ClientDir))
				{
					sameBase.ClientDir = savedItem.ClientDir ?? "";
				}
			}
			else if (!list.Any((Endpoint x) => string.Equals(x.CardKey, itemCardKey, StringComparison.OrdinalIgnoreCase) || (string.IsNullOrWhiteSpace(savedItem.RoleName) && string.Equals(x.Key, savedItem.Key, StringComparison.OrdinalIgnoreCase))) && TryParseKey(savedItem.Key, out user, out host, out port))
			{
				if (IsInvalidHost(host) || port <= 0)
				{
					LogHelper.Log("[实例多开] 忽略空地址角色绑定：" + savedItem.Key);
					continue;
				}
				list.Add(new Endpoint
				{
					User = user,
					Host = host,
					Port = port,
					ListenPort = savedItem.ListenPort,
					Enabled = savedItem.Enabled,
					Group = "机器人代理",
					RoleName = (savedItem.RoleName ?? ""),
					ServerHint = InferServerHint(host),
					ClientDir = (savedItem.ClientDir ?? "")
				});
			}
		}
		HashSet<string> claimedLegacyKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (ProxyGroup group in SettingsManager.Instance.ProxyGroups ?? new List<ProxyGroup>())
		{
			string groupTag = ((group.Name ?? "").Contains("脱盒", StringComparison.OrdinalIgnoreCase) ? "脱盒代理" : "机器人代理");
			foreach (ProxyGroupRole role in group.Roles ?? new List<ProxyGroupRole>())
			{
				string key = KeyOf(role, group);
				if (string.IsNullOrWhiteSpace(role.Account) || !TryParseKey(key, out var user2, out var host2, out var port2) || IsInvalidHost(host2) || port2 <= 0)
				{
					continue;
				}
				string roleName = role.RoleName ?? "";
				Endpoint existing = null;
				existing = (string.IsNullOrWhiteSpace(roleName) ? list.FirstOrDefault((Endpoint x) => string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase)) : (list.FirstOrDefault((Endpoint x) => string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase) && string.Equals(x.RoleName ?? "", roleName, StringComparison.OrdinalIgnoreCase)) ?? list.FirstOrDefault((Endpoint x) => string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(x.RoleName))));
				if (existing != null)
				{
					existing.Group = groupTag;
					if (string.IsNullOrWhiteSpace(existing.RoleName) && !string.IsNullOrWhiteSpace(roleName))
					{
						existing.RoleName = roleName;
					}
					if (string.IsNullOrWhiteSpace(existing.ServerHint))
					{
						existing.ServerHint = InferServerHint(host2);
					}
					if (role.ListenPort >= 1 && role.ListenPort <= 65535)
					{
						existing.ListenPort = role.ListenPort;
					}
					continue;
				}
				NexusEndpointSetting roleSaved = null;
				string roleCardKey = (string.IsNullOrWhiteSpace(roleName) ? key : (key + "#" + roleName));
				if (!saved.TryGetValue(roleCardKey, out roleSaved) && !string.IsNullOrWhiteSpace(roleName) && saved.TryGetValue(key, out var legacy) && claimedLegacyKeys.Add(key))
				{
					roleSaved = legacy;
				}
				int listenPort = ((role.ListenPort >= 1 && role.ListenPort <= 65535) ? role.ListenPort : (roleSaved?.ListenPort ?? 0));
				if (listenPort <= 0)
				{
					for (; list.Any((Endpoint x) => x.ListenPort == next); next++)
					{
					}
					listenPort = next++;
				}
				list.Add(new Endpoint
				{
					User = user2,
					Host = host2,
					Port = port2,
					ListenPort = listenPort,
					Enabled = (roleSaved?.Enabled ?? false),
					AutoStart = (roleSaved?.AutoStart ?? false),
					Group = groupTag,
					RoleName = roleName,
					ServerHint = InferServerHint(host2),
					ClientDir = (roleSaved?.ClientDir ?? "")
				});
			}
		}
		ApplyRoleNames(list);
		foreach (Endpoint e2 in list)
		{
			if (saved.TryGetValue(e2.CardKey, out var cardSaved))
			{
				e2.AutoStart = cardSaved.AutoStart;
			}
		}
		Dictionary<string, int> cardCountByKey = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
		foreach (Endpoint e3 in list)
		{
			cardCountByKey.TryGetValue(e3.Key, out var n);
			cardCountByKey[e3.Key] = n + 1;
		}
		foreach (Endpoint e4 in list)
		{
			if (!saved.ContainsKey(e4.CardKey) && cardCountByKey.TryGetValue(e4.Key, out var cards) && cards == 1 && saved.TryGetValue(e4.Key, out var baseSaved))
			{
				e4.AutoStart = baseSaved.AutoStart;
			}
		}
		for (int i = 0; i < list.Count; i++)
		{
			for (int j = list.Count - 1; j > i; j--)
			{
				if (string.Equals(list[i].CardKey, list[j].CardKey, StringComparison.OrdinalIgnoreCase))
				{
					Endpoint keep = list[i];
					Endpoint drop = list[j];
					if (keep.ListenPort <= 0 && drop.ListenPort > 0)
					{
						keep.ListenPort = drop.ListenPort;
					}
					keep.Enabled = keep.Enabled || drop.Enabled;
					keep.AutoStart = keep.AutoStart || drop.AutoStart;
					if (string.IsNullOrWhiteSpace(keep.Group) || keep.Group == "默认")
					{
						keep.Group = drop.Group;
					}
					list.RemoveAt(j);
					LogHelper.Log("[实例多开] 合并重复卡片：" + keep.CardKey);
				}
			}
		}
		PurgeStaleHiddenCards();
		HashSet<string> hidden = new HashSet<string>(SettingsManager.Instance.NexusHiddenCards ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
		if (hidden.Count > 0)
		{
			int removed = list.RemoveAll((Endpoint endpoint) => hidden.Contains(endpoint.CardKey) || (string.IsNullOrWhiteSpace(endpoint.RoleName) && hidden.Contains(endpoint.Key)));
			if (removed > 0)
			{
				LogHelper.Log("[实例多开] 已隐藏 " + removed + " 个被删除卡片的角色");
			}
		}
		ResolvePortConflicts(list);
		ApplySessionOverflow(list);
		LogAlignment(list);
		return list;
	}

	private static void ResolvePortConflicts(List<Endpoint> list)
	{
		try
		{
			HashSet<int> used = new HashSet<int>();
			int reserved = SettingsManager.Instance.ProxyListenPort;
			if (reserved > 0)
			{
				used.Add(reserved);
			}
			int moved = 0;
			foreach (Endpoint e in list)
			{
				if (e.ListenPort <= 0 || used.Add(e.ListenPort))
				{
					continue;
				}
				int next = Math.Max(20000, e.ListenPort + 1);
				while (used.Contains(next) || next > 65535)
				{
					next++;
					if (next > 65535)
					{
						next = 20001;
						break;
					}
				}
				int old = e.ListenPort;
				e.ListenPort = next;
				used.Add(next);
				moved++;
				PersistEndpointPort(e, next);
				LogHelper.Log("[实例多开] 端口冲突：角色「" + (string.IsNullOrWhiteSpace(e.RoleName) ? e.User : e.RoleName) + "」原端口 " + old + " 已被占用，改用 " + next + "（目标 " + e.ServerKey + "）");
				if (IsBotGroup(e) && e.Enabled && SettingsManager.Instance.AutoStartBotOnStartup && HasUsableAccount(e))
				{
					string botUser = (string.IsNullOrWhiteSpace(e.RoleName) ? e.User : e.RoleName);
					EnsureBotAccount(e.ServerHint, botUser, next, "机器人代理", e.CardKey, ClientDirOf(e));
				}
			}
			if (moved > 0)
			{
				LogHelper.Log("[实例多开] 端口冲突自愈：本次调整 " + moved + " 张卡片的本地端口");
			}
		}
		catch (Exception ex)
		{
			LogHelper.Log("[实例多开] 端口冲突自愈失败：" + ex.Message);
		}
	}

	private static void PurgeStaleHiddenCards()
	{
		try
		{
			AppSettings cfg = SettingsManager.Instance;
			List<string> hidden = cfg.NexusHiddenCards;
			if (hidden == null || hidden.Count == 0)
			{
				return;
			}
			HashSet<string> stillInGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (ProxyGroup group in cfg.ProxyGroups ?? new List<ProxyGroup>())
			{
				foreach (ProxyGroupRole role in group.Roles ?? new List<ProxyGroupRole>())
				{
					if (role != null && !string.IsNullOrWhiteSpace(role.Account))
					{
						string baseKey = KeyOf(role, group);
						stillInGroups.Add(baseKey);
						if (!string.IsNullOrWhiteSpace(role.RoleName))
						{
							stillInGroups.Add(baseKey + "#" + role.RoleName);
						}
					}
				}
			}
			if (stillInGroups.Count != 0)
			{
				int restored = hidden.RemoveAll((string k) => stillInGroups.Contains(k) && !IsBotTombstoned(k));
				if (restored > 0)
				{
					SettingsManager.Save(cfg);
					LogHelper.Log("[实例多开] 自愈：已恢复 " + restored + " 个被隐藏的卡片（对应角色仍在快速启动分组里）");
				}
			}
		}
		catch (Exception ex)
		{
			LogHelper.Log("[实例多开] 恢复隐藏卡片失败：" + ex.Message);
		}
	}

	private static void LogAlignment(List<Endpoint> list)
	{
		try
		{
			StringBuilder sb = new StringBuilder();
			foreach (Endpoint e in list.OrderBy((Endpoint x) => x.ListenPort))
			{
				var (host, port) = ResolveTarget(e);
				sb.Append(e.Key).Append('|').Append(e.ListenPort)
					.Append('>')
					.Append(host)
					.Append(':')
					.Append(port)
					.Append('|')
					.Append(e.Enabled)
					.Append('|')
					.Append(e.Group)
					.Append('\n');
			}
			string signature = sb.ToString();
			if (signature == _lastAlignmentSignature)
			{
				return;
			}
			_lastAlignmentSignature = signature;
			foreach (Endpoint e2 in list.OrderBy((Endpoint x) => x.ListenPort))
			{
				(string Host, int Port) tuple2 = ResolveTarget(e2);
				string host2 = tuple2.Host;
				int port2 = tuple2.Port;
				string name = (string.IsNullOrWhiteSpace(e2.RoleName) ? e2.User : e2.RoleName);
				LogHelper.Log("[端口对准] " + name + " 本地 127.0.0.1:" + e2.ListenPort + " → " + host2 + ":" + port2 + "（" + e2.Group + (e2.Enabled ? "，已启用" : "，未启用") + "）");
			}
			foreach (IGrouping<int, Endpoint> reused in from x in list
				where x.ListenPort > 0
				group x by x.ListenPort into g
				where g.Count() > 1
				select g)
			{
				LogHelper.Log("[端口对准] 注意：本地端口 " + reused.Key + " 被多个角色共用：" + string.Join("、", reused.Select((Endpoint x) => string.IsNullOrWhiteSpace(x.RoleName) ? x.User : x.RoleName)));
			}
		}
		catch
		{
		}
	}

	public static string KeyOf(ProxyGroupRole role, ProxyGroup group)
	{
		string server = ((!string.IsNullOrWhiteSpace(role.ServerName)) ? role.ServerName : (group?.ServerName ?? ""));
		string host = server ?? "";
		int port = 25565;
		int colon = host.LastIndexOf(':');
		if (colon > 0 && int.TryParse(host.Substring(colon + 1), out var parsed))
		{
			port = parsed;
			host = host.Substring(0, colon);
		}
		return role.Account + "@" + host + ":" + port;
	}

	private static void ApplyRoleNames(List<Endpoint> list)
	{
		Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		foreach (ProxyGroup group in SettingsManager.Instance.ProxyGroups ?? new List<ProxyGroup>())
		{
			foreach (ProxyGroupRole role in group.Roles ?? new List<ProxyGroupRole>())
			{
				string server = (string.IsNullOrWhiteSpace(role.ServerName) ? group.ServerName : role.ServerName);
				string host = server ?? "";
				int port = 25565;
				int colon = host.LastIndexOf(':');
				if (colon > 0 && int.TryParse(host.Substring(colon + 1), out var parsed))
				{
					port = parsed;
					host = host.Substring(0, colon);
				}
				string key = role.Account + "@" + host + ":" + port;
				if (!map.ContainsKey(key) && !string.IsNullOrWhiteSpace(role.RoleName))
				{
					map[key] = role.RoleName;
				}
			}
		}
		foreach (Endpoint e in list)
		{
			if (map.TryGetValue(e.Key, out var name) && string.IsNullOrWhiteSpace(e.RoleName))
			{
				e.RoleName = name;
			}
		}
	}

	private static List<(NexusConfigService.Account Account, string Hint)> LoadAllAccounts(string gameDir)
	{
		List<(NexusConfigService.Account, string)> result = new List<(NexusConfigService.Account, string)>();
		List<string> dirs = new List<string>();
		AddDir(gameDir);
		try
		{
			string pcl = (SettingsManager.Instance.PclPath ?? "").Trim();
			string versions = Path.Combine(Path.GetDirectoryName(pcl) ?? "", ".minecraft", "versions");
			if (Directory.Exists(versions))
			{
				foreach (string dir in Directory.EnumerateDirectories(versions))
				{
					string name = Path.GetFileName(dir);
					if (name.Contains("挂号版", StringComparison.OrdinalIgnoreCase) && !IsBackupDir(dir) && File.Exists(Path.Combine(dir, "config", "mythosnexus.json")))
					{
						AddDir(dir);
					}
				}
			}
		}
		catch
		{
		}
		foreach (string dir2 in dirs)
		{
			string hint = InferServerHint(Path.GetFileName(dir2));
			try
			{
				NexusConfigService.Snapshot snapshot = NexusConfigService.Load(dir2);
				foreach (NexusConfigService.Account account in snapshot.Accounts ?? new List<NexusConfigService.Account>())
				{
					result.Add((account, hint));
				}
			}
			catch (Exception ex)
			{
				LogHelper.Log("[实例多开] 读取客户端花名册失败（" + dir2 + "）：" + ex.Message);
			}
		}
		return result;
		void AddDir(string text)
		{
			if (!string.IsNullOrWhiteSpace(text) && Directory.Exists(text) && !dirs.Any((string x) => string.Equals(x, text, StringComparison.OrdinalIgnoreCase)))
			{
				dirs.Add(text);
			}
		}
	}

	private static string InferServerHint(string text)
	{
		if (string.IsNullOrWhiteSpace(text))
		{
			return "";
		}
		if (text.Contains("元素", StringComparison.OrdinalIgnoreCase))
		{
			return "元素之诗";
		}
		if (text.Contains("失落", StringComparison.OrdinalIgnoreCase))
		{
			return "失落世界";
		}
		return "";
	}

	private static (string Host, int Port) ResolveTarget(Endpoint e)
	{
		string host = (e.Host ?? "").Trim();
		int port = ((e.Port > 0) ? e.Port : 25565);
		ServerPreset preset = FindPreset(host);
		if (preset == null && IsPlaceholderHost(host))
		{
			string hint = ((!string.IsNullOrWhiteSpace(e.ServerHint)) ? e.ServerHint : (SettingsManager.Instance.ProxyPresetName ?? ""));
			preset = FindPreset(hint) ?? FindPreset("元素之诗");
		}
		if (preset != null)
		{
			return (Host: preset.Host, Port: preset.Port);
		}
		return (Host: host, Port: port);
	}

	private static ServerPreset? FindPreset(string name)
	{
		if (string.IsNullOrWhiteSpace(name))
		{
			return null;
		}
		ServerPreset preset = ServerPresets.Find(name);
		if (preset != null)
		{
			return preset;
		}
		preset = ServerPresets.All.FirstOrDefault((ServerPreset p) => string.Equals(p.Host, name, StringComparison.OrdinalIgnoreCase));
		if (preset != null)
		{
			return preset;
		}
		return ServerPresets.All.FirstOrDefault((ServerPreset p) => (!string.IsNullOrWhiteSpace(p.Name) && name.Contains(p.Name, StringComparison.OrdinalIgnoreCase)) || (!string.IsNullOrWhiteSpace(name) && p.Name.Contains(name, StringComparison.OrdinalIgnoreCase)));
	}

	public static void SyncModDebugFlag(bool on)
	{
		try
		{
			string dir = ResolveGameDir();
			if (!string.IsNullOrWhiteSpace(dir))
			{
				try
				{
					string cfgDir = Path.Combine(dir, "config");
					Directory.CreateDirectory(cfgDir);
					File.WriteAllText(Path.Combine(cfgDir, "nexus-debug.txt"), on ? "1" : "0");
				}
				catch
				{
				}
			}
			LogHelper.Log("[调试模式] 模组诊断日志开关 → " + (on ? "开" : "关"));
		}
		catch (Exception ex)
		{
			LogHelper.Log("[调试模式] 同步模组开关失败：" + ex.Message);
		}
	}

	private static bool IsElementPoetryTarget(string host, int port)
	{
		ServerPreset preset = ServerPresets.Find("元素之诗");
		return preset != null && string.Equals(preset.Host, host, StringComparison.OrdinalIgnoreCase) && preset.Port == port;
	}

	public static void FlushPendingElementPoetryWarn()
	{
		int pending = Interlocked.Exchange(ref _pendingWarnCount, 0);
		if (pending > 0)
		{
			ShowElementPoetryWarn(pending);
		}
	}

	private static void WarnElementPoetryOverLimit(int willBeCount)
	{
		try
		{
			AppSettings cfg = SettingsManager.Instance;
			if (cfg.ElementPoetryWarnCount < 3)
			{
				cfg.ElementPoetryWarnCount++;
				SettingsManager.Save(cfg);
				LogHelper.Log("[实例多开] 元素之诗机器人代理第 " + willBeCount + " 个，提醒 " + cfg.ElementPoetryWarnCount + "/" + 3);
				if (BatchMode)
				{
					_pendingWarnCount = willBeCount;
				}
				else
				{
					ShowElementPoetryWarn(willBeCount);
				}
			}
		}
		catch (Exception ex)
		{
			LogHelper.Log("[实例多开] 元素之诗提醒失败：" + ex.Message);
		}
	}

	private static void ShowElementPoetryWarn(int willBeCount)
	{
		try
		{
			MainWindow win = MainWindow.Instance;
			if (win == null)
			{
				return;
			}
			win.DispatcherQueue.TryEnqueue(async () =>
			{
				try
				{
					if (!(win.Content?.XamlRoot == null))
					{
						ContentDialog dialog = new ContentDialog
						{
							Title = "元素之诗 · 机器人代理数量提醒",
							Content = NexusNotice.BuildElementPoetryContent(willBeCount),
							PrimaryButtonText = "知道了",
							CloseButtonText = "继续启动",
							DefaultButton = ContentDialogButton.Primary,
							XamlRoot = win.Content.XamlRoot
						};
						await DialogGate.ShowAsync(dialog);
					}
				}
				catch (Exception ex2)
				{
					Exception ex3 = ex2;
					LogHelper.Log("[实例多开] 元素之诗提醒弹窗失败：" + ex3.Message);
				}
			});
		}
		catch (Exception ex)
		{
			LogHelper.Log("[实例多开] 元素之诗提醒失败：" + ex.Message);
		}
	}

	private static bool IsPlaceholderHost(string host)
	{
		if (string.IsNullOrWhiteSpace(host))
		{
			return true;
		}
		string value = host.Trim();
		return string.Equals(value, "null", StringComparison.OrdinalIgnoreCase) || string.Equals(value, "localhost", StringComparison.OrdinalIgnoreCase) || string.Equals(value, "127.0.0.1", StringComparison.Ordinal) || string.Equals(value, "::1", StringComparison.Ordinal) || string.Equals(value, "0.0.0.0", StringComparison.Ordinal);
	}

	private static bool IsInvalidHost(string host)
	{
		if (string.IsNullOrWhiteSpace(host))
		{
			return true;
		}
		string value = host.Trim();
		return string.Equals(value, "null", StringComparison.OrdinalIgnoreCase) || string.Equals(value, "(null)", StringComparison.OrdinalIgnoreCase) || string.Equals(value, "undefined", StringComparison.OrdinalIgnoreCase);
	}

	private static void SanitizeSavedEndpoints()
	{
		AppSettings cfg = SettingsManager.Instance;
		List<NexusEndpointSetting> raw = cfg.NexusEndpoints;
		if (raw == null || raw.Count == 0)
		{
			return;
		}
		List<NexusEndpointSetting> cleaned = new List<NexusEndpointSetting>(raw.Count);
		foreach (NexusEndpointSetting item in raw)
		{
			if (item != null && !string.IsNullOrWhiteSpace(item.Key))
			{
				if (!TryParseKey(item.Key, out var _, out var host, out var port) || IsInvalidHost(host) || port <= 0)
				{
					LogHelper.Log("[实例多开] 已清理无效角色绑定：" + item.Key);
				}
				else
				{
					cleaned.Add(item);
				}
			}
		}
		if (cleaned.Count != raw.Count)
		{
			cfg.NexusEndpoints = cleaned;
			SettingsManager.Save(cfg);
		}
	}

	private static bool TryParseKey(string key, out string user, out string host, out int port)
	{
		user = "";
		host = "";
		port = 25565;
		if (string.IsNullOrWhiteSpace(key))
		{
			return false;
		}
		int at = key.LastIndexOf('@');
		if (at <= 0 || at >= key.Length - 1)
		{
			return false;
		}
		user = key.Substring(0, at);
		string server = key.Substring(at + 1);
		int colon = server.LastIndexOf(':');
		if (colon <= 0 || colon >= server.Length - 1)
		{
			host = server;
			return true;
		}
		host = server.Substring(0, colon);
		return int.TryParse(server.Substring(colon + 1), out port) && port > 0;
	}

	public static void Save(IEnumerable<Endpoint> endpoints)
	{
		AppSettings cfg = SettingsManager.Instance;
		cfg.NexusEndpoints = endpoints.Select((Endpoint e) => new NexusEndpointSetting
		{
			Key = e.Key,
			RoleName = (e.RoleName ?? ""),
			ListenPort = e.ListenPort,
			Enabled = e.Enabled,
			AutoStart = e.AutoStart
		}).ToList();
		SettingsManager.Save(cfg);
	}

	public static bool SetCardAutoStart(Endpoint e, bool autoStart)
	{
		try
		{
			AppSettings cfg = SettingsManager.Instance;
			string cardKey = e.CardKey;
			NexusEndpointSetting item = (cfg.NexusEndpoints ?? new List<NexusEndpointSetting>()).FirstOrDefault((NexusEndpointSetting x) => string.Equals(CardKeyOf(x), cardKey, StringComparison.OrdinalIgnoreCase));
			bool changed = false;
			if (item == null)
			{
				cfg.NexusEndpoints.Add(new NexusEndpointSetting
				{
					Key = e.Key,
					RoleName = (e.RoleName ?? ""),
					ListenPort = e.ListenPort,
					Enabled = e.Enabled,
					AutoStart = autoStart
				});
				changed = true;
			}
			else
			{
				if (string.IsNullOrWhiteSpace(item.RoleName) && !string.IsNullOrWhiteSpace(e.RoleName))
				{
					item.RoleName = e.RoleName;
					changed = true;
				}
				if (item.AutoStart != autoStart)
				{
					item.AutoStart = autoStart;
					changed = true;
				}
			}
			if (changed)
			{
				SettingsManager.Save(cfg);
				LogHelper.Log("[实例多开] 卡片自启动 = " + (autoStart ? "开" : "关") + "：" + cardKey);
			}
			return true;
		}
		catch (Exception ex)
		{
			LogHelper.Log("[实例多开] 保存卡片自启动开关失败：" + ex.Message);
			return false;
		}
	}

	public static int StartMembers(string gameDir, IEnumerable<string> cardKeys)
	{
		HashSet<string> wanted = new HashSet<string>(cardKeys ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
		if (wanted.Count == 0)
		{
			return 0;
		}
		List<Endpoint> all = Load(gameDir);
		IEnumerable<Endpoint> source = all.Where((Endpoint e) => wanted.Contains(e.CardKey));
		if (!source.Any())
		{
			source = all.Where((Endpoint e) => wanted.Contains(e.Key));
		}
		int started = Start(source);
		if (!BatchMode)
		{
			ApplyRoleFiles(all, (from b in ProxyCaptureService.ActiveBindingsSnapshot()
				select b.ListenPort).ToList());
		}
		return started;
	}

	private static bool IsBotGroup(Endpoint e)
	{
		return string.Equals(e.Group, "机器人代理", StringComparison.OrdinalIgnoreCase);
	}

	public static int RecreateBotCardsForClient(string clientDir)
	{
		if (string.IsNullOrWhiteSpace(clientDir))
		{
			return 0;
		}
		try
		{
			string gameDir = ResolveGameDir();
			if (string.IsNullOrWhiteSpace(gameDir))
			{
				return 0;
			}
			List<Endpoint> all = Load(gameDir);
			int count = 0;
			foreach (Endpoint e in all)
			{
				if (e.Enabled && IsBotGroup(e) && e.ListenPort > 0 && InDisplayScope(e) && HasUsableAccount(e) && string.Equals(ClientDirOf(e), clientDir, StringComparison.OrdinalIgnoreCase))
				{
					string botUser = (string.IsNullOrWhiteSpace(e.RoleName) ? e.User : e.RoleName);
					if (EnsureBotAccount(e.ServerHint, botUser, e.ListenPort, "机器人代理", e.CardKey, ClientDirOf(e)))
					{
						MarkBotAccountWritten(ClientDirOf(e), botUser, e.ListenPort);
						count++;
					}
				}
			}
			return count;
		}
		catch (Exception ex)
		{
			LogHelper.Log("[游戏监听] 重写机器人代理卡片失败：" + ex.Message);
			return 0;
		}
	}

	public static int RestartAutoStartBotsForClient(string clientDir)
	{
		if (string.IsNullOrWhiteSpace(clientDir))
		{
			return 0;
		}
		try
		{
			string gameDir = ResolveGameDir();
			if (string.IsNullOrWhiteSpace(gameDir))
			{
				return 0;
			}
			List<Endpoint> all = Load(gameDir);
			IReadOnlyList<ProxyCaptureService.ActiveBindingInfo> active = ProxyCaptureService.ActiveBindingsSnapshot();
			HashSet<int> botPorts = (from b in active
				where (b.Tag ?? "").StartsWith("nexus-", StringComparison.OrdinalIgnoreCase)
				select b.ListenPort).ToHashSet();
			List<Endpoint> targets = all.Where((Endpoint e) => e.Enabled && IsBotGroup(e) && e.ListenPort > 0 && InDisplayScope(e) && HasUsableAccount(e) && string.Equals(ClientDirOf(e), clientDir, StringComparison.OrdinalIgnoreCase)).ToList();
			if (targets.Count == 0)
			{
				return 0;
			}
			List<Endpoint> missing = targets.Where((Endpoint e) => !botPorts.Contains(e.ListenPort)).ToList();
			if (missing.Count == 0)
			{
				LogHelper.Log("[游戏监听] 自启动机器人代理 " + targets.Count + " 个都已在监听，无需重启");
				return 0;
			}
			Task.Run(async () =>
			{
				int ok = 0;
				foreach (Endpoint e in missing)
				{
					try
					{
						if (StartMembers(gameDir, new string[1] { e.CardKey }) > 0)
						{
							ok++;
						}
					}
					catch (Exception ex2)
					{
						LogHelper.Log("[游戏监听] 补启动机器人失败（" + e.CardKey + "）：" + ex2.Message);
					}
					await Task.Delay(1200).ConfigureAwait(continueOnCapturedContext: false);
				}
				LogHelper.Log("[游戏监听] 补齐自启动机器人代理：" + ok + "/" + missing.Count + " 个已建立监听");
			});
			LogHelper.Log("[游戏监听] 自启动机器人代理 " + targets.Count + " 个，其中 " + missing.Count + " 个缺监听，开始逐个补齐");
			return missing.Count;
		}
		catch (Exception ex)
		{
			LogHelper.Log("[游戏监听] 重启自启动机器人代理失败：" + ex.Message);
			return 0;
		}
	}

	public static List<(string RoleName, int OldPort, int NewPort)> SyncGroupRolePorts(ProxyGroup group)
	{
		List<(string, int, int)> changed = new List<(string, int, int)>();
		if (group?.Roles == null || group.Roles.Count == 0)
		{
			return changed;
		}
		AppSettings cfg = SettingsManager.Instance;
		List<NexusEndpointSetting> list = cfg.NexusEndpoints ?? new List<NexusEndpointSetting>();
		string server = (group.ServerName ?? "").Trim();
		foreach (ProxyGroupRole role in group.Roles)
		{
			if (role == null || string.IsNullOrWhiteSpace(role.RoleName) || role.ListenPort <= 0)
			{
				continue;
			}
			List<NexusEndpointSetting> matched = list.Where((NexusEndpointSetting nexusEndpointSetting) => nexusEndpointSetting != null && string.Equals((nexusEndpointSetting.RoleName ?? "").Trim(), role.RoleName.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
			if (server.Length > 0)
			{
				List<NexusEndpointSetting> byServer = matched.Where((NexusEndpointSetting nexusEndpointSetting) => (nexusEndpointSetting.Key ?? "").IndexOf(server, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
				if (byServer.Count > 0)
				{
					matched = byServer;
				}
			}
			int oldPort = 0;
			foreach (NexusEndpointSetting s in matched)
			{
				if (s.ListenPort != role.ListenPort)
				{
					if (oldPort == 0)
					{
						oldPort = s.ListenPort;
					}
					s.ListenPort = role.ListenPort;
				}
			}
			string hint = (string.IsNullOrWhiteSpace(role.ServerName) ? server : role.ServerName);
			bool live = ProxyCaptureService.ActiveBindingsSnapshot().Any((ProxyCaptureService.ActiveBindingInfo b) => string.Equals((b.LoginName ?? "").Trim(), role.RoleName.Trim(), StringComparison.OrdinalIgnoreCase) && (b.ListenPort == role.ListenPort || (oldPort > 0 && b.ListenPort == oldPort)));
			if (!string.IsNullOrWhiteSpace(hint) && (live || SettingsManager.Instance.AutoStartBotOnStartup))
			{
				EnsureBotAccount(hint, role.RoleName, role.ListenPort);
			}
			if (oldPort != role.ListenPort)
			{
				changed.Add((role.RoleName, oldPort, role.ListenPort));
			}
		}
		SettingsManager.Save(cfg);
		return changed;
	}

	public static bool MoveRoleProxy(string gameDir, string roleName, int oldPort, int newPort)
	{
		try
		{
			IReadOnlyList<ProxyCaptureService.ActiveBindingInfo> live = ProxyCaptureService.ActiveBindingsSnapshot();
			if (live.Any((ProxyCaptureService.ActiveBindingInfo b) => b.ListenPort == newPort))
			{
				return true;
			}
			if (oldPort <= 0 || !live.Any((ProxyCaptureService.ActiveBindingInfo b) => b.ListenPort == oldPort && (string.Equals((b.LoginName ?? "").Trim(), (roleName ?? "").Trim(), StringComparison.OrdinalIgnoreCase) || (b.Tag ?? "").StartsWith("nexus-", StringComparison.OrdinalIgnoreCase))))
			{
				LogHelper.Log("[快速启动] 端口更新：" + roleName + " " + newPort + "（该角色未在运行，仅改配置）");
				return true;
			}
			if (oldPort > 0)
			{
				ProxyCaptureService.StopBindingForRole(oldPort, roleName);
			}
			List<Endpoint> all = Load(gameDir);
			Endpoint ep = all.FirstOrDefault((Endpoint e) => e.ListenPort == newPort && string.Equals((e.RoleName ?? "").Trim(), (roleName ?? "").Trim(), StringComparison.OrdinalIgnoreCase)) ?? all.FirstOrDefault((Endpoint e) => e.ListenPort == newPort);
			if (ep == null)
			{
				LogHelper.Log("[快速启动] 端口迁移：找不到端口 " + newPort + " 对应的卡片（角色 " + roleName + "）");
				return false;
			}
			int started = StartMembers(gameDir, new string[1] { ep.CardKey });
			bool listening = ProxyCaptureService.ActiveBindingsSnapshot().Any((ProxyCaptureService.ActiveBindingInfo b) => b.ListenPort == newPort);
			LogHelper.Log("[快速启动] 端口迁移：" + roleName + " " + oldPort + " → " + newPort + "，已提交 " + started + " 条，监听=" + listening);
			return listening;
		}
		catch (Exception ex)
		{
			LogHelper.Log("[快速启动] 端口迁移失败（" + roleName + " → " + newPort + "）：" + ex.Message);
			return false;
		}
	}

	public static int DedupeRoleProxiesAndRetarget(string gameDir)
	{
		int removed = 0;
		try
		{
			IReadOnlyList<ProxyCaptureService.ActiveBindingInfo> active = ProxyCaptureService.ActiveBindingsSnapshot();
			Dictionary<string, int> keep = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
			List<(int, int, string)> duplicates = new List<(int, int, string)>();
			foreach (ProxyCaptureService.ActiveBindingInfo b in active)
			{
				string key = (b.LoginName ?? "").Trim() + "|" + (b.TargetHost ?? "").ToLowerInvariant() + ":" + b.TargetPort;
				if (keep.TryGetValue(key, out var keepPort))
				{
					duplicates.Add((b.ListenPort, keepPort, (b.LoginName ?? "").Trim()));
				}
				else
				{
					keep[key] = b.ListenPort;
				}
			}
			if (duplicates.Count == 0)
			{
				return 0;
			}
			AppSettings cfg = SettingsManager.Instance;
			bool changed = false;
			foreach (var item in duplicates)
			{
				int dupPort = item.Item1;
				int keepPort2 = item.Item2;
				string login = item.Item3;
				ProxyCaptureService.ActiveBindingInfo dupBinding = active.FirstOrDefault((ProxyCaptureService.ActiveBindingInfo activeBindingInfo) => activeBindingInfo.ListenPort == dupPort && string.Equals((activeBindingInfo.LoginName ?? "").Trim(), login, StringComparison.OrdinalIgnoreCase));
				if (!ProxyCaptureService.StopBindingForRole(dupPort, login))
				{
					continue;
				}
				removed++;
				if (dupBinding != null && (dupBinding.Tag ?? "").StartsWith("nexus-", StringComparison.OrdinalIgnoreCase))
				{
					RemoveBotAccountFromAllClients(login, dupPort);
				}
				foreach (NexusEndpointSetting s in cfg.NexusEndpoints ?? new List<NexusEndpointSetting>())
				{
					if (s.ListenPort == dupPort && string.Equals((s.RoleName ?? "").Trim(), login, StringComparison.OrdinalIgnoreCase))
					{
						s.ListenPort = keepPort2;
						changed = true;
					}
				}
				LogHelper.Log("[代理抓取] 去重：角色 " + login + " 重复监听 127.0.0.1:" + dupPort + " 已停掉，配置改指向 " + keepPort2);
			}
			if (changed)
			{
				SettingsManager.Save(cfg);
				ApplyRoleFilesNow(gameDir);
			}
		}
		catch (Exception ex)
		{
			LogHelper.Log("[代理抓取] 巡检去重失败：" + ex.Message);
		}
		return removed;
	}

	public static void ApplyRoleFilesNow(string gameDir)
	{
		try
		{
			if (!string.IsNullOrWhiteSpace(gameDir))
			{
				List<Endpoint> all = Load(gameDir);
				ApplyRoleFiles(all, (from b in ProxyCaptureService.ActiveBindingsSnapshot()
					select b.ListenPort).ToList());
			}
		}
		catch (Exception ex)
		{
			LogHelper.Log("[实例多开] 批量写回客户端账号失败：" + ex.Message);
		}
	}

	public static int RemoveQuickStartRole(Endpoint e)
	{
		int removed = 0;
		try
		{
			AppSettings cfg = SettingsManager.Instance;
			string roleName = e.RoleName ?? "";
			foreach (ProxyGroup group in cfg.ProxyGroups ?? new List<ProxyGroup>())
			{
				List<ProxyGroupRole> roles = group.Roles;
				if (roles == null || roles.Count == 0)
				{
					continue;
				}
				for (int i = roles.Count - 1; i >= 0; i--)
				{
					ProxyGroupRole role = roles[i];
					if (!string.Equals(KeyOf(role, group), e.Key, StringComparison.OrdinalIgnoreCase))
					{
						continue;
					}
					bool num;
					if (!string.IsNullOrWhiteSpace(roleName))
					{
						num = string.Equals(role.RoleName ?? "", roleName, StringComparison.OrdinalIgnoreCase);
					}
					else
					{
						if (role.ListenPort == e.ListenPort)
						{
							goto IL_00f5;
						}
						num = role.ListenPort <= 0;
					}
					if (!num)
					{
						continue;
					}
					goto IL_00f5;
					IL_00f5:
					roles.RemoveAt(i);
					removed++;
					LogHelper.Log("[实例多开] 已删除快速启动角色：" + (string.IsNullOrWhiteSpace(role.RoleName) ? role.Account : role.RoleName) + "（分组 " + group.Name + "）");
				}
			}
		}
		catch (Exception ex)
		{
			LogHelper.Log("[实例多开] 删除快速启动角色失败：" + ex.Message);
		}
		return removed;
	}

	private static ProxyGroupRole? FindBotRole(Endpoint e)
	{
		IEnumerable<ProxyGroup> groups = SettingsManager.Instance.ProxyGroups ?? new List<ProxyGroup>();
		ProxyGroupRole byName = groups.SelectMany((ProxyGroup g) => g.Roles ?? new List<ProxyGroupRole>()).FirstOrDefault((ProxyGroupRole r) => !string.IsNullOrWhiteSpace(e.RoleName) && string.Equals(r.RoleName, e.RoleName, StringComparison.OrdinalIgnoreCase) && string.Equals(r.Account, e.User, StringComparison.OrdinalIgnoreCase));
		return byName ?? groups.SelectMany((ProxyGroup g) => g.Roles ?? new List<ProxyGroupRole>()).FirstOrDefault((ProxyGroupRole r) => string.Equals(r.Account, e.User, StringComparison.OrdinalIgnoreCase));
	}

	private static bool AccountNameMatches(string? stored, string? input)
	{
		if (string.IsNullOrWhiteSpace(stored) || string.IsNullOrWhiteSpace(input))
		{
			return false;
		}
		string a = stored.Trim();
		string b = input.Trim();
		if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase))
		{
			return true;
		}
		return b.IndexOf('@') < 0 && a.StartsWith(b + "@", StringComparison.OrdinalIgnoreCase);
	}

	private static bool HasUsableAccount(Endpoint e)
	{
		if (e == null)
		{
			return false;
		}
		List<AccountStore.LocalAccount> accounts = AccountStore.All.ToList();
		if (accounts.Count == 0)
		{
			return false;
		}
		string user = (e.User ?? "").Trim();
		if (user.Length > 0)
		{
			int byName = accounts.FindIndex((AccountStore.LocalAccount a) => AccountNameMatches(a.Account, user));
			if (byName >= 0)
			{
				return true;
			}
		}
		ProxyGroupRole role = FindBotRole(e);
		if (role != null)
		{
			int idx = accounts.FindIndex((AccountStore.LocalAccount a) => string.Equals(a.Channel ?? "", role.Channel ?? "", StringComparison.Ordinal) && AccountNameMatches(a.Account, role.Account));
			if (idx < 0)
			{
				idx = accounts.FindIndex((AccountStore.LocalAccount a) => !string.IsNullOrWhiteSpace(a.Nickname) && string.Equals(a.Nickname, role.Account ?? "", StringComparison.OrdinalIgnoreCase));
			}
			if (idx >= 0)
			{
				return true;
			}
		}
		return false;
	}

	public static int DisableBotCardsForPorts(IEnumerable<int>? listenPorts)
	{
		HashSet<int> ports = new HashSet<int>(listenPorts ?? Enumerable.Empty<int>());
		if (ports.Count == 0)
		{
			return 0;
		}
		try
		{
			string gameDir = ResolveGameDir();
			if (string.IsNullOrWhiteSpace(gameDir))
			{
				return 0;
			}
			List<Endpoint> all = Load(gameDir);
			List<Endpoint> targets = all.Where((Endpoint endpoint) => IsBotGroup(endpoint) && endpoint.ListenPort > 0 && ports.Contains(endpoint.ListenPort)).ToList();
			if (targets.Count == 0)
			{
				return 0;
			}
			AppSettings cfg = SettingsManager.Instance;
			bool changed = false;
			foreach (Endpoint e in targets)
			{
				string botUser = (string.IsNullOrWhiteSpace(e.RoleName) ? e.User : e.RoleName);
				RemoveBotAccountFromAllClients(botUser, e.ListenPort);
				e.Enabled = false;
				NexusEndpointSetting item = (cfg.NexusEndpoints ?? new List<NexusEndpointSetting>()).FirstOrDefault((NexusEndpointSetting x) => string.Equals(CardKeyOf(x), e.CardKey, StringComparison.OrdinalIgnoreCase) || (string.IsNullOrWhiteSpace(e.RoleName) && string.Equals(x.Key, e.Key, StringComparison.OrdinalIgnoreCase) && x.ListenPort == e.ListenPort));
				if (item != null && item.Enabled)
				{
					item.Enabled = false;
					changed = true;
				}
			}
			if (changed)
			{
				SettingsManager.Save(cfg);
			}
			LogHelper.Log("[实例多开] 已在代理页停止时停用机器人卡片 " + targets.Count + " 张（端口 " + string.Join("、", targets.Select((Endpoint endpoint) => endpoint.ListenPort)) + "），避免自启动把监听挂回来");
			return targets.Count;
		}
		catch (Exception ex)
		{
			LogHelper.Log("[实例多开] 停用机器人卡片失败：" + ex.Message);
			return 0;
		}
	}

	public static int ForgetDeletedAccounts(IEnumerable<(string Channel, string Account)>? deleted)
	{
		HashSet<string> removed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		if (deleted != null)
		{
			foreach (var pair in deleted)
			{
				if (!string.IsNullOrWhiteSpace(pair.Account))
				{
					removed.Add(pair.Account.Trim());
				}
			}
		}
		if (removed.Count == 0)
		{
			return 0;
		}
		try
		{
			string gameDir = ResolveGameDir();
			List<Endpoint> all = (string.IsNullOrWhiteSpace(gameDir) ? new List<Endpoint>() : Load(gameDir));
			List<Endpoint> affected = all.Where((Endpoint endpoint) => IsRemovedAccount(endpoint.User)).ToList();
			int stopped = 0;
			foreach (Endpoint e in affected)
			{
				if (e.ListenPort > 0 && ProxyCaptureService.StopPort(e.ListenPort))
				{
					stopped++;
				}
				if (IsBotGroup(e) && e.ListenPort > 0)
				{
					string botUser = (string.IsNullOrWhiteSpace(e.RoleName) ? e.User : e.RoleName);
					RemoveBotAccountFromAllClients(botUser, e.ListenPort);
				}
			}
			AppSettings cfg = SettingsManager.Instance;
			int memoryRemoved = cfg.LastLaunchBindings?.RemoveAll((SavedProxyBinding x) => IsRemovedAccount(x.Account)) ?? 0;
			List<SavedProxyBinding> lastLaunchBindings = cfg.LastLaunchBindings;
			if (lastLaunchBindings == null || lastLaunchBindings.Count == 0)
			{
				cfg.LastLaunchSource = "";
				cfg.LastLaunchSummary = "";
			}
			int cardsRemoved = 0;
			if (cfg.NexusEndpoints != null)
			{
				cardsRemoved = cfg.NexusEndpoints.RemoveAll((NexusEndpointSetting x) =>
				{
					TryParseKey(x.Key, out var user, out var _, out var _);
					return IsRemovedAccount(user);
				});
			}
			if (cfg.NexusHiddenCards != null)
			{
				cfg.NexusHiddenCards.RemoveAll((string x) =>
				{
					TryParseKey(x, out var user, out var _, out var _);
					return IsRemovedAccount(user);
				});
			}
			TryParseKey(cfg.MarketAccountKey ?? "", out var marketUser, out var host, out var port);
			if (IsRemovedAccount(marketUser))
			{
				cfg.MarketAccountKey = "";
			}
			TryParseKey(cfg.ViewAccountKey ?? "", out var viewUser, out host, out port);
			if (IsRemovedAccount(viewUser))
			{
				cfg.ViewAccountKey = "";
			}
			if (cfg.MarketAccountKeyByGroup != null)
			{
				foreach (string key in cfg.MarketAccountKeyByGroup.Keys.ToList())
				{
					TryParseKey(cfg.MarketAccountKeyByGroup[key] ?? "", out var groupUser, out host, out port);
					if (IsRemovedAccount(groupUser))
					{
						cfg.MarketAccountKeyByGroup.Remove(key);
					}
				}
			}
			if (AccountStore.All.Count == 0)
			{
				cfg.LastLaunchBindings?.Clear();
				cfg.LastLaunchSource = "";
				cfg.LastLaunchSummary = "";
				cfg.LastAutoStartGroupNames?.Clear();
			}
			SettingsManager.Save(cfg);
			LogHelper.Log("[账号] 已清理删除账号的关联数据：账号 " + removed.Count + " 个，监听 " + stopped + " 个，机器人卡片 " + cardsRemoved + " 张，自启动记忆 " + memoryRemoved + " 条");
			return affected.Count;
		}
		catch (Exception ex)
		{
			LogHelper.Log("[账号] 清理删除账号的关联数据失败：" + ex.Message);
			return 0;
		}
		bool IsRemovedAccount(string? name)
		{
			if (string.IsNullOrWhiteSpace(name))
			{
				return false;
			}
			foreach (string account in removed)
			{
				if (AccountNameMatches(name, account) || AccountNameMatches(account, name))
				{
					return true;
				}
			}
			return false;
		}
	}

	private static int Start(IEnumerable<Endpoint> source)
	{
		List<ProxyCaptureService.ProxyBinding> bindings = new List<ProxyCaptureService.ProxyBinding>();
		List<(ProxyCaptureService.ProxyBinding, Endpoint, string, bool, bool)> plan = new List<(ProxyCaptureService.ProxyBinding, Endpoint, string, bool, bool)>();
		IReadOnlyList<ProxyCaptureService.ActiveBindingInfo> activeBindings = ProxyCaptureService.ActiveBindingsSnapshot();
		int eleBotCount = activeBindings.Count((ProxyCaptureService.ActiveBindingInfo b) => string.Equals(b.Tag, "nexus-bot", StringComparison.OrdinalIgnoreCase) && IsElementPoetryTarget(b.TargetHost ?? "", b.TargetPort));
		string marketKey = (SettingsManager.Instance.MarketAccountKey ?? "").Trim();
		foreach (Endpoint e in source.Where((Endpoint endpoint2) => endpoint2.Enabled && endpoint2.ListenPort > 0 && !string.IsNullOrWhiteSpace(endpoint2.User) && !string.IsNullOrWhiteSpace(endpoint2.Host)))
		{
			(string Host, int Port) tuple = ResolveTarget(e);
			string host = tuple.Host;
			int port = tuple.Port;
			bool isBot = string.Equals(e.Group, "机器人代理", StringComparison.OrdinalIgnoreCase);
			bool isMarket = marketKey.Length > 0 && string.Equals(e.Key, marketKey, StringComparison.OrdinalIgnoreCase);
			bool alreadyNexusListening = activeBindings.Any((ProxyCaptureService.ActiveBindingInfo b) => b.ListenPort == e.ListenPort && (b.Tag ?? "").StartsWith("nexus-", StringComparison.OrdinalIgnoreCase));
			if (isBot && !isMarket && IsElementPoetryTarget(host, port) && !alreadyNexusListening)
			{
				eleBotCount++;
				if (eleBotCount > 5)
				{
					WarnElementPoetryOverLimit(eleBotCount);
				}
			}
			string loginName = (string.IsNullOrWhiteSpace(e.RoleName) ? e.User : e.RoleName);
			int reusePort = 0;
			foreach (ProxyCaptureService.ActiveBindingInfo ab in activeBindings)
			{
				if (string.Equals((ab.LoginName ?? "").Trim(), (loginName ?? "").Trim(), StringComparison.OrdinalIgnoreCase) && string.Equals(ab.TargetHost ?? "", host, StringComparison.OrdinalIgnoreCase) && ab.TargetPort == port)
				{
					reusePort = ab.ListenPort;
					break;
				}
			}
			if (reusePort > 0 && reusePort != e.ListenPort)
			{
				LogHelper.Log("[实例多开] " + loginName + "@" + host + ":" + port + " 已有代理在 127.0.0.1:" + reusePort + "，本次复用该端口（不再新开第二条连接）");
			}
			int authIndex = -1;
			string authKey = "";
			if (isBot | isMarket)
			{
				ProxyGroupRole role = FindBotRole(e);
				if (role != null)
				{
					authIndex = ProxyStarter.ResolveAccountIndex(role, AccountStore.All.ToList(), out var _);
				}
				if (authIndex >= 0 && authIndex < AccountStore.All.Count)
				{
					AccountStore.LocalAccount authAcct = AccountStore.All[authIndex];
					authKey = authAcct.Channel + "|" + authAcct.Account;
				}
				if (authIndex < 0)
				{
					LogHelper.Log("[实例多开] 警告：" + e.Key + " 没找到可用的网易登录态，进服会因认证失败被踢（请先在账号管理登录该账号）");
				}
			}
			LogHelper.Log("[实例多开] " + e.User + " 本地 127.0.0.1:" + e.ListenPort + " -> " + e.Host + ":" + e.Port + "（登录名 " + loginName + ((authIndex >= 0) ? ("，认证账号 #" + authIndex) : "，无认证") + "）" + ((string.Equals(host, e.Host, StringComparison.OrdinalIgnoreCase) && port == e.Port) ? "" : ("（预设地址 " + host + ":" + port + "）")));
			ProxyCaptureService.ProxyBinding binding = new ProxyCaptureService.ProxyBinding
			{
				ListenPort = ((reusePort > 0) ? reusePort : e.ListenPort),
				LoginName = loginName,
				TargetHost = host,
				TargetPort = port,
				AuthAccountIndex = authIndex,
				AuthAccountKey = authKey,
				Tag = (isMarket ? "nexus-market" : (isBot ? "nexus-bot" : "nexus-manual")),
				RequireExactPort = false,
				AllowPortFallback = true
			};
			bindings.Add(binding);
			plan.Add((binding, e, loginName, isBot, isMarket));
		}
		if (bindings.Count == 0)
		{
			return 0;
		}
		ProxyCaptureService.StartBatch(bindings, bindings[0].TargetHost ?? "", bindings[0].TargetPort);
		HashSet<int> listeningPorts = new HashSet<int>(from x in ProxyCaptureService.ActiveBindingsSnapshot()
			select x.ListenPort);
		foreach (var item in plan)
		{
			ProxyCaptureService.ProxyBinding binding2 = item.Item1;
			Endpoint endpoint = item.Item2;
			string loginName2 = item.Item3;
			bool isBot2 = item.Item4;
			bool isMarket2 = item.Item5;
			int actual = binding2.ListenPort;
			if (actual <= 0 || !listeningPorts.Contains(actual))
			{
				LogHelper.Log("[端口自适配] " + endpoint.Key + " 监听未建立，保留配置端口 " + endpoint.ListenPort);
				continue;
			}
			if (actual != endpoint.ListenPort)
			{
				LogHelper.Log("[端口自适配] " + endpoint.Key + " 配置端口 " + endpoint.ListenPort + " 不可用，已改用 " + actual);
				endpoint.ListenPort = actual;
				PersistEndpointPort(endpoint, actual);
			}
			if (isBot2 && !isMarket2)
			{
				EnsureBotAccount(endpoint.ServerHint, loginName2, actual, "机器人代理", endpoint.CardKey, ClientDirOf(endpoint));
			}
			else if (isMarket2)
			{
				RemoveBotAccount(endpoint.ServerHint, loginName2, actual, ClientDirOf(endpoint));
			}
		}
		return bindings.Count;
	}

	private static void PersistEndpointPort(Endpoint endpoint, int port)
	{
		try
		{
			AppSettings cfg = SettingsManager.Instance;
			string cardKey = endpoint.CardKey;
			string roleName = endpoint.RoleName ?? "";
			bool changed = false;
			NexusEndpointSetting saved = (cfg.NexusEndpoints ?? new List<NexusEndpointSetting>()).FirstOrDefault((NexusEndpointSetting x) => string.Equals(CardKeyOf(x), cardKey, StringComparison.OrdinalIgnoreCase) || (string.IsNullOrWhiteSpace(roleName) && string.Equals(x.Key, endpoint.Key, StringComparison.OrdinalIgnoreCase) && (x.ListenPort == endpoint.ListenPort || x.ListenPort <= 0)));
			if (saved != null && saved.ListenPort != port)
			{
				saved.ListenPort = port;
				changed = true;
			}
			foreach (ProxyGroup group in cfg.ProxyGroups ?? new List<ProxyGroup>())
			{
				foreach (ProxyGroupRole role in group.Roles ?? new List<ProxyGroupRole>())
				{
					if (!string.Equals(KeyOf(role, group), endpoint.Key, StringComparison.OrdinalIgnoreCase))
					{
						continue;
					}
					bool num;
					if (!string.IsNullOrWhiteSpace(roleName))
					{
						num = string.Equals(role.RoleName ?? "", roleName, StringComparison.OrdinalIgnoreCase);
					}
					else
					{
						if (role.ListenPort == endpoint.ListenPort)
						{
							goto IL_0174;
						}
						num = role.ListenPort <= 0;
					}
					if (!num)
					{
						continue;
					}
					goto IL_0174;
					IL_0174:
					if (role.ListenPort != port)
					{
						role.ListenPort = port;
						changed = true;
					}
				}
			}
			if (changed)
			{
				SettingsManager.Save(cfg);
			}
		}
		catch (Exception ex)
		{
			LogHelper.DebugError(ex, "[实例多开] 端口自适配写回失败");
		}
	}

	public static void ApplyRoleFiles(IEnumerable<Endpoint> endpoints, ICollection<int>? startedPorts = null)
	{
		try
		{
			List<Endpoint> list = endpoints?.ToList() ?? new List<Endpoint>();
			AppSettings cfg = SettingsManager.Instance;
			string marketKey = (cfg.MarketAccountKey ?? "").Trim();
			string viewKey = (cfg.ViewAccountKey ?? "").Trim();
			Endpoint market = ((marketKey.Length == 0) ? null : list.FirstOrDefault((Endpoint x) => string.Equals(x.Key, marketKey, StringComparison.OrdinalIgnoreCase)));
			Endpoint view = ((viewKey.Length == 0) ? null : list.FirstOrDefault((Endpoint x) => string.Equals(x.Key, viewKey, StringComparison.OrdinalIgnoreCase)));
			bool marketLive = market != null && (startedPorts?.Contains(market.ListenPort) ?? true);
			List<string> dirs = new List<string>();
			foreach (Endpoint e in list)
			{
				string dir = ClientDirOf(e);
				if (!string.IsNullOrWhiteSpace(dir) && !dirs.Contains(dir, StringComparer.OrdinalIgnoreCase))
				{
					dirs.Add(dir);
				}
			}
			foreach (string marketClient in EnumerateMarketClientDirs())
			{
				if (!dirs.Contains(marketClient, StringComparer.OrdinalIgnoreCase))
				{
					dirs.Add(marketClient);
				}
			}
			List<string> marketDirs = ((market == null) ? new List<string>() : ResolveMarketClientDirs(market));
			string viewDir = ((view == null) ? "" : ClientDirOf(view));
			string viewName;
			if (view == null)
			{
				viewName = "";
			}
			else
			{
				viewName = (string.IsNullOrWhiteSpace(view.RoleName) ? view.User : view.RoleName);
			}
			string marketOwner;
			if (market == null)
			{
				marketOwner = "";
			}
			else
			{
				marketOwner = (string.IsNullOrWhiteSpace(market.RoleName) ? market.User : market.RoleName);
			}
			foreach (string dir2 in dirs)
			{
				bool isMarketDir = marketLive && marketDirs.Contains(dir2, StringComparer.OrdinalIgnoreCase);
				WriteMarketReconnect(dir2, isMarketDir ? ("127.0.0.1:" + market.ListenPort) : "", isMarketDir, isMarketDir ? marketOwner : "");
				NexusConfigService.SaveViewAccount(dir2, string.Equals(dir2, viewDir, StringComparison.OrdinalIgnoreCase) ? viewName : "");
			}
			if (market != null)
			{
				LogHelper.Log("[行情角色] " + market.Key + (marketLive ? (" → 127.0.0.1:" + market.ListenPort + "（仅该真人角色启用行情，机器人代理不作为机器人会话）") : " 的本地端口未监听，行情自动重连已关闭"));
				if (marketLive)
				{
					foreach (string marketClient2 in marketDirs)
					{
						LogHelper.Log("[行情角色] 目标客户端：" + Path.GetFileName(marketClient2) + "（owner=" + marketOwner + "）");
						NexusConfigService.SetLocalAutoJoinZone(marketClient2, marketOwner, market.ListenPort, 0);
						LogHelper.Log("[行情角色] 已关闭自动进区：" + Path.GetFileName(marketClient2) + "（" + marketOwner + "@127.0.0.1:" + market.ListenPort + "）");
					}
				}
			}
			if (view != null)
			{
				LogHelper.Log("[画面角色] 实例 " + Path.GetFileName(viewDir) + " 启动后自动显示 " + viewName + " 的画面");
			}
		}
		catch (Exception ex)
		{
			LogHelper.Log("[行情角色] 写入行情/画面配置失败：" + ex.Message);
		}
	}

	private static void WriteMarketReconnect(string clientDir, string address, bool enabled, string owner = "")
	{
		if (string.IsNullOrWhiteSpace(clientDir))
		{
			return;
		}
		string mods = Path.Combine(clientDir, "mods");
		string marketDir = Path.Combine(clientDir, "market-prices");
		if (Directory.Exists(marketDir) || (Directory.Exists(mods) && Directory.GetFiles(mods, "*交易行行情*.jar").Length != 0))
		{
			Directory.CreateDirectory(marketDir);
			StringBuilder sb = new StringBuilder();
			sb.AppendLine("# 掉线自动重连（MhyunBox 自动生成）");
			sb.AppendLine("enabled=" + (enabled ? "true" : "false"));
			sb.AppendLine("address=" + (string.IsNullOrWhiteSpace(address) ? "127.0.0.1:25565" : address));
			sb.AppendLine("delay=8");
			sb.AppendLine("menuAutoConnect=" + (enabled ? "true" : "false"));
			sb.AppendLine("menuDelay=15");
			string path = Path.Combine(marketDir, "reconnect.txt");
			File.WriteAllText(path, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
			string ownerPath = Path.Combine(marketDir, "owner.txt");
			if (enabled && !string.IsNullOrWhiteSpace(owner))
			{
				File.WriteAllText(ownerPath, owner.Trim() + Environment.NewLine, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
			}
			else if (File.Exists(ownerPath))
			{
				File.Delete(ownerPath);
			}
			if (enabled)
			{
				LogHelper.Log("[行情角色] 已写行情重连配置：" + path + " → " + address);
			}
			WriteMarketRoleBridge(clientDir, enabled ? owner : "", enabled);
		}
	}

	private static void WriteMarketRoleBridge(string clientDir, string roleName, bool enabled)
	{
		try
		{
			string cfgDir = Path.Combine(clientDir, "config");
			Directory.CreateDirectory(cfgDir);
			string rolePath = Path.Combine(cfgDir, "nexus-market-role.txt");
			string cmdPath = Path.Combine(cfgDir, "nexus-market-walk.txt");
			string want = (enabled ? (roleName ?? "").Trim() : "");
			string old = (File.Exists(rolePath) ? File.ReadAllText(rolePath).Trim() : "");
			if (!string.Equals(old, want, StringComparison.Ordinal))
			{
				File.WriteAllText(rolePath, want, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
				File.WriteAllText(cmdPath, (want.Length == 0) ? "stop" : "start", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
				LogHelper.Log("[行情角色] 行情桥已更新：" + Path.GetFileName(clientDir) + " role=" + ((want.Length == 0) ? "(无)" : want) + " cmd=" + ((want.Length == 0) ? "stop" : "start"));
			}
		}
		catch (Exception ex)
		{
			LogHelper.Log("[行情角色] 写行情桥失败：" + ex.Message);
		}
	}

	public static bool TryAutoStartBotsOnLaunch()
	{
		try
		{
			AppSettings cfg = SettingsManager.Instance;
			string dir = ResolveGameDir();
			if (string.IsNullOrWhiteSpace(dir))
			{
				return false;
			}
			List<Endpoint> all = Load(dir);
			HashSet<string> scope = DisplayScopeCardKeys();
			if (scope != null)
			{
				LogHelper.Log("[实例多开] 显示组作用域生效：只恢复「" + cfg.DisplayGroupName + "」组内的机器人（" + scope.Count + " 个角色键）");
			}
			List<Endpoint> resume = new List<Endpoint>();
			int skippedNoLogin = 0;
			foreach (Endpoint e in all)
			{
				if (IsBotGroup(e) && e.ListenPort > 0 && (scope == null || scope.Contains(e.Key)) && (e.Enabled || (cfg.AutoStartBotOnStartup && e.AutoStart)))
				{
					if (!HasUsableAccount(e))
					{
						skippedNoLogin++;
					}
					else
					{
						resume.Add(e);
					}
				}
			}
			if (skippedNoLogin > 0)
			{
				LogHelper.Log("[实例多开] 有 " + skippedNoLogin + " 张机器人卡对应的账号已不存在（已删除 / 未绑定），本次不恢复");
			}
			HashSet<int> keepPorts = new HashSet<int>(resume.Select((Endpoint endpoint) => endpoint.ListenPort));
			PruneBotAccountsByPorts(all, keepPorts);
			int rebuilt = 0;
			foreach (Endpoint e2 in resume)
			{
				string botUser = (string.IsNullOrWhiteSpace(e2.RoleName) ? e2.User : e2.RoleName);
				if (EnsureBotAccount(e2.ServerHint, botUser, e2.ListenPort, "机器人代理", e2.CardKey, ClientDirOf(e2)))
				{
					rebuilt++;
					MarkBotAccountWritten(ClientDirOf(e2), botUser, e2.ListenPort);
				}
			}
			if (resume.Count == 0)
			{
				LogHelper.Log("[实例多开] 没有需要恢复的机器人会话（没有已启动/已勾选自启且账号仍存在的卡），本次不启动");
				return false;
			}
			string names = string.Join("、", from endpoint in resume.Take(8)
				select string.IsNullOrWhiteSpace(endpoint.RoleName) ? endpoint.User : endpoint.RoleName);
			if (resume.Count > 8)
			{
				names = names + " 等 " + resume.Count + " 个";
			}
			LogHelper.Log("[实例多开] 程序启动恢复机器人会话：" + resume.Count + " 张卡（" + names + "），已覆盖重建游戏内账号 " + rebuilt + " 个，开始逐个重建代理监听");
			Task.Run(async () =>
			{
				int ok = 0;
				foreach (Endpoint e3 in resume)
				{
					try
					{
						if (StartMembers(dir, new string[1] { e3.CardKey }) > 0)
						{
							ok++;
						}
					}
					catch (Exception ex2)
					{
						LogHelper.Log("[实例多开] 恢复机器人监听失败（" + e3.CardKey + "）：" + ex2.Message);
					}
					await Task.Delay(1300).ConfigureAwait(continueOnCapturedContext: false);
				}
				ApplyRoleFiles(all, (from b in ProxyCaptureService.ActiveBindingsSnapshot()
					select b.ListenPort).ToList());
				LogHelper.Log("[实例多开] 机器人会话恢复完成：" + ok + "/" + resume.Count + " 个监听已重建");
			});
			MainWindow.Instance?.ShowToast("已自愈恢复 " + resume.Count + " 个机器人会话：" + names);
			return true;
		}
		catch (Exception ex)
		{
			LogHelper.Log("[实例多开] 启动机器人恢复失败：" + ex.Message);
			return false;
		}
	}

	private static int PruneBotAccountsByPorts(List<Endpoint> endpoints, HashSet<int> allowedPorts, bool clearAllLoopback = false)
	{
		int removed = 0;
		HashSet<string> dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		try
		{
			foreach (string d in EnumerateClientDirs())
			{
				if (!string.IsNullOrWhiteSpace(d))
				{
					dirs.Add(d);
				}
			}
		}
		catch
		{
		}
		foreach (Endpoint e in endpoints ?? new List<Endpoint>())
		{
			string d2 = ClientDirOf(e);
			if (!string.IsNullOrWhiteSpace(d2))
			{
				dirs.Add(d2);
			}
		}
		foreach (string dir in dirs)
		{
			if (string.IsNullOrWhiteSpace(dir))
			{
				continue;
			}
			try
			{
				NexusConfigService.Snapshot snap = NexusConfigService.Load(dir);
				bool clearAll = clearAllLoopback;
				foreach (NexusConfigService.Account account in snap.Accounts)
				{
					if (IsPlaceholderHost(account.Host) && !allowedPorts.Contains(account.Port) && (clearAll || string.Equals(account.Note, "MhyunBox 机器人号代理", StringComparison.Ordinal)))
					{
						NexusConfigService.RemoveAccount(dir, account.Key);
						removed++;
						LogHelper.Log("[实例多开] 清理不自动运行的机器人账号：" + account.Key + " → " + Path.GetFileName(dir));
					}
				}
				int orphans = NexusConfigService.PruneOrphanMarkerBindings(dir, allowedPorts, clearAll);
				removed += orphans;
				if (orphans > 0)
				{
					LogHelper.Log("[实例多开] 清理孤儿机器人绑定 " + orphans + " 条 → " + Path.GetFileName(dir));
				}
			}
			catch (Exception ex)
			{
				LogHelper.Log("[实例多开] 清理机器人账号失败（" + Path.GetFileName(dir) + "）：" + ex.Message);
			}
		}
		return removed;
	}

	public static int ClearAllBotProxyCards()
	{
		try
		{
			int removed = PruneBotAccountsByPorts(new List<Endpoint>(), new HashSet<int>(), clearAllLoopback: true);
			lock (WrittenBotAccounts)
			{
				WrittenBotAccounts.Clear();
				MissingBotStrikes.Clear();
			}
			LogHelper.Log("[实例多开] 已清理游戏内机器人代理卡片：账号/绑定 " + removed + " 条");
			return removed;
		}
		catch (Exception ex)
		{
			LogHelper.Log("[实例多开] 清理游戏内机器人代理卡片失败：" + ex.Message);
			return 0;
		}
	}
}
