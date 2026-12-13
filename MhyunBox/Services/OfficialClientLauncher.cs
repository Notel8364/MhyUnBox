using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MhyunBox.Settings;

namespace MhyunBox.Services;

public static class OfficialClientLauncher
{
	private static readonly object Gate = new object();

	private static readonly List<Process> _processes = new List<Process>();

	public static bool IsRunning
	{
		get
		{
			List<int> pids;
			return LivePids(out pids) > 0;
		}
	}

	public static int RunningCount
	{
		get
		{
			List<int> pids;
			return LivePids(out pids);
		}
	}

	public static int RunningPid
	{
		get
		{
			LivePids(out var pids);
			return (pids.Count != 0) ? pids[pids.Count - 1] : 0;
		}
	}

	public static IReadOnlyList<int> RunningPids
	{
		get
		{
			LivePids(out var pids);
			return pids;
		}
	}

	private static int LivePids(out List<int> pids)
	{
		pids = new List<int>();
		lock (Gate)
		{
			for (int i = _processes.Count - 1; i >= 0; i--)
			{
				Process p = _processes[i];
				try
				{
					if (p.HasExited)
					{
						_processes.RemoveAt(i);
					}
					else
					{
						pids.Add(p.Id);
					}
				}
				catch
				{
					_processes.RemoveAt(i);
				}
			}
			return pids.Count;
		}
	}

	public static string? FindClientRoot(string? preferred = null)
	{
		List<string> candidates = new List<string>();
		if (!string.IsNullOrWhiteSpace(preferred))
		{
			candidates.Add(preferred.Trim());
		}
		string configured = SettingsManager.Instance.OfficialClientRoot ?? "";
		if (!string.IsNullOrWhiteSpace(configured))
		{
			candidates.Add(configured.Trim());
		}
		char[] array = new char[4] { 'C', 'D', 'E', 'F' };
		foreach (char drive in array)
		{
			candidates.Add(drive + ":\\MCLDownload\\Game\\.minecraft");
		}
		foreach (string item in candidates)
		{
			try
			{
				string root = item.TrimEnd('\\');
				if (File.Exists(Path.Combine(root, "versions", "1.20", "1.20.json")) || File.Exists(Path.Combine(root, "version", "1.20", "1.20.json")))
				{
					return root;
				}
				if (PclClientLauncher.IsVersionsContainer(Path.GetFileName(root)))
				{
					string parent = Path.GetDirectoryName(root) ?? "";
					if (parent.Length > 0 && (File.Exists(Path.Combine(parent, "versions", "1.20", "1.20.json")) || File.Exists(Path.Combine(parent, "version", "1.20", "1.20.json"))))
					{
						return parent;
					}
				}
			}
			catch
			{
			}
		}
		return null;
	}

	public static string? FindBundledJava(string mcRoot)
	{
		try
		{
			string jreDir = Path.Combine(mcRoot, "jre");
			if (!Directory.Exists(jreDir))
			{
				return null;
			}
			string[] hits = Directory.GetFiles(jreDir, "javaw.exe", SearchOption.AllDirectories);
			if (hits.Length == 0)
			{
				hits = Directory.GetFiles(jreDir, "java.exe", SearchOption.AllDirectories);
			}
			if (hits.Length == 0)
			{
				return null;
			}
			return hits.OrderByDescending((string h) => h.Contains("\\bin\\")).FirstOrDefault();
		}
		catch
		{
			return null;
		}
	}

