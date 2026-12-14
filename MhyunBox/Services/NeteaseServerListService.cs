using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace MhyunBox.Services;

public static class NeteaseServerListService
{
	public sealed class NetGameSummary
	{
		[JsonPropertyName("entity_id")]
		public string EntityId { get; set; } = "";

		[JsonPropertyName("name")]
		public string Name { get; set; } = "";

		[JsonPropertyName("online_count")]
		public string OnlineCount { get; set; } = "";

		[JsonPropertyName("title_image_url")]
		public string TitleImageUrl { get; set; } = "";

		[JsonPropertyName("brief_summary")]
		public string BriefSummary { get; set; } = "";

		public string CoverUrl { get; set; } = "";
	}

	public sealed class ServerAddressInfo
	{
		public bool Ok;

		public string Ip = "";

		public int Port;

		public int GameStatus;

		public bool InWhitelist;

		public string Announcement = "";

		public string Message = "";

		public string HostPort => (Ok && Port > 0) ? (Ip + ":" + Port) : Ip;
	}

	private const string ApiBase = "https://x19apigatewayobt.nie.netease.com";

	private const string ListPath = "/item/query/available";

	private const string AddressPath = "/item-address/get";

	private const string DetailPath = "/item-details/get_v2";

	private static readonly string[] MasterTypeCandidates = new string[2] { "2", "11" };

	private static readonly JsonSerializerOptions Relaxed = new JsonSerializerOptions
	{
		Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
		DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
	};

	private static readonly HttpClient ImageHttp = new HttpClient(new HttpClientHandler
	{
		UseProxy = false
	})
	{
		Timeout = TimeSpan.FromSeconds(15.0)
	};

	private static readonly Dictionary<string, string> CoverCache = new Dictionary<string, string>(StringComparer.Ordinal);

	private static string UserAgent => "WPFLauncher/" + (NeteaseYggdrasil.LauncherVersion ?? "0.0.0.0");

	private static string CachePath => Path.Combine(AppContext.BaseDirectory, "MhyUnBox_Logs", "server_list_cache.json");

