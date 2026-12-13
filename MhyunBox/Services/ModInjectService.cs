using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using MhyunBox.Settings;

namespace MhyunBox.Services;

public static class ModInjectService
{
	private sealed class VersionKeyComparer : IComparer<List<object>>
	{
		public static readonly VersionKeyComparer Instance = new VersionKeyComparer();

		public int Compare(List<object>? x, List<object>? y)
		{
			return CompareVersionKeys(x ?? new List<object>(), y ?? new List<object>());
		}
	}

	public const string MoreShowDownloadPage = "https://elementsystem.xyz/downloads/";

	private static readonly HttpClient Http;

	private static readonly object SiteLock;

	private static List<(string Name, string Url)> _siteJars;

	private static DateTime _siteJarsAt;

	private static readonly TimeSpan SiteCacheTtl;

	static ModInjectService()
	{
		Http = new HttpClient
		{
			Timeout = TimeSpan.FromSeconds(15.0)
		};
		SiteLock = new object();
		_siteJarsAt = DateTime.MinValue;
		SiteCacheTtl = TimeSpan.FromMinutes(10.0);
		try
		{
			Http.DefaultRequestHeaders.UserAgent.ParseAdd("MhyUnBox/6.8");
		}
		catch
		{
		}
	}

	public static string ModsDirectory()
	{
		string text = (SettingsManager.Instance.ModSourceDir ?? "").Trim();
		if (string.IsNullOrWhiteSpace(text))
		{
			text = Path.Combine(AppContext.BaseDirectory, "Mods");
		}
		return text;
	}

	public static List<ModInjectRule> LoadRules()
	{
		return new List<ModInjectRule>
		{
			new ModInjectRule
			{
				Keywords = { "元素芝士", "元素之诗", "1.12.2-Forge" },
				SourceFileName = "moreshow-1.6.4.jar",
				TargetFileName = "moreshow-1.6.4.jar",
				ModId = "moreshow",
				ModVersion = "1.6.4",
				Family = "moreshow",
				Kind = "moreshow",
				DownloadPage = "https://elementsystem.xyz/downloads/"
			},
			new ModInjectRule
			{
				Keywords = { "元素芝士", "元素之诗", "失落世界" },
				SourceFileName = "MhyCPTD-1.2.3.jar",
				TargetFileName = "MhyCPTD-1.2.3.jar",
				ModId = "mhcp",
				ModVersion = "1.2.3",
				Family = "mhycptd",
				Kind = "cptd"
			}
		};
	}

	private static string ReadPclVersion(string minecraftDir)
	{
		try
		{
			string path = Path.Combine(minecraftDir, "PCL.ini");
			if (!File.Exists(path))
			{
				return "";
			}
			string[] array = File.ReadAllLines(path);
			string[] array2 = array;
			string[] array3 = array2;
			foreach (string text in array3)
			{
				if (text.StartsWith("Version:"))
				{
					return text.Substring("Version:".Length).Trim();
				}
			}
		}
		catch
		{
		}
		return "";
	}

	public static List<ClientDetection> DetectAll(string? pclExePath)
	{
		List<ClientDetection> list = new List<ClientDetection>();
		if (string.IsNullOrWhiteSpace(pclExePath) || !File.Exists(pclExePath))
		{
			return list;
		}
		string text = Path.Combine(Path.GetDirectoryName(pclExePath) ?? "", ".minecraft");
		if (!Directory.Exists(text))
		{
			return list;
		}
		List<ModInjectRule> rules = LoadRules();
		string text2 = Path.Combine(text, "versions");
		List<string> list2 = new List<string>();
		try
		{
			if (Directory.Exists(text2))
			{
				foreach (DirectoryInfo item in new DirectoryInfo(text2).EnumerateDirectories())
				{
					list2.Add(item.Name);
				}
			}
		}
		catch
		{
		}
		string text3 = ReadPclVersion(text);
		foreach (string candidate in list2)
		{
			if (text3.Length > 0 && !candidate.Equals(text3, StringComparison.OrdinalIgnoreCase))
			{
				continue;
			}
			foreach (ModInjectRule rule in rules)
			{
				bool flag = false;
				foreach (string keyword in rule.Keywords)
				{
					if (!string.IsNullOrWhiteSpace(keyword) && candidate.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0)
					{
						flag = true;
						break;
					}
				}
				if (flag)
				{
					list.Add(new ClientDetection
					{
						Matched = true,
						VersionDir = candidate,
						ModsDir = Path.Combine(text2, candidate, "mods"),
						Rule = rule,
						Detail = "识别到客户端（版本: " + candidate + "）"
					});
				}
			}
		}
		return list;
	}

