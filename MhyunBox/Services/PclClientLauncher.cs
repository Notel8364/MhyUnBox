using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MhyunBox.Settings;

namespace MhyunBox.Services;

public static class PclClientLauncher
{
	private static string QuoteArg(string? value)
	{
		string text = value ?? "";
		return (text.IndexOf(' ') >= 0) ? ("\"" + text + "\"") : text;
	}

	public static bool IsVersionsContainer(string? name)
	{
		return string.Equals(name, "versions", StringComparison.OrdinalIgnoreCase) || string.Equals(name, "version", StringComparison.OrdinalIgnoreCase);
	}

	private static bool HasVersionsContainer(string root)
	{
		return IsVersionsContainer(Path.GetFileName(root.TrimEnd('\\', '/'))) || Directory.Exists(Path.Combine(root, "versions")) || Directory.Exists(Path.Combine(root, "version"));
	}

	public static string? ResolveMcRoot(string? dir)
	{
		try
		{
			string path = (dir ?? "").Trim();
			if (path.Length == 0 || !Directory.Exists(path))
			{
				return null;
			}
			path = Path.GetFullPath(path).TrimEnd('\\', '/');
			string name = Path.GetFileName(path) ?? "";
			DirectoryInfo parent = Directory.GetParent(path);
			if (IsVersionsContainer(name))
			{
				return parent?.FullName;
			}
			if (parent != null && IsVersionsContainer(parent.Name))
			{
				return parent.Parent?.FullName;
			}
			if (HasVersionsContainer(path))
			{
				return path;
			}
			string inner = Path.Combine(path, ".minecraft");
			if (HasVersionsContainer(inner))
			{
				return inner;
			}
			return null;
		}
		catch (Exception ex)
		{
			LogHelper.DebugError(ex, "[PCL客户端] 归一客户端目录失败：" + dir);
			return null;
		}
	}

	public static List<string> EnumerateVersionDirectories(string? dir)
	{
		List<string> list = new List<string>();
		try
		{
			string mcRoot = ResolveMcRoot(dir);
			if (mcRoot == null)
			{
				return list;
			}
			HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			string[] array = new string[2] { "versions", "version" };
			foreach (string containerName in array)
			{
				string container = Path.Combine(mcRoot, containerName);
				if (!Directory.Exists(container))
				{
					continue;
				}
				string[] directories = Directory.GetDirectories(container);
				foreach (string versionDir in directories)
				{
					if (IsLaunchableVersionDir(versionDir) && seen.Add(versionDir))
					{
						list.Add(versionDir);
					}
				}
			}
			list.Sort(StringComparer.OrdinalIgnoreCase);
		}
		catch (Exception ex)
		{
			LogHelper.DebugError(ex, "[PCL客户端] 枚举版本目录失败：" + dir);
		}
		return list;
	}

	private static bool IsLaunchableVersionDir(string dir)
	{
		try
		{
			if (Directory.GetFiles(dir, "*.json").Length != 0)
			{
				return true;
			}
			if (Directory.Exists(Path.Combine(dir, "mods")) || Directory.Exists(Path.Combine(dir, "config")))
			{
				return true;
			}
			string[] array = new string[2] { "versions", "version" };
			foreach (string containerName in array)
			{
				string nested = Path.Combine(dir, containerName);
				if (Directory.Exists(nested) && Directory.GetDirectories(nested).Any((string d) => Directory.GetFiles(d, "*.json").Length != 0))
				{
					return true;
				}
			}
		}
		catch
		{
		}
		return false;
	}

	public static PclClientInfo? Detect(string? dir)
	{
		try
		{
			string path = (dir ?? "").Trim();
			if (path.Length == 0 || !Directory.Exists(path))
			{
				return null;
			}
			path = Path.GetFullPath(path).TrimEnd('\\', '/');
			string dirName = Path.GetFileName(path) ?? "";
			DirectoryInfo parent = Directory.GetParent(path);
			if (parent != null && IsVersionsContainer(parent.Name) && (File.Exists(Path.Combine(path, dirName + ".json")) || Directory.GetFiles(path, "*.json").Length != 0 || Directory.Exists(Path.Combine(path, "versions")) || Directory.Exists(Path.Combine(path, "version"))))
			{
				return PickVersion(parent.Parent?.FullName ?? path, path);
			}
			if (IsVersionsContainer(dirName))
			{
				return PickVersion(parent?.FullName ?? path, null);
			}
			if (Directory.Exists(Path.Combine(path, "versions")) || Directory.Exists(Path.Combine(path, "version")))
			{
				return PickVersion(path, null);
			}
			string inner = Path.Combine(path, ".minecraft");
			if (Directory.Exists(Path.Combine(inner, "versions")) || Directory.Exists(Path.Combine(inner, "version")))
			{
				return PickVersion(inner, null);
			}
			return null;
		}
		catch (Exception ex)
		{
			LogHelper.DebugError(ex, "[PCL客户端] 检测客户端目录失败：" + dir);
			return null;
		}
	}

