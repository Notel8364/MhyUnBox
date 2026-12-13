using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace MhyunBox.Services;

public static class GitHubService
{
	public sealed class UpdateInfo
	{
		public bool Ok;

		public bool HasUpdate;

		public string CurrentVersion = "";

		public string LatestTag = "";

		public string LatestName = "";

		public string PublishedAt = "";

		public string HtmlUrl = "";

		public string DownloadUrl = "";

		public string Notes = "";

		public string Message = "";
	}

	public sealed class MergeRequestResult
	{
		public bool Ok;

		public string Message = "";

		public string? PrUrl;

		public bool OpenedInBrowser;
	}

	public const string RepoOwner = "Notel8364";

	public const string RepoName = "MhyUnBox";

	public const string DefaultBranch = "main";

	private const string TokenStoreName = "github_pat";

	private const string ApiBase = "https://api.github.com";

	private static readonly HttpClient Http = CreateClient();

	public static string RepoUrl => "https://github.com/Notel8364/MhyUnBox";

	public static string ReleasesUrl => RepoUrl + "/releases";

	public static string IssuesUrl => RepoUrl + "/issues";

	public static bool HasToken => !string.IsNullOrWhiteSpace(LoadToken());

	private static HttpClient CreateClient()
	{
		HttpClient client = new HttpClient
		{
			Timeout = TimeSpan.FromSeconds(20.0)
		};
		client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("MhyUnBox", TrimVersion("v11.0.7")));
		client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
		client.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
		return client;
	}

	public static string? LoadToken()
	{
		try
		{
			string text = SecureStore.Load("github_pat");
			if (string.IsNullOrWhiteSpace(text))
			{
				return null;
			}
			return text.Trim();
		}
		catch
		{
			return null;
		}
	}

	public static void SaveToken(string token)
	{
		if (string.IsNullOrWhiteSpace(token))
		{
			SecureStore.Delete("github_pat");
		}
		else
		{
			SecureStore.Save("github_pat", token.Trim());
		}
	}

	public static async Task<UpdateInfo> CheckUpdateAsync(CancellationToken ct = default(CancellationToken))
	{
		UpdateInfo info = new UpdateInfo
		{
			CurrentVersion = "v11.0.7"
		};
		try
		{
			using HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/repos/Notel8364/MhyUnBox/releases/latest");
			AttachAuth(req);
			using HttpResponseMessage resp = await Http.SendAsync(req, ct).ConfigureAwait(continueOnCapturedContext: false);
			if (resp.StatusCode == HttpStatusCode.NotFound)
			{
				return await CheckByLatestCommitAsync(info, ct).ConfigureAwait(continueOnCapturedContext: false);
			}
			string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
			if (!resp.IsSuccessStatusCode)
			{
				info.Message = "GitHub 返回 " + (int)resp.StatusCode + "：" + Shorten(ExtractApiMessage(json) ?? json);
				return info;
			}
			using JsonDocument doc = JsonDocument.Parse(json);
			JsonElement root = doc.RootElement;
			info.LatestTag = GetString(root, "tag_name") ?? "";
			info.LatestName = GetString(root, "name") ?? "";
			info.HtmlUrl = GetString(root, "html_url") ?? ReleasesUrl;
			info.PublishedAt = GetString(root, "published_at") ?? "";
			info.Notes = TrimNotes(GetString(root, "body"));
			if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
			{
				foreach (JsonElement a in assets.EnumerateArray())
				{
					string url = GetString(a, "browser_download_url");
					if (!string.IsNullOrWhiteSpace(url))
					{
						info.DownloadUrl = url;
						break;
					}
				}
			}
			info.HasUpdate = IsNewer(info.LatestTag, info.CurrentVersion);
			info.Ok = true;
			if (string.IsNullOrWhiteSpace(info.Message))
			{
				info.Message = (info.HasUpdate ? "发现新版本" : "当前已是最新版本");
			}
			return info;
		}
		catch (OperationCanceledException)
		{
			info.Message = "检查超时，请稍后重试";
			return info;
		}
		catch (Exception ex2)
		{
			Exception ex3 = ex2;
			LogHelper.LogError(ex3, "[GitHub] 更新检查失败");
			info.Message = "检查失败：" + ex3.Message;
			return info;
		}
	}

	private static async Task<UpdateInfo> CheckByLatestCommitAsync(UpdateInfo info, CancellationToken ct)
	{
		try
		{
			using HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/repos/Notel8364/MhyUnBox/commits/main");
			AttachAuth(req);
			using HttpResponseMessage resp = await Http.SendAsync(req, ct).ConfigureAwait(continueOnCapturedContext: false);
			string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
			if (!resp.IsSuccessStatusCode)
			{
				info.Message = "仓库暂无 Release，且无法读取最新提交（" + (int)resp.StatusCode + "）";
				return info;
			}
			using JsonDocument doc = JsonDocument.Parse(json);
			JsonElement root = doc.RootElement;
			info.LatestTag = (((GetString(root, "sha") ?? "").Length > 7) ? (GetString(root, "sha") ?? "").Substring(0, 7) : "");
			if (root.TryGetProperty("commit", out var commit) && commit.TryGetProperty("committer", out var committer))
			{
				info.PublishedAt = GetString(committer, "date") ?? "";
			}
			info.Notes = (commit.TryGetProperty("message", out var msg) ? msg.GetString() : null) ?? "";
			info.HtmlUrl = RepoUrl;
			info.HasUpdate = false;
			info.Ok = true;
			info.Message = "仓库还没有发布 Release，无法自动判定新旧；已显示 main 分支最新提交。";
			return info;
		}
		catch (Exception ex)
		{
			Exception ex2 = ex;
			LogHelper.LogError(ex2, "[GitHub] 提交信息读取失败");
			info.Message = "读取仓库信息失败：" + ex2.Message;
			return info;
		}
	}

	public static async Task<MergeRequestResult> SubmitMergeRequestAsync(string title, string body, CancellationToken ct = default(CancellationToken))
	{
		string safeTitle = (title ?? "").Trim();
		if (string.IsNullOrWhiteSpace(safeTitle))
		{
			return new MergeRequestResult
			{
				Message = "标题不能为空"
			};
		}
		string token = LoadToken();
		if (!string.IsNullOrWhiteSpace(token))
		{
			try
			{
				return await SubmitViaApiAsync(safeTitle, body ?? "", token, ct).ConfigureAwait(continueOnCapturedContext: false);
			}
			catch (OperationCanceledException)
			{
				return new MergeRequestResult
				{
					Message = "提交超时，已改为打开网页提交",
					OpenedInBrowser = OpenCompareInBrowser(safeTitle, body ?? "", "")
				};
			}
			catch (Exception ex2)
			{
				LogHelper.LogError(ex2, "[GitHub] API 提交 PR 失败，回退网页提交");
				MergeRequestResult fallback = new MergeRequestResult
				{
					Message = "程序内提交失败（" + ex2.Message + "），已打开网页预填页，请点一下即可完成提交。"
				};
				fallback.OpenedInBrowser = OpenCompareInBrowser(safeTitle, body ?? "", "");
				return fallback;
			}
		}
		bool opened = OpenCompareInBrowser(safeTitle, body ?? "", "");
		return new MergeRequestResult
		{
			Ok = opened,
			OpenedInBrowser = opened,
			Message = (opened ? "未配置 Token，已打开网页预填页，点「Create pull request」即可提交合并请求。" : ("打开浏览器失败，请手动访问 " + RepoUrl))
		};
	}

	private static async Task<MergeRequestResult> SubmitViaApiAsync(string title, string body, string token, CancellationToken ct)
	{
		string baseSha = await GetBranchShaAsync("main", token, ct).ConfigureAwait(continueOnCapturedContext: false);
		if (string.IsNullOrEmpty(baseSha))
		{
			throw new InvalidOperationException("无法获取 main 分支的最新提交（仓库不存在或 Token 无权限）");
		}
		string slug = Slugify(title);
		string branch = "pr/" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + slug;
		if (!(await CreateBranchAsync(branch, baseSha, token, ct).ConfigureAwait(continueOnCapturedContext: false)))
		{
			throw new InvalidOperationException("创建分支失败（Token 可能缺少写权限）");
		}
		string path = "PR/" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + slug + ".md";
		if (!(await CommitFileAsync(path, BuildRequestBody(title, body), branch, token, ct).ConfigureAwait(continueOnCapturedContext: false)))
		{
			throw new InvalidOperationException("提交文件失败");
		}
		string prUrl = await CreatePullRequestAsync(title, BuildRequestBody(title, body), branch, token, ct).ConfigureAwait(continueOnCapturedContext: false);
		if (string.IsNullOrWhiteSpace(prUrl))
		{
			throw new InvalidOperationException("创建 Pull Request 失败");
		}
		return new MergeRequestResult
		{
			Ok = true,
			PrUrl = prUrl,
			Message = "合并请求已提交：" + prUrl
		};
	}

	private static async Task<string?> GetBranchShaAsync(string branch, string token, CancellationToken ct)
	{
		using HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Get, $"{"https://api.github.com"}/repos/{"Notel8364"}/{"MhyUnBox"}/git/ref/heads/{branch}");
		AttachAuth(req, token);
		using HttpResponseMessage resp = await Http.SendAsync(req, ct).ConfigureAwait(continueOnCapturedContext: false);
		if (!resp.IsSuccessStatusCode)
		{
			return null;
		}
		using JsonDocument doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(continueOnCapturedContext: false));
		if (doc.RootElement.TryGetProperty("object", out var obj) && obj.TryGetProperty("sha", out var sha))
		{
			return sha.GetString();
		}
		return null;
	}

	private static async Task<bool> CreateBranchAsync(string branch, string sha, string token, CancellationToken ct)
	{
		using HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, "https://api.github.com/repos/Notel8364/MhyUnBox/git/refs")
		{
			Content = new StringContent(JsonSerializer.Serialize(new
			{
				@ref = "refs/heads/" + branch,
				sha = sha
			}), Encoding.UTF8, "application/json")
		};
		AttachAuth(req, token);
		using HttpResponseMessage resp = await Http.SendAsync(req, ct).ConfigureAwait(continueOnCapturedContext: false);
		return resp.IsSuccessStatusCode;
	}

	private static async Task<bool> CommitFileAsync(string path, string content, string branch, string token, CancellationToken ct)
	{
		using HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Put, $"{"https://api.github.com"}/repos/{"Notel8364"}/{"MhyUnBox"}/contents/{Uri.EscapeDataString(path)}")
		{
			Content = new StringContent(JsonSerializer.Serialize(new
			{
				message = "chore: 提交合并请求（来自 MhyUnBox）",
				content = Convert.ToBase64String(Encoding.UTF8.GetBytes(content)),
				branch = branch
			}), Encoding.UTF8, "application/json")
		};
		AttachAuth(req, token);
		using HttpResponseMessage resp = await Http.SendAsync(req, ct).ConfigureAwait(continueOnCapturedContext: false);
		return resp.IsSuccessStatusCode;
	}

	private static async Task<string?> CreatePullRequestAsync(string title, string body, string head, string token, CancellationToken ct)
	{
		using HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, "https://api.github.com/repos/Notel8364/MhyUnBox/pulls")
		{
			Content = new StringContent(JsonSerializer.Serialize(new
			{
				title = title,
				body = body,
				head = head,
				@base = "main"
			}), Encoding.UTF8, "application/json")
		};
		AttachAuth(req, token);
		using HttpResponseMessage resp = await Http.SendAsync(req, ct).ConfigureAwait(continueOnCapturedContext: false);
		string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
		if (!resp.IsSuccessStatusCode)
		{
			throw new InvalidOperationException(Shorten(ExtractApiMessage(json) ?? json));
		}
		using JsonDocument doc = JsonDocument.Parse(json);
		if (doc.RootElement.TryGetProperty("html_url", out var url))
		{
			return url.GetString();
		}
		return null;
	}

	public static bool OpenCompareInBrowser(string title, string body, string head)
	{
		try
		{
			string headPart = (string.IsNullOrWhiteSpace(head) ? "main" : head);
			string url = $"{RepoUrl}/compare/{"main"}...{headPart}?quick_pull=1&title={Uri.EscapeDataString(title)}&body={Uri.EscapeDataString(body ?? "")}";
			return OpenUrl(url);
		}
		catch
		{
			return false;
		}
	}

	public static bool OpenUrl(string url)
	{
		try
		{
			Process.Start(new ProcessStartInfo(url)
			{
				UseShellExecute = true
			});
			return true;
		}
		catch (Exception ex)
		{
			LogHelper.LogError(ex, "[GitHub] 打开链接失败");
			return false;
		}
	}

	public static string BuildRequestBody(string title, string body)
	{
		StringBuilder sb = new StringBuilder();
		sb.AppendLine("## 合并请求");
		sb.AppendLine();
		sb.AppendLine("**标题**：" + (title ?? "").Trim());
		sb.AppendLine();
		sb.AppendLine("### 说明");
		sb.AppendLine(string.IsNullOrWhiteSpace(body) ? "（未填写）" : body.Trim());
		sb.AppendLine();
		sb.AppendLine("---");
		sb.AppendLine();
		sb.AppendLine("> 本请求由 MhyUnBox v11.0.7 提交");
		sb.AppendLine("> ");
		sb.AppendLine("> - 系统：" + Environment.OSVersion.VersionString);
		sb.AppendLine("> - 运行时：.NET " + Environment.Version);
		sb.AppendLine("> - 提交时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
		return sb.ToString();
	}

	public static bool IsNewer(string? latest, string? current)
	{
		int[] a = ParseVersion(latest);
		int[] b = ParseVersion(current);
		if (a.Length == 0 || b.Length == 0)
		{
			return false;
		}
		int n = Math.Max(a.Length, b.Length);
		for (int i = 0; i < n; i++)
		{
			int x = ((i < a.Length) ? a[i] : 0);
			int y = ((i < b.Length) ? b[i] : 0);
			if (x > y)
			{
				return true;
			}
			if (x < y)
			{
				return false;
			}
		}
		return false;
	}

	private static int[] ParseVersion(string? text)
	{
		if (string.IsNullOrWhiteSpace(text))
		{
			return Array.Empty<int>();
		}
		string s = text.Trim();
		if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase))
		{
			s = s.Substring(1);
		}
		string[] parts = s.Split(new char[3] { '.', '-', '+' }, StringSplitOptions.RemoveEmptyEntries);
		List<int> list = new List<int>();
		string[] array = parts;
		string[] array2 = array;
		foreach (string p in array2)
		{
			if (!int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out var value))
			{
				break;
			}
			list.Add(value);
		}
		return list.ToArray();
	}

	private static void AttachAuth(HttpRequestMessage req, string? token = null)
	{
		string t = token ?? LoadToken();
		if (!string.IsNullOrWhiteSpace(t))
		{
			req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", t);
		}
	}

	private static string? GetString(JsonElement obj, string name)
	{
		if (obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String)
		{
			return v.GetString();
		}
		return null;
	}

	private static string? ExtractApiMessage(string json)
	{
		try
		{
			using JsonDocument doc = JsonDocument.Parse(json);
			if (doc.RootElement.TryGetProperty("message", out var m))
			{
				return m.GetString();
			}
		}
		catch
		{
		}
		return null;
	}

	private static string TrimNotes(string? body)
	{
		if (string.IsNullOrWhiteSpace(body))
		{
			return "";
		}
		string s = body.Trim();
		return (s.Length > 600) ? (s.Substring(0, 600) + "…") : s;
	}

	private static string Shorten(string? s)
	{
		if (string.IsNullOrWhiteSpace(s))
		{
			return "";
		}
		string t = s.Trim();
		return (t.Length > 200) ? (t.Substring(0, 200) + "…") : t;
	}

	private static string Slugify(string title)
	{
		StringBuilder sb = new StringBuilder();
		string text = title.Trim().ToLowerInvariant();
		foreach (char c in text)
		{
			if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'))
			{
				sb.Append(c);
			}
			else if (c == ' ' || c == '-' || c == '_' || c == '/' || c == '.' || c == ':')
			{
				sb.Append('-');
			}
			if (sb.Length >= 28)
			{
				break;
			}
		}
		string s = sb.ToString().Trim('-');
		return string.IsNullOrWhiteSpace(s) ? "request" : s;
	}

	private static string TrimVersion(string v)
	{
		string s = (v ?? "").Trim();
		if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase))
		{
			s = s.Substring(1);
		}
		return string.IsNullOrWhiteSpace(s) ? "1.0" : s;
	}
}