	public static ClientDetection DetectClient(string? pclExePath)
	{
		ClientDetection clientDetection = new ClientDetection();
		if (string.IsNullOrWhiteSpace(pclExePath) || !File.Exists(pclExePath))
		{
			clientDetection.Detail = "未找到 PCL 启动器";
			return clientDetection;
		}
		List<ClientDetection> all = DetectAll(pclExePath);
		ClientDetection clientDetection2 = all.FirstOrDefault((ClientDetection h) => h.Rule != null && h.Rule.Kind == "moreshow") ?? all.FirstOrDefault();
		if (clientDetection2 != null)
		{
			return clientDetection2;
		}
		string text = Path.Combine(Path.GetDirectoryName(pclExePath) ?? "", ".minecraft");
		if (!Directory.Exists(text))
		{
			clientDetection.Detail = "未找到 " + text;
			return clientDetection;
		}
		clientDetection.Detail = "未识别到元素之诗客户端（.minecraft\\versions 下无匹配版本目录）";
		return clientDetection;
	}

	public static (InjectResultKind Kind, string Message) InjectAll(string? pclExePath, bool injectCptd)
	{
		List<ClientDetection> list = DetectAll(pclExePath);
		if (list.Count == 0)
		{
			return (Kind: InjectResultKind.NoMatch, Message: DetectClient(pclExePath).Detail + "，未执行注入");
		}
		List<string> list2 = new List<string>();
		bool flag = false;
		bool flag2 = false;
		foreach (ClientDetection item in (from h in list
			group h by h.ModsDir + "|" + h.Rule?.Kind into g
			select g.First()).ToList())
		{
			try
			{
				if (item.Rule != null && item.Rule.Kind == "cptd" && !injectCptd)
				{
					list2.Add("[" + item.VersionDir + "] " + DisableCptdIn(item.ModsDir));
					continue;
				}
				(InjectResultKind Kind, string Message) tuple = InjectRuleInto(item);
				InjectResultKind Kind = tuple.Kind;
				string Message = tuple.Message;
				flag |= Kind == InjectResultKind.Failed;
				flag2 |= Kind == InjectResultKind.Injected;
				list2.Add("[" + item.VersionDir + "] " + Message);
			}
			catch (Exception ex)
			{
				flag = true;
				LogHelper.LogError(ex, "[模组注入] 注入异常: " + item.VersionDir);
				list2.Add("[" + item.VersionDir + "] 注入失败: " + ex.Message);
			}
		}
		return (Kind: flag ? InjectResultKind.Failed : ((!flag2) ? InjectResultKind.AlreadyLatest : InjectResultKind.Injected), Message: string.Join("；", list2));
	}

	public static (InjectResultKind Kind, string Message) Inject(string? pclExePath)
	{
		bool flag = true;
		try
		{
			flag = SettingsManager.Instance?.PclInjectCptd ?? true;
		}
		catch
		{
		}
		return InjectAll(pclExePath, flag);
	}

	private static (InjectResultKind Kind, string Message) InjectRuleInto(ClientDetection hit)
	{
		ModInjectRule rule = hit.Rule;
		string modsDir = hit.ModsDir;
		Directory.CreateDirectory(modsDir);
		if (rule.Kind == "moreshow")
		{
			return InjectMoreShow(modsDir);
		}
		return InjectCptd(modsDir);
	}