	private static PclClientInfo PickVersion(string mcRoot, string? forcedVersionDir)
	{
		try
		{
			string versionsDir = Path.Combine(mcRoot, "versions");
			if (!Directory.Exists(versionsDir))
			{
				string singular = Path.Combine(mcRoot, "version");
				if (Directory.Exists(singular))
				{
					versionsDir = singular;
				}
			}
			string forcedJson = null;
			if (forcedVersionDir != null && Directory.Exists(forcedVersionDir))
			{
				string dirName = Path.GetFileName(forcedVersionDir) ?? "";
				string sameName = Path.Combine(forcedVersionDir, dirName + ".json");
				if (dirName.Length > 0 && File.Exists(sameName))
				{
					forcedJson = sameName;
				}
				else
				{
					string[] jsons = Directory.GetFiles(forcedVersionDir, "*.json");
					forcedJson = jsons.Where((string j) => File.Exists(Path.Combine(forcedVersionDir, Path.GetFileNameWithoutExtension(j) + ".jar"))).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault() ?? jsons.OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
				}
			}
			string best;
			if (forcedJson != null)
			{
				best = Path.GetDirectoryName(forcedJson);
			}
			else
			{
				List<string> candidates = (from d in Directory.GetDirectories(versionsDir)
					where File.Exists(Path.Combine(d, Path.GetFileName(d) + ".json"))
					select d).ToList();
				if (candidates.Count == 0)
				{
					candidates = (from d in Directory.GetDirectories(versionsDir)
						where Directory.GetFiles(d, "*.json").Length != 0 && Directory.GetFiles(d, "*.jar").Length != 0
						select d).ToList();
					if (candidates.Count == 0)
					{
						return null;
					}
				}
				best = candidates.OrderByDescending((string d) =>
				{
					string fileName = Path.GetFileName(d);
					if (fileName.Contains("1.12.2", StringComparison.OrdinalIgnoreCase))
					{
						return 3;
					}
					return fileName.Contains("forge", StringComparison.OrdinalIgnoreCase) ? 2 : 0;
				}).ThenByDescending((string d) => Directory.GetLastWriteTimeUtc(d)).First();
				string name0 = Path.GetFileName(best);
				forcedJson = Path.Combine(best, name0 + ".json");
				if (!File.Exists(forcedJson))
				{
					forcedJson = Directory.GetFiles(best, "*.json").OrderByDescending(File.GetLastWriteTimeUtc).First();
				}
			}
			string json = forcedJson;
			string name1 = Path.GetFileNameWithoutExtension(json);
			string work = ((Directory.Exists(Path.Combine(best, "mods")) || Directory.Exists(Path.Combine(best, "config"))) ? best : mcRoot);
			return new PclClientInfo
			{
				McRoot = mcRoot,
				VersionName = name1,
				VersionJson = json,
				WorkingDir = work
			};
		}
		catch
		{
			return null;
		}
	}