	public static string? FindSystemJava()
	{
		List<string> homes = new List<string>();
		try
		{
			string env = Environment.GetEnvironmentVariable("JAVA_HOME") ?? "";
			if (env.Length != 0)
			{
				homes.Add(env);
			}
		}
		catch
		{
		}
		string[] array = new string[3] { "C:\\Program Files\\Java", "C:\\Program Files\\Eclipse Adoptium", "C:\\Program Files\\Microsoft" };
		foreach (string baseDir in array)
		{
			try
			{
				if (!Directory.Exists(baseDir))
				{
					continue;
				}
				string[] directories = Directory.GetDirectories(baseDir);
				foreach (string d in directories)
				{
					if (d.Contains("jdk", StringComparison.OrdinalIgnoreCase) || d.Contains("jre", StringComparison.OrdinalIgnoreCase))
					{
						homes.Add(d);
					}
				}
			}
			catch
			{
			}
		}
		try
		{
			string path = Environment.GetEnvironmentVariable("PATH");
			if (!string.IsNullOrWhiteSpace(path))
			{
				string[] array2 = path.Split(';');
				foreach (string p in array2)
				{
					if (p.Length != 0 && File.Exists(Path.Combine(p, "javaw.exe")))
					{
						homes.Add(Path.GetDirectoryName(p.TrimEnd('\\')) ?? p);
					}
				}
			}
		}
		catch
		{
		}
		foreach (string home in homes)
		{
			string[] array3 = new string[2] { "javaw.exe", "java.exe" };
			foreach (string name in array3)
			{
				try
				{
					string cand = Path.Combine(home, "bin", name);
					if (File.Exists(cand))
					{
						return cand;
					}
				}
				catch
				{
				}
			}
		}
		return null;
	}

	public static string? FindJavaExe(string mcRoot)
	{
		try
		{
			DirectoryInfo install = Directory.GetParent(mcRoot.TrimEnd('\\'))?.Parent;
			if (install != null)
			{
				string ext = Path.Combine(install.FullName, "ext");
				if (Directory.Exists(ext))
				{
					string jre = (from d in Directory.EnumerateDirectories(ext, "jre-*")
						orderby d descending
						select d).FirstOrDefault();
					if (jre != null)
					{
						string[] names = new string[2] { "javaw.exe", "java.exe" };
						string[] array = names;
						foreach (string name in array)
						{
							string[] hits = Directory.GetFiles(jre, name, SearchOption.AllDirectories);
							if (hits.Length != 0)
							{
								return hits.OrderByDescending((string h) => h.Contains("\\bin\\")).FirstOrDefault();
							}
						}
					}
				}
			}
		}
		catch
		{
		}
		try
		{
			string[] hits2 = Directory.GetFiles(mcRoot, "javaw.exe", SearchOption.AllDirectories);
			if (hits2.Length != 0)
			{
				return hits2.FirstOrDefault((string h) => h.Contains("\\bin\\"));
			}
		}
		catch
		{
		}
		return null;
	}

	private static string Uuid32(string name)
	{
		byte[] hash = MD5.HashData(Encoding.UTF8.GetBytes("OfflinePlayer:" + name));
		hash[6] = (byte)((hash[6] & 0xF) | 0x30);
		hash[8] = (byte)((hash[8] & 0x3F) | 0x80);
		return Convert.ToHexString(hash).ToLowerInvariant();
	}

	private static bool LooksLikeUuid32(string s)
	{
		return !string.IsNullOrWhiteSpace(s) && Regex.IsMatch(s.Trim(), "^[0-9a-fA-F]{32}$");
	}