	private static (InjectResultKind Kind, string Message) InjectMoreShow(string modsDir)
	{
		List<string> parts = new List<string>();
		bool failed = false;
		bool injected = false;
		try
		{
			string siteMain = TryFetchFamilyFromSite(IsSiteMainJarName);
			string localMain = HighestLocalMatch("moreshow-");
			string mainSrc = PickNewer(siteMain, localMain);
			if (mainSrc == null)
			{
				failed = true;
				parts.Add("主模组源缺失（程序 Mods 目录无 moreshow-*.jar，官网也未取到）");
			}
			else
			{
				(int Removed, string Action, string FinalName) tuple = EnsureFamilySingle(modsDir, InMainJarFamily, mainSrc, keepClientNewer: false);
				int removed = tuple.Removed;
				string action = tuple.Action;
				injected |= action.StartsWith("已注入", StringComparison.Ordinal) || action.StartsWith("已更新", StringComparison.Ordinal);
				parts.Add(action + ((removed > 0) ? ("，已清理同族文件 " + removed + " 个") : ""));
			}
		}
		catch (Exception ex)
		{
			failed = true;
			LogHelper.LogError(ex, "[模组注入] 更多显示主模组处理失败");
			parts.Add("主模组处理失败: " + ex.Message);
		}
		try
		{
			string siteExtra = TryFetchFamilyFromSite(IsSiteExtraJarName);
			string localExtra = HighestLocalMatch("MoreShow_Extra");
			string extraSrc = PickNewer(siteExtra, localExtra);
			if (extraSrc == null)
			{
				parts.Add("附属未获取到下载源（官网不可达且无本地缓存），保留现状");
			}
			else
			{
				(int Removed, string Action, string FinalName) tuple2 = EnsureFamilySingle(modsDir, InExtraJarFamily, extraSrc, keepClientNewer: false);
				int removed2 = tuple2.Removed;
				string action2 = tuple2.Action;
				injected |= action2.StartsWith("已注入", StringComparison.Ordinal) || action2.StartsWith("已更新", StringComparison.Ordinal);
				string from = ((siteExtra != null && string.Equals(Path.GetFileName(extraSrc), Path.GetFileName(siteExtra), StringComparison.OrdinalIgnoreCase)) ? "官网最新" : "本地缓存");
				parts.Add("附属" + action2 + "（" + from + "）" + ((removed2 > 0) ? ("，已清理同族文件 " + removed2 + " 个") : ""));
			}
		}
		catch (Exception ex2)
		{
			LogHelper.LogError(ex2, "[模组注入] 更多显示附属处理失败");
			parts.Add("附属处理失败: " + ex2.Message);
		}
		string text = string.Join("；", parts);
		LogHelper.Log("[模组注入] [更多显示] " + text);
		return (Kind: failed ? InjectResultKind.Failed : ((!injected) ? InjectResultKind.AlreadyLatest : InjectResultKind.Injected), Message: text);
	}

	private static (InjectResultKind Kind, string Message) InjectCptd(string modsDir)
	{
		string src = HighestLocalMatch("MhyCPTD-") ?? HighestLocalMatch("CPTD-");
		if (src == null)
		{
			string[] family = (from f in SafeFiles(modsDir)
				where InCptdJarFamily(Path.GetFileName(f))
				select f).ToArray();
			if (family.Length != 0)
			{
				return (Kind: InjectResultKind.AlreadyLatest, Message: "未获取到 CPTD 更新源，保留现有模组: " + Path.GetFileName(family[0]));
			}
			return (Kind: InjectResultKind.Failed, Message: "CPTD 模组源缺失（程序 Mods 目录无 MhyCPTD-*.jar）");
		}
		try
		{
			(int Removed, string Action, string FinalName) tuple = EnsureFamilySingle(modsDir, InCptdJarFamily, src, keepClientNewer: true);
			int removed = tuple.Removed;
			string action = tuple.Action;
			bool injected = action.StartsWith("已注入", StringComparison.Ordinal) || action.StartsWith("已更新", StringComparison.Ordinal);
			string text = action + ((removed > 0) ? ("，已清理同族文件 " + removed + " 个") : "");
			LogHelper.Log("[模组注入] [CPTD] " + text);
			return (Kind: (!injected) ? InjectResultKind.AlreadyLatest : InjectResultKind.Injected, Message: text);
		}
		catch (Exception ex)
		{
			LogHelper.LogError(ex, "[模组注入] CPTD 注入失败");
			return (Kind: InjectResultKind.Failed, Message: "CPTD 注入失败: " + ex.Message);
		}
	}

