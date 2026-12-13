using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using MhyunBox.Settings;
using Microsoft.Win32;

namespace MhyunBox.Services;

public static class LauncherScanner
{
	public readonly struct GameCommandInfo(int controlPort, int gamePort, int gameId, bool hasGameId, long launcherGameId, int userId, string token)
	{
		public readonly int ControlPort = controlPort;

		public readonly int GamePort = gamePort;

		public readonly int EffectivePort = ((gamePort > 0) ? gamePort : controlPort);

		public readonly int GameId = gameId;

		public readonly bool HasGameId = hasGameId;

		public readonly long LauncherGameId = launcherGameId;

		public readonly int UserId = userId;

		public readonly string Token = token;
	}

	private static readonly TimeSpan ProcessQueryTimeout = TimeSpan.FromSeconds(10.0);

	private static readonly TimeSpan PatchlistTimeout = TimeSpan.FromSeconds(10.0);

	private static readonly string[] DirCandidates = new string[16]
	{
		"{d}\\FeverApps\\MC", "{d}\\FeverApps\\MCLauncher", "{d}\\MCLDownload", "{d}\\网易\\我的世界", "{d}\\Netease\\MCLauncher", "{d}\\Program Files\\Netease\\MCLauncher", "{d}\\Program Files (x86)\\Netease\\MCLauncher", "{d}\\Program Files\\网易\\我的世界启动器", "{d}\\Program Files (x86)\\网易\\我的世界启动器", "{d}\\Games\\FeverApps\\MC",
		"{d}\\Games\\Netease\\MCLauncher", "{d}\\MCLauncher", "{d}\\FeverApps", "{d}\\MCL", "{d}\\Minecraft\\Netease", "{d}\\我的世界"
	};

	public const string UpdaterRelativePath = "Updater\\MCLauncherUpdater.exe";

	public const string LauncherExeName = "WPFLauncher.exe";

	public const string FeverPlatformExeName = "FeverGamesLauncher.exe";

	private static readonly string[] FeverDirCandidates = new string[5] { "{d}\\FeverGames", "{d}\\FeverApps\\FeverGames", "{d}\\Program Files\\FeverGames", "{d}\\Program Files (x86)\\FeverGames", "{d}\\Games\\FeverGames" };

