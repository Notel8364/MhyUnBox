using System;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MhyunBox.Settings;

namespace MhyunBox.Services;

public static class BuildStampService
{
	private sealed class BuildManifest
	{
		public long Size { get; init; }

		public string Sha256 { get; init; } = "";

		public string Version { get; init; } = "";

		public DateTime? UpdatedUtc { get; init; }
	}

	public const string DllFileName = "MhyunBox.dll";

	private const string ManifestUrl = "https://raw.githubusercontent.com/Notel8364/MhyUnBox/main/dll-manifest.json";

	private static readonly HttpClient Http = CreateClient();

	private static readonly SemaphoreSlim RemoteLock = new SemaphoreSlim(1, 1);

	private static BuildManifest? _remoteManifest;

	private static string? _remoteError;

	private static DateTime _remoteFetchedAtUtc = DateTime.MinValue;

	private static readonly TimeSpan RemoteCache = TimeSpan.FromMinutes(30.0);

	private static HttpClient CreateClient()
	{
		HttpClient client = new HttpClient
		{
			Timeout = TimeSpan.FromSeconds(12.0)
		};
		try
		{
			client.DefaultRequestHeaders.UserAgent.ParseAdd("MhyUnBox/" + "v10.7.4".TrimStart('v', 'V'));
		}
		catch
		{
		}
		return client;
	}