	private static (int Removed, string Action, string FinalName) EnsureFamilySingle(string modsDir, Func<string, bool> inFamily, string sourcePath, bool keepClientNewer)
	{
		string srcName = Path.GetFileName(sourcePath);
		string srcVer = ExtractVersion(srcName);
		long srcLen = new FileInfo(sourcePath).Length;
		List<string> files = (from f in SafeFiles(modsDir)
			where inFamily(Path.GetFileName(f))
			select f).OrderByDescending((string f) => VersionTokens(ExtractVersion(Path.GetFileName(f))), VersionKeyComparer.Instance).ToList();
		int removed = 0;
		if (keepClientNewer && files.Count > 0)
		{
			string best = files[0];
			if (CompareVersionKeys(VersionTokens(ExtractVersion(Path.GetFileName(best))), VersionTokens(srcVer)) > 0)
			{
				foreach (string dup in files.Skip(1))
				{
					if (SafeDelete(dup))
					{
						removed++;
					}
				}
				return (Removed: removed, Action: "客户端已有更新版 " + Path.GetFileName(best) + "，保留不覆盖", FinalName: Path.GetFileName(best));
			}
		}
		string same = files.FirstOrDefault((string f) => string.Equals(Path.GetFileName(f), srcName, StringComparison.OrdinalIgnoreCase));
		if (same == null || new FileInfo(same).Length != srcLen)
		{
			foreach (string old in files)
			{
				if (SafeDelete(old))
				{
					removed++;
				}
			}
			string dst = Path.Combine(modsDir, srcName);
			File.Copy(sourcePath, dst, overwrite: true);
			foreach (string leftover in (from f in SafeFiles(modsDir)
				where inFamily(Path.GetFileName(f)) && !string.Equals(Path.GetFileName(f), srcName, StringComparison.OrdinalIgnoreCase)
				select f).ToList())
			{
				if (SafeDelete(leftover))
				{
					removed++;
				}
			}
			return (Removed: removed, Action: ((files.Count > 0) ? "已更新为 " : "已注入 ") + srcName, FinalName: srcName);
		}
		foreach (string dup2 in files.Where((string f) => !string.Equals(Path.GetFileName(f), srcName, StringComparison.OrdinalIgnoreCase)))
		{
			if (SafeDelete(dup2))
			{
				removed++;
			}
		}
		return (Removed: removed, Action: srcName + " 已就绪", FinalName: srcName);
	}

	private static bool InMainJarFamily(string fileName)
	{
		return fileName.StartsWith("moreshow", StringComparison.OrdinalIgnoreCase) && !fileName.StartsWith("MoreShow_Extra", StringComparison.OrdinalIgnoreCase);
	}

	private static bool InExtraJarFamily(string fileName)
	{
		return fileName.StartsWith("MoreShow_Extra", StringComparison.OrdinalIgnoreCase);
	}

	private static bool InCptdJarFamily(string fileName)
	{
		return fileName.ToLowerInvariant().Contains("cptd");
	}