	public static OfficialClientLaunchResult Launch(int proxyPort, string? loginName = null, int authAccountIndex = -1, string? clientRoot = null, bool consoleJava = false, Action<string>? log = null, int gameType = 1, int launcherPort = 0, long uid = 0L, string? token = null, string? javaHome = null, string? directAddress = null, string? memoryArg = null, string? extraJvmArgs = null)
	{
		OfficialClientLaunchResult result = new OfficialClientLaunchResult();
		try
		{
			string direct = (directAddress ?? "").Trim();
			string targetHost = "";
			int targetPort = 0;
			if (direct.Length > 0)
			{
				if (!TryParseAddress(direct, out targetHost, out targetPort))
				{
					result.Message = "直连地址格式不正确（应为 host:port）：" + direct;
					return result;
				}
			}
			else if (proxyPort > 0)
			{
				if (proxyPort > 65535)
				{
					result.Message = "代理端口不合法：" + proxyPort;
					return result;
				}
				targetHost = "127.0.0.1";
				targetPort = proxyPort;
			}
			bool hasTarget = targetPort > 0 && targetHost.Length > 0;
			string explicitRoot = (clientRoot ?? "").Trim().TrimEnd('\\');
			// 2026-12-13：launcherPort>0（布吉岛 1.21.11）时不做 1.20.1 客户端目录限制，
			// 允许自由选择任意 versions 目录启动（PCL 链会按版本 JSON 正常拼命令行）。
			if (explicitRoot.Length > 0 && launcherPort <= 0 && !File.Exists(Path.Combine(explicitRoot, "versions", "1.20", "1.20.json")) && !File.Exists(Path.Combine(explicitRoot, "version", "1.20", "1.20.json")))
			{
				PclClientInfo explicitPcl = PclClientLauncher.Detect(explicitRoot);
				if (explicitPcl != null)
				{
					return LaunchViaPcl(explicitPcl, targetHost, targetPort, loginName, authAccountIndex, uid, javaHome, consoleJava, memoryArg, extraJvmArgs);
				}
				result.Message = "指定的客户端目录不是可启动的客户端（需要 versions\\<版本>\\<版本>.json 或 versions\\1.20\\1.20.json）：" + explicitRoot;
				LogHelper.Log("[启动] " + result.Message);
				return result;
			}
			string root = FindClientRoot(clientRoot);
			if (root == null && launcherPort <= 0)
			{
				PclClientInfo pcl = PclClientLauncher.Detect(explicitRoot) ?? PclClientLauncher.Detect(SettingsManager.Instance.OfficialClientRoot ?? "");
				if (pcl != null)
				{
					return LaunchViaPcl(pcl, targetHost, targetPort, loginName, authAccountIndex, uid, javaHome, consoleJava, memoryArg, extraJvmArgs);
				}
				result.Message = "未找到官方客户端（需要 versions\\1.20\\1.20.json）或 PCL 客户端（versions\\<版本>\\<版本>.json）。可在设置里指定 .minecraft 目录";
				return result;
			}
			if (root == null)
			{
				// 2026-12-13：root==null（如布吉岛 1.21.11 PCL 版本目录）必须回退 PCL Detect，
				// 否则用户选了合法 PCL 目录也会被误判"需要 1.20.1"。
				PclClientInfo bjdPcl = PclClientLauncher.Detect(explicitRoot)
					?? PclClientLauncher.Detect(SettingsManager.Instance.OfficialClientRoot ?? "");
				if (bjdPcl != null)
				{
					return LaunchViaPcl(bjdPcl, targetHost, targetPort, loginName, authAccountIndex, uid, javaHome, consoleJava, memoryArg, extraJvmArgs);
				}
				result.Message = "未找到可识别的官方/PCL 客户端目录（需含 versions/<版本>/<版本>.json）：" + ((explicitRoot.Length > 0) ? explicitRoot : "(未指定)");
				LogHelper.Log("[官方客户端] " + result.Message);
				return result;
			}
			result.Root = root;
			string versionJson = Path.Combine(root, "versions", "1.20", "1.20.json");
			using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(versionJson));
			string jvmArgs = (doc.RootElement.TryGetProperty("jvm_arguments", out var jvmEl) ? (jvmEl.GetString() ?? "") : "");
			string gameArgs = (doc.RootElement.TryGetProperty("parameter_arguments", out var gameEl) ? (gameEl.GetString() ?? "") : "");
			if (jvmArgs.Length == 0 || gameArgs.Length == 0)
			{
				result.Message = "版本 JSON 缺少 jvm_arguments / parameter_arguments，不是官方启动器生成的版本文件";
				return result;
			}
			AccountStore.LocalAccount account = null;
			IReadOnlyList<AccountStore.LocalAccount> all = AccountStore.All;
			if (authAccountIndex >= 0 && authAccountIndex < all.Count)
			{
				account = all[authAccountIndex];
			}
			string name = (loginName ?? "").Trim();
			if (name.Length == 0)
			{
				name = ((!string.IsNullOrWhiteSpace(account?.Nickname)) ? account.Nickname : "Player");
			}
			if (account == null)
			{
				account = all.FirstOrDefault((AccountStore.LocalAccount a) => string.Equals(a.Nickname, name, StringComparison.OrdinalIgnoreCase)) ?? all.FirstOrDefault((AccountStore.LocalAccount a) => a.RoleNames != null && a.RoleNames.Contains(name)) ?? all.FirstOrDefault();
			}
			if (uid <= 0 && account != null && long.TryParse(account.EntityId, out var parsedUid) && parsedUid > 0)
			{
				uid = parsedUid;
			}
			string uuid = ((account != null && LooksLikeUuid32(account.EntityId)) ? account.EntityId.Trim().ToUpperInvariant() : Uuid32(name).ToUpperInvariant());
			string javaExe = null;
			string effectiveJavaHome = (javaHome ?? "").Trim();
			if (effectiveJavaHome.Length == 0)
			{
				effectiveJavaHome = (SettingsManager.Instance.OfficialClientJavaHome ?? "").Trim();
			}
			if (effectiveJavaHome.Length > 0)
			{
				string[] array = new string[2] { "javaw.exe", "java.exe" };
				foreach (string javaName in array)
				{
					string cand = Path.Combine(effectiveJavaHome, "bin", javaName);
					if (File.Exists(cand))
					{
						javaExe = cand;
						break;
					}
				}
				if (javaExe == null)
				{
					string[] hits = Directory.GetFiles(effectiveJavaHome, "javaw.exe", SearchOption.AllDirectories);
					if (hits.Length != 0)
					{
						javaExe = hits.OrderByDescending((string h) => h.Contains("\\bin\\")).FirstOrDefault();
					}
				}
			}
			if (effectiveJavaHome.Length == 0 && javaExe == null)
			{
				javaExe = FindBundledJava(root);
				if (javaExe != null)
				{
					LogHelper.Log("[官方客户端] 使用包内自带 JRE：" + javaExe);
				}
			}
			if (javaExe == null)
			{
				javaExe = FindJavaExe(root);
			}
			if (javaExe == null)
			{
				string sysJava = FindSystemJava();
				if (sysJava != null)
				{
					javaExe = sysJava;
					LogHelper.Log("[官方客户端] 未在客户端目录找到 JRE，改用本机 Java：" + sysJava);
				}
			}
			if (javaExe == null)
			{
				result.Message = "未找到可用的 Java（请在「JRE 目录」里选择一个 JDK/JRE，或留空自动查找）";
				return result;
			}
			if (!consoleJava)
			{
				string javaw = javaExe.Replace("\\java.exe", "\\javaw.exe");
				if (File.Exists(javaw))
				{
					javaExe = javaw;
				}
			}
			string natives = Path.Combine(root, "versions", "1.20", "natives");
			string runtime = Path.Combine(natives, "runtime");
			string filterPath = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) + "\\Netease\\MCLauncher\\config\\fltmp";
			if (!Directory.Exists(filterPath))
			{
				filterPath = "";
			}
			int lastSpace = jvmArgs.LastIndexOf(' ');
			string jvmPrefix = ((lastSpace > 0) ? jvmArgs.Substring(0, lastSpace) : jvmArgs);
			string mainClass = ((lastSpace > 0) ? jvmArgs.Substring(lastSpace + 1) : "");
			string ourJvm = string.Join(" ", memoryArg ?? "-Xmx2000M", "-Xmn128M", "-Djava.library.path=\"" + natives + "\"", "-Druntime_path=\"" + runtime + "\"", "-DlauncherControlPort=" + ((launcherPort > 0) ? launcherPort : 9), "-DlauncherGameId=" + 4661334467366178884L, "-DuserId=" + uid, "-DToken=" + (string.IsNullOrWhiteSpace(token) ? new string('0', 64) : token), "-DServer=RELEASE");
			if (!string.IsNullOrWhiteSpace(extraJvmArgs))
			{
				ourJvm = ourJvm + " " + extraJvmArgs.Trim();
			}
			string finalJvm = jvmPrefix + " " + ourJvm;
			if (mainClass.Length != 0)
			{
				finalJvm = finalJvm + " " + mainClass;
			}
			string quickPlayRel = Path.Combine("quickPlay", "java", "mhyunbox_quickplay_" + (hasTarget ? targetPort : 0) + ".json");
			string quickPlayAbs = Path.Combine(root, quickPlayRel);
			if (hasTarget && gameType < 2)
			{
				try
				{
					Directory.CreateDirectory(Path.GetDirectoryName(quickPlayAbs));
					string qp = "[{\"type\":\"multiplayer\",\"id\":\"" + targetHost + ":" + targetPort + "\",\"name\":\"MhyunBox\",\"gamemode\":\"survival\"}]";
					File.WriteAllText(quickPlayAbs, qp, Encoding.UTF8);
				}
				catch
				{
				}
			}
			string game = gameArgs;
			game = game.Replace("${auth_player_name}", name);
			game = game.Replace("${auth_uuid}", uuid);
			game = game.Replace("${auth_access_token}", "0");
			game = Regex.Replace(game, "--quickPlayPath\\s+\\S+", "--quickPlayPath " + quickPlayRel);
			string userPropsJson = "{\"uid\":[" + uid + ",0],\"gameid\":[1,0],\"launcherport\":[" + ((launcherPort > 0) ? launcherPort : 9) + ",0],\"filterkey\":[\"nwxlygdrfanmnuwokuwuaynlwtpzfcrg\",\"0\"],\"filterpath\":[\"" + EscapeJson(filterPath) + "\",\"0\"],\"timedelta\":[0,0],\"launchversion\":[\"1.15.34.21425\",\"0\"]}";
			string userPropsEx = "{GameType:" + gameType + ",isFilter:true,channel:a50_sdk_cn,timedelta:0,launcherVersion:1.15.34.21425}";
			game = game + " --userProperties \"" + userPropsJson.Replace("\"", "\\\"") + "\"";
			game = game + " --userPropertiesEx " + userPropsEx;
			if (hasTarget)
			{
				game = game + " --server " + targetHost + " --port " + targetPort;
			}
			game = ((!hasTarget || gameType >= 2) ? Regex.Replace(game, "--quickPlayPath\\s+\\S+", "") : (game + " --quickPlayMultiplayer " + targetHost + ":" + targetPort));
			string fullArgs = finalJvm + " " + game;
			string sanitized = (result.CommandLine = Regex.Replace(fullArgs, "-DToken=[0-9a-fA-F]{8,}", "-DToken=***"));
			LogHelper.Log("[官方客户端] 脱盒启动：root=" + root + "，java=" + javaExe + "，登录名=" + name + "，uuid=" + uuid + "，目标=" + (hasTarget ? (targetHost + ":" + targetPort) : "主菜单"));
			log?.Invoke("官方客户端脱盒启动中…");
			if (SettingsManager.Instance.DebugMode)
			{
				LogHelper.Debug("[官方客户端] 完整命令行：" + sanitized);
			}
			ProcessStartInfo psi = new ProcessStartInfo
			{
				FileName = javaExe,
				Arguments = fullArgs,
				WorkingDirectory = root,
				UseShellExecute = false,
				CreateNoWindow = false
			};
			Process p = new Process
			{
				StartInfo = psi,
				EnableRaisingEvents = true
			};
			p.Exited += delegate
			{
				try
				{
					LogHelper.Log("[官方客户端] 已退出（pid " + p.Id + "，退出码 " + p.ExitCode + "）");
				}
				catch
				{
				}
				lock (Gate)
				{
					_processes.Remove(p);
				}
			};
			if (!p.Start())
			{
				result.Message = "进程启动失败（java 未能创建）";
				return result;
			}
			lock (Gate)
			{
				_processes.Add(p);
			}
			result.Ok = true;
			result.Pid = p.Id;
			result.Message = "已启动官方客户端（pid " + p.Id + "）" + (hasTarget ? ("，目标 " + targetHost + ":" + targetPort) : "（未自动进服）") + "（登录名 " + name + "）";
			LogHelper.Log("[官方客户端] " + result.Message);
			log?.Invoke(result.Message);
			return result;
		}
		catch (Exception ex)
		{
			LogHelper.LogError(ex, "[官方客户端] 脱盒启动失败");
			result.Message = "启动失败：" + ex.Message;
			return result;
		}
	}

	private static OfficialClientLaunchResult LaunchViaPcl(PclClientInfo pcl, string targetHost, int targetPort, string? loginName, int authAccountIndex, long uid, string? javaHome, bool consoleJava, string? memoryArg = null, string? extraJvmArgs = null)
	{
		OfficialClientLaunchResult result = new OfficialClientLaunchResult();
		AccountStore.LocalAccount pclAcc = null;
		IReadOnlyList<AccountStore.LocalAccount> pclAll = AccountStore.All;
		string pclName = (loginName ?? "").Trim();
		if (authAccountIndex >= 0 && authAccountIndex < pclAll.Count)
		{
			pclAcc = pclAll[authAccountIndex];
		}
		if (pclName.Length == 0)
		{
			pclName = ((!string.IsNullOrWhiteSpace(pclAcc?.Nickname)) ? pclAcc.Nickname : "Player");
		}
		long pclUid = uid;
		if (pclAcc == null)
		{
			pclAcc = pclAll.FirstOrDefault((AccountStore.LocalAccount a) => string.Equals(a.Nickname, pclName, StringComparison.OrdinalIgnoreCase)) ?? pclAll.FirstOrDefault((AccountStore.LocalAccount a) => a.RoleNames != null && a.RoleNames.Contains(pclName)) ?? pclAll.FirstOrDefault();
		}
		if (pclUid <= 0 && pclAcc != null && long.TryParse(pclAcc.EntityId, out var pclParsed) && pclParsed > 0)
		{
			pclUid = pclParsed;
		}
		string pclUuid = ((pclAcc != null && LooksLikeUuid32(pclAcc.EntityId)) ? pclAcc.EntityId.Trim().ToUpperInvariant() : Uuid32(pclName).ToUpperInvariant());
		OfficialClientLaunchResult pr = PclClientLauncher.Launch(pcl, targetHost, targetPort, pclName, pclUuid, pclUid, javaHome, consoleJava, memoryArg, extraJvmArgs);
		result.Ok = pr.Ok;
		result.Message = pr.Message;
		result.Pid = pr.Pid;
		result.Root = pr.Root;
		result.CommandLine = pr.CommandLine;
		return result;
	}

	private static bool TryParseAddress(string text, out string host, out int port)
	{
		host = "";
		port = 0;
		try
		{
			string s = (text ?? "").Trim();
			int idx = s.LastIndexOf(':');
			if (idx < 0)
			{
				return false;
			}
			host = s.Substring(0, idx).Trim();
			string portText = s.Substring(idx + 1).Trim();
			if (!int.TryParse(portText, out port) || port < 1 || port > 65535)
			{
				return false;
			}
			if (host.Length == 0)
			{
				host = "127.0.0.1";
			}
			return true;
		}
		catch
		{
			return false;
		}
	}

	private static string EscapeJson(string s)
	{
		return s.Replace("\\", "\\\\").Replace("\"", "\\\"");
	}

	public static void Stop()
	{
		List<Process> all;
		lock (Gate)
		{
			all = _processes.ToList();
			_processes.Clear();
		}
		foreach (Process p in all)
		{
			try
			{
				if (!p.HasExited)
				{
					LogHelper.Log("[官方客户端] 正在关闭（pid " + p.Id + "）");
					p.Kill(entireProcessTree: true);
					p.WaitForExit(8000);
				}
			}
			catch (Exception ex)
			{
				LogHelper.LogError(ex, "[官方客户端] 关闭失败");
			}
		}
	}
}
