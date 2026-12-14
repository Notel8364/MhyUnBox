using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using MhyunBox.Settings;

namespace MhyunBox.Services;

public static class CrcSaltSourceManager
{
	private static readonly List<SaltSourceState> _sources;

	private static readonly object Gate;

	[CompilerGenerated]
	[DebuggerBrowsable(DebuggerBrowsableState.Never)]
	private static string StatusText__BackingField;

	[CompilerGenerated]
	[DebuggerBrowsable(DebuggerBrowsableState.Never)]
	private static SaltSourceKind LastSuccessKind__BackingField;

	public const string DefaultAlaneAddress = "http://191.40.41.220/api/crc_salt.txt";

	public static IReadOnlyList<SaltSourceState> Sources => _sources;

	public static string StatusText
	{
		[CompilerGenerated]
		get
		{
			return StatusText__BackingField;
		}
		[CompilerGenerated]
		private set
		{
			StatusText__BackingField = value;
		}
	}

	public static SaltSourceKind LastSuccessKind
	{
		[CompilerGenerated]
		get
		{
			return LastSuccessKind__BackingField;
		}
		[CompilerGenerated]
		private set
		{
			LastSuccessKind__BackingField = value;
		}
	}

	public static string AlaneAddress
	{
		get
		{
			try
			{
				string v = SettingsManager.Instance?.AlaneSaltUrl ?? "";
				return string.IsNullOrWhiteSpace(v) ? "http://191.40.41.220/api/crc_salt.txt" : v.Trim();
			}
			catch
			{
				return "http://191.40.41.220/api/crc_salt.txt";
			}
		}
	}

	public static string Auth404Address
	{
		get
		{
			try
			{
				string v = SettingsManager.Instance?.Auth404BaseUrl ?? "";
				return string.IsNullOrWhiteSpace(v) ? "https://404.xthdx.wiki" : v.Trim();
			}
			catch
			{
				return "https://404.xthdx.wiki";
			}
		}
	}

	public static bool HasManualOverride
	{
		get
		{
			try
			{
				string v = SettingsManager.Instance?.CrcSalt ?? "";
				return v.Length == 32 && v.All((char c) => Uri.IsHexDigit(c));
			}
			catch
			{
				return false;
			}
		}
	}

	public static event Action? StateChanged;

	static CrcSaltSourceManager()
	{
		_sources = new List<SaltSourceState>();
		Gate = new object();
		StatusText__BackingField = "尚未获取";
		LastSuccessKind__BackingField = SaltSourceKind.Alane;
		_sources.Add(new SaltSourceState
		{
			Kind = SaltSourceKind.Alane,
			Name = "Alane",
			Address = "http://191.40.41.220/api/crc_salt.txt"
		});
		_sources.Add(new SaltSourceState
		{
			Kind = SaltSourceKind.Auth404,
			Name = "404授权服",
			Address = "https://404.xthdx.wiki"
		});
		_sources.Add(new SaltSourceState
		{
			Kind = SaltSourceKind.Official,
			Name = "网易官方DLL"
		});
	}

	private static SaltSourceState Get(SaltSourceKind kind)
	{
		return _sources.First((SaltSourceState s) => s.Kind == kind);
	}

