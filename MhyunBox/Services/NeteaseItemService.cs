using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace MhyunBox.Services;

public static class NeteaseItemService
{
	private const string ApiBase = "https://x19apigatewayobt.nie.netease.com";

	private const string DownloadPath = "/user-item-download-v2";

	private const string QueryPath = "/item/query/available";

	private static string UserAgent => "WPFLauncher/" + (NeteaseYggdrasil.LauncherVersion ?? "0.0.0.0");

	public static async Task<string?> FetchLatestItemUrlAsync(long gameId, string userId, string userToken, Action<string>? log, CancellationToken ct)
	{
		if (gameId <= 0)
		{
			log?.Invoke("[item] gameId 无效");
			return null;
		}
		if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(userToken))
		{
			log?.Invoke("[item] 缺少网易游戏会话（EntityId/Token），请先到账号绑定页绑定并验证账号");
			return null;
		}
		try
		{
			string body = "{\"offset\":0,\"length\":0,\"item_id\":\"" + gameId + "\"}";
			var (status, text) = await PostAsync("/user-item-download-v2", body, userId, userToken, ct);
			log?.Invoke($"[item] POST {"/user-item-download-v2"} item_id={gameId} => HTTP {status} {Truncate(text)}");
			string url = ExtractItemUrl(text, out string failReason);
			if (url != null)
			{
				log?.Invoke("[item] 已获取下载地址: " + url);
				return url;
			}
			log?.Invoke("[item] 直接按 gameId 获取失败：" + (failReason ?? "响应中未找到下载地址"));
			string iid = await QueryItemIdForGameAsync(gameId, userId, userToken, log, ct);
			if (!string.IsNullOrWhiteSpace(iid) && iid != gameId.ToString())
			{
				string body2 = "{\"offset\":0,\"length\":0,\"item_id\":\"" + iid + "\"}";
				var (status2, text2) = await PostAsync("/user-item-download-v2", body2, userId, userToken, ct);
				log?.Invoke($"[item] POST {"/user-item-download-v2"} item_id={iid} => HTTP {status2} {Truncate(text2)}");
				string url2 = ExtractItemUrl(text2, out string failReason2);
				if (url2 != null)
				{
					log?.Invoke("[item] 已获取下载地址(iid): " + url2);
					return url2;
				}
				log?.Invoke("[item] 按 iid 获取失败：" + (failReason2 ?? "响应中未找到下载地址"));
			}
			else
			{
				log?.Invoke("[item] 可用 item 列表中未找到该服务器的 iid（可能账号未包含该服或接口有变）");
			}
			if (!string.IsNullOrWhiteSpace(failReason))
			{
				log?.Invoke("[item] 失败原因：" + failReason);
			}
			return null;
		}
		catch (Exception ex)
		{
			log?.Invoke("[item] 异常: " + ex.Message);
			return null;
		}
	}

	public static async Task<List<(string EntityId, string Iid, string Name)>> ListAvailableItemsAsync(string userId, string userToken, Action<string>? log, CancellationToken ct)
	{
		List<(string, string, string)> list = new List<(string, string, string)>();
		if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(userToken))
		{
			return list;
		}
		try
		{
			for (int offset = 0; offset < 500; offset += 50)
			{
				string body = "{\"item_type\":1,\"sort_type\":8,\"offset\":" + offset + ",\"length\":50,\"with_title_image\":1,\"with_mc_versions\":1}";
				var (status, text) = await PostAsync("/item/query/available", body, userId, userToken, ct);
				log?.Invoke($"[item] POST {"/item/query/available"} offset={offset} => HTTP {status} {Truncate(text)}");
				int added = 0;
				using (JsonDocument doc = JsonDocument.Parse(text))
				{
					JsonElement root = doc.RootElement;
					int code = TryGetInt(root, "code");
					if (code != 0)
					{
						log?.Invoke("[item] 列表查询返回 code=" + code + " " + TryGetString(root, "message"));
					}
					else
					{
						if (!root.TryGetProperty("entity", out var entity))
						{
							break;
						}
						foreach (JsonElement item in EnumerateEntities(entity))
						{
							string eid = TryGetString(item, "entity_id") ?? TryGetString(item, "game_id") ?? "";
							string iid = TryGetString(item, "iid") ?? TryGetString(item, "item_id") ?? "";
							string name = TryGetString(item, "name") ?? "";
							if (!string.IsNullOrWhiteSpace(eid) || !string.IsNullOrWhiteSpace(name))
							{
								list.Add((eid, iid, name));
								added++;
							}
						}
						entity = default;
						goto IL_0433;
					}
				}
				break;
				IL_0433:
				if (added < 50)
				{
					break;
				}
			}
		}
		catch (Exception ex)
		{
			log?.Invoke("[item] 列表查询异常: " + ex.Message);
		}
		return list;
	}

	private static async Task<string?> QueryItemIdForGameAsync(long gameId, string userId, string userToken, Action<string>? log, CancellationToken ct)
	{
		List<(string EntityId, string Iid, string Name)> list = await ListAvailableItemsAsync(userId, userToken, null, ct);
		foreach (var (entityId, iid, name) in list)
		{
			if (entityId == gameId.ToString())
			{
				log?.Invoke($"[item] 列表命中: {name} entity_id={entityId} iid={iid}");
				return iid;
			}
		}
		if (list.Count > 0)
		{
			log?.Invoke("[item] 可用 item 共 " + list.Count + " 个，未包含 gameId=" + gameId);
		}
		return null;
	}

	private static async Task<(int Status, string Body)> PostAsync(string path, string body, string userId, string userToken, CancellationToken ct)
	{
		using HttpClient http = new HttpClient();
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

	private static string? ExtractItemUrl(string json, out string? failReason)
	{
		failReason = null;
		if (string.IsNullOrWhiteSpace(json))
		{
			failReason = "空响应";
			return null;
		}
		try
		{
			using JsonDocument doc = JsonDocument.Parse(json);
			JsonElement root = doc.RootElement;
			int code = TryGetInt(root, "code");
			if (code != 0)
			{
				failReason = "code=" + code + " " + (TryGetString(root, "message") ?? TryGetString(root, "details") ?? "");
				if (string.IsNullOrWhiteSpace(failReason) || failReason == "code=" + code)
				{
					failReason = "接口返回 code=" + code;
				}
			}
			string byName = FindString(root, (string s) => s.Contains("item_") && s.EndsWith(".7z", StringComparison.OrdinalIgnoreCase));
			if (byName != null)
			{
				return NormalizeUrl(byName);
			}
			string[] array = new string[3] { "res_url", "url", "download_url" };
			foreach (string key in array)
			{
				string v = FindByKey(root, key);
				if (!string.IsNullOrWhiteSpace(v) && v.StartsWith("http", StringComparison.OrdinalIgnoreCase))
				{
					return NormalizeUrl(v);
				}
			}
			string anyHttp = FindString(root, (string s) => s.StartsWith("http", StringComparison.OrdinalIgnoreCase));
			if (anyHttp != null)
			{
				return NormalizeUrl(anyHttp);
			}
			if (failReason == null)
			{
				failReason = "响应中未找到下载地址字段";
			}
			return null;
		}
		catch (Exception ex)
		{
			failReason = "响应解析失败: " + ex.Message;
			return null;
		}
	}

	private static string NormalizeUrl(string url)
	{
		if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
		{
			return url;
		}
		if (url.StartsWith("/"))
		{
			return "https://x19.gph.netease.com" + url;
		}
		return "https://x19.gph.netease.com/" + url;
	}

	private static IEnumerable<JsonElement> EnumerateEntities(JsonElement entity)
	{
		if (entity.ValueKind == JsonValueKind.Array)
		{
			foreach (JsonElement item in entity.EnumerateArray())
			{
				if (item.ValueKind == JsonValueKind.Object)
				{
					yield return item;
				}
			}
		}
		else
		{
			if (entity.ValueKind != JsonValueKind.Object)
			{
				yield break;
			}
			string[] array = new string[3] { "entities", "list", "items" };
			foreach (string key in array)
			{
				if (entity.TryGetProperty(key, out var sub) && sub.ValueKind == JsonValueKind.Array)
				{
					foreach (JsonElement item2 in sub.EnumerateArray())
					{
						if (item2.ValueKind == JsonValueKind.Object)
						{
							yield return item2;
						}
					}
				}
				sub = default;
			}
		}
	}

	private static string? FindByKey(JsonElement root, string key)
	{
		string found = null;
		Visit(root, (JsonElement el) =>
		{
			if (found == null && el.ValueKind == JsonValueKind.Object && el.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String)
			{
				string text = value.GetString() ?? "";
				if (!string.IsNullOrWhiteSpace(text))
				{
					found = text;
				}
			}
		});
		return found;
	}

	private static string? FindString(JsonElement root, Func<string, bool> predicate)
	{
		string found = null;
		Visit(root, (JsonElement el) =>
		{
			if (found == null && el.ValueKind == JsonValueKind.String)
			{
				string text = el.GetString() ?? "";
				if (!string.IsNullOrWhiteSpace(text) && predicate(text))
				{
					found = text;
				}
			}
		});
		return found;
	}

	private static void Visit(JsonElement el, Action<JsonElement> action)
	{
		action(el);
		switch (el.ValueKind)
		{
		case JsonValueKind.Object:
		{
			foreach (JsonProperty item3 in el.EnumerateObject())
			{
				Visit(item3.Value, action);
			}
			break;
		}
		case JsonValueKind.Array:
		{
			foreach (JsonElement item2 in el.EnumerateArray())
			{
				Visit(item2, action);
			}
			break;
		}
		}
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

	private static string Truncate(string s)
	{
		if (string.IsNullOrEmpty(s))
		{
			return "";
		}
		return (s.Length > 300) ? (s.Substring(0, 300) + "…") : s;
	}
	// ===== 2026-12-13 从 12/8 快照移植：ItemFetchResult/VerboseAsync =====
	public sealed class ItemFetchResult
	{
		public string? Url;

		public string? FailReason;

		public bool AuthFailed;
	}

	public static async Task<ItemFetchResult> FetchLatestItemUrlVerboseAsync(long gameId, string userId, string userToken, Action<string>? log, CancellationToken ct)
	{
		ItemFetchResult result = new ItemFetchResult();
		if (gameId <= 0)
		{
			result.FailReason = "gameId 无效";
			log?.Invoke("[item] gameId 无效");
			return result;
		}
		if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(userToken))
		{
			result.FailReason = "缺少网易游戏会话（EntityId/Token）";
			log?.Invoke("[item] 缺少网易游戏会话（EntityId/Token），请先到账号绑定页绑定并验证账号");
			return result;
		}
		try
		{
			// 首选：item_id 直接用 gameId（网易物品体系里服务器实体的 entity_id 即 gameId）
			string body = "{\"offset\":0,\"length\":0,\"item_id\":\"" + gameId.ToString() + "\"}";
			var (status, text) = await PostAsync(DownloadPath, body, userId, userToken, ct);
			log?.Invoke($"[item] POST {DownloadPath} item_id={gameId} => HTTP {status} {Truncate(text)}");
			result.AuthFailed |= IsAuthFailureCode(text);
			string? url = ExtractItemUrl(text, out string? failReason);
			if (url != null)
			{
				result.Url = url;
				log?.Invoke("[item] 已获取下载地址: " + url);
				return result;
			}
			result.FailReason = failReason;
			log?.Invoke("[item] 直接按 gameId 获取失败：" + (failReason ?? "响应中未找到下载地址"));
			// 回退：查可用 item 列表，按 entity_id 找该服实体，取其 iid 再试
			string? iid = await QueryItemIdForGameAsync(gameId, userId, userToken, log, ct);
			if (!string.IsNullOrWhiteSpace(iid) && iid != gameId.ToString())
			{
				string body2 = "{\"offset\":0,\"length\":0,\"item_id\":\"" + iid + "\"}";
				var (status2, text2) = await PostAsync(DownloadPath, body2, userId, userToken, ct);
				log?.Invoke($"[item] POST {DownloadPath} item_id={iid} => HTTP {status2} {Truncate(text2)}");
				result.AuthFailed |= IsAuthFailureCode(text2);
				string? url2 = ExtractItemUrl(text2, out string? failReason2);
				if (url2 != null)
				{
					result.Url = url2;
					log?.Invoke("[item] 已获取下载地址(iid): " + url2);
					return result;
				}
				result.FailReason = failReason2;
				log?.Invoke("[item] 按 iid 获取失败：" + (failReason2 ?? "响应中未找到下载地址"));
			}
			else
			{
				log?.Invoke("[item] 可用 item 列表中未找到该服务器的 iid（可能账号未包含该服或接口有变）");
			}
			if (!string.IsNullOrWhiteSpace(result.FailReason))
			{
				log?.Invoke("[item] 失败原因：" + result.FailReason);
			}
			return result;
		}
		catch (Exception ex)
		{
			result.FailReason = "异常: " + ex.Message;
			log?.Invoke("[item] 异常: " + ex.Message);
			return result;
		}
	}

	// ===== 2026-12-13 从 12/8 快照移植：认证失败码判定 =====
	private static bool IsAuthFailureCode(string json)
	{
		if (string.IsNullOrWhiteSpace(json))
		{
			return false;
		}
		try
		{
			using JsonDocument doc = JsonDocument.Parse(json);
			int code = TryGetInt(doc.RootElement, "code");
			return code == 10 || code == 22;
		}
		catch
		{
			return false;
		}
	}

}
