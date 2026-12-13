using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace MhyunBox.Services;

public static class Auth404Client
{
	public sealed class Auth404Account
	{
		public string Username { get; set; } = "";

		public string Password { get; set; } = "";

		public string Token { get; set; } = "";

		public string HwidMode { get; set; } = "";

		public string SavedAt { get; set; } = "";
	}

	public const string DefaultBaseUrl = "https://404.xthdx.wiki";

	public const string DefaultBackupUrl = "http://39.105.154.212:6669";

	public const string AppVersion = "1.3.9";

	public const string DefaultHwidMode = "real";

	private static readonly TimeSpan HttpTimeout = TimeSpan.FromSeconds(15.0);

	private const string AccountStoreName = "auth404_account";

	private const string SessionStoreName = "auth404_session";

	public static string SessionFilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MhyUnBox", "auth404_session.json");

	public static string ReadMachineGuid()
	{
		try
		{
			using RegistryKey key = Registry.LocalMachine.OpenSubKey("SOFTWARE\\Microsoft\\Cryptography");
			return (key?.GetValue("MachineGuid")?.ToString() ?? "").Trim();
		}
		catch
		{
			return "";
		}
	}

	public static string ReadBiosUuid()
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
			psi.ArgumentList.Add("(Get-CimInstance Win32_ComputerSystemProduct).UUID");
			using Process proc = Process.Start(psi);
			if (proc == null)
			{
				return "";
			}
			string outp = proc.StandardOutput.ReadToEnd().Trim();
			proc.WaitForExit(8000);
			return outp;
		}
		catch
		{
			return "";
		}
	}

	public static string ComputeHwid(string mode, string? account = null, string? fixedHwid = null)
	{
		switch ((mode ?? "").Trim().ToLowerInvariant())
		{
		case "fixed":
			return (fixedHwid ?? "").Trim().ToUpperInvariant();
		case "random":
			return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("404-launcher-machine-guid-v2|" + Guid.NewGuid().ToString("N")))).ToUpperInvariant();
		case "spoof":
		{
			string seed = "mhyunbox-spoof|" + (account ?? "default");
			return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(seed))).ToUpperInvariant();
		}
		default:
		{
			string guid = ReadMachineGuid();
			if (!string.IsNullOrEmpty(guid))
			{
				return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("404-launcher-machine-guid-v2|" + guid))).ToUpperInvariant();
			}
			string uuid = ReadBiosUuid();
			if (!string.IsNullOrEmpty(uuid))
			{
				return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("404-launcher-bios-uuid-v2|" + uuid))).ToUpperInvariant();
			}
			return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("404-launcher-machine-guid-v2|fallback"))).ToUpperInvariant();
		}
		}
	}

	public static async Task<(bool Ok, string Message, string Token, string Hwid)> LoginAsync(string baseUrl, string username, string password, string hwidMode, string fixedHwid, CancellationToken ct)
	{
		string hwid = ComputeHwid(hwidMode, username, fixedHwid);
		List<string> errors = new List<string>();
		List<string> urls = BuildAuthUrls(baseUrl, errors);
		if (urls.Count == 0)
		{
			return (Ok: false, Message: "登录失败: " + string.Join(" ｜ ", errors), Token: "", Hwid: hwid);
		}
		List<(string Body, string Tag)> candidates = new List<(string, string)>
		{
			(JsonSerializer.Serialize(new Dictionary<string, string>
			{
				["username"] = username,
				["password"] = password
			}), "user/pass"),
			(JsonSerializer.Serialize(new Dictionary<string, string>
			{
				["username"] = username,
				["password"] = password,
				["hwid"] = hwid
			}), "user/pass/hwid"),
			(JsonSerializer.Serialize(new Dictionary<string, string>
			{
				["account"] = username,
				["password"] = password
			}), "account/pass")
		};
		LogHelper.Salt($"[404] 登录开始：主地址={EndpointForLog((urls.Count > 0) ? urls[0] : baseUrl)} 账号={Mask(username)} 密码已隐藏 HWID模式={hwidMode} HWID={Mask(hwid)}");
		foreach (string url in urls)
		{
			using HttpClient http = CreateAuthHttpClient(hwid);
			foreach (var (body, tag) in candidates)
			{
				try
				{
					LogHelper.Salt($"[404] 尝试 POST {url}/api/login 格式={tag} 凭据已隐藏");
					using HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, url + "/api/login");
					req.Content = new StringContent(body, Encoding.UTF8, "application/json");
					using HttpResponseMessage resp = await http.SendAsync(req, ct).ConfigureAwait(continueOnCapturedContext: false);
					string text = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
					string safeText = Redact(text, password);
					LogHelper.Salt($"[404] 登录响应 HTTP {(int)resp.StatusCode}（{tag}）body长度={text.Length}");
					if (resp.IsSuccessStatusCode)
					{
						string token = ExtractToken(text);
						if (!string.IsNullOrEmpty(token))
						{
							LogHelper.Salt("[404] 登录成功，token 长度=" + token.Length);
							return (Ok: true, Message: "登录成功（" + tag + "）", Token: token, Hwid: hwid);
						}
						errors.Add(url + " (" + tag + ") HTTP " + (int)resp.StatusCode + " 响应无 token 字段: " + Truncate(safeText));
					}
					else
					{
						errors.Add(url + " (" + tag + ") " + DescribeError((int)resp.StatusCode, safeText));
					}
				}
				catch (Exception ex)
				{
					errors.Add(url + " (" + tag + ") " + ex.GetType().Name + ": " + ex.Message);
				}
			}
		}
		LogHelper.Salt("[404] 登录失败汇总: " + string.Join(" ｜ ", errors));
		return (Ok: false, Message: "登录失败: " + string.Join(" ｜ ", errors), Token: "", Hwid: hwid);
	}

	private static List<string> BuildAuthUrls(string? primary, List<string> errors)
	{
		List<string> urls = new List<string>();
		if (TryNormalizeBaseUrl(primary, out string normalized, out string error))
		{
			urls.Add(normalized);
		}
		else if (!string.IsNullOrEmpty(error))
		{
			errors.Add(error);
			LogHelper.Salt("[404] 地址被拒绝: " + error);
		}
		if (TryNormalizeBaseUrl("http://39.105.154.212:6669", out string backup, out string _) && !urls.Exists((string u) => string.Equals(u, backup, StringComparison.OrdinalIgnoreCase)))
		{
			urls.Add(backup);
		}
		return urls;
	}

	private static bool TryNormalizeBaseUrl(string? raw, out string normalized, out string? error)
	{
		normalized = "";
		error = null;
		string value = (string.IsNullOrWhiteSpace(raw) ? "https://404.xthdx.wiki" : raw.Trim());
		if (!Uri.TryCreate(value, UriKind.Absolute, out Uri uri) || string.IsNullOrEmpty(uri.Host))
		{
			error = "地址格式无效（需为 http:// 或 https:// 绝对地址）";
			return false;
		}
		if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
		{
			error = "地址协议不受支持（仅允许 http/https）";
			return false;
		}
		if (!string.IsNullOrEmpty(uri.UserInfo))
		{
			error = "地址中不允许包含用户名/密码";
			return false;
		}
		if (uri.Scheme == Uri.UriSchemeHttp && !uri.IsLoopback && !string.Equals(uri.Host, "39.105.154.212", StringComparison.OrdinalIgnoreCase))
		{
			error = "安全策略拒绝：账号凭据只能发送到 HTTPS 地址（内置备用服务器除外）";
			return false;
		}
		UriBuilder builder = new UriBuilder(uri)
		{
			Query = string.Empty,
			Fragment = string.Empty
		};
		normalized = builder.Uri.GetLeftPart(UriPartial.Path).TrimEnd('/');
		if (string.IsNullOrWhiteSpace(normalized))
		{
			error = "地址格式无效";
			return false;
		}
		return true;
	}

	private static HttpClient CreateAuthHttpClient(string hwid, string? token = null)
	{
		HttpClient http = new HttpClient(new HttpClientHandler
		{
			AllowAutoRedirect = false
		})
		{
			Timeout = HttpTimeout
		};
		http.DefaultRequestHeaders.UserAgent.ParseAdd("404Launcher/1.3.9");
		http.DefaultRequestHeaders.TryAddWithoutValidation("X-Client-Version", "1.3.9");
		http.DefaultRequestHeaders.TryAddWithoutValidation("X-Client-Channel", "desktop");
		http.DefaultRequestHeaders.TryAddWithoutValidation("X-Client-HWID", hwid);
		http.DefaultRequestHeaders.TryAddWithoutValidation("X-Client-HWID-Algorithm", "machine-guid-v2");
		if (!string.IsNullOrEmpty(token))
		{
			http.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", "Bearer " + token);
		}
		return http;
	}

	private static string EndpointForLog(string? url)
	{
		if (Uri.TryCreate(url, UriKind.Absolute, out Uri uri) && !string.IsNullOrEmpty(uri.Host))
		{
			return uri.Scheme + "://" + uri.Host + (uri.IsDefaultPort ? "" : (":" + uri.Port));
		}
		return "(无效地址)";
	}

	private static string Mask(string? value)
	{
		if (string.IsNullOrEmpty(value))
		{
			return "(空)";
		}
		if (value.Length <= 4)
		{
			return new string('*', value.Length);
		}
		return value.Substring(0, 2) + new string('*', Math.Min(8, value.Length - 4)) + value.Substring(value.Length - 2);
	}

	private static string Redact(string? text, params string?[] secrets)
	{
		if (string.IsNullOrEmpty(text))
		{
			return text ?? "";
		}
		string result = text;
		foreach (string secret in secrets)
		{
			if (!string.IsNullOrEmpty(secret))
			{
				result = result.Replace(secret, "***", StringComparison.Ordinal);
			}
		}
		return result;
	}

	private static string? ExtractToken(string json)
	{
		try
		{
			using JsonDocument doc = JsonDocument.Parse(json);
			JsonElement root = doc.RootElement;
			string[] array = new string[9] { "token", "access_token", "auth_token", "session", "session_token", "Token", "data", "result", "auth" };
			foreach (string key in array)
			{
				if (!root.TryGetProperty(key, out var v))
				{
					continue;
				}
				if (v.ValueKind == JsonValueKind.String)
				{
					string s = v.GetString() ?? "";
					if (s.Length >= 8)
					{
						return s;
					}
				}
				else
				{
					if (v.ValueKind != JsonValueKind.Object)
					{
						continue;
					}
					string[] array2 = new string[2] { "token", "access_token" };
					foreach (string k2 in array2)
					{
						if (v.TryGetProperty(k2, out var v2) && v2.ValueKind == JsonValueKind.String && (v2.GetString() ?? "").Length >= 8)
						{
							return v2.GetString();
						}
					}
				}
			}
		}
		catch
		{
		}
		return null;
	}

	public static async Task<(bool Ok, string Message, string? Salt)> FetchCrcSaltAsync(string baseUrl, string token, string hwid, CancellationToken ct)
	{
		if (string.IsNullOrWhiteSpace(token))
		{
			return (Ok: false, Message: "未登录（无 token），请先登录 404 账号", Salt: null);
		}
		if (string.IsNullOrWhiteSpace(hwid))
		{
			hwid = ComputeHwid("real");
		}
		List<string> errors = new List<string>();
		List<string> urls = BuildAuthUrls(baseUrl, errors);
		if (urls.Count == 0)
		{
			return (Ok: false, Message: "404 盐值获取失败: " + string.Join(" ｜ ", errors), Salt: null);
		}
		LogHelper.Salt($"[404] 取盐开始：主地址={EndpointForLog((urls.Count > 0) ? urls[0] : baseUrl)} token长度={token.Length} HWID={Mask(hwid)}");
		foreach (string url in urls)
		{
			try
			{
				LogHelper.Salt("[404] 尝试 GET " + url + "/api/crc-salt");
				using HttpClient http = CreateAuthHttpClient(hwid, token);
				using HttpResponseMessage resp = await http.GetAsync(url + "/api/crc-salt", ct).ConfigureAwait(continueOnCapturedContext: false);
				string text = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
				string safeText = Redact(text, token);
				LogHelper.Salt($"[404] 取盐响应 HTTP {(int)resp.StatusCode} body长度={text.Length}");
				if (!resp.IsSuccessStatusCode)
				{
					errors.Add(url + " " + DescribeError((int)resp.StatusCode, safeText));
					continue;
				}
				var (ok, msg, salt) = DecodeCrcSaltResponse(text, token);
				LogHelper.Salt($"[404] 剥层结果 ok={ok} msg={msg} salt={((salt == null) ? "(null)" : Mask(salt))}");
				if (ok)
				{
					return (Ok: true, Message: msg, Salt: salt);
				}
				errors.Add(url + " " + msg);
			}
			catch (Exception ex)
			{
				errors.Add(url + " " + ex.GetType().Name + ": " + ex.Message);
			}
		}
		return (Ok: false, Message: "404 盐值获取失败: " + string.Join(" ｜ ", errors), Salt: null);
	}

	public static (bool Ok, string Message, string? Salt) DecodeCrcSaltResponse(string json, string token)
	{
		try
		{
			using JsonDocument doc = JsonDocument.Parse(json);
			JsonElement root = doc.RootElement;
			if (!root.TryGetProperty("payload", out var payloadEl))
			{
				return (Ok: false, Message: "响应无 payload 字段", Salt: null);
			}
			string payload = payloadEl.GetString() ?? "";
			int layers = 3;
			if (root.TryGetProperty("layers", out var layersEl) && layersEl.ValueKind == JsonValueKind.Number)
			{
				layers = layersEl.GetInt32();
			}
			if (layers < 1)
			{
				layers = 1;
			}
			if (layers > 8)
			{
				layers = 8;
			}
			LogHelper.Salt($"[404] 开始剥层：声明层数={layers} payload长度={payload.Length}");
			for (int n = layers; n >= 1; n--)
			{
				byte[] key = Fernet.DeriveKey("404-crc-salt-layer-" + n + ":" + token);
				if (!Fernet.TryDecrypt(key, payload, out byte[] plain) || plain == null)
				{
					LogHelper.Salt($"[404] 第 {n} 层解密失败（token 长度={token.Length}）");
					return (Ok: false, Message: "第 " + n + " 层 Fernet 解密失败（token 不匹配或层数不符）", Salt: null);
				}
				LogHelper.Salt($"[404] 第 {n} 层解密成功，产出 {plain.Length}B" + ((n == 1) ? "" : "，继续剥内层"));
				if (n == 1)
				{
					string salt = Encoding.UTF8.GetString(plain).Trim().ToUpperInvariant();
					if (salt.Length != 32 || !salt.All((char c) => Uri.IsHexDigit(c)))
					{
						return (Ok: false, Message: "末层明文不是 32 位十六进制盐值: " + Truncate(salt), Salt: null);
					}
					return (Ok: true, Message: "三层剥层成功", Salt: salt);
				}
				payload = Encoding.UTF8.GetString(plain).Trim();
			}
			return (Ok: false, Message: "剥层循环异常", Salt: null);
		}
		catch (Exception ex)
		{
			return (Ok: false, Message: "响应解析失败: " + ex.GetType().Name, Salt: null);
		}
	}

	public static void SaveAccount(string username, string password, string token, string hwidMode = "")
	{
		try
		{
			SecureStore.Save("auth404_account", JsonSerializer.Serialize(new Auth404Account
			{
				Username = username,
				Password = password,
				Token = token,
				HwidMode = hwidMode,
				SavedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
			}));
		}
		catch
		{
		}
	}

	public static Auth404Account? LoadAccount()
	{
		try
		{
			string text = SecureStore.Load("auth404_account");
			if (string.IsNullOrWhiteSpace(text))
			{
				return null;
			}
			return JsonSerializer.Deserialize<Auth404Account>(text);
		}
		catch
		{
			return null;
		}
	}

	public static void SaveSession(string token, string username)
	{
		try
		{
			SecureStore.Save("auth404_session", JsonSerializer.Serialize(new Dictionary<string, string>
			{
				["token"] = token,
				["username"] = username
			}));
			try
			{
				if (File.Exists(SessionFilePath))
				{
					File.Delete(SessionFilePath);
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

	public static (string Token, string Username) LoadSession()
	{
		try
		{
			string text = SecureStore.Load("auth404_session");
			if (!string.IsNullOrWhiteSpace(text))
			{
				using (JsonDocument doc = JsonDocument.Parse(text))
				{
					JsonElement u;
					return (Token: doc.RootElement.GetProperty("token").GetString() ?? "", Username: doc.RootElement.TryGetProperty("username", out u) ? (u.GetString() ?? "") : "");
				}
			}
		}
		catch
		{
		}
		try
		{
			if (File.Exists(SessionFilePath))
			{
				using (JsonDocument doc2 = JsonDocument.Parse(File.ReadAllText(SessionFilePath)))
				{
					(string, string) result = (doc2.RootElement.GetProperty("token").GetString() ?? "", doc2.RootElement.TryGetProperty("username", out var u2) ? (u2.GetString() ?? "") : "");
					if (!string.IsNullOrWhiteSpace(result.Item1))
					{
						SaveSession(result.Item1, result.Item2);
					}
					return result;
				}
			}
		}
		catch
		{
		}
		return (Token: "", Username: "");
	}

	public static string DescribeError(int statusCode, string body)
	{
		string raw = Truncate(body);
		try
		{
			using JsonDocument doc = JsonDocument.Parse(body);
			JsonElement root = doc.RootElement;
			string err = "";
			string latest = "";
			if (root.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String)
			{
				err = e.GetString() ?? "";
			}
			if (root.TryGetProperty("latest_version", out var l) && l.ValueKind == JsonValueKind.String)
			{
				latest = l.GetString() ?? "";
			}
			if (statusCode == 426 && latest.Length > 0)
			{
				return "服务端版本门禁：要求客户端版本 ≥ " + latest + "（本程序当前伪装为 1.3.9）";
			}
			if (err.Length > 0)
			{
				return "服务端返回：" + err;
			}
		}
		catch
		{
		}
		return "HTTP " + statusCode + ": " + raw;
	}

	private static string Truncate(string s)
	{
		if (string.IsNullOrEmpty(s))
		{
			return "(空)";
		}
		return (s.Length > 200) ? (s.Substring(0, 200) + "…") : s;
	}
}