	public static async Task<(string? Salt, string? Version, string SourceName)> AcquireAsync(CancellationToken ct, Action<string>? log = null)
	{
		try
		{
			AppSettings cfg = SettingsManager.Instance;
			Get(SaltSourceKind.Alane).Address = AlaneAddress;
			Get(SaltSourceKind.Auth404).Address = Auth404Address;
			string manual = cfg?.CrcSalt ?? "";
			if (manual.Length == 32 && manual.All((char c) => Uri.IsHexDigit(c)))
			{
				SetStatus("使用手输盐值 " + Mask(manual));
				return (Salt: manual, Version: cfg?.LastGoodLauncherVersion, SourceName: "手输");
			}
			var (salt, msg) = await TryAlaneAsync(ct, log).ConfigureAwait(continueOnCapturedContext: false);
			if (salt != null)
			{
				MarkSuccess(SaltSourceKind.Alane, salt, msg);
				return (Salt: salt, Version: null, SourceName: "Alane");
			}
			MarkFailure(SaltSourceKind.Alane, msg);
			if (!string.IsNullOrWhiteSpace(cfg?.Auth404Token))
			{
				string hwid = cfg?.Auth404FixedHwid ?? "";
				string mode = cfg?.Auth404HwidMode ?? "real";
				if (string.IsNullOrEmpty(hwid) && (mode == "spoof" || mode == "random"))
				{
					hwid = Auth404Client.ComputeHwid(mode, cfg?.Auth404Username);
				}
				else if (string.IsNullOrEmpty(hwid))
				{
					hwid = Auth404Client.ComputeHwid("real");
				}
				var (ok2, s2, m2) = await Auth404Client.FetchCrcSaltAsync(Auth404Address, cfg.Auth404Token, hwid, ct).ConfigureAwait(continueOnCapturedContext: false);
				if (ok2 && s2 != null)
				{
					MarkSuccess(SaltSourceKind.Auth404, s2, m2);
					return (Salt: s2, Version: null, SourceName: "404授权服");
				}
				MarkFailure(SaltSourceKind.Auth404, m2);
			}
			else
			{
				Get(SaltSourceKind.Auth404).LastMessage = "未登录 404 账号";
			}
			OfficialSaltResult official = await OfficialLauncherSaltClient.TryAcquireAsync(ct, log).ConfigureAwait(continueOnCapturedContext: false);
			if (official.Salt != null)
			{
				MarkSuccess(SaltSourceKind.Official, official.Salt, official.Message);
				return (Salt: official.Salt, Version: official.Version, SourceName: "网易官方DLL");
			}
			MarkFailure(SaltSourceKind.Official, official.Message);
			if (!string.IsNullOrEmpty(official.Version))
			{
				log?.Invoke("[盐值源] 官方源未取得盐值，但取得启动器版本 " + official.Version);
				return (Salt: null, Version: official.Version, SourceName: "网易官方DLL(仅版本)");
			}
			SetStatus("所有盐值源均不可用：" + string.Join("；", _sources.Select((SaltSourceState saltSourceState) => saltSourceState.Name + "(" + saltSourceState.LastMessage + ")")));
			return (Salt: null, Version: null, SourceName: "");
		}
		catch (Exception ex)
		{
			Exception ex2 = ex;
			SetStatus("盐值索取异常: " + ex2.Message);
			return (Salt: null, Version: null, SourceName: "");
		}
	}

	private static async Task<(string? Salt, string Message)> TryAlaneAsync(CancellationToken ct, Action<string>? log)
	{
		SaltSourceState s = Get(SaltSourceKind.Alane);
		s.LastAttemptUtc = DateTime.UtcNow;
		List<string> candidates = ExpandAddresses(AlaneAddress);
		List<string> errors = new List<string>();
		foreach (string url in candidates)
		{
			var (ok, salt, msg) = await ProbeSaltUrlAsync(url, ct).ConfigureAwait(continueOnCapturedContext: false);
			if (ok && salt != null)
			{
				RememberAddress(s, url);
				return (Salt: salt, Message: "获取成功");
			}
			errors.Add(url + " " + msg);
		}
		string primaryErr = string.Join(" ｜ ", errors);
		foreach (string fallback in s.AddressHistory.AsEnumerable().Reverse())
		{
			if (!candidates.Contains(fallback, StringComparer.OrdinalIgnoreCase))
			{
				log?.Invoke("[盐值源] Alane 当前地址不可用，回退之前可用地址 " + fallback);
				var (fok, fsalt, fmsg) = await ProbeSaltUrlAsync(fallback, ct).ConfigureAwait(continueOnCapturedContext: false);
				if (fok && fsalt != null)
				{
					log?.Invoke("[盐值源] 回退地址 " + fallback + " 可用，已采用");
					return (Salt: fsalt, Message: "当前地址不可用，已回退 " + fallback + " 并获取成功");
				}
				primaryErr = primaryErr + " ｜ 回退 " + fallback + " 也不可用：" + fmsg;
			}
		}
		return (Salt: null, Message: primaryErr);
	}