	private static readonly string[] ShortcutDirs = new string[2]
	{
		Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
		Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory))
	};

	public const string NeedGameProcessHint = "未发现运行中的游戏进程，需要先让游戏真正跑起来：打开官方启动器 → 游戏中心 → 选一个服务器 → 点「跳转运行游戏」。注意：不要点启动器左下角的「开始游戏」，那样会直接和服务器断开连接。";

	public static async Task<LauncherScanResult> ScanProcessesOnlyAsync(CancellationToken ct, Action<string>? log = null)
	{
		LauncherScanResult result = new LauncherScanResult();
		try
		{
			await ScanProcessesAsync(result, ct, log).ConfigureAwait(continueOnCapturedContext: false);
		}
		catch (Exception ex)
		{
			Exception ex2 = ex;
			log?.Invoke("[扫盘] 进程扫描异常: " + ex2.Message);
		}
		return result;
	}

	public static async Task<LauncherScanResult> ScanAsync(CancellationToken ct, Action<string>? log = null)
	{
		LauncherScanResult result = new LauncherScanResult();
		try
		{
			await ScanProcessesAsync(result, ct, log).ConfigureAwait(continueOnCapturedContext: false);
			ScanDirectories(result, log);
			await FetchPatchlistVersionAsync(result, ct, log).ConfigureAwait(continueOnCapturedContext: false);
			StringBuilder sb = new StringBuilder();
			sb.Append("启动器安装 ").Append(result.Launchers.Count).Append(" 处：");
			foreach (OfficialLauncherInfo launcher in result.Launchers)
			{
				sb.Append("\n  · ").Append(launcher);
			}
			if (result.Launchers.Count == 0)
			{
				sb.Append("（未找到 WPFLauncher.exe）");
			}
			sb.Append("\n运行中游戏/启动器 ").Append(result.RunningGames.Count).Append(" 个");
			foreach (RunningGameInfo runningGame in result.RunningGames)
			{
				sb.Append("\n  · pid=").Append(runningGame.Pid).Append(' ')
					.Append(runningGame.ProcessName)
					.Append(" 控制端口=")
					.Append(runningGame.LauncherPort)
					.Append(" gameid=")
					.Append(runningGame.GameIdShort)
					.Append(" userId=")
					.Append(runningGame.UserId);
			}
			if (!string.IsNullOrEmpty(result.PatchlistVersion))
			{
				sb.Append("\nx19 patchlist 最新启动器版本：").Append(result.PatchlistVersion);
			}
			result.Summary = sb.ToString();
			log?.Invoke("[扫盘] " + result.Summary.Replace("\n", " | "));
		}
		catch (Exception ex)
		{
			Exception ex2 = ex;
			result.Summary = "扫描异常: " + ex2.Message;
			log?.Invoke("[扫盘] 异常: " + ex2.Message);
		}
		return result;
	}

	private static async Task ScanProcessesAsync(LauncherScanResult result, CancellationToken ct, Action<string>? log)
	{
		foreach (var (pid, name, cmd) in await QueryProcessesAsync(ct).ConfigureAwait(continueOnCapturedContext: false))
		{
			if (!string.IsNullOrEmpty(cmd))
			{
				bool isGame = name.Contains("java", StringComparison.OrdinalIgnoreCase);
				GameCommandInfo parsed = ParseGameCommandLine(cmd);
				int controlPort = parsed.ControlPort;
				int gameIdShort = parsed.GameId;
				bool hasGameId = parsed.HasGameId;
				int port = parsed.EffectivePort;
				long launcherGameId = parsed.LauncherGameId;
				int userId = parsed.UserId;
				string token = parsed.Token;
				if ((isGame || name.Contains("wpf", StringComparison.OrdinalIgnoreCase)) && (port != 0 || isGame))
				{
					result.RunningGames.Add(new RunningGameInfo
					{
						Pid = pid,
						ProcessName = name,
						ControlPort = controlPort,
						LauncherPort = port,
						GameIdShort = gameIdShort,
						HasGameId = hasGameId,
						LauncherGameId = launcherGameId,
						UserId = userId,
						Token = token,
						CommandLine = cmd
					});
				}
			}
		}
		log?.Invoke($"[扫盘] 进程扫描完成：{result.RunningGames.Count} 个相关进程");
	}

	public static GameCommandInfo ParseGameCommandLine(string cmd)
	{
		int controlPort = 0;
		Match m = Regex.Match(cmd, "-DlauncherControlPort=(\\d+)");
		if (m.Success)
		{
			int.TryParse(m.Groups[1].Value, out controlPort);
		}
		int gameId = 0;
		bool hasGameId = false;
		Match m2 = Regex.Match(cmd, "\\\\\"gameid\\\\\"\\s*:\\s*\\[?\\s*(\\d+)");
		if (!m2.Success)
		{
			m2 = Regex.Match(cmd, "\"gameid\"\\s*:\\s*\\[?\\s*(\\d+)");
		}
		if (m2.Success)
		{
			int.TryParse(m2.Groups[1].Value, out gameId);
			hasGameId = true;
		}
		int gamePort = 0;
		Match m2b = Regex.Match(cmd, "\\\\\"launcherport\\\\\"\\s*:\\s*\\[?\\s*(\\d+)");
		if (!m2b.Success)
		{
			m2b = Regex.Match(cmd, "\"launcherport\"\\s*:\\s*\\[?\\s*(\\d+)");
		}
		if (m2b.Success)
		{
			int.TryParse(m2b.Groups[1].Value, out gamePort);
		}
		long launcherGameId = 0L;
		Match m4 = Regex.Match(cmd, "-DlauncherGameId=(\\d+)");
		if (m4.Success)
		{
			long.TryParse(m4.Groups[1].Value, out launcherGameId);
		}
		int userId = 0;
		Match m5 = Regex.Match(cmd, "-DuserId=(\\d+)");
		if (m5.Success)
		{
			int.TryParse(m5.Groups[1].Value, out userId);
		}
		string token = "";
		Match m6 = Regex.Match(cmd, "-DToken=([0-9A-Fa-f]{16,64})");
		if (m6.Success)
		{
			token = m6.Groups[1].Value;
		}
		return new GameCommandInfo(controlPort, gamePort, gameId, hasGameId, launcherGameId, userId, token);
	}

	private static async Task<List<(int, string, string)>> QueryProcessesAsync(CancellationToken ct)
	{
		List<(int, string, string)> list = new List<(int, string, string)>();
		try
		{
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
			psi.ArgumentList.Add("Get-CimInstance Win32_Process -Filter \"Name='javaw.exe' OR Name='java.exe' OR Name='WPFLauncher.exe'\" | Select-Object ProcessId,Name,CommandLine | ConvertTo-Json -Compress -Depth 2");
			using Process proc = Process.Start(psi);
			if (proc == null)
			{
				return list;
			}
			string output = await proc.StandardOutput.ReadToEndAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
			if (!proc.WaitForExit((int)ProcessQueryTimeout.TotalMilliseconds))
			{
				try
				{
					proc.Kill();
				}
				catch
				{
				}
				return list;
			}
			output = output.Trim();
			if (string.IsNullOrEmpty(output))
			{
				return list;
			}
			JsonElement root = JsonSerializer.Deserialize<JsonElement>(output);
			if (root.ValueKind == JsonValueKind.Array)
			{
				foreach (JsonElement item in root.EnumerateArray())
				{
					int pid = (item.TryGetProperty("ProcessId", out var p) ? p.GetInt32() : 0);
					string name = (item.TryGetProperty("Name", out var n) ? (n.GetString() ?? "") : "");
					string cmd = (item.TryGetProperty("CommandLine", out var c) ? (c.GetString() ?? "") : "");
					list.Add((pid, name, cmd));
					p = default;
					n = default;
					c = default;
				}
			}
			else if (root.ValueKind == JsonValueKind.Object)
			{
				int pid2 = (root.TryGetProperty("ProcessId", out var p2) ? p2.GetInt32() : 0);
				string name2 = (root.TryGetProperty("Name", out var n2) ? (n2.GetString() ?? "") : "");
				string cmd2 = (root.TryGetProperty("CommandLine", out var c2) ? (c2.GetString() ?? "") : "");
				list.Add((pid2, name2, cmd2));
			}
		}
		catch
		{
		}
		return list;
	}

	private static void ScanDirectories(LauncherScanResult result, Action<string>? log)
	{
		HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		List<string> candidates = new List<string>();
		List<string> roots = new List<string> { "C:" };
		try
		{
			DriveInfo[] drives = DriveInfo.GetDrives();
			foreach (DriveInfo d in drives)
			{
				if (d.IsReady && d.DriveType == DriveType.Fixed)
				{
					string r = d.RootDirectory.FullName.TrimEnd('\\');
					if (!roots.Contains(r, StringComparer.OrdinalIgnoreCase))
					{
						roots.Add(r);
					}
				}
			}
		}
		catch
		{
		}
		string[] dirCandidates = DirCandidates;
		foreach (string tpl in dirCandidates)
		{
			foreach (string root in roots)
			{
				candidates.Add(tpl.Replace("{d}", root));
			}
		}
		candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Netease", "MCLauncher"));
		candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Netease", "MCLauncher"));
		candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Netease", "MCLauncher"));
		foreach (string dir in EnumerateRegistryUninstallPaths())
		{
			if (!string.IsNullOrWhiteSpace(dir))
			{
				candidates.Add(dir);
			}
		}
		try
		{
			string remembered = SettingsManager.Instance?.OfficialLauncherPath ?? "";
			if (!string.IsNullOrWhiteSpace(remembered) && !candidates.Contains(remembered))
			{
				candidates.Insert(0, remembered);
			}
		}
		catch
		{
		}
		foreach (string dir2 in candidates)
		{
			if (!string.IsNullOrWhiteSpace(dir2) && !seen.Contains(dir2) && Directory.Exists(dir2))
			{
				seen.Add(dir2);
				TryAddLauncher(result, dir2);
				if (Directory.Exists(Path.Combine(dir2, "MC")))
				{
					TryAddLauncher(result, Path.Combine(dir2, "MC"));
				}
			}
		}
		if (result.Launchers.Count == 0)
		{
			ShallowDriveScan(result, seen, log);
		}
		log?.Invoke($"[扫盘] 目录扫描完成：{result.Launchers.Count} 处官方启动器");
	}

	private static int CompareVersionLocal(string a, string b)
	{
		try
		{
			int[] x = Array.ConvertAll(a.Split('.'), int.Parse);
			int[] y = Array.ConvertAll(b.Split('.'), int.Parse);
			int n = Math.Max(x.Length, y.Length);
			for (int i = 0; i < n; i++)
			{
				int dx = ((i < x.Length) ? x[i] : 0);
				int dy = ((i < y.Length) ? y[i] : 0);
				int c = dx.CompareTo(dy);
				if (c != 0)
				{
					return c;
				}
			}
			return 0;
		}
		catch
		{
			return string.CompareOrdinal(a, b);
		}
	}

	private static IEnumerable<string> EnumerateRegistryUninstallPaths()
	{
		List<string> paths = new List<string>();
		string[] roots = new string[2] { "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall", "SOFTWARE\\WOW6432Node\\Microsoft\\Windows\\CurrentVersion\\Uninstall" };
		RegistryKey[] views = new RegistryKey[2]
		{
			Registry.LocalMachine,
			Registry.CurrentUser
		};
		RegistryKey[] array = views;
		RegistryKey[] array2 = array;
		foreach (RegistryKey hive in array2)
		{
			string[] array3 = roots;
			string[] array4 = array3;
			foreach (string sub in array4)
			{
				try
				{
					using RegistryKey key = hive.OpenSubKey(sub);
					if (key == null)
					{
						continue;
					}
					string[] subKeyNames = key.GetSubKeyNames();
					foreach (string name in subKeyNames)
					{
						try
						{
							using RegistryKey app = key.OpenSubKey(name);
							if (app == null)
							{
								continue;
							}
							string displayName = (app.GetValue("DisplayName") as string) ?? "";
							if (displayName.IndexOf("我的世界", StringComparison.OrdinalIgnoreCase) >= 0 || displayName.IndexOf("Minecraft", StringComparison.OrdinalIgnoreCase) >= 0 || displayName.IndexOf("网易", StringComparison.OrdinalIgnoreCase) >= 0)
							{
								string loc = (app.GetValue("InstallLocation") as string) ?? (app.GetValue("InstallSource") as string) ?? "";
								if (!string.IsNullOrWhiteSpace(loc))
								{
									paths.Add(loc);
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
			}
		}
		return paths;
	}

	private static void ShallowDriveScan(LauncherScanResult result, HashSet<string> seen, Action<string>? log)
	{
		try
		{
			DriveInfo[] drives = DriveInfo.GetDrives();
			DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(6.0);
			List<Task> tasks = new List<Task>();
			DriveInfo[] array = drives;
			DriveInfo[] array2 = array;
			foreach (DriveInfo d in array2)
			{
				if (!d.IsReady || d.DriveType != DriveType.Fixed)
				{
					continue;
				}
				string root = d.RootDirectory.FullName;
				tasks.Add(Task.Run(() =>
				{
					try
					{
						if (DateTime.UtcNow > deadline)
						{
							return;
						}
						foreach (string current in Directory.EnumerateDirectories(root))
						{
							if (DateTime.UtcNow > deadline)
							{
								break;
							}
							try
							{
								if (File.Exists(Path.Combine(current, "WPFLauncher.exe")))
								{
									TryAddLauncher(result, current);
								}
								else
								{
									foreach (string current2 in Directory.EnumerateDirectories(current))
									{
										if (DateTime.UtcNow > deadline)
										{
											break;
										}
										try
										{
											if (File.Exists(Path.Combine(current2, "WPFLauncher.exe")))
											{
												TryAddLauncher(result, current2);
											}
											else if (File.Exists(Path.Combine(Path.Combine(current2, "MC"), "WPFLauncher.exe")))
											{
												TryAddLauncher(result, Path.Combine(current2, "MC"));
											}
										}
										catch
										{
										}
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
				}, CancellationToken.None));
			}
			Task.WhenAll(tasks).Wait(7000);
		}
		catch
		{
		}
	}

	private static void TryAddLauncher(LauncherScanResult result, string dir)
	{
		try
		{
			string exe = Path.Combine(dir, "WPFLauncher.exe");
			if (!File.Exists(exe))
			{
				return;
			}
			foreach (OfficialLauncherInfo existing in result.Launchers)
			{
				if (string.Equals(existing.LauncherExe, exe, StringComparison.OrdinalIgnoreCase))
				{
					return;
				}
			}
			OfficialLauncherInfo info = new OfficialLauncherInfo
			{
				LauncherExe = exe,
				Directory = dir,
				Version = ReadLauncherVersion(dir),
				HasMclCommon = File.Exists(Path.Combine(dir, "mcl.common.dll")),
				HasAuthBridgeDll = File.Exists(Path.Combine(dir, "api-ms-win-crt-utility-l1-1-1.dll"))
			};
			foreach (RunningGameInfo runningGame in result.RunningGames)
			{
				if (runningGame.ProcessName.Contains("wpf", StringComparison.OrdinalIgnoreCase))
				{
					info.IsRunning = true;
				}
			}
			result.Launchers.Add(info);
			try
			{
				AppSettings cfg = SettingsManager.Instance;
				if (cfg != null && cfg.OfficialLauncherPath != exe)
				{
					cfg.OfficialLauncherPath = exe;
					SettingsManager.Save(cfg);
				}
			}
			catch
			{
			}
		}
		catch
		{
		}
	}

	public static string ReadLauncherVersion(string dir)
	{
		try
		{
			string exe = Path.Combine(dir, "WPFLauncher.exe");
			if (File.Exists(exe))
			{
				FileVersionInfo fvi = FileVersionInfo.GetVersionInfo(exe);
				string v = (fvi.FileVersion ?? "").Trim();
				if (Regex.IsMatch(v, "^\\d+\\.\\d+\\.\\d+\\.\\d+$"))
				{
					return v;
				}
				string pv = (fvi.ProductVersion ?? "").Trim();
				if (Regex.IsMatch(pv, "^\\d+\\.\\d+\\.\\d+\\.\\d+$"))
				{
					return pv;
				}
			}
			string vi = Path.Combine(dir, "versionInfo");
			if (File.Exists(vi))
			{
				string first = (File.ReadAllLines(vi).FirstOrDefault() ?? "").Trim();
				if (Regex.IsMatch(first, "^\\d+\\.\\d+\\.\\d+\\.\\d+$"))
				{
					return first;
				}
			}
		}
		catch
		{
		}
		return "";
	}

	public static string? FindFeverPlatform()
	{
		try
		{
			string saved = SettingsManager.Instance?.FeverPlatformPath ?? "";
			if (!string.IsNullOrEmpty(saved) && File.Exists(saved))
			{
				return saved;
			}
		}
		catch
		{
		}
		foreach (string d in GetFixedDrives())
		{
			string[] feverDirCandidates = FeverDirCandidates;
			foreach (string candidate in feverDirCandidates)
			{
				string exe = Path.Combine(candidate.Replace("{d}", d), "FeverGamesLauncher.exe");
				if (File.Exists(exe))
				{
					RememberFeverPlatform(exe);
					return exe;
				}
			}
		}
		string[] shortcutDirs = ShortcutDirs;
		foreach (string dir in shortcutDirs)
		{
			if (!Directory.Exists(dir))
			{
				continue;
			}
			string[] lnks;
			try
			{
				lnks = Directory.GetFiles(dir, "*.lnk");
			}
			catch
			{
				continue;
			}
			string[] array = lnks;
			foreach (string lnk in array)
			{
				string name = Path.GetFileNameWithoutExtension(lnk);
				if (!name.Contains("发烧", StringComparison.OrdinalIgnoreCase) && !name.Contains("Fever", StringComparison.OrdinalIgnoreCase) && !name.Contains("我的世界", StringComparison.OrdinalIgnoreCase))
				{
					continue;
				}
				string target = ResolveShortcutTarget(lnk);
				if (string.IsNullOrEmpty(target) || !File.Exists(target))
				{
					continue;
				}
				if (Path.GetFileName(target).Equals("FeverGamesLauncher.exe", StringComparison.OrdinalIgnoreCase))
				{
					RememberFeverPlatform(target);
					return target;
				}
				if (!Path.GetFileName(target).Equals("WPFLauncher.exe", StringComparison.OrdinalIgnoreCase))
				{
					continue;
				}
				try
				{
					AppSettings cfg = SettingsManager.Instance;
					if (cfg.OfficialLauncherPath != target)
					{
						cfg.OfficialLauncherPath = target;
						SettingsManager.Save(cfg);
					}
				}
				catch
				{
				}
			}
		}
		return null;
	}

	private static void RememberFeverPlatform(string exe)
	{
		try
		{
			AppSettings cfg = SettingsManager.Instance;
			if (cfg.FeverPlatformPath != exe)
			{
				cfg.FeverPlatformPath = exe;
				SettingsManager.Save(cfg);
			}
		}
		catch
		{
		}
	}

	public static string? ResolveShortcutTarget(string lnkPath)
	{
		try
		{
			ProcessStartInfo psi = new ProcessStartInfo("powershell.exe")
			{
				RedirectStandardOutput = true,
				UseShellExecute = false,
				CreateNoWindow = true
			};
			psi.ArgumentList.Add("-NoProfile");
			psi.ArgumentList.Add("-NonInteractive");
			psi.ArgumentList.Add("-Command");
			psi.ArgumentList.Add("(New-Object -ComObject WScript.Shell).CreateShortcut(\"" + lnkPath + "\").TargetPath");
			using Process p = Process.Start(psi);
			if (p == null)
			{
				return null;
			}
			string outp = p.StandardOutput.ReadToEnd().Trim();
			p.WaitForExit(8000);
			return string.IsNullOrEmpty(outp) ? null : outp;
		}
		catch
		{
			return null;
		}
	}

	public static bool IsFeverPlatformRunning()
	{
		try
		{
			return Process.GetProcessesByName(Path.GetFileNameWithoutExtension("FeverGamesLauncher.exe")).Length != 0;
		}
		catch
		{
			return false;
		}
	}

	public static (bool Ok, string Message, string? ExePath) LaunchFeverPlatform()
	{
		try
		{
			string exe = FindFeverPlatform();
			if (string.IsNullOrEmpty(exe))
			{
				return (Ok: false, Message: "未找到 FeverGamesLauncher.exe（已扫候选目录与桌面快捷方式），请手动打开发烧平台", ExePath: null);
			}
			ProcessStartInfo psi = new ProcessStartInfo(exe)
			{
				WorkingDirectory = Path.GetDirectoryName(exe),
				UseShellExecute = true
			};
			Process.Start(psi);
			return (Ok: true, Message: "已拉起发烧平台 " + exe, ExePath: exe);
		}
		catch (Exception ex)
		{
			return (Ok: false, Message: "拉起发烧平台失败: " + ex.GetType().Name + ": " + ex.Message, ExePath: null);
		}
	}

	private static List<string> GetFixedDrives()
	{
		List<string> list = new List<string>();
		try
		{
			DriveInfo[] drives = DriveInfo.GetDrives();
			foreach (DriveInfo d in drives)
			{
				if (d.DriveType == DriveType.Fixed && d.IsReady)
				{
					list.Add(d.Name.TrimEnd('\\'));
				}
			}
		}
		catch
		{
		}
		return list;
	}

	public static (bool Ok, string Message, string? ExePath) LaunchOfficialLauncher(string? launcherExe = null)
	{
		try
		{
			string exe = launcherExe ?? "";
			if (string.IsNullOrEmpty(exe))
			{
				exe = SettingsManager.Instance?.OfficialLauncherPath ?? "";
			}
			if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
			{
				return (Ok: false, Message: "未找到 WPFLauncher.exe，请先执行一次扫描", ExePath: null);
			}
			ProcessStartInfo psi = new ProcessStartInfo(exe)
			{
				WorkingDirectory = Path.GetDirectoryName(exe),
				UseShellExecute = true
			};
			Process.Start(psi);
			return (Ok: true, Message: "已拉起官方启动器 " + exe, ExePath: exe);
		}
		catch (Exception ex)
		{
			return (Ok: false, Message: "拉起失败: " + ex.GetType().Name + ": " + ex.Message, ExePath: null);
		}
	}

	public static bool IsLauncherRunning()
	{
		try
		{
			Process[] all = Process.GetProcessesByName(Path.GetFileNameWithoutExtension("WPFLauncher.exe"));
			return all.Length != 0;
		}
		catch
		{
			return false;
		}
	}

	public static (bool Ok, string Message, string? UpdaterPath) TriggerOfficialUpdate(string? launcherExe = null)
	{
		try
		{
			string dir = null;
			if (!string.IsNullOrEmpty(launcherExe))
			{
				dir = Path.GetDirectoryName(launcherExe);
			}
			if (string.IsNullOrEmpty(dir))
			{
				try
				{
					dir = SettingsManager.Instance?.OfficialLauncherPath;
					dir = (string.IsNullOrEmpty(dir) ? null : Path.GetDirectoryName(dir));
				}
				catch
				{
					dir = null;
				}
			}
			if (string.IsNullOrEmpty(dir))
			{
				return (Ok: false, Message: "未知官方启动器安装目录，请先执行一次扫描", UpdaterPath: null);
			}
			string updater = Path.Combine(dir, "Updater\\MCLauncherUpdater.exe");
			if (!File.Exists(updater))
			{
				return (Ok: false, Message: "该目录没有 Updater\\MCLauncherUpdater.exe，无法主动触发更新（目录：" + dir + "）", UpdaterPath: null);
			}
			ProcessStartInfo psi = new ProcessStartInfo(updater)
			{
				WorkingDirectory = dir,
				UseShellExecute = true
			};
			Process.Start(psi);
			return (Ok: true, Message: "已拉起官方更新器 " + updater, UpdaterPath: updater);
		}
		catch (Exception ex)
		{
			return (Ok: false, Message: "触发更新失败: " + ex.GetType().Name + ": " + ex.Message, UpdaterPath: null);
		}
	}

	private static async Task FetchPatchlistVersionAsync(LauncherScanResult result, CancellationToken ct, Action<string>? log)
	{
		try
		{
			using HttpClient http = new HttpClient
			{
				Timeout = PatchlistTimeout
			};
			http.DefaultRequestHeaders.UserAgent.ParseAdd("WPFLauncher/" + (NeteaseYggdrasil.LauncherVersion ?? "0.0.0.0"));
			string body = await http.GetStringAsync("https://x19.update.netease.com/pl/x19_java_patchlist", ct).ConfigureAwait(continueOnCapturedContext: false);
			string best = null;
			foreach (Match item in Regex.Matches(body, "\"(\\d+\\.\\d+\\.\\d+\\.\\d+)\""))
			{
				string value = item.Groups[1].Value;
				if (best == null || CompareVersionLocal(value, best) > 0)
				{
					best = value;
				}
			}
			result.PatchlistVersion = best ?? "";
		}
		catch (Exception ex)
		{
			Exception ex2 = ex;
			log?.Invoke("[扫盘] patchlist 获取失败: " + ex2.GetType().Name + ": " + ex2.Message);
		}
	}
}