	private static bool IsSiteMainJarName(string fileName)
	{
		return fileName.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) && InMainJarFamily(fileName);
	}

	private static bool IsSiteExtraJarName(string fileName)
	{
		return fileName.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) && InExtraJarFamily(fileName);
	}

	private static string? PickNewer(string? a, string? b)
	{
		if (a == null)
		{
			return b;
		}
		if (b == null)
		{
			return a;
		}
		int num = CompareVersionKeys(VersionTokens(ExtractVersion(Path.GetFileName(a))), VersionTokens(ExtractVersion(Path.GetFileName(b))));
		return (num >= 0) ? a : b;
	}

	private static List<(string Name, string Url)> GetSiteJars(bool forceRefresh = false)
	{
		lock (SiteLock)
		{
			if (!forceRefresh && _siteJars != null && DateTime.UtcNow - _siteJarsAt < SiteCacheTtl)
			{
				return _siteJars;
			}
			List<(string, string)> list = new List<(string, string)>();
			string html = DownloadStringWithRetry("https://elementsystem.xyz/downloads/");
			if (html == null)
			{
				if (_siteJars != null)
				{
					return _siteJars;
				}
				_siteJars = list;
				_siteJarsAt = DateTime.UtcNow;
				return list;
			}
			foreach (Match item in Regex.Matches(html, "href=\"([^\"]+\\.jar)\"", RegexOptions.IgnoreCase))
			{
				string raw = Uri.UnescapeDataString(item.Groups[1].Value);
				string abs;
				try
				{
					abs = new Uri(new Uri("https://elementsystem.xyz/downloads/"), raw).ToString();
				}
				catch
				{
					continue;
				}
				string name = raw;
				int num = name.LastIndexOf('/');
				if (num >= 0)
				{
					name = name.Substring(num + 1);
				}
				if (name.EndsWith(".jar", StringComparison.OrdinalIgnoreCase))
				{
					list.Add((name, abs));
				}
			}
			_siteJars = list;
			_siteJarsAt = DateTime.UtcNow;
			if (list.Count == 0)
			{
				LogHelper.Log("[模组注入] 官网页面未解析到任何 jar 链接: https://elementsystem.xyz/downloads/");
			}
			else
			{
				LogHelper.Log("[模组注入] 官网清单: " + string.Join("、", list.Select(((string Name, string Url) x) => x.Name)));
			}
			return list;
		}
	}

	private static string DownloadStringWithRetry(string url)
	{
		for (int attempt = 1; attempt <= 3; attempt++)
		{
			try
			{
				return Http.GetStringAsync(url).GetAwaiter().GetResult();
			}
			catch (Exception ex)
			{
				if (attempt >= 3)
				{
					LogHelper.Log("[模组注入] 官网页面拉取失败（已重试 " + attempt + " 次）: " + ex.GetType().Name + ": " + ex.Message);
					return null;
				}
				Thread.Sleep(350 * attempt);
			}
		}
		return null;
	}

	private static string? TryFetchFamilyFromSite(Func<string, bool> isSiteJarName)
	{
		string tmp = null;
		try
		{
			List<(string, string)> jars = GetSiteJars();
			if (jars.Count == 0)
			{
				return null;
			}
			(string, string) best = jars.Where(((string Name, string Url) j) => isSiteJarName(j.Name)).OrderByDescending(((string Name, string Url) j) => VersionTokens(ExtractVersion(j.Name)), VersionKeyComparer.Instance).ThenBy(((string Name, string Url) j) => j.Name.Length)
				.FirstOrDefault();
			if (string.IsNullOrEmpty(best.Item1))
			{
				return null;
			}
			string dir = ModsDirectory();
			Directory.CreateDirectory(dir);
			string local = Path.Combine(dir, best.Item1);
			if (File.Exists(local) && new FileInfo(local).Length > 0)
			{
				return local;
			}
			tmp = local + ".tmp";
			using (HttpResponseMessage response = Http.GetAsync(best.Item2).GetAwaiter().GetResult())
			{
				if (!response.IsSuccessStatusCode)
				{
					LogHelper.Log("[模组注入] 官网下载失败 HTTP " + (int)response.StatusCode + ": " + best.Item2);
					return null;
				}
				using FileStream destination = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None);
				response.Content.CopyToAsync(destination).GetAwaiter().GetResult();
			}
			if (!File.Exists(tmp) || new FileInfo(tmp).Length == 0)
			{
				LogHelper.Log("[模组注入] 官网下载内容为空: " + best.Item2);
				return null;
			}
			File.Move(tmp, local, overwrite: true);
			tmp = null;
			LogHelper.Log("[模组注入] 已从官网下载最新: " + best.Item1 + "（" + new FileInfo(local).Length / 1024 + " KB）");
			string[] array = SafeFiles(dir);
			foreach (string other in array)
			{
				string fn = Path.GetFileName(other);
				if (isSiteJarName(fn) && !string.Equals(fn, best.Item1, StringComparison.OrdinalIgnoreCase))
				{
					SafeDelete(other);
				}
			}
			return local;
		}
		catch (Exception ex)
		{
			if (tmp != null)
			{
				SafeDelete(tmp);
			}
			LogHelper.Log("[模组注入] 官网获取最新包失败（回退本地缓存/内置包）: " + ex.GetType().Name + ": " + ex.Message);
			return null;
		}
	}

	private static string? HighestLocalMatch(string prefix)
	{
		string text = null;
		List<object> bestKey = null;
		string[] array = SafeFiles(ModsDirectory());
		string[] array2 = array;
		foreach (string text2 in array2)
		{
			string fileName = Path.GetFileName(text2);
			if (!fileName.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase) && fileName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && fileName.EndsWith(".jar", StringComparison.OrdinalIgnoreCase))
			{
				List<object> list = VersionTokens(ExtractVersion(fileName));
				if (text == null || CompareVersionKeys(list, bestKey) > 0)
				{
					text = text2;
					bestKey = list;
				}
			}
		}
		return text;
	}

	private static string DisableCptdIn(string modsDir)
	{
		int num = 0;
		string[] array = SafeFiles(modsDir);
		string[] array2 = array;
		foreach (string text in array2)
		{
			string fileName = Path.GetFileName(text);
			if (fileName.ToLowerInvariant().Contains("mhycptd") && !fileName.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase))
			{
				try
				{
					File.Move(text, text + ".disabled");
					num++;
				}
				catch (Exception ex)
				{
					LogHelper.LogError(ex, "[模组注入] 禁用 CPTD 失败: " + text);
				}
			}
		}
		string text2 = ((num > 0) ? ("CPTD 模组已禁用（改名 " + num + " 个，游戏不再加载）") : "CPTD 模组未注入");
		LogHelper.Log("[模组注入] " + text2 + "（" + modsDir + "）");
		return text2;
	}

	private static string[] SafeFiles(string dir)
	{
		try
		{
			return Directory.Exists(dir) ? Directory.EnumerateFiles(dir).ToArray() : Array.Empty<string>();
		}
		catch
		{
			return Array.Empty<string>();
		}
	}

	private static bool SafeDelete(string file)
	{
		try
		{
			File.Delete(file);
			return true;
		}
		catch (Exception ex)
		{
			LogHelper.LogError(ex, "[模组注入] 删除旧版失败: " + file);
			return false;
		}
	}

	private static string ExtractVersion(string fileName)
	{
		string text = fileName ?? "";
		if (text.EndsWith(".jar", StringComparison.OrdinalIgnoreCase))
		{
			text = text.Substring(0, text.Length - 4);
		}
		int num = text.LastIndexOf('-');
		return (num >= 0) ? text.Substring(num + 1) : text;
	}

	private static List<object> VersionTokens(string version)
	{
		List<object> list = new List<object>();
		if (string.IsNullOrWhiteSpace(version))
		{
			return list;
		}
		foreach (Match item in Regex.Matches(version, "\\d+|[^\\d]+"))
		{
			string value = item.Value;
			list.Add(char.IsDigit(value[0]) ? ((object)long.Parse(value)) : value.ToLowerInvariant());
		}
		return list;
	}

	private static int CompareVersionKeys(List<object> a, List<object> b)
	{
		int count = Math.Max(a.Count, b.Count);
		for (int i = 0; i < count; i++)
		{
			object obj = ((i < a.Count) ? a[i] : null);
			object obj2 = ((i < b.Count) ? b[i] : null);
			if (obj == null && obj2 == null)
			{
				return 0;
			}
			if (obj == null)
			{
				return -1;
			}
			if (obj2 == null)
			{
				return 1;
			}
			if (obj is long num && obj2 is long num2)
			{
				if (num != num2)
				{
					return num.CompareTo(num2);
				}
				continue;
			}
			if (obj is string text && obj2 is string text2)
			{
				int num3 = string.CompareOrdinal(text, text2);
				if (num3 != 0)
				{
					return num3;
				}
				continue;
			}
			if (!(obj is long))
			{
				return -1;
			}
			return 1;
		}
		return 0;
	}

	public static List<(string ModId, string Version, string TargetFileName)> DeclaredMods()
	{
		List<(string, string, string)> list = new List<(string, string, string)>();
		foreach (ModInjectRule item in LoadRules())
		{
			string version = item.ModVersion;
			if (item.Kind == "cptd")
			{
				string text = HighestLocalMatch("MhyCPTD-");
				if (text != null)
				{
					version = ExtractVersion(Path.GetFileName(text));
				}
			}
			list.Add((item.ModId, version, item.TargetFileName));
		}
		return list;
	}
}