	public static List<string> ExpandAddresses(string raw)
	{
		List<string> list = new List<string>();
		if (string.IsNullOrWhiteSpace(raw))
		{
			list.Add("http://191.40.41.220/api/crc_salt.txt");
			return list;
		}
		string[] array = raw.Replace("\r\n", "\n").Replace(',', '\n').Split('\n');
		foreach (string s in array)
		{
			string t = s.Trim();
			if (!string.IsNullOrWhiteSpace(t) && !list.Contains(t))
			{
				list.Add(t);
			}
		}
		if (list.Count == 0)
		{
			list.Add("http://191.40.41.220/api/crc_salt.txt");
		}
		return list;
	}

	public static string? ExtractSaltFromText(string? text)
	{
		if (string.IsNullOrWhiteSpace(text))
		{
			return null;
		}
		Match m = Regex.Match(text, "(?<![0-9A-Za-z])([0-9A-Fa-f]{32})(?![0-9A-Za-z])");
		if (m.Success)
		{
			return m.Groups[1].Value.ToUpperInvariant();
		}
		Match j = Regex.Match(text, "\"(?:salt|crc_salt|crcSalt)\"\\s*:\\s*\"([0-9A-Fa-f]{32})\"", RegexOptions.IgnoreCase);
		if (j.Success)
		{
			return j.Groups[1].Value.ToUpperInvariant();
		}
		return null;
	}

	public static async Task<(bool Ok, string? Salt, string Message)> ProbeSaltUrlAsync(string url, CancellationToken ct)
	{
		if (string.IsNullOrWhiteSpace(url))
		{
			return (Ok: false, Salt: null, Message: "地址为空");
		}
		if (!Uri.TryCreate(url, UriKind.Absolute, out Uri u) || (u.Scheme != "http" && u.Scheme != "https"))
		{
			return (Ok: false, Salt: null, Message: "地址格式不正确（须为 http:// 或 https:// 开头的绝对地址）");
		}
		try
		{
			using HttpClient http = new HttpClient
			{
				Timeout = TimeSpan.FromSeconds(8.0)
			};
			http.DefaultRequestHeaders.UserAgent.ParseAdd("MhyUnBox/7.7.0");
			using HttpResponseMessage resp = await http.GetAsync(u, ct).ConfigureAwait(continueOnCapturedContext: false);
			string text = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
			if (!resp.IsSuccessStatusCode)
			{
				return (Ok: false, Salt: null, Message: "HTTP " + (int)resp.StatusCode + ((text.Length > 0) ? (": " + Trim(text)) : ""));
			}
			string salt = ExtractSaltFromText(text);
			if (salt == null)
			{
				return (Ok: false, Salt: null, Message: "响应中没有 32 位十六进制盐值：" + Trim(text));
			}
			return (Ok: true, Salt: salt, Message: "可用");
		}
		catch (Exception ex)
		{
			return (Ok: false, Salt: null, Message: ex.GetType().Name + ": " + ex.Message);
		}
	}

	private static string Trim(string s)
	{
		if (string.IsNullOrEmpty(s))
		{
			return "(空)";
		}
		s = s.Trim();
		return (s.Length > 120) ? (s.Substring(0, 120) + "…") : s;
	}

	public static async Task<(bool Ok, string? Salt, string Message, string? Fallback)> ValidateAlaneAddressAsync(string url, CancellationToken ct)
	{
		var (ok, salt, msg) = await ProbeSaltUrlAsync(url, ct).ConfigureAwait(continueOnCapturedContext: false);
		if (ok)
		{
			RememberAddress(Get(SaltSourceKind.Alane), url);
			return (Ok: true, Salt: salt, Message: "地址可用，已获取盐值 " + Mask(salt ?? ""), Fallback: null);
		}
		return new ValueTuple<bool, string, string, string>(item4: Get(SaltSourceKind.Alane).AddressHistory.LastOrDefault((string a) => !string.Equals(a, url, StringComparison.OrdinalIgnoreCase)), item1: false, item2: null, item3: "地址不可用：" + msg);
	}