	public static BuildStampInfo CheckLocal()
	{
		string dll = Path.Combine(AppContext.BaseDirectory, "MhyunBox.dll");
		long size = 0L;
		string sha = "";
		try
		{
			if (File.Exists(dll))
			{
				using FileStream fs = new FileStream(dll, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
				size = fs.Length;
				sha = Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
			}
		}
		catch (Exception ex)
		{
			LogHelper.LogError(ex, "[DLL校验] 读取本地 DLL 失败");
		}
		bool hasLocal = size > 0 && sha.Length == 64;
		return new BuildStampInfo
		{
			DllPath = dll,
			LocalSize = size,
			LocalSha256 = sha,
			Status = ((!hasLocal) ? BuildStampStatus.Mixed : BuildStampStatus.Current),
			StatusText = (hasLocal ? "本地 DLL 已读取" : "本地 MhyunBox.dll 读取失败（文件缺失或被占用）")
		};
	}

	public static async Task<BuildStampInfo> CheckAsync(bool forceRefresh = false)
	{
		BuildStampInfo local = CheckLocal();
		BuildManifest remote = await GetRemoteManifestAsync(forceRefresh).ConfigureAwait(continueOnCapturedContext: false);
		BuildStampStatus status;
		string text;
		if (!local.HasLocal)
		{
			status = BuildStampStatus.Mixed;
			text = "无法读取本地 DLL，建议重新获取完整包";
		}
		else if (remote == null)
		{
			status = BuildStampStatus.Unknown;
			text = "无法获取仓库 DLL 校验清单（网络或文件不可用）";
		}
		else
		{
			Version localVersion = ParseVersion("v10.7.4");
			Version remoteVersion = ParseVersion(remote.Version);
			int versionCompare = ((localVersion != null && remoteVersion != null) ? localVersion.CompareTo(remoteVersion) : 0);
			if (localVersion != null && remoteVersion != null && versionCompare > 0)
			{
				status = BuildStampStatus.Ahead;
				text = "本地 DLL 版本 v10.7.4 高于仓库清单 v" + remote.Version + "（仓库清单尚未更新），无需更换 DLL";
			}
			else if (localVersion != null && remoteVersion != null && versionCompare < 0)
			{
				status = BuildStampStatus.Behind;
				text = "仓库 DLL 版本 v" + remote.Version + " 高于本地 v10.7.4，建议更新 DLL";
			}
			else if (localVersion != null && remoteVersion != null)
			{
				status = BuildStampStatus.Current;
				text = "版本一致（v10.7.4）；本地构建与仓库发布包的 SHA 可能不同，无需更换";
			}
			else if (local.LocalSize != remote.Size)
			{
				status = BuildStampStatus.Behind;
				text = "DLL 大小与仓库不一致：本地 " + FormatSize(local.LocalSize) + " / 仓库 " + FormatSize(remote.Size);
			}
			else if (!string.Equals(local.LocalSha256, remote.Sha256, StringComparison.OrdinalIgnoreCase))
			{
				status = BuildStampStatus.Behind;
				text = "DLL 内容与仓库不一致（SHA256 不同），建议更新 DLL";
			}
			else
			{
				status = BuildStampStatus.Current;
				text = "与仓库 DLL 完全一致" + (string.IsNullOrWhiteSpace(remote.Version) ? "" : ("（v" + remote.Version + "）"));
			}
		}
		return new BuildStampInfo
		{
			DllPath = local.DllPath,
			LocalSize = local.LocalSize,
			LocalSha256 = local.LocalSha256,
			RemoteSize = remote?.Size,
			RemoteSha256 = remote?.Sha256,
			RemoteVersion = remote?.Version,
			RemoteUpdatedUtc = remote?.UpdatedUtc,
			RemoteError = ((remote == null) ? (_remoteError ?? "未能获取仓库校验清单") : null),
			Status = status,
			StatusText = text
		};
	}

	public static void StartStartupCheck()
	{
		Task.Run(async () =>
		{
			try
			{
				await Task.Delay(TimeSpan.FromSeconds(10.0)).ConfigureAwait(continueOnCapturedContext: false);
				BuildStampInfo info = await CheckAsync().ConfigureAwait(continueOnCapturedContext: false);
				LogHelper.Log("[DLL校验] 本地 size=" + FormatSize(info.LocalSize) + " sha=" + ShortHash(info.LocalSha256) + " 仓库 size=" + (info.RemoteSize.HasValue ? FormatSize(info.RemoteSize.Value) : "获取失败") + " sha=" + (info.RemoteSha256 ?? "获取失败") + " => " + info.Status.ToString() + "：" + info.StatusText);
				if (info.Status == BuildStampStatus.Behind || info.Status == BuildStampStatus.Mixed)
				{
					if (!SettingsManager.Instance.DllUpdatePromptEnabled)
					{
						LogHelper.Log("[DLL校验] 已关闭弹窗提醒更新，仅记录状态");
					}
					else
					{
						string today = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
						if (!string.Equals(SettingsManager.Instance.BuildCheckPromptDate, today, StringComparison.Ordinal))
						{
							try
							{
								AppSettings settings = SettingsManager.Instance;
								settings.BuildCheckPromptDate = today;
								SettingsManager.Save(settings);
							}
							catch
							{
							}
							string body = BuildPromptText(info);
							MainWindow window = MainWindow.Instance;
							if (window != null)
							{
								window.DispatcherQueue.TryEnqueue(async () =>
								{
									await CommunityChannel.ShowJoinPromptAsync("发现 DLL 版本不一致", body, "一键加群换 DLL");
								});
							}
						}
					}
				}
			}
			catch (Exception ex)
			{
				Exception ex2 = ex;
				LogHelper.LogError(ex2, "[DLL校验] 启动校验失败");
			}
		});
	}

	public static string BuildPromptText(BuildStampInfo info, bool preview = false)
	{
		string local = (info.HasLocal ? (FormatSize(info.LocalSize) + " / " + ShortHash(info.LocalSha256)) : "读取失败");
		string remote = (info.RemoteSize.HasValue ? (FormatSize(info.RemoteSize.Value) + " / " + ShortHash(info.RemoteSha256 ?? "")) : (info.RemoteError ?? "获取失败"));
		BuildStampStatus status = info.Status;
		if (1 == 0)
		{
		}
		string text = status switch
		{
			BuildStampStatus.Mixed => "本地 MhyunBox.dll 读不到（文件缺失、被占用或损坏），请加群下载完整包后整体替换。", 
			BuildStampStatus.Behind => "仓库 DLL 版本高于本地 DLL，请加群下载最新 DLL 替换，或从仓库拉取源码重新构建后合并。", 
			BuildStampStatus.Ahead => "本地 DLL 版本高于仓库清单，仓库清单尚未跟上发版；无需更换 DLL。", 
			BuildStampStatus.Unknown => "暂时拿不到仓库的 DLL 校验清单，无法判断一致性；可稍后点「重新检测」。", 
			_ => "当前本地 DLL 与仓库清单完全一致；这条提示用于预览提醒样式。", 
		};
		if (1 == 0)
		{
		}
		string advice = text;
		string head = (preview ? "（预览）真实使用时只会在 DLL 与仓库不一致或读取失败时弹出。\n\n" : "");
		return head + "本地 DLL：" + local + "\n仓库 DLL：" + remote + "\n\n" + advice + "\n\nQQ 群：1124833900（更新 DLL / 反馈问题 / 崩溃日志）";
	}

	public static string FormatSize(long bytes)
	{
		return bytes.ToString("N0", CultureInfo.InvariantCulture) + " 字节";
	}

	private static Version? ParseVersion(string? text)
	{
		if (string.IsNullOrWhiteSpace(text))
		{
			return null;
		}
		string value = text.Trim().TrimStart('v', 'V');
		int dash = value.IndexOf('-');
		if (dash >= 0)
		{
			value = value.Substring(0, dash);
		}
		Version version;
		return Version.TryParse(value, out version) ? version : null;
	}

	public static string ShortHash(string? sha)
	{
		if (string.IsNullOrWhiteSpace(sha))
		{
			return "—";
		}
		return (sha.Length <= 12) ? sha : (sha.Substring(0, 12) + "…");
	}

	private static async Task<BuildManifest?> GetRemoteManifestAsync(bool forceRefresh)
	{
		if (!forceRefresh && _remoteManifest != null && DateTime.UtcNow - _remoteFetchedAtUtc < RemoteCache)
		{
			return _remoteManifest;
		}
		if (!(await RemoteLock.WaitAsync(TimeSpan.FromSeconds(5.0)).ConfigureAwait(continueOnCapturedContext: false)))
		{
			return _remoteManifest;
		}
		try
		{
			if (!forceRefresh && _remoteManifest != null && DateTime.UtcNow - _remoteFetchedAtUtc < RemoteCache)
			{
				return _remoteManifest;
			}
			string url = "https://raw.githubusercontent.com/Notel8364/MhyUnBox/main/dll-manifest.json" + (forceRefresh ? ("?t=" + DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture)) : "");
			using JsonDocument doc = JsonDocument.Parse(await Http.GetStringAsync(url).ConfigureAwait(continueOnCapturedContext: false));
			JsonElement root = doc.RootElement;
			long size = ((root.TryGetProperty("size", out var sizeNode) && sizeNode.TryGetInt64(out var parsedSize)) ? parsedSize : 0);
			string sha = (root.TryGetProperty("sha256", out var shaNode) ? (shaNode.GetString() ?? "").Trim().ToLowerInvariant() : "");
			string version = (root.TryGetProperty("version", out var versionNode) ? (versionNode.GetString() ?? "") : "");
			DateTime? updated = null;
			if (root.TryGetProperty("updated", out var dateNode) && DateTime.TryParse(dateNode.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsedDate))
			{
				updated = parsedDate;
			}
			if (size <= 0 || sha.Length != 64)
			{
				throw new FormatException("清单缺少有效的 size / sha256");
			}
			_remoteManifest = new BuildManifest
			{
				Size = size,
				Sha256 = sha,
				Version = version,
				UpdatedUtc = updated
			};
			_remoteError = null;
			_remoteFetchedAtUtc = DateTime.UtcNow;
			return _remoteManifest;
		}
		catch (Exception ex)
		{
			Exception ex2 = ex;
			_remoteError = "清单获取失败：" + ex2.Message;
			LogHelper.Log("[DLL校验] " + _remoteError);
		}
		finally
		{
			RemoteLock.Release();
		}
		return _remoteManifest;
	}
}