	public static OfficialClientLaunchResult Launch(PclClientInfo info, string targetHost, int targetPort, string loginName, string uuid, long uid, string? javaHome = null, bool consoleJava = false, string? memoryArg = null, string? extraJvmArgs = null, int launcherPort = 0, string? token = null)
	{
		bool bjdMode = launcherPort > 0;
		OfficialClientLaunchResult result = new OfficialClientLaunchResult
		{
			Root = info.McRoot
		};
		try
		{
			string nativesDir = Path.Combine(Path.GetDirectoryName(info.VersionJson), "natives");
			List<JsonElement> chain = new List<JsonElement>();
			List<string> libNames = new List<string>();
			string versionDir = Path.GetDirectoryName(info.VersionJson);
			string cursor = info.VersionJson;
			HashSet<string> visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			while (!visited.Contains(cursor) && File.Exists(cursor))
			{
				visited.Add(cursor);
				using (JsonDocument doc = JsonDocument.Parse(File.ReadAllText(cursor)))
				{
					JsonElement clone = doc.RootElement.Clone();
					chain.Add(clone);
					if (clone.TryGetProperty("inheritsFrom", out var inh))
					{
						cursor = Path.Combine(versionDir, inh.GetString() + ".json");
						continue;
					}
				}
				break;
			}
			if (chain.Count == 0)
			{
				result.Message = "版本 JSON 解析失败：" + info.VersionJson;
				return result;
			}
			JsonElement child = chain[0];
			string mainClass = (child.TryGetProperty("mainClass", out var mcEl) ? (mcEl.GetString() ?? "") : "");
			if (mainClass.Length == 0)
			{
				result.Message = "版本 JSON 缺少 mainClass";
				return result;
			}
			string gameArgs = (child.TryGetProperty("minecraftArguments", out var maEl) ? (maEl.GetString() ?? "") : "");
			if (gameArgs.Length == 0)
			{
				foreach (JsonElement item in chain)
				{
					if (!item.TryGetProperty("arguments", out var argsEl) || !argsEl.TryGetProperty("game", out var gameEl) || gameEl.ValueKind != JsonValueKind.Array)
					{
						continue;
					}
					StringBuilder sb = new StringBuilder();
					foreach (JsonElement g in gameEl.EnumerateArray())
					{
						if (g.ValueKind == JsonValueKind.String)
						{
							sb.Append(g.GetString()).Append(' ');
						}
					}
					gameArgs = sb.ToString().TrimEnd();
					break;
				}
			}
			if (gameArgs.Length == 0)
			{
				gameArgs = "--username ${auth_player_name} --version ${version_name} --gameDir ${game_directory} --assetsDir ${assets_root} --assetIndex ${assets_index_name} --uuid ${auth_uuid} --accessToken ${auth_access_token} --userType ${user_type}";
			}
			string clientJar = Path.Combine(versionDir, Path.GetFileNameWithoutExtension(info.VersionJson) + ".jar");
			if (!File.Exists(clientJar))
			{
				foreach (JsonElement item2 in chain)
				{
					string id = (item2.TryGetProperty("id", out var idEl) ? (idEl.GetString() ?? "") : "");
					if (id.Length > 0)
					{
						string cand = Path.Combine(Path.Combine(info.McRoot, "versions", id), id + ".jar");
						if (File.Exists(cand))
						{
							clientJar = cand;
							break;
						}
					}
				}
			}
			if (!File.Exists(clientJar))
			{
				result.Message = "未找到版本 jar（" + versionDir + "）";
				return result;
			}
			Directory.CreateDirectory(nativesDir);
			List<string> classpath = new List<string> { clientJar };
			foreach (JsonElement item3 in chain)
			{
				if (!item3.TryGetProperty("libraries", out var libsEl) || libsEl.ValueKind != JsonValueKind.Array)
				{
					continue;
				}
				foreach (JsonElement lib in libsEl.EnumerateArray())
				{
					try
					{
						if (!RulesAllowWindows(lib))
						{
							continue;
						}
						string path = ResolveLibPath(info.McRoot, lib, out var isNative);
						if (path.Length != 0 && File.Exists(path))
						{
							if (isNative)
							{
								ExtractNatives(path, nativesDir);
							}
							else if (!classpath.Contains(path, StringComparer.OrdinalIgnoreCase))
							{
								classpath.Add(path);
							}
						}
					}
					catch
					{
					}
				}
			}
			(int Min, int Max) tuple = JavaRangeFor(chain, info.VersionName);
			int javaMin = tuple.Min;
			int javaMax = tuple.Max;
			string javaExe = ResolveJava(info.McRoot, versionDir, javaHome, javaMin, javaMax);
			if (javaExe == null)
			{
				result.Message = $"未找到满足需求（Java {javaMin}~{((javaMax == int.MaxValue) ? "+" : javaMax.ToString())}）的 Java；可在启动卡 JRE 目录里指定";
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
			string assetsRoot = Path.Combine(info.McRoot, "assets");
			string assetsIndex = (child.TryGetProperty("assets", out var assetsEl) ? (assetsEl.GetString() ?? "legacy") : "legacy");
			string gameAssets = (assetsIndex.Equals("legacy", StringComparison.OrdinalIgnoreCase) ? Path.Combine(assetsRoot, "virtual", "legacy") : assetsRoot);
			Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
			{
				["auth_player_name"] = QuoteArg(loginName),
				["auth_uuid"] = uuid,
				["auth_access_token"] = "0",
				["auth_session"] = "",
				["auth_xuid"] = "",
				["clientid"] = "",
				["user_type"] = "legacy",
				// 2026-12-13：布吉岛时 user_properties 带 uid/gameid/launcherport（对齐官方启动器）。
				["user_properties"] = bjdMode
					? "{\"uid\":[" + uid + ",0],\"gameid\":[1,0],\"launcherport\":[" + launcherPort + ",0]}"
					: "{}",
				["version_name"] = QuoteArg(info.VersionName),
				["version_type"] = "MhyunBox",
				["assets_index_name"] = assetsIndex,
				["assets_root"] = QuoteArg(assetsRoot),
				["game_assets"] = QuoteArg(gameAssets),
				["game_directory"] = QuoteArg(info.WorkingDir),
				["launcher_name"] = "MhyunBox",
				["launcher_version"] = "v11.0.7".TrimStart('v'),
				["native_directory"] = QuoteArg(nativesDir),
				["classpath"] = string.Join(";", classpath),
				["classpath_separator"] = ";"
			};
			string game = Regex.Replace(gameArgs, "\\$\\{([a-zA-Z0-9_]+)\\}", (Match m) => map.TryGetValue(m.Groups[1].Value, out var value) ? value : "");
			bool hasTarget = targetPort > 0 && targetHost.Length > 0;
			if (hasTarget)
			{
				game = game + " --server " + targetHost + " --port " + targetPort;
			}
			string cp = string.Join(";", classpath);
			// 2026-12-13：从版本 JSON 链提取 --add-opens / --add-exports（NeoForge 1.21.11 +
			// JDK22 必需，如 --add-opens java.base/java.lang.invoke=ALL-UNNAMED）。
			// 之前自己拼 JVM 参数时漏掉这些，导致 mod 加载期 InaccessibleObjectException:
			// module java.base does not "opens java.lang.invoke" to unnamed module。
			string jsonJvmFlags = "";
			foreach (JsonElement je in chain)
			{
				if (je.TryGetProperty("jvm_arguments", out var jvmEl))
				{
					string ja = jvmEl.GetString() ?? "";
					string[] toks = ja.Split(new char[1] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
					for (int t = 0; t < toks.Length; t++)
					{
						if (toks[t].StartsWith("--add-opens", StringComparison.Ordinal)
							|| toks[t].StartsWith("--add-exports", StringComparison.Ordinal))
						{
							// 成对提取：标志本身 + 紧跟的 module/package=target 参数
							jsonJvmFlags += " " + toks[t];
							if (t + 1 < toks.Length)
							{
								jsonJvmFlags += " " + toks[++t];
							}
						}
					}
				}
			}
			List<string> jvmParts = new List<string>
			{
				memoryArg ?? "-Xmx2000M",
				"-XX:+UseG1GC",
				"-XX:-UseAdaptiveSizePolicy",
				"-XX:-OmitStackTraceInFastThrow",
				"-XX:+UnlockExperimentalVMOptions",
				"-XX:G1NewSizePercent=23",
				"-XX:G1ReservePercent=20",
				"-XX:MaxGCPauseMillis=40",
				"-XX:G1HeapRegionSize=16M",
				"-Djava.library.path=\"" + nativesDir + "\"",
				// 2026-12-13 恢复 12/8 布吉岛修复：launcherPort>0（布吉岛 1.21.11）时注入
				// 假启动器控制端口/网易身份/native SDK runtime/主 jar 校验等必需参数——
				// 缺失即 mod 连不上假启动器、reviewName 断连、preInit C++ 异常。
				(bjdMode
					? "-DlauncherControlPort=\"" + launcherPort + "\""
						+ " -DlauncherGameId=4661334467366178884"
						+ " -DuserId=\"" + uid + "\""
						+ " -DToken=\"" + (string.IsNullOrWhiteSpace(token) ? new string('0', 64) : token) + "\""
						+ " -DServer=RELEASE"
						+ " -Druntime_path=\"" + Path.Combine(nativesDir, "runtime") + "\""
					: ""),
				// 2026-12-13：NeoForge 生产模式必需属性，所有 PCL 启动都注入（不只 bjdMode）。
				// 日志实证：缺失时 GameLocator 报 "libraryDirectory must point to the libraries
				// directory"，全部 mod 被判 "minecraft/neoforge not installed"、安装损坏退出码 1。
				"-Dminecraft.client.jar=\"" + clientJar + "\"",
				"-DlibraryDirectory=\"" + Path.Combine(info.McRoot, "libraries") + "\"",
				"-Dfml.ignoreInvalidMinecraftCertificates=true",
				"-Dfml.ignorePatchDiscrepancies=true",
				"-Dlog4j2.formatMsgNoLookups=true",
				"-cp \"" + cp + "\"",
				mainClass
			};
			if (!string.IsNullOrWhiteSpace(extraJvmArgs))
			{
				jvmParts.Insert(jvmParts.Count - 1, extraJvmArgs.Trim());
			}
			if (!string.IsNullOrWhiteSpace(jsonJvmFlags))
			{
				jvmParts.Insert(jvmParts.Count - 1, jsonJvmFlags.Trim());
				LogHelper.Log("[PCL客户端] 已从版本 JSON 继承 JVM 开放参数：" + jsonJvmFlags.Trim());
			}
			string jvm = string.Join(" ", jvmParts);
			string fullArgs = (result.CommandLine = jvm + " " + game);
			LogHelper.Log($"[PCL客户端] 启动 root={info.McRoot} 版本={info.VersionName} java={javaExe} 工作目录={info.WorkingDir} 目标={(hasTarget ? (targetHost + ":" + targetPort) : "主菜单")} 登录名={loginName}");
			ProcessStartInfo psi = new ProcessStartInfo
			{
				FileName = javaExe,
				Arguments = fullArgs,
				// 2026-12-13 恢复 12/8 修复：布吉岛时 cwd 对齐官方客户端（.minecraft 根），
				// SDK native 按 cwd 读资源；--gameDir 已是绝对路径不受影响。
				WorkingDirectory = bjdMode ? info.McRoot : info.WorkingDir,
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
					LogHelper.Log("[PCL客户端] 已退出（pid " + p.Id + "，退出码 " + p.ExitCode + "）");
				}
				catch
				{
				}
			};
			if (!p.Start())
			{
				result.Message = "进程启动失败（java 未能创建）";
				return result;
			}
			result.Ok = true;
			result.Pid = p.Id;
			result.Message = "已启动 PCL 客户端 " + info.VersionName + "（pid " + p.Id + "）" + (hasTarget ? ("，目标 " + targetHost + ":" + targetPort) : "（未自动进服）");
			LogHelper.Log("[PCL客户端] " + result.Message);
			return result;
		}
		catch (Exception ex)
		{
			LogHelper.LogError(ex, "[PCL客户端] 启动失败");
			result.Message = "启动失败：" + ex.Message;
			return result;
		}
	}

	private static string? ResolveJava(string mcRoot, string versionDir, string? javaHome, int minMajor, int maxMajor)
	{
		int recommended = Math.Max(8, Math.Min(minMajor, maxMajor));
		List<(int, string, int)> candidates = CollectCandidates(mcRoot, versionDir, javaHome);
		(int, string, int) best = candidates.Where(((int Priority, string Exe, int Major) c) => c.Major >= 5).OrderBy(((int Priority, string Exe, int Major) c) => ((c.Major < minMajor || c.Major > maxMajor) ? 1 : 0, Math.Abs(c.Major - recommended), c.Priority)).FirstOrDefault();
		if (best.Item2 != null)
		{
			LogHelper.Log($"[PCL客户端] Java 选择：{best.Item2}（主版本 {best.Item3}，需求 {minMajor}~{maxMajor}）");
			return best.Item2;
		}
		return OfficialClientLauncher.FindSystemJava();
	}

	private static List<(int Priority, string Exe, int Major)> CollectCandidates(string? mcRoot, string? versionDir, string? javaHome)
	{
		List<(int Priority, string Exe, int Major)> candidates = new List<(int, string, int)>();
		try
		{
			string explicitHome = (javaHome ?? "").Trim();
			if (explicitHome.Length == 0)
			{
				explicitHome = (SettingsManager.Instance.OfficialClientJavaHome ?? "").Trim();
			}
			if (explicitHome.Length > 0)
			{
				string dir0 = explicitHome.TrimEnd('\\');
				string exe0 = new string[2] { "javaw.exe", "java.exe" }.Select((string n) => Path.Combine(dir0, "bin", n)).FirstOrDefault(File.Exists) ?? new string[2] { "javaw.exe", "java.exe" }.Select((string n) => Path.Combine(dir0, n)).FirstOrDefault(File.Exists) ?? (Directory.Exists(Path.Combine(dir0, "bin")) ? null : Directory.GetFiles(dir0, "java*.exe", SearchOption.AllDirectories).FirstOrDefault());
				if (exe0 != null && File.Exists(exe0))
				{
					int major0 = JavaMajorFromName(dir0);
					if (major0 < 0)
					{
						major0 = ProbeJavaMajor(exe0);
					}
					candidates.Add((0, exe0, major0));
				}
			}
			if (mcRoot != null)
			{
				string[] array = new string[3]
				{
					Path.Combine(mcRoot, "jre"),
					Path.Combine(mcRoot, "runtime"),
					Path.Combine(versionDir ?? "", "jre")
				};
				foreach (string bundledRoot in array)
				{
					if (bundledRoot.Length != 0 && Directory.Exists(bundledRoot))
					{
						string[] directories = Directory.GetDirectories(bundledRoot);
						foreach (string sub in directories)
						{
							AddHome(sub, 1);
						}
						AddHome(bundledRoot, 1);
					}
				}
			}
			string[] array2 = new string[7]
			{
				"C:\\Program Files\\Java",
				"C:\\Program Files\\Eclipse Adoptium",
				"C:\\Program Files\\Amazon Corretto",
				"C:\\Program Files\\Zulu",
				"C:\\Program Files (x86)\\Java",
				Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ".minecraft", "runtime"),
				Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".jdks")
			};
			foreach (string baseDir in array2)
			{
				try
				{
					if (Directory.Exists(baseDir))
					{
						string[] directories2 = Directory.GetDirectories(baseDir);
						foreach (string sub2 in directories2)
						{
							AddHome(sub2, 2);
						}
					}
				}
				catch
				{
				}
			}
			try
			{
				string msRoot = "C:\\Program Files\\Microsoft";
				if (Directory.Exists(msRoot))
				{
					string[] directories3 = Directory.GetDirectories(msRoot, "jdk-*");
					foreach (string sub3 in directories3)
					{
						AddHome(sub3, 2);
					}
				}
			}
			catch
			{
			}
			string[] array3 = new string[2] { "JDK_HOME", "JAVA_HOME" };
			foreach (string envName in array3)
			{
				try
				{
					string env = Environment.GetEnvironmentVariable(envName);
					if (!string.IsNullOrWhiteSpace(env))
					{
						AddHome(env, 2);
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
		for (int i = 0; i < candidates.Count; i++)
		{
			if (candidates[i].Major < 0)
			{
				int probed = ProbeJavaMajor(candidates[i].Exe);
				candidates[i] = (candidates[i].Priority, candidates[i].Exe, probed);
			}
		}
		return candidates;
		void AddHome(string? home, int priority)
		{
			if (!string.IsNullOrWhiteSpace(home))
			{
				string dir1 = home.Trim().TrimEnd('\\');
				if (dir1.Length != 0 && Directory.Exists(dir1))
				{
					string[] names = new string[2] { "javaw.exe", "java.exe" };
					string found = null;
					string[] array4 = names;
					foreach (string name in array4)
					{
						string cand = Path.Combine(dir1, "bin", name);
						if (File.Exists(cand))
						{
							found = cand;
							break;
						}
					}
					if (found == null)
					{
						found = names.Select((string n) => Path.Combine(dir1, n)).FirstOrDefault(File.Exists);
					}
					if (found != null)
					{
						int major1 = JavaMajorFromName(dir1);
						candidates.Add((priority, found, major1));
					}
				}
			}
		}
	}

	public static List<(string Home, string Exe, int Major)> EnumerateJavas()
	{
		HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		List<(string, string, int)> list = new List<(string, string, int)>();
		foreach (var c in from tuple in CollectCandidates(null, null, null)
			orderby tuple.Priority, tuple.Major
			select tuple)
		{
			try
			{
				if (!string.IsNullOrEmpty(c.Exe) && c.Major >= 5 && seen.Add(c.Exe))
				{
					string dir = Path.GetDirectoryName(c.Exe) ?? "";
					string home = (string.Equals(Path.GetFileName(dir), "bin", StringComparison.OrdinalIgnoreCase) ? (Path.GetDirectoryName(dir) ?? dir) : dir);
					list.Add((home, c.Exe, c.Major));
				}
			}
			catch
			{
			}
		}
		return list.OrderBy(((string Home, string Exe, int Major) j) => j.Major).ToList();
	}

	private static (int Min, int Max) JavaRangeFor(List<JsonElement> chain, string versionName)
	{
		try
		{
			foreach (JsonElement el in chain)
			{
				if (el.TryGetProperty("javaVersion", out var jv) && jv.TryGetProperty("majorVersion", out var mv) && mv.TryGetInt32(out var code) && code >= 5)
				{
					return (code <= 8) ? (Min: 8, Max: 8) : (Min: code, Max: int.MaxValue);
				}
				if (el.TryGetProperty("java_version", out var jv2) && jv2.TryGetInt32(out var code2) && code2 >= 5)
				{
					return (code2 <= 8) ? (Min: 8, Max: 8) : (Min: code2, Max: int.MaxValue);
				}
			}
		}
		catch
		{
		}
		string n = versionName ?? "";
		if (Has(new string[3] { "1.21", "1.20.5", "1.20.6" }))
		{
			return (Min: 21, Max: int.MaxValue);
		}
		if (Has(new string[3] { "1.18", "1.19", "1.20" }))
		{
			return (Min: 17, Max: int.MaxValue);
		}
		if (Has(new string[1] { "1.17" }))
		{
			return (Min: 16, Max: int.MaxValue);
		}
		if (Has(new string[4] { "1.13", "1.14", "1.15", "1.16" }))
		{
			return (Min: 8, Max: int.MaxValue);
		}
		if (Has(new string[6] { "1.7", "1.8", "1.9", "1.10", "1.11", "1.12" }))
		{
			return (Min: 8, Max: 8);
		}
		return (Min: 8, Max: int.MaxValue);
		bool Has(params string[] keys)
		{
			return keys.Any((string k) => n.Contains(k, StringComparison.OrdinalIgnoreCase));
		}
	}

	private static int JavaMajorFromName(string dir)
	{
		try
		{
			string n = Path.GetFileName(dir.TrimEnd('\\'));
			Match m = Regex.Match(n, "(?<![0-9.])1[._]([0-9]+)(?![0-9])");
			if (m.Success && int.TryParse(m.Groups[1].Value, out var v1) && v1 >= 5 && v1 <= 30)
			{
				return v1;
			}
			m = Regex.Match(n, "[0-9]+");
			if (m.Success && int.TryParse(m.Value, out var v2) && v2 >= 5 && v2 <= 30)
			{
				return v2;
			}
		}
		catch
		{
		}
		return -1;
	}

	private static int ProbeJavaMajor(string javaExe)
	{
		try
		{
			using Process p = new Process();
			p.StartInfo = new ProcessStartInfo
			{
				FileName = javaExe,
				Arguments = "-version",
				UseShellExecute = false,
				RedirectStandardError = true,
				RedirectStandardOutput = true,
				CreateNoWindow = true
			};
			p.Start();
			string err = p.StandardError.ReadToEnd();
			if (!p.WaitForExit(8000))
			{
				try
				{
					p.Kill();
				}
				catch
				{
				}
				return -1;
			}
			Match m = Regex.Match(err, "version \"(\\d+)(?:\\.(\\d+))?(?:[^\"]*)\"");
			if (m.Success)
			{
				int a = int.Parse(m.Groups[1].Value);
				if (a == 1 && m.Groups[2].Success && int.TryParse(m.Groups[2].Value, out var b))
				{
					return b;
				}
				return a;
			}
		}
		catch
		{
		}
		return -1;
	}

	private static bool RulesAllowWindows(JsonElement lib)
	{
		try
		{
			if (!lib.TryGetProperty("rules", out var rules) || rules.ValueKind != JsonValueKind.Array || rules.GetArrayLength() == 0)
			{
				return true;
			}
			bool allowed = false;
			foreach (JsonElement rule in rules.EnumerateArray())
			{
				string action = (rule.TryGetProperty("action", out var actEl) ? (actEl.GetString() ?? "") : "");
				bool osMatch = true;
				if (rule.TryGetProperty("os", out var osEl))
				{
					string osName = (osEl.TryGetProperty("name", out var nameEl) ? (nameEl.GetString() ?? "") : "");
					osMatch = string.Equals(osName, "windows", StringComparison.OrdinalIgnoreCase);
				}
				if (osMatch)
				{
					allowed = action.Equals("allow", StringComparison.OrdinalIgnoreCase);
				}
			}
			return allowed;
		}
		catch
		{
			return true;
		}
	}

	private static string ResolveLibPath(string mcRoot, JsonElement lib, out bool isNative)
	{
		isNative = false;
		try
		{
			if (lib.TryGetProperty("downloads", out var dl) && dl.TryGetProperty("artifact", out var art) && art.TryGetProperty("path", out var pathEl))
			{
				string rel = (pathEl.GetString() ?? "").Replace('/', Path.DirectorySeparatorChar);
				if (rel.Length > 0)
				{
					string abs = (Path.IsPathRooted(rel) ? rel : Path.Combine(mcRoot, "libraries", rel));
					if (File.Exists(abs))
					{
						return abs;
					}
				}
			}
		}
		catch
		{
		}
		try
		{
			bool hasNativeKey = false;
			string classifier = null;
			if (lib.TryGetProperty("natives", out var nat))
			{
				if (nat.ValueKind == JsonValueKind.Object && nat.TryGetProperty("windows", out var winEl))
				{
					hasNativeKey = true;
					classifier = winEl.GetString() ?? "natives-windows";
				}
				else if (nat.ValueKind == JsonValueKind.String && nat.GetString() == "windows")
				{
					hasNativeKey = true;
					classifier = "natives-windows";
				}
			}
			if (hasNativeKey)
			{
				isNative = true;
				string name = (lib.TryGetProperty("name", out var nameEl) ? (nameEl.GetString() ?? "") : "");
				return AbsFromMaven(mcRoot, MavenRelative(name, classifier));
			}
			if (lib.TryGetProperty("name", out var n2))
			{
				return AbsFromMaven(mcRoot, MavenRelative(n2.GetString() ?? "", null));
			}
		}
		catch
		{
		}
		return "";
	}

	private static string AbsFromMaven(string mcRoot, string rel)
	{
		return (rel.Length == 0) ? "" : Path.Combine(mcRoot, "libraries", rel.Replace('/', Path.DirectorySeparatorChar));
	}

	private static string MavenRelative(string coord, string? classifier)
	{
		try
		{
			string[] parts = coord.Split(':');
			if (parts.Length < 3)
			{
				return "";
			}
			string group = parts[0].Replace('.', '/');
			string artifact = parts[1];
			string version = parts[2];
			string ext = ((parts.Length > 3 && parts[3].Length > 0) ? parts[3] : "jar");
			string file = ((classifier != null && classifier.Length > 0) ? (artifact + "-" + version + "-" + classifier + "." + ext) : (artifact + "-" + version + "." + ext));
			return group + "/" + artifact + "/" + version + "/" + file;
		}
		catch
		{
			return "";
		}
	}

	private static void ExtractNatives(string jarPath, string destDir)
	{
		try
		{
			using ZipArchive zip = ZipFile.OpenRead(jarPath);
			foreach (ZipArchiveEntry entry in zip.Entries)
			{
				if (!entry.FullName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || entry.FullName.Contains('/'))
				{
					continue;
				}
				string dest = Path.Combine(destDir, entry.FullName);
				using Stream src = entry.Open();
				using FileStream fs = new FileStream(dest, FileMode.Create, FileAccess.Write);
				src.CopyTo(fs);
			}
		}
		catch (Exception ex)
		{
			LogHelper.Log("[PCL客户端] natives 解包失败 " + Path.GetFileName(jarPath) + " => " + ex.Message);
		}
	}
}