	public static async Task<byte[]?> DownloadImageAsync(string url, CancellationToken ct = default(CancellationToken))
	{
		if (string.IsNullOrWhiteSpace(url))
		{
			return null;
		}
		try
		{
			using HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Get, url);
			req.Headers.UserAgent.ParseAdd(UserAgent);
			req.Headers.TryAddWithoutValidation("Referer", "https://mc.163.com/");
			req.Headers.TryAddWithoutValidation("Accept", "image/avif,image/webp,image/png,image/jpeg,*/*");
			using HttpResponseMessage resp = await ImageHttp.SendAsync(req, ct).ConfigureAwait(continueOnCapturedContext: false);
			if (!resp.IsSuccessStatusCode)
			{
				return null;
			}
			byte[] data = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
			return (data.Length != 0) ? data : null;
		}
		catch (Exception)
		{
			return null;
		}
	}

	public static async Task<List<NetGameSummary>> ListServersAsync(string userId, string userToken, int offset, int length, string? keyword = null, CancellationToken ct = default(CancellationToken))
	{
		if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(userToken))
		{
			throw new InvalidOperationException("缺少网易游戏会话（EntityId/Token），请先到账号绑定页登录");
		}
		string[] masterTypeCandidates = MasterTypeCandidates;
		foreach (string masterType in masterTypeCandidates)
		{
			string body = JsonSerializer.Serialize(new Dictionary<string, object>
			{
				["available_mc_versions"] = Array.Empty<string>(),
				["item_type"] = 1,
				["length"] = length,
				["offset"] = offset,
				["master_type_id"] = masterType,
				["secondary_type_id"] = ""
			}, Relaxed);
			var (status, text) = await PostAsync("/item/query/available", body, userId, userToken, ct);
			var (code, msg) = ParseCode(text);
			LogHelper.Log($"[服务器列表] POST {"/item/query/available"} master_type={masterType} offset={offset} length={length} => HTTP {status} code={code} {msg}");
			switch (code)
			{
			case 22:
				throw new NeteaseRoleService.NeteaseSessionKickedException(string.IsNullOrWhiteSpace(msg) ? "您的帐号在另一处登录" : msg);
			case 0:
			{
				List<NetGameSummary> list = new List<NetGameSummary>();
				try
				{
					JsonElement arr;
					using (JsonDocument doc = JsonDocument.Parse(text))
					{
						if (doc.RootElement.TryGetProperty("entities", out arr) && arr.ValueKind == JsonValueKind.Array)
						{
							foreach (JsonElement item2 in arr.EnumerateArray())
							{
								NetGameSummary item = JsonSerializer.Deserialize<NetGameSummary>(item2.GetRawText(), Relaxed);
								if (item != null && !string.IsNullOrWhiteSpace(item.EntityId) && !string.IsNullOrWhiteSpace(item.Name))
								{
									list.Add(item);
								}
							}
						}
					}
					arr = default;
				}
				catch
				{
				}
				if (list.Count <= 0 && offset != 0)
				{
					break;
				}
				if (!string.IsNullOrWhiteSpace(keyword))
				{
					string k = keyword.Trim();
					list = list.Where((NetGameSummary s) => s.Name.Contains(k, StringComparison.OrdinalIgnoreCase) || s.EntityId.Contains(k, StringComparison.OrdinalIgnoreCase) || (!string.IsNullOrWhiteSpace(s.BriefSummary) && s.BriefSummary.Contains(k, StringComparison.OrdinalIgnoreCase))).ToList();
				}
				return list;
			}
			}
		}
		throw new InvalidOperationException("服务器列表查询失败（未返回有效数据，请确认账号会话有效后重试）");
	}

	public static async Task<ServerAddressInfo> ResolveAddressAsync(string userId, string userToken, string gameId, CancellationToken ct = default(CancellationToken))
	{
		ServerAddressInfo info = new ServerAddressInfo();
		if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(userToken))
		{
			info.Message = "缺少网易游戏会话（EntityId/Token），请先到账号绑定页登录";
			return info;
		}
		if (string.IsNullOrWhiteSpace(gameId) || !long.TryParse(gameId, out var _))
		{
			info.Message = "gameId 无效";
			return info;
		}
		try
		{
			string body = "{\"item_id\":\"" + gameId + "\"}";
			var (status, text) = await PostAsync("/item-address/get", body, userId, userToken, ct);
			var (code, msg) = ParseCode(text);
			LogHelper.Log($"[服务器列表] POST {"/item-address/get"} item_id={gameId} => HTTP {status} code={code} {msg}");
			if (code == 0)
			{
				JsonElement? entity = TryGetEntity(text);
				if (entity.HasValue)
				{
					info.Ip = TryGetString(entity.Value, "ip") ?? "";
					info.Port = TryGetInt(entity.Value, "port");
					info.GameStatus = TryGetInt(entity.Value, "game_status");
					info.InWhitelist = TryGetBool(entity.Value, "in_whitelist") == true;
					info.Announcement = TryGetString(entity.Value, "announcement") ?? "";
				}
			}
			if (string.IsNullOrWhiteSpace(info.Ip) || info.Port <= 0)
			{
				var (status2, text2) = await PostAsync("/item-details/get_v2", body, userId, userToken, ct);
				var (code2, msg2) = ParseCode(text2);
				LogHelper.Log($"[服务器列表] POST {"/item-details/get_v2"} item_id={gameId} => HTTP {status2} code={code2} {msg2}");
				if (code2 == 0)
				{
					JsonElement? detail = TryGetEntity(text2);
					if (detail.HasValue)
					{
						if (string.IsNullOrWhiteSpace(info.Ip))
						{
							info.Ip = TryGetString(detail.Value, "server_address") ?? "";
						}
						if (info.Port <= 0)
						{
							info.Port = TryGetInt(detail.Value, "server_port");
						}
						if (string.IsNullOrWhiteSpace(info.Announcement))
						{
							info.Announcement = TryGetString(detail.Value, "detail_description") ?? "";
						}
					}
				}
			}
			if (!string.IsNullOrWhiteSpace(info.Ip) && info.Port <= 0)
			{
				info.Port = 25565;
			}
			info.Ok = !string.IsNullOrWhiteSpace(info.Ip) && info.Port > 0;
			if (!info.Ok)
			{
				info.Message = "未能解析到服务器地址（接口未返回 ip/port）";
			}
			return info;
		}
		catch (Exception ex)
		{
			LogHelper.DebugError(ex, "[服务器列表] 地址解析异常");
			info.Message = "地址解析异常：" + ex.Message;
			return info;
		}
	}

	public static async Task<string> GetCoverUrlAsync(string userId, string userToken, string gameId, CancellationToken ct = default(CancellationToken))
	{
		if (string.IsNullOrWhiteSpace(gameId))
		{
			return "";
		}
		lock (CoverCache)
		{
			if (CoverCache.TryGetValue(gameId, out var hit))
			{
				return hit;
			}
		}
		try
		{
			string body = "{\"item_id\":\"" + gameId + "\"}";
			(int Status, string Body) tuple = await PostAsync("/item-details/get_v2", body, userId, userToken, ct);
			int status = tuple.Status;
			string text = tuple.Body;
			(int, string) tuple2 = ParseCode(text);
			int code = tuple2.Item1;
			string msg = tuple2.Item2;
			string url = "";
			if (code == 0)
			{
				JsonElement? entity = TryGetEntity(text);
				if (entity.HasValue && entity.Value.ValueKind == JsonValueKind.Object && entity.Value.TryGetProperty("brief_image_urls", out var arr) && arr.ValueKind == JsonValueKind.Array)
				{
					foreach (JsonElement item in arr.EnumerateArray())
					{
						string u = item.GetString();
						if (!string.IsNullOrWhiteSpace(u))
						{
							url = u;
							break;
						}
					}
				}
			}
			else
			{
				LogHelper.Log($"[服务器列表] 封面获取失败 item_id={gameId} HTTP {status} code={code} {msg}");
				if (code == 22)
				{
					throw new NeteaseRoleService.NeteaseSessionKickedException(string.IsNullOrWhiteSpace(msg) ? "您的帐号在另一处登录" : msg);
				}
			}
			lock (CoverCache)
			{
				if (!string.IsNullOrWhiteSpace(url))
				{
					CoverCache[gameId] = url;
				}
			}
			return url;
		}
		catch (NeteaseRoleService.NeteaseSessionKickedException)
		{
			throw;
		}
		catch (Exception ex2)
		{
			LogHelper.Log("[服务器列表] 封面获取异常 item_id=" + gameId + " => " + ex2.Message);
			return "";
		}
	}

	public static List<NetGameSummary> LoadCache()
	{
		try
		{
			if (File.Exists(CachePath))
			{
				return JsonSerializer.Deserialize<List<NetGameSummary>>(File.ReadAllText(CachePath)) ?? new List<NetGameSummary>();
			}
		}
		catch
		{
		}
		return new List<NetGameSummary>();
	}

	public static void SaveCache(List<NetGameSummary> items)
	{
		try
		{
			string dir = Path.GetDirectoryName(CachePath);
			if (!string.IsNullOrEmpty(dir))
			{
				Directory.CreateDirectory(dir);
			}
			File.WriteAllText(CachePath, JsonSerializer.Serialize(items, new JsonSerializerOptions
			{
				WriteIndented = true
			}));
		}
		catch
		{
		}
	}

	private static async Task<(int Status, string Body)> PostAsync(string path, string body, string userId, string userToken, CancellationToken ct)
	{
		using HttpClient http = new HttpClient(new HttpClientHandler
		{
			UseProxy = false
		});
		http.Timeout = TimeSpan.FromSeconds(20.0);
		using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, "https://x19apigatewayobt.nie.netease.com" + path);
		request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
		request.Content = new StringContent(body, Encoding.UTF8, "application/json");
		foreach (KeyValuePair<string, string> item in NeteaseCipher.ComputeHttpRequestToken(path, body, userId, userToken))
		{
			request.Headers.TryAddWithoutValidation(item.Key, item.Value);
		}
		using HttpResponseMessage response = await http.SendAsync(request, ct);
		int statusCode = (int)response.StatusCode;
		return (Status: statusCode, Body: await response.Content.ReadAsStringAsync(ct));
	}

	private static JsonElement? TryGetEntity(string json)
	{
		try
		{
			using JsonDocument doc = JsonDocument.Parse(json);
			if (doc.RootElement.TryGetProperty("entity", out var el))
			{
				return el.Clone();
			}
		}
		catch
		{
		}
		return null;
	}

	private static (int Code, string? Message) ParseCode(string text)
	{
		try
		{
			using JsonDocument doc = JsonDocument.Parse(text);
			if (doc.RootElement.TryGetProperty("code", out var value))
			{
				int code = 0;
				if (value.ValueKind == JsonValueKind.Number)
				{
					value.TryGetInt32(out code);
				}
				else if (value.ValueKind == JsonValueKind.String)
				{
					int.TryParse(value.GetString(), out code);
				}
				string msg = null;
				if (doc.RootElement.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String)
				{
					msg = m.GetString();
				}
				return (Code: code, Message: msg);
			}
		}
		catch
		{
		}
		return (Code: -1, Message: null);
	}

	private static string? TryGetString(JsonElement el, string key)
	{
		try
		{
			if (el.ValueKind == JsonValueKind.Object && el.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String)
			{
				return v.GetString();
			}
		}
		catch
		{
		}
		return null;
	}

	private static int TryGetInt(JsonElement el, string key)
	{
		try
		{
			if (el.ValueKind == JsonValueKind.Object && el.TryGetProperty(key, out var v))
			{
				if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n))
				{
					return n;
				}
				if (v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), out var n2))
				{
					return n2;
				}
			}
		}
		catch
		{
		}
		return -1;
	}

	private static bool? TryGetBool(JsonElement el, string key)
	{
		try
		{
			if (el.ValueKind == JsonValueKind.Object && el.TryGetProperty(key, out var v))
			{
				if (v.ValueKind == JsonValueKind.True)
				{
					return true;
				}
				if (v.ValueKind == JsonValueKind.False)
				{
					return false;
				}
				if (v.ValueKind == JsonValueKind.String && bool.TryParse(v.GetString(), out var b))
				{
					return b;
				}
			}
		}
		catch
		{
		}
		return null;
	}
}