	public static async Task<List<SaltSourceComparison>> CompareSourcesAsync(CancellationToken ct, Action<string>? log = null)
	{
		List<SaltSourceComparison> rows = new List<SaltSourceComparison>();
		LogHelper.Salt("======== 三源一致性对比开始 ========");
		AppSettings cfg = null;
		try
		{
			cfg = SettingsManager.Instance;
		}
		catch
		{
		}
		SaltSourceComparison alane = new SaltSourceComparison
		{
			Kind = SaltSourceKind.Alane,
			Name = "Alane",
			Address = AlaneAddress
		};
		List<string> alaneErrors = new List<string>();
		foreach (string url in ExpandAddresses(AlaneAddress))
		{
			var (ok, salt, msg) = await ProbeSaltUrlAsync(url, ct).ConfigureAwait(continueOnCapturedContext: false);
			if (ok && salt != null)
			{
				alane.Ok = true;
				alane.Salt = salt;
				alane.Message = "获取成功";
				break;
			}
			alaneErrors.Add(url + " " + msg);
		}
		if (!alane.Ok)
		{
			alane.Message = string.Join(" ｜ ", alaneErrors);
		}
		rows.Add(alane);
		SaltSourceComparison a404 = new SaltSourceComparison
		{
			Kind = SaltSourceKind.Auth404,
			Name = "404授权服",
			Address = Auth404Address
		};
		string token = cfg?.Auth404Token ?? "";
		if (string.IsNullOrWhiteSpace(token))
		{
			a404.Message = "未登录 404 账号（需登录且订阅有效才能取盐）";
			LogHelper.Salt("[链路] 404 源：settings 里没有 Auth404Token，视作未登录（先去首页登录 404 账号）");
		}
		else
		{
			string mode = cfg?.Auth404HwidMode ?? "real";
			(bool Ok, string Message, string? Salt) tuple2 = await Auth404Client.FetchCrcSaltAsync(hwid: Auth404Client.ComputeHwid(mode, cfg?.Auth404Username), baseUrl: Auth404Address, token: token, ct: ct).ConfigureAwait(continueOnCapturedContext: false);
			bool ok2 = tuple2.Ok;
			string msg2 = tuple2.Message;
			string salt2 = tuple2.Salt;
			a404.Ok = ok2;
			a404.Salt = salt2;
			a404.Message = msg2;
		}
		rows.Add(a404);
		SaltSourceComparison official = new SaltSourceComparison
		{
			Kind = SaltSourceKind.Official,
			Name = "网易官方DLL",
			Address = "控制端口（需游戏进程运行）"
		};
		OfficialSaltResult r = await OfficialLauncherSaltClient.TryAcquireAsync(ct, log).ConfigureAwait(continueOnCapturedContext: false);
		official.Ok = r.Salt != null;
		official.Salt = r.Salt;
		official.Message = r.Message;
		official.Version = r.Version ?? "";
		rows.Add(official);
		LogHelper.Salt($"[链路] Alane={alane.Salt ?? "失败"} 404={a404.Salt ?? "失败"} 官方={official.Salt ?? "失败"}（官方版本={official.Version}）");
		LogHelper.Salt("======== 三源一致性对比结束 ========");
		return rows;
	}

	public static string BuildComparisonVerdict(List<SaltSourceComparison> rows)
	{
		List<SaltSourceComparison> available = rows.Where((SaltSourceComparison r) => r.Ok && r.Salt != null).ToList();
		if (available.Count == 0)
		{
			return "三个源当前均不可用，无法比较一致性。";
		}
		if (available.Count == 1)
		{
			return "当前只有 1 个源可用（" + available[0].Name + "），无法比较一致性。\n另外两个源的前置条件：404 授权服需登录 404 账号且订阅有效；网易官方 DLL 需游戏进程正在运行（会读取其控制端口）。";
		}
		if (available.All((SaltSourceComparison r) => r.Salt == available[0].Salt))
		{
			return "✅ " + available.Count + " 个可用源给出的盐值完全一致：" + Mask(available[0].Salt);
		}
		return "⚠ " + available.Count + " 个可用源给出的盐值不一致：" + string.Join("、", available.Select((SaltSourceComparison r) => r.Name + "=" + Mask(r.Salt))) + "\n说明各源同步时机不同 —— 应以能成功进游戏的那个为准（盐值与启动器版本号成对校验）。";
	}

