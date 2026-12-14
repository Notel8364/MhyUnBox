using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MhyunBox.Settings;

namespace MhyunBox.Services;

public static class MarketTokenService
{
	private static readonly string[] BotDirs = new string[1] { "C:\\MarisaBot" };

	private static readonly string[] ExtraRoots = new string[1] { "C:\\Notel_Exe" };

	private const int ScanMaxDepth = 6;

	private const int PeriodMs = 600000;

	private static Timer? _timer;

	private static string? _lastSyncedToken;

	private static bool _loggedEmptySync;

	private static readonly string[] PrunedNames = new string[9] { "windows", "program files", "program files (x86)", "programdata", "appdata", "node_modules", "$recycle.bin", "system volume information", "users" };

	public static void StartBackgroundSync()
	{
		if (_timer != null)
		{
			return;
		}
		_timer = new Timer(delegate
		{
			try
			{
				SyncAsync().GetAwaiter().GetResult();
			}
			catch (Exception ex)
			{
				LogHelper.LogError(ex, "[行情token] 后台同步异常");
			}
		}, null, 8000, 600000);
		LogHelper.Log("[行情token] 后台同步已启动（每 10 分钟扫描一次 market-prices\\sync.txt）");
	}

	public static async Task SyncAsync()
	{
		string token = await Task.Run(() => FindToken(out var _, out var _)).ConfigureAwait(continueOnCapturedContext: false);
		if (string.IsNullOrWhiteSpace(token))
		{
			if (await Task.Run(() =>
			{
				FindToken(out var _, out var syncFileExists);
				return syncFileExists;
			}).ConfigureAwait(continueOnCapturedContext: false) && !_loggedEmptySync)
			{
				_loggedEmptySync = true;
				LogHelper.Log("[行情token] 已找到 market-prices\\sync.txt，但 token 为空 —— 请把分享者提供的 token 填进 sync.txt 的 token= 行，10 分钟内会自动同步给机器人");
			}
			if (_lastSyncedToken != null)
			{
				LogHelper.Log("[行情token] 实例里已找不到有效 token（sync.txt 被清空或移除）");
				_lastSyncedToken = null;
			}
		}
		else
		{
			if (string.Equals(_lastSyncedToken, token, StringComparison.Ordinal))
			{
				return;
			}
			string[] botDirs = BotDirs;
			foreach (string botDir in botDirs)
			{
				try
				{
					string secretsDir = Path.Combine(botDir, "secrets");
					Directory.CreateDirectory(secretsDir);
					string path = Path.Combine(secretsDir, "market.token");
					string old = (File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : "").Trim();
					if (string.Equals(old, token, StringComparison.Ordinal))
					{
						LogHelper.Log("[行情token] token 未变化，跳过写入");
						continue;
					}
					File.WriteAllText(path, token + Environment.NewLine, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
					LogHelper.Log($"[行情token] 已写入 {path}（长度 {token.Length}）");
				}
				catch (Exception ex)
				{
					LogHelper.LogError(ex, "[行情token] 写入失败: " + botDir);
				}
			}
			_lastSyncedToken = token;
		}
	}

	private static string FindToken(out string source, out bool syncFileExists)
	{
		source = "";
		syncFileExists = false;
		foreach (string mcDir in CandidateMinecraftDirs())
		{
			string[] array = new string[2]
			{
				Path.Combine(mcDir, "market-prices", "sync.txt"),
				Path.Combine(mcDir, "Market-prices", "sync.txt")
			};
			foreach (string candidate in array)
			{
				if (!syncFileExists && File.Exists(candidate))
				{
					syncFileExists = true;
				}
				string token = ReadTokenFromSyncFile(candidate);
				if (!string.IsNullOrWhiteSpace(token))
				{
					source = candidate;
					return token;
				}
			}
			try
			{
				string versionsDir = Path.Combine(mcDir, "versions");
				if (!Directory.Exists(versionsDir))
				{
					continue;
				}
				foreach (DirectoryInfo item in new DirectoryInfo(versionsDir).EnumerateDirectories())
				{
					string candidate2 = Path.Combine(item.FullName, "market-prices", "sync.txt");
					if (!syncFileExists && File.Exists(candidate2))
					{
						syncFileExists = true;
					}
					string token2 = ReadTokenFromSyncFile(candidate2);
					if (!string.IsNullOrWhiteSpace(token2))
					{
						source = candidate2;
						return token2;
					}
				}
			}
			catch (Exception ex)
			{
				LogHelper.LogError(ex, "[行情token] 枚举 versions 失败: " + mcDir);
			}
		}
		return "";
	}

	private static string ReadTokenFromSyncFile(string path)
	{
		try
		{
			if (!File.Exists(path))
			{
				return "";
			}
			string[] array = File.ReadAllLines(path, Encoding.UTF8);
			string[] array2 = array;
			foreach (string line in array2)
			{
				string text = line.Trim();
				if (!text.StartsWith("#") && text.StartsWith("token=", StringComparison.OrdinalIgnoreCase))
				{
					return text.Substring("token=".Length).Trim();
				}
			}
		}
		catch (Exception ex)
		{
			LogHelper.LogError(ex, "[行情token] 读取失败: " + path);
		}
		return "";
	}

	private static IEnumerable<string> CandidateMinecraftDirs()
	{
		HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		List<string> list = new List<string>();
		Action<string> add = (string? mc) =>
		{
			if (!string.IsNullOrWhiteSpace(mc) && Directory.Exists(mc) && seen.Add(mc))
			{
				list.Add(mc);
			}
		};
		try
		{
			AppSettings instance = SettingsManager.Instance;
			string pclPath = instance.PclPath;
			if (!string.IsNullOrWhiteSpace(pclPath) && File.Exists(pclPath))
			{
				add(Path.Combine(Path.GetDirectoryName(pclPath) ?? "", ".minecraft"));
			}
			string pclClientRootDir = instance.PclClientRootDir;
			if (!string.IsNullOrWhiteSpace(pclClientRootDir))
			{
				string? fileName = Path.GetFileName(pclClientRootDir.TrimEnd(Path.DirectorySeparatorChar));
				if (fileName != null && fileName.Equals(".minecraft", StringComparison.OrdinalIgnoreCase))
				{
					add(pclClientRootDir);
				}
				else
				{
					add(Path.Combine(pclClientRootDir, ".minecraft"));
				}
			}
			string dragonCoreTargetDir = instance.DragonCoreTargetDir;
			if (!string.IsNullOrWhiteSpace(dragonCoreTargetDir))
			{
				add(AscendToMinecraft(dragonCoreTargetDir));
			}
		}
		catch (Exception ex)
		{
			LogHelper.LogError(ex, "[行情token] 从设置推导 .minecraft 失败");
		}
		string[] extraRoots = ExtraRoots;
		string[] array = extraRoots;
		foreach (string root in array)
		{
			if (!Directory.Exists(root))
			{
				continue;
			}
			foreach (string item in FindMinecraftDirs(root, 0))
			{
				add(item);
			}
		}
		return list;
	}

	private static string? AscendToMinecraft(string startDir)
	{
		string text = startDir;
		for (int i = 0; i < 6; i++)
		{
			if (text == null)
			{
				break;
			}
			string? fileName = Path.GetFileName(text);
			if (fileName != null && fileName.Equals(".minecraft", StringComparison.OrdinalIgnoreCase))
			{
				return text;
			}
			text = Path.GetDirectoryName(text);
		}
		return null;
	}

	private static IEnumerable<string> FindMinecraftDirs(string root, int depth)
	{
		if (depth > 6)
		{
			yield break;
		}
		DirectoryInfo[] directories;
		try
		{
			directories = new DirectoryInfo(root).EnumerateDirectories().ToArray();
		}
		catch
		{
			yield break;
		}
		DirectoryInfo[] array = directories;
		DirectoryInfo[] array2 = array;
		foreach (DirectoryInfo directoryInfo in array2)
		{
			string name = directoryInfo.Name;
			if (PrunedNames.Any((string p) => name.Equals(p, StringComparison.OrdinalIgnoreCase)) || name.StartsWith("$"))
			{
				continue;
			}
			if (name.Equals(".minecraft", StringComparison.OrdinalIgnoreCase) && Directory.Exists(Path.Combine(directoryInfo.FullName, "versions")))
			{
				yield return directoryInfo.FullName;
				continue;
			}
			foreach (string item in FindMinecraftDirs(directoryInfo.FullName, depth + 1))
			{
				yield return item;
			}
		}
	}
}