	private static void RememberAddress(SaltSourceState s, string address)
	{
		if (!string.IsNullOrEmpty(address) && !s.AddressHistory.Contains(address))
		{
			s.AddressHistory.Add(address);
		}
	}

	public static void ReportVerifyFailure(string detail)
	{
		lock (Gate)
		{
			SaltSourceKind failed = LastSuccessKind;
			SaltSourceState s = Get(failed);
			s.SessionFailed = true;
			s.LastOk = false;
			s.LastMessage = "status=0x11 盐/版本校验失败";
			SaltSourceKind next = NextAvailable(failed);
			StatusText = "检测到 " + detail + " → " + s.Name + " 已失效，转向 " + ((next == failed) ? "无可用源（保持上次盐值）" : Get(next).Name);
			LogHelper.Log("[盐值源] " + StatusText);
			StateChanged?.Invoke();
		}
	}

	private static SaltSourceKind NextAvailable(SaltSourceKind from)
	{
		SaltSourceKind[] order = new SaltSourceKind[3]
		{
			SaltSourceKind.Alane,
			SaltSourceKind.Auth404,
			SaltSourceKind.Official
		};
		int idx = Array.IndexOf(order, from);
		for (int i = 1; i <= order.Length; i++)
		{
			SaltSourceKind k = order[(idx + i) % order.Length];
			if (Get(k).Available)
			{
				return k;
			}
		}
		return from;
	}

	public static void MarkSuccess(SaltSourceKind kind, string salt, string message)
	{
		lock (Gate)
		{
			SaltSourceState s = Get(kind);
			s.SessionFailed = false;
			s.LastOk = true;
			s.LastMessage = message;
			s.LastAttemptUtc = DateTime.UtcNow;
			s.LastSalt = salt;
			if (!string.IsNullOrEmpty(s.Address))
			{
				RememberAddress(s, s.Address);
			}
			LastSuccessKind = kind;
			StatusText = "当前盐值来源：" + s.Name + "（" + Mask(salt) + "）";
			StateChanged?.Invoke();
		}
	}

	public static void MarkFailure(SaltSourceKind kind, string message)
	{
		lock (Gate)
		{
			SaltSourceState s = Get(kind);
			s.LastOk = false;
			s.LastMessage = message;
			s.LastAttemptUtc = DateTime.UtcNow;
			StateChanged?.Invoke();
		}
	}

	public static void ResetSessionFlags()
	{
		lock (Gate)
		{
			foreach (SaltSourceState s in _sources)
			{
				s.SessionFailed = false;
			}
			StatusText = "已重置盐值源失效标记";
			StateChanged?.Invoke();
		}
	}

	public static void SetStatus(string text)
	{
		lock (Gate)
		{
			StatusText = text;
			StateChanged?.Invoke();
		}
	}

	public static string Mask(string salt)
	{
		if (string.IsNullOrEmpty(salt) || salt.Length < 8)
		{
			return "(空)";
		}
		return salt.Substring(0, 4) + "***" + salt.Substring(salt.Length - 4);
	}

	public static string BuildStatusLines()
	{
		List<string> lines = new List<string>();
		foreach (SaltSourceState s in _sources)
		{
			lines.Add("· " + s.StatusLine);
		}
		lines.Add("· 当前：" + StatusText);
		if (HasManualOverride)
		{
			lines.Add("· 手输盐值已启用（自动刷新不会覆盖手输值）");
		}
		return string.Join("\n", lines);
	}
}
