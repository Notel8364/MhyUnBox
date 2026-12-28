using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using MhyunBox.Settings;

namespace MhyunBox.Services;

public static class ClientUpdater
{
	public sealed class LocalPkgInfo
	{
		public string Path = "";

		public string PackageName = "";

		public long GameId;

		public string Ver = "";

		public string Hash = "";

		public long Size;

		public DateTime Modified;

		public string Md5 = "";

		public bool Md5Ok;

		public bool Md5Checkable;
	}

	public sealed class RemotePackageInfo
	{
		public int Status;

		public string Reason = "";

		public long ContentLength = -1L;

		public bool AcceptRanges;

		public DateTimeOffset? LastModified;

		public string UpdateTimeText => LastModified.HasValue ? LastModified.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") : "未知（CDN 未返回 Last-Modified）";
	}

	private static readonly HttpClient Http = new HttpClient(new HttpClientHandler
	{
		AutomaticDecompression = (DecompressionMethods.GZip | DecompressionMethods.Deflate),
		UseProxy = true
	});

	private static readonly string LogPath = Path.Combine(AppContext.BaseDirectory, "MhyUnBox_Logs", "ClientUpdate.log");

	public const int ParallelThreads = 16;

	private const int ReadTimeoutMs = 90000;

	public static async Task<string> RunAsync(string url, long gameId, string installRoot, bool force, bool writeSnapshot, Action<string> log, CancellationToken ct, string? extraMergeTarget = null)
	{
		ItemUrl parsed = ItemUrl.Parse(url);
		if (parsed == null)
		{
			throw new InvalidOperationException("URL 不符合 item_<gameid>_<m>_v<ver>_<hash>.7z / .zip / .exe 格式");
		}
		long targetId = ((gameId > 0) ? gameId : parsed.GameId);
		if (gameId > 0 && parsed.GameId != targetId)
		{
			throw new InvalidOperationException($"URL 的 gameId {parsed.GameId} 与所选服务器 {gameId} 不一致");
		}
		L(log, $"parsed: {parsed.PackageName} gameId={parsed.GameId} module={parsed.Module} ver={parsed.Ver} hash={parsed.Hash}");
		ServerEntry serverEntry = (ServerRegistry.Load().Entries.TryGetValue(targetId, out var value) ? value : null);
		if (serverEntry != null)
		{
			L(log, $"server: {serverEntry.Name} (module={serverEntry.Module}, frozen={serverEntry.Frozen})");
			if (serverEntry.Frozen && !force)
			{
				throw new InvalidOperationException(serverEntry.Name + " 已冻结（该服从不更新客户端包），勾选“强制覆盖”可绕过。");
			}
		}
		else
		{
			L(log, "server unknown, treated as active");
		}
		if (serverEntry != null && !string.IsNullOrWhiteSpace(serverEntry.LastHash) && parsed.Hash.Length == 32)
		{
			string installedAt = (serverEntry.InstalledAt.HasValue ? serverEntry.InstalledAt.Value.ToString("yyyy-MM-dd HH:mm") : "未知");
			if (string.Equals(serverEntry.LastHash, parsed.Hash, StringComparison.OrdinalIgnoreCase))
			{
				L(log, $"已是最新：本机已装的 hash 与本次地址一致（{serverEntry.LastHash}，安装于 {installedAt}）");
			}
			else
			{
				L(log, $"检测到新版本：本机已装 hash={serverEntry.LastHash}（安装于 {installedAt}）→ 本次 hash={parsed.Hash}");
			}
		}
		string fullPath = Path.GetFullPath(installRoot);
		string instanceMc = Path.Combine(fullPath, "cache\\game", targetId.ToString(), ".minecraft");
		string text = Path.Combine(fullPath, "Game", ".minecraft");
		string target = (Directory.Exists(instanceMc) ? instanceMc : text);
		L(log, "install target: " + target);
		string work = ResPkgWorkDir(targetId);
		Directory.CreateDirectory(work);
		string pkg = Path.Combine(work, parsed.PackageName);
		string marker = pkg + ".installed";
		if (File.Exists(marker) && !force)
		{
			throw new InvalidOperationException($"该包已安装到 {target}（删除 {marker} 或勾选“强制覆盖”）");
		}
		string partPath = pkg + ".part";
		try
		{
			if (File.Exists(partPath))
			{
				L(log, "发现上次中断的下载残留（" + Path.GetFileName(partPath) + "），删除后重新下载");
				File.Delete(partPath);
			}
		}
		catch
		{
		}
		bool reused = File.Exists(pkg);
		if (reused)
		{
			FileInfo local = new FileInfo(pkg);
			L(log, $"检测到本地已有该资源包（{local.Length:N0} 字节，{local.LastWriteTime:yyyy-MM-dd HH:mm}），跳过下载直接校验");
		}
		string md5 = (reused ? Md5File(pkg) : "");
		if (!reused || (parsed.Hash.Length == 32 && !string.Equals(md5, parsed.Hash, StringComparison.OrdinalIgnoreCase)))
		{
			if (reused)
			{
				L(log, "本地包 MD5 不符，删除后重新下载");
				try
				{
					File.Delete(pkg);
				}
				catch
				{
				}
				throw new InvalidOperationException("本地已有包校验失败已删除，请再点一次「下载最新资源包」重新下载");
			}
			L(log, "checking " + url);
			HttpResponseMessage httpResponseMessage = await Http.SendAsync(new HttpRequestMessage(HttpMethod.Head, url), HttpCompletionOption.ResponseHeadersRead, ct);
			L(log, $"HEAD {(int)httpResponseMessage.StatusCode} {httpResponseMessage.ReasonPhrase}");
			if (httpResponseMessage.StatusCode == HttpStatusCode.NotFound)
			{
				throw new InvalidOperationException("404 - 该 item 版本在 CDN 上已过期（hash 过期）。需要当前 hash。");
			}
			ct.ThrowIfCancellationRequested();
			if (!httpResponseMessage.IsSuccessStatusCode)
			{
				throw new InvalidOperationException($"unexpected HEAD status {(int)httpResponseMessage.StatusCode}");
			}
			Http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) MCLDownload/1.15.28.11160 Minecraft/1.12.2");
			long totalLen = httpResponseMessage.Content.Headers.ContentLength ?? (-1);
			bool acceptRanges = httpResponseMessage.Headers.AcceptRanges.Contains("bytes");
			DateTimeOffset? remoteModified = httpResponseMessage.Content.Headers.LastModified ?? httpResponseMessage.Headers.Date;
			if (remoteModified.HasValue)
			{
				L(log, "资源包更新时间（CDN Last-Modified）：" + remoteModified.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"));
			}
			else
			{
				L(log, "资源包更新时间：CDN 未返回 Last-Modified，无法获取");
			}
			L(log, "downloading to " + pkg + ((acceptRanges && totalLen > 52428800) ? $"（多线程 {16} 分块加速）" : "（单线程）"));
			Stopwatch sw = Stopwatch.StartNew();
			if (acceptRanges && totalLen > 52428800)
			{
				await ParallelDownloadAsync(url, partPath, totalLen, log, ct);
			}
			else
			{
				using HttpResponseMessage res = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
				using Stream src = await res.Content.ReadAsStreamAsync(ct);
				using FileStream dst = File.Create(partPath);
				await CopyWithTimeoutAsync(src, dst, ct);
			}
			ct.ThrowIfCancellationRequested();
			if (totalLen > 0 && new FileInfo(partPath).Length != totalLen)
			{
				throw new InvalidOperationException($"下载不完整（期望 {totalLen:N0} 字节，实际 {new FileInfo(partPath).Length:N0} 字节）。重新点击「下载最新资源包」会先清掉 .part 再完整下载，请检查网络/CDN 稳定性。");
			}
			File.Move(partPath, pkg, overwrite: true);
			sw.Stop();
			FileInfo fileInfo = new FileInfo(pkg);
			L(log, $"downloaded {fileInfo.Length:N0} bytes in {sw.Elapsed.TotalSeconds:N1}s");
			md5 = Md5File(pkg);
		}
		L(log, "md5=" + md5);
		if (parsed.Hash.Length == 32)
		{
			if (!string.Equals(md5, parsed.Hash, StringComparison.OrdinalIgnoreCase))
			{
				L(log, "MD5 校验失败（期望 " + parsed.Hash + "，实际 " + md5 + "），拒绝安装并清理下载包");
				try
				{
					File.Delete(pkg);
				}
				catch
				{
				}
				throw new InvalidOperationException($"下载包 MD5 校验失败（期望 {parsed.Hash}，实际 {md5}），已拒绝安装，请检查更新源/网络（可能被篡改）。");
			}
			L(log, "MD5 校验通过，与 URL hash 一致");
		}
		else
		{
			L(log, "URL hash 非 32 位 md5 格式（" + parsed.Hash + "），跳过完整性校验");
		}
		SettingsManager.Instance.LastResPkgUrl = url;
		try
		{
			SettingsManager.Save(SettingsManager.Instance);
		}
		catch
		{
		}
		return await InstallFromPackageAsync(parsed, pkg, targetId, installRoot, writeSnapshot, log, ct, extraMergeTarget, url, work, md5);
	}

	public static string ResPkgRoot()
	{
		string text = SettingsManager.Instance.ResPkgDownloadDir?.Trim() ?? "";
		if (!string.IsNullOrWhiteSpace(text))
		{
			return text;
		}
		return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "MhyunBox资源包");
	}

	public static string ResPkgWorkDir(long gameId)
	{
		return Path.Combine(ResPkgRoot(), gameId.ToString());
	}

	private static async Task<int> ReadWithTimeoutAsync(Stream src, byte[] buffer, CancellationToken ct)
	{
		using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
		linked.CancelAfter(90000);
		try
		{
			return await src.ReadAsync(buffer, linked.Token);
		}
		catch (OperationCanceledException) when (!ct.IsCancellationRequested)
		{
			throw new InvalidOperationException($"下载连接 {90} 秒无新数据（疑似 CDN 僵死），已中止等待");
		}
	}

	private static async Task CopyWithTimeoutAsync(Stream src, Stream dst, CancellationToken ct)
	{
		byte[] buffer = new byte[1048576];
		while (true)
		{
			int num;
			int n = (num = await ReadWithTimeoutAsync(src, buffer, ct));
			if (num <= 0)
			{
				break;
			}
			await dst.WriteAsync(buffer.AsMemory(0, n), ct);
		}
	}

	private static async Task ParallelDownloadAsync(string url, string pkg, long totalLen, Action<string> log, CancellationToken ct)
	{
		long part = totalLen / 16;
		using (FileStream fileStream = new FileStream(pkg, FileMode.Create, FileAccess.Write, FileShare.Write, 1048576))
		{
			fileStream.SetLength(totalLen);
		}
		long done = 0L;
		object sync = new object();
		Stopwatch sw = Stopwatch.StartNew();
		List<Task> list = new List<Task>();
		for (int i = 0; i < 16; i++)
		{
			long num = i * part;
			long num2 = ((i == 15) ? (totalLen - 1) : (num + part - 1));
			if (num > num2)
			{
				continue;
			}
			list.Add(Task.Run(async () =>
			{
				using FileStream fileStream2 = new FileStream(pkg, FileMode.Open, FileAccess.Write, FileShare.Write, 1048576, FileOptions.Asynchronous);
				using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, url);
				request.Headers.Range = new RangeHeaderValue(num, num2);
				using HttpResponseMessage httpResponseMessage = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
				httpResponseMessage.EnsureSuccessStatusCode();
				using Stream stream = await httpResponseMessage.Content.ReadAsStreamAsync(ct);
				fileStream2.Seek(num, SeekOrigin.Begin);
				byte[] array = new byte[1048576];
				while (true)
				{
					int num4;
					int num3 = (num4 = await ReadWithTimeoutAsync(stream, array, ct));
					if (num4 <= 0)
					{
						break;
					}
					await fileStream2.WriteAsync(array.AsMemory(0, num3), ct);
					lock (sync)
					{
						done += num3;
					}
				}
			}, ct));
		}
		Task task = Task.WhenAll(list);
		Task.Run(async () =>
		{
			double lastDone = -1.0;
			int stallTicks = 0;
			try
			{
				while (!task.IsCompleted)
				{
					await Task.Delay(3000, ct);
					double num4 = (double)Interlocked.Read(in done) / 1048576.0;
					if (num4 <= lastDone + 0.01)
					{
						stallTicks++;
						if (stallTicks >= 3)
						{
							L(log, $"  ⚠ 已 {stallTicks * 3} 秒无新数据（累计 {num4:N0}/{(double)totalLen / 1048576.0:N0} MB），若持续 90 秒将中止并回退重下");
						}
					}
					else
					{
						stallTicks = 0;
						lastDone = num4;
						double num5b = num4 / sw.Elapsed.TotalSeconds;
						L(log, $"  下载中 {num4:N0}/{(double)totalLen / 1048576.0:N0} MB（{num5b:N1} MB/s，{16} 线程）");
					}
				}
			}
			catch
			{
			}
		}, ct);
		try
		{
			await task;
		}
		catch (Exception) when (!ct.IsCancellationRequested)
		{
			L(log, "多线程下载异常，回退单线程重新下载...");
			using HttpResponseMessage res2 = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
			using Stream src2 = await res2.Content.ReadAsStreamAsync(ct);
			using FileStream dst2 = File.Create(pkg);
			await CopyWithTimeoutAsync(src2, dst2, ct);
		}
	}

	public static async Task<List<LocalPkgInfo>> ScanLocalPackagesAsync(Action<string>? log, CancellationToken ct)
	{
		List<LocalPkgInfo> list = new List<LocalPkgInfo>();
		List<string> list2 = new List<string>();
		try
		{
			list2.Add(ResPkgRoot());
		}
		catch
		{
		}
		try
		{
			list2.Add(Path.Combine(Path.GetTempPath(), "mhyunbox_respkg"));
		}
		catch
		{
		}
		List<string> list3 = new List<string>();
		foreach (string item in list2)
		{
			if (!Directory.Exists(item))
			{
				continue;
			}
			try
			{
				string[] array = new string[3] { "item_*.7z", "item_*.zip", "item_*.exe" };
				foreach (string pattern in array)
				{
					foreach (string item2 in Directory.EnumerateFiles(item, pattern, SearchOption.AllDirectories))
					{
						if (!list3.Any((string p) => string.Equals(p, item2, StringComparison.OrdinalIgnoreCase)))
						{
							list3.Add(item2);
						}
					}
				}
			}
			catch
			{
			}
		}
		foreach (string path in list3)
		{
			ct.ThrowIfCancellationRequested();
			try
			{
				Match match = Regex.Match(Path.GetFileName(path), "^item_(\\d+)_(\\d+)_(v\\d+)_([0-9A-Za-z]+)\\.(7z|zip|exe)$", RegexOptions.IgnoreCase);
				if (match.Success)
				{
					LocalPkgInfo localPkgInfo = new LocalPkgInfo
					{
						Path = path,
						PackageName = Path.GetFileName(path),
						GameId = long.Parse(match.Groups[1].Value),
						Ver = match.Groups[3].Value,
						Hash = match.Groups[4].Value,
						Size = new FileInfo(path).Length,
						Modified = File.GetLastWriteTime(path)
					};
					LocalPkgInfo localPkgInfo2 = localPkgInfo;
					localPkgInfo2.Md5 = await Task.Run(() => Md5File(path), ct);
					localPkgInfo.Md5Ok = localPkgInfo.Hash.Length == 32 && string.Equals(localPkgInfo.Md5, localPkgInfo.Hash, StringComparison.OrdinalIgnoreCase);
					localPkgInfo.Md5Checkable = localPkgInfo.Hash.Length == 32;
					list.Add(localPkgInfo);
					string text;
					if (localPkgInfo.Md5Checkable)
					{
						text = (localPkgInfo.Md5Ok ? "通过" : "不符");
					}
					else
					{
						text = "无法校验（非MD5命名）";
					}
					log?.Invoke(string.Concat(str1: text, str0: $"[本地包] {localPkgInfo.PackageName}  {(double)localPkgInfo.Size / 1048576.0:N0} MB  {localPkgInfo.Modified:MM-dd HH:mm}  MD5 "));
				}
			}
			catch (OperationCanceledException)
			{
				throw;
			}
			catch
			{
			}
		}
		return list.OrderByDescending((LocalPkgInfo p) => p.Modified).ToList();
	}

	public static async Task<string> RunFromPackageAsync(string pkgPath, long gameId, string installRoot, bool writeSnapshot, Action<string> log, CancellationToken ct, string? extraMergeTarget = null)
	{
		if (!File.Exists(pkgPath))
		{
			throw new FileNotFoundException("资源包不存在：" + pkgPath);
		}
		Match match = Regex.Match(Path.GetFileName(pkgPath), "^item_(\\d+)_(\\d+)_(v\\d+)_([0-9A-Za-z]+)\\.(7z|zip|exe)$", RegexOptions.IgnoreCase);
		if (!match.Success)
		{
			throw new InvalidOperationException("文件名不符合 item_<gameid>_<m>_v<ver>_<hash>.7z / .zip / .exe，无法识别（请用原始下载文件名）");
		}
		ItemUrl parsed = new ItemUrl
		{
			GameId = long.Parse(match.Groups[1].Value),
			Module = match.Groups[2].Value,
			Ver = match.Groups[3].Value,
			Hash = match.Groups[4].Value,
			PackageName = Path.GetFileName(pkgPath)
		};
		long targetId = ((gameId > 0) ? gameId : parsed.GameId);
		if (gameId > 0 && parsed.GameId != targetId)
		{
			throw new InvalidOperationException($"资源包的 gameId {parsed.GameId} 与所选服务器 {gameId} 不一致");
		}
		L(log, "本地包安装：" + pkgPath);
		string text = Md5File(pkgPath);
		L(log, "md5=" + text);
		if (parsed.Hash.Length == 32 && !string.Equals(text, parsed.Hash, StringComparison.OrdinalIgnoreCase))
		{
			throw new InvalidOperationException($"本地包 MD5 校验失败（期望 {parsed.Hash}，实际 {text}），包可能不完整或被篡改");
		}
		if (parsed.Hash.Length != 32)
		{
			L(log, "hash 非 MD5 命名，用 7z 完整性测试代替校验...");
			string sevenZip = Resolve7z();
			using Process p = Process.Start(new ProcessStartInfo
			{
				FileName = sevenZip,
				Arguments = "t \"" + pkgPath + "\"",
				RedirectStandardOutput = true,
				RedirectStandardError = true,
				UseShellExecute = false,
				CreateNoWindow = true
			}) ?? throw new InvalidOperationException("无法启动 7z 完整性测试进程");
			Task<string> testOutTask = p.StandardOutput.ReadToEndAsync(ct);
			Task<string> testErrTask = p.StandardError.ReadToEndAsync(ct);
			string output = await testOutTask;
			string testError = await testErrTask;
			await p.WaitForExitAsync(ct);
			if (p.ExitCode != 0)
			{
				throw new InvalidOperationException("资源包完整性测试失败（7z t 返回 " + p.ExitCode + "）——这个包极可能是下载中断的残留文件，请在「扫描本地资源包」里删掉它后重新点「下载最新资源包」下载。日志尾部：" + string.Join(" | ", (from s in (output + "\n" + testError).Split('\n')
					select s.Trim() into s
					where s.Length > 0
					select s).TakeLast(3)));
			}
			L(log, "7z 完整性测试通过");
		}
		L(log, "MD5 校验通过");
		return await InstallFromPackageAsync(work: Path.GetDirectoryName(Path.GetFullPath(pkgPath)), parsed: parsed, pkg: pkgPath, targetId: targetId, installRoot: installRoot, writeSnapshot: writeSnapshot, log: log, ct: ct, extraMergeTarget: extraMergeTarget, urlForRecord: "(本地包 " + parsed.PackageName + ")", md5: text);
	}

	private static async Task<string> InstallFromPackageAsync(ItemUrl parsed, string pkg, long targetId, string installRoot, bool writeSnapshot, Action<string> log, CancellationToken ct, string? extraMergeTarget, string urlForRecord, string work, string md5)
	{
		ServerEntry serverEntry = (ServerRegistry.Load().Entries.TryGetValue(targetId, out var value) ? value : null);
		string fullPath = Path.GetFullPath(installRoot);
		string instanceMc = Path.Combine(fullPath, "cache\\game", targetId.ToString(), ".minecraft");
		string text = Path.Combine(fullPath, "Game", ".minecraft");
		string target = (Directory.Exists(instanceMc) ? instanceMc : text);
		L(log, "install target: " + target);
		Directory.CreateDirectory(target);
		string text2 = Resolve7z();
		L(log, "7z: " + text2);
		await EnsureArchiveEntriesSafeAsync(text2, pkg, ct);
		string marker = pkg + ".installed";
		bool isElementPoetry = targetId == 4658261307332877912L || string.Equals(serverEntry?.Name, "元素之诗", StringComparison.Ordinal);
		string dragonTarget = (isElementPoetry ? ResolveDragonCoreTarget() : null);
		string tempDragonTarget = null;
		if (isElementPoetry && dragonTarget == null && !string.IsNullOrWhiteSpace(extraMergeTarget))
		{
			try
			{
				string resolvedTarget = await DragonCoreTrimService.ResolvePackDirAsync(extraMergeTarget);
				if (resolvedTarget != null && DragonCoreTrimService.LooksLikeDragonCoreDir(resolvedTarget))
				{
					dragonTarget = resolvedTarget;
					if (DragonCoreTrimService.IsTempDir(resolvedTarget))
					{
						tempDragonTarget = resolvedTarget;
						L(log, "元素之诗：从「第二合并路径」压缩包临时解出 DragonCore（仅本次更新使用，不记为长期路径）: " + resolvedTarget);
					}
					else
					{
						SettingsManager.Instance.DragonCoreTargetDir = resolvedTarget;
						SettingsManager.Save(SettingsManager.Instance);
						L(log, "元素之诗：从「第二合并路径」解析到 DragonCore 裁剪目标: " + resolvedTarget);
					}
				}
			}
			catch (Exception ex)
			{
				Exception ex4 = ex;
				L(log, "元素之诗：解析「第二合并路径」失败，按原逻辑回退: " + ex4.Message);
			}
		}
		bool trimmed = false;
		if (isElementPoetry && dragonTarget == null)
		{
			L(log, "元素之诗：未找到 PCL 客户端 DragonCore 目录（无记忆路径也无自动候选），回退全量合并进网易实例");
		}
		if (dragonTarget != null)
		{
			try
			{
				trimmed = await TryElementPoetryTrimAsync(text2, pkg, work, dragonTarget, target, log, ct);
			}
			finally
			{
				DragonCoreTrimService.CleanupTempDir(tempDragonTarget);
			}
			if (!trimmed)
			{
				L(log, "DragonCore 裁剪未命中（包内无 DragonCore 或提取失败），回退全量合并");
			}
		}
		string stage = Path.Combine(work, "stage");
		if (!trimmed)
		{
			if (Directory.Exists(stage))
			{
				Directory.Delete(stage, recursive: true);
			}
			Directory.CreateDirectory(stage);
			L(log, "extracting...");
			await ExtractAsync(text2, pkg, stage, null, ct);
			ct.ThrowIfCancellationRequested();
			L(log, "extracted");
			foreach (var item in MergeDirs(stage, target, parsed.Hash))
			{
				int value3 = MergeCopy(item.Item1, item.Item2, target, work, parsed.Hash);
				L(log, $"  {Path.GetFileName(item.Item2)}: {value3} files");
			}
			int num = MergeLoose(stage, target, parsed.Hash);
			if (num > 0)
			{
				L(log, $"  loose files: {num}");
			}
			if (!string.IsNullOrWhiteSpace(extraMergeTarget) && DragonCoreTrimService.LooksLikeDragonCoreDir(extraMergeTarget))
			{
				L(log, "第二合并目标是 DragonCore 资源包目录，跳过全量合并（裁剪路径已单独处理）: " + extraMergeTarget);
			}
			else if (!string.IsNullOrWhiteSpace(extraMergeTarget) && Directory.Exists(extraMergeTarget) && !string.Equals(Path.GetFullPath(extraMergeTarget), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
			{
				L(log, "第二合并目标（PCL 客户端）: " + extraMergeTarget);
				foreach (var item2 in MergeDirs(stage, extraMergeTarget, parsed.Hash))
				{
					int pclFiles = MergeCopy(item2.Item1, item2.Item2, extraMergeTarget, work, parsed.Hash);
					L(log, $"  [PCL] {Path.GetFileName(item2.Item2)}: {pclFiles} files");
				}
				int num2 = MergeLoose(stage, extraMergeTarget, parsed.Hash);
				if (num2 > 0)
				{
					L(log, $"  [PCL] loose files: {num2}");
				}
				try
				{
					SettingsManager.Instance.PclClientRootDir = extraMergeTarget;
					SettingsManager.Save(SettingsManager.Instance);
				}
				catch
				{
				}
			}
			else if (!string.IsNullOrWhiteSpace(extraMergeTarget))
			{
				L(log, "第二合并目标无效或不存在，跳过：" + extraMergeTarget);
			}
		}
		if (writeSnapshot)
		{
			WriteSnapshot(instanceMc, parsed.PackageName);
		}
		File.WriteAllText(marker, $"url={urlForRecord}\ninstalled={DateTime.Now:yyyy-MM-dd HH:mm:ss}\ntarget={target}\nmd5={md5}");
		ServerRegistry serverRegistry = ServerRegistry.Load();
		serverEntry = (serverRegistry.Entries.TryGetValue(targetId, out var value4) ? value4 : new ServerEntry
		{
			GameId = targetId
		});
		ServerEntry serverEntry2 = serverEntry;
		if (serverEntry2.Name == null)
		{
			serverEntry2.Name = "unknown";
		}
		serverEntry2 = serverEntry;
		if (serverEntry2.Module == null)
		{
			serverEntry2.Module = parsed.Module;
		}
		serverEntry.LastUrl = urlForRecord;
		serverEntry.LastHash = parsed.Hash;
		serverEntry.InstalledAt = DateTime.Now;
		serverRegistry.Entries[targetId] = serverEntry;
		serverRegistry.Save();
		CleanupHelper.RemoveTempDir(Path.Combine(work, "stage"), log);
		CleanupHelper.RemoveTempDir(Path.Combine(work, "stage_dragon"), log);
		CleanupHelper.RemoveTempDir(Path.Combine(work, "stage_rest"), log);
		if (CleanupHelper.RecycleAfterInstall(pkg, log))
		{
			// 资源包已移入回收站后，它的 .installed 标记已没有对应包体；留着会让
			// 之后重新下载同名包时被误判为“该包已安装”而拒绝安装，这里一并清掉。
			try
			{
				if (File.Exists(marker))
				{
					File.Delete(marker);
					L(log, "已清理已安装标记：" + Path.GetFileName(marker));
				}
			}
			catch (Exception ex)
			{
				L(log, "清理已安装标记失败（可忽略）：" + ex.Message);
			}
		}
		L(log, "DONE. Restart Minecraft so the new resources load.");
		return "DONE  hash=" + md5;
	}

	public static async Task<RemotePackageInfo> ProbeAsync(string url, Action<string> log, CancellationToken ct)
	{
		RemotePackageInfo info = new RemotePackageInfo();
		Http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) MCLDownload/1.15.28.11160 Minecraft/1.12.2");
		L(log, "checking " + url);
		using HttpResponseMessage r = await Http.SendAsync(new HttpRequestMessage(HttpMethod.Head, url), HttpCompletionOption.ResponseHeadersRead, ct);
		info.Status = (int)r.StatusCode;
		info.Reason = r.ReasonPhrase ?? "";
		info.ContentLength = r.Content.Headers.ContentLength ?? (-1);
		info.AcceptRanges = r.Headers.AcceptRanges.Contains("bytes");
		info.LastModified = r.Content.Headers.LastModified ?? r.Headers.Date;
		L(log, $"HEAD {info.Status} {info.Reason}");
		if (r.StatusCode == HttpStatusCode.NotFound)
		{
			L(log, "404 —— 该 item 版本在 CDN 上已过期（hash 过期），需要当前 hash");
		}
		else if (r.IsSuccessStatusCode && info.ContentLength > 0)
		{
			L(log, $"可下载（{info.ContentLength:N0} 字节）");
		}
		L(log, "资源包更新时间：" + info.UpdateTimeText);
		return info;
	}

	public static async Task<string> CheckAsync(string url, string installRoot, Action<string> log, CancellationToken ct)
	{
		ItemUrl itemUrl = ItemUrl.Parse(url);
		if (itemUrl == null)
		{
			throw new InvalidOperationException("URL 不符合 item_<gameid>_<m>_v<ver>_<hash>.7z / .zip / .exe 格式");
		}
		L(log, $"parsed: {itemUrl.PackageName} gameId={itemUrl.GameId} module={itemUrl.Module} ver={itemUrl.Ver} hash={itemUrl.Hash}");
		ServerEntry installed = null;
		if (ServerRegistry.Load().Entries.TryGetValue(itemUrl.GameId, out var value))
		{
			installed = value;
			L(log, $"server: {value.Name} (module={value.Module}, frozen={value.Frozen})");
		}
		RemotePackageInfo info = await ProbeAsync(url, log, ct);
		StringBuilder sb = new StringBuilder();
		StringBuilder stringBuilder = sb;
		StringBuilder stringBuilder2 = stringBuilder;
		StringBuilder.AppendInterpolatedStringHandler handler = new StringBuilder.AppendInterpolatedStringHandler(6, 2, stringBuilder);
		handler.AppendLiteral("HEAD ");
		handler.AppendFormatted(info.Status);
		handler.AppendLiteral(" ");
		handler.AppendFormatted(info.Reason);
		stringBuilder2.Append(ref handler);
		if (info.Status == 404)
		{
			sb.Append("   ← hash 已过期，当前包在 CDN 上不存在");
		}
		else if (info.Status >= 200 && info.Status < 300)
		{
			sb.Append("   ← 可下载");
			if (info.ContentLength > 0)
			{
				stringBuilder = sb;
				StringBuilder stringBuilder3 = stringBuilder;
				handler = new StringBuilder.AppendInterpolatedStringHandler(6, 1, stringBuilder);
				handler.AppendLiteral(" (");
				handler.AppendFormatted(info.ContentLength, "N0");
				handler.AppendLiteral(" 字节)");
				stringBuilder3.Append(ref handler);
			}
		}
		sb.AppendLine();
		sb.AppendLine("资源包更新时间：" + info.UpdateTimeText);
		if (installed != null)
		{
			string installedAt = (installed.InstalledAt.HasValue ? installed.InstalledAt.Value.ToString("yyyy-MM-dd HH:mm") : "未知");
			if (string.IsNullOrWhiteSpace(installed.LastHash))
			{
				sb.AppendLine("本机尚未安装过该服的资源包");
			}
			else if (string.Equals(installed.LastHash, itemUrl.Hash, StringComparison.OrdinalIgnoreCase))
			{
				stringBuilder = sb;
				StringBuilder stringBuilder4 = stringBuilder;
				handler = new StringBuilder.AppendInterpolatedStringHandler(28, 2, stringBuilder);
				handler.AppendLiteral("已是最新：本机已装的就是这个版本（hash ");
				handler.AppendFormatted(installed.LastHash);
				handler.AppendLiteral("，安装于 ");
				handler.AppendFormatted(installedAt);
				handler.AppendLiteral("）");
				stringBuilder4.AppendLine(ref handler);
			}
			else
			{
				stringBuilder = sb;
				StringBuilder stringBuilder5 = stringBuilder;
				handler = new StringBuilder.AppendInterpolatedStringHandler(31, 3, stringBuilder);
				handler.AppendLiteral("有新版本：本机已装 hash=");
				handler.AppendFormatted(installed.LastHash);
				handler.AppendLiteral("（安装于 ");
				handler.AppendFormatted(installedAt);
				handler.AppendLiteral("）→ 本次 hash=");
				handler.AppendFormatted(itemUrl.Hash);
				stringBuilder5.AppendLine(ref handler);
			}
		}
		return sb.ToString();
	}

	public static string Scan(string dir, Action<string> log)
	{
		L(log, "scanning " + dir + " ...");
		StringBuilder stringBuilder = new StringBuilder();
		Dictionary<long, HashSet<string>> dictionary = new Dictionary<long, HashSet<string>>();
		if (Directory.Exists(dir))
		{
			foreach (string item in Directory.EnumerateFiles(dir, "*.log", SearchOption.AllDirectories))
			{
				try
				{
					string[] array = File.ReadAllLines(item);
					for (int i = 0; i < array.Length; i++)
					{
						Match match = Regex.Match(array[i], "https?://[^\\s']*?item_(\\d+)_(\\d+)_(v\\d+)_([0-9A-Za-z]+)\\.(7z|zip|exe)", RegexOptions.IgnoreCase);
						if (match.Success)
						{
							long key = long.Parse(match.Groups[1].Value);
							if (!dictionary.TryGetValue(key, out var value))
							{
								HashSet<string> hashSet = (dictionary[key] = new HashSet<string>());
								HashSet<string> hashSet3 = hashSet;
								HashSet<string> hashSet4 = hashSet3;
								value = hashSet4;
							}
							value.Add(match.Value);
						}
					}
				}
				catch
				{
				}
			}
		}
		ServerRegistry serverRegistry = ServerRegistry.Load();
		bool flag = false;
		foreach (KeyValuePair<long, HashSet<string>> item2 in dictionary)
		{
			flag = true;
			string value2 = (serverRegistry.Entries.TryGetValue(item2.Key, out var value3) ? value3.Name : "unknown");
			StringBuilder stringBuilder2 = stringBuilder;
			StringBuilder stringBuilder3 = stringBuilder2;
			StringBuilder.AppendInterpolatedStringHandler handler = new StringBuilder.AppendInterpolatedStringHandler(9, 2, stringBuilder2);
			handler.AppendLiteral("== ");
			handler.AppendFormatted(value2);
			handler.AppendLiteral(" (");
			handler.AppendFormatted(item2.Key);
			handler.AppendLiteral(") ==");
			stringBuilder3.AppendLine(ref handler);
			foreach (string item3 in item2.Value)
			{
				stringBuilder2 = stringBuilder;
				StringBuilder stringBuilder4 = stringBuilder2;
				handler = new StringBuilder.AppendInterpolatedStringHandler(2, 1, stringBuilder2);
				handler.AppendLiteral("  ");
				handler.AppendFormatted(item3);
				stringBuilder4.AppendLine(ref handler);
			}
		}
		if (!flag)
		{
			stringBuilder.AppendLine("未找到 item_ URL。之前的会话未发生版本更新下发。");
		}
		string text = stringBuilder.ToString().TrimEnd();
		L(log, text);
		return text;
	}

	private static void L(Action<string> log, string msg)
	{
		string text = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {msg}";
		try
		{
			log?.Invoke(text);
		}
		catch
		{
		}
		if (!LogHelper.DebugEnabled)
		{
			return;
		}
		try
		{
			LogHelper.Debug("[资源包] " + msg);
		}
		catch
		{
		}
		try
		{
			Directory.CreateDirectory(Path.GetDirectoryName(LogPath));
			File.AppendAllText(LogPath, text + Environment.NewLine, Encoding.UTF8);
		}
		catch
		{
		}
	}

	internal static string Resolve7z()
	{
		string[] array = new string[5]
		{
			Path.Combine(AppContext.BaseDirectory, "7z.exe"),
			Path.Combine(AppContext.BaseDirectory, "7za.exe"),
			"C:\\Program Files\\7-Zip\\7z.exe",
			"C:\\Program Files (x86)\\7-Zip\\7z.exe",
			Path.Combine(AppContext.BaseDirectory, "7zr.exe")
		};
		string[] array2 = array;
		string[] array3 = array2;
		foreach (string text in array3)
		{
			if (File.Exists(text))
			{
				return text;
			}
		}
		throw new InvalidOperationException("找不到内置 7zr.exe（程序目录），且未安装 7-Zip，请重新获取完整程序");
	}

	internal static bool IsLimited7zr(string sevenZip)
	{
		try
		{
			return string.Equals(Path.GetFileNameWithoutExtension(sevenZip), "7zr", StringComparison.OrdinalIgnoreCase);
		}
		catch
		{
			return false;
		}
	}

	internal static async Task ExtractAsync(string sevenZip, string pkg, string outDir, string[]? includes, CancellationToken ct)
	{
		ProcessStartInfo processStartInfo = new ProcessStartInfo(sevenZip)
		{
			RedirectStandardError = true,
			RedirectStandardOutput = true,
			UseShellExecute = false,
			CreateNoWindow = true
		};
		processStartInfo.ArgumentList.Add("x");
		processStartInfo.ArgumentList.Add("-y");
		processStartInfo.ArgumentList.Add("-o" + outDir);
		processStartInfo.ArgumentList.Add(pkg);
		if (includes != null)
		{
			foreach (string inc in includes)
			{
				processStartInfo.ArgumentList.Add(inc);
			}
		}
		using Process proc = Process.Start(processStartInfo) ?? throw new InvalidOperationException("无法启动 7z 解压进程");
		Task<string> outTask = proc.StandardOutput.ReadToEndAsync(ct);
		Task<string> errTask = proc.StandardError.ReadToEndAsync(ct);
		string o = await outTask;
		string e = await errTask;
		await proc.WaitForExitAsync(ct);
		if (proc.ExitCode != 0)
		{
			throw new InvalidOperationException($"7z exit={proc.ExitCode} {o} {e}");
		}
	}

	internal static async Task EnsureArchiveEntriesSafeAsync(string sevenZip, string pkg, CancellationToken ct)
	{
		foreach (string entry in await ListArchiveAsync(sevenZip, pkg, ct))
		{
			if (entry.Length == 0 || ArchiveSafety.IsSafeEntryPath(entry))
			{
				continue;
			}
			throw new InvalidDataException("资源包内出现非法路径，已拒绝解压：" + entry);
		}
	}

	private static async Task<List<string>> ListArchiveAsync(string sevenZip, string pkg, CancellationToken ct)
	{
		ProcessStartInfo psi = new ProcessStartInfo(sevenZip)
		{
			RedirectStandardError = true,
			RedirectStandardOutput = true,
			UseShellExecute = false,
			CreateNoWindow = true
		};
		psi.ArgumentList.Add("l");
		psi.ArgumentList.Add("-slt");
		psi.ArgumentList.Add(pkg);
		using Process proc = Process.Start(psi) ?? throw new InvalidOperationException("无法启动 7z 列表进程");
		Task<string> outTask = proc.StandardOutput.ReadToEndAsync(ct);
		Task<string> errTask = proc.StandardError.ReadToEndAsync(ct);
		string o = await outTask;
		string e = await errTask;
		await proc.WaitForExitAsync(ct);
		if (proc.ExitCode != 0)
		{
			throw new InvalidOperationException($"7z l exit={proc.ExitCode} {e}");
		}
		List<string> list = new List<string>();
		bool inEntries = false;
		bool sawSeparator = false;
		string[] array = o.Split('\n');
		foreach (string raw in array)
		{
			string text = raw.TrimEnd('\r');
			if (!inEntries)
			{
				if (text.StartsWith("----------", StringComparison.Ordinal))
				{
					inEntries = true;
					sawSeparator = true;
				}
			}
			else if (text.StartsWith("Path = ", StringComparison.Ordinal))
			{
				string path = text.Substring(7).Trim();
				if (path.Length > 0)
				{
					list.Add(path);
				}
			}
		}
		if (!sawSeparator)
		{
			throw new InvalidOperationException("无法解析 7z 条目列表（未找到条目分隔线），已停止解压");
		}
		return list;
	}

	private static string? ResolveDragonCoreTarget()
	{
		try
		{
			string remembered = SettingsManager.Instance.DragonCoreTargetDir;
			if (!string.IsNullOrWhiteSpace(remembered) && Directory.Exists(remembered))
			{
				return remembered;
			}
			string rememberedPcl = SettingsManager.Instance.PclClientRootDir;
			if (!string.IsNullOrWhiteSpace(rememberedPcl) && string.Equals(Path.GetFileName(rememberedPcl.TrimEnd(Path.DirectorySeparatorChar)), "DragonCore", StringComparison.OrdinalIgnoreCase) && Directory.Exists(rememberedPcl))
			{
				return rememberedPcl;
			}
			return DragonCoreTrimService.DefaultCandidateDirs().FirstOrDefault();
		}
		catch
		{
			return null;
		}
	}

	public static string? GetDragonCoreTargetForUi()
	{
		return ResolveDragonCoreTarget();
	}

	public static string? NormalizePclPick(string picked, Action<string>? log = null)
	{
		try
		{
			string full = Path.GetFullPath(picked);
			string name = Path.GetFileName(full.TrimEnd(Path.DirectorySeparatorChar));
			if (string.Equals(name, "DragonCore", StringComparison.OrdinalIgnoreCase) && Directory.Exists(full))
			{
				try
				{
					SettingsManager.Instance.DragonCoreTargetDir = full;
					SettingsManager.Save(SettingsManager.Instance);
					log?.Invoke("[浏览] 所选 DragonCore 已记为元素之诗裁剪目标：" + full);
				}
				catch
				{
				}
				string text = Path.GetDirectoryName(full);
				while (text != null && !string.Equals(Path.GetFileName(text), "versions", StringComparison.OrdinalIgnoreCase))
				{
					text = Path.GetDirectoryName(text);
				}
				if (text != null)
				{
					return PickInstanceFromVersions(text, log);
				}
				log?.Invoke("[浏览] DragonCore 上层没有 versions 目录，未推导出失落实例");
				return null;
			}
			if (Directory.Exists(Path.Combine(full, "mods")) || Directory.Exists(Path.Combine(full, "config")) || Directory.Exists(Path.Combine(full, "resourcepacks")))
			{
				return full;
			}
			string text2 = null;
			if (string.Equals(name, "versions", StringComparison.OrdinalIgnoreCase))
			{
				text2 = full;
			}
			else if (Directory.Exists(Path.Combine(full, "versions")))
			{
				text2 = Path.Combine(full, "versions");
			}
			else if (Directory.Exists(Path.Combine(full, ".minecraft", "versions")))
			{
				text2 = Path.Combine(full, ".minecraft", "versions");
			}
			if (text2 != null)
			{
				return PickInstanceFromVersions(text2, log);
			}
			return null;
		}
		catch
		{
			return null;
		}
	}

	private static string? PickInstanceFromVersions(string versionsDir, Action<string>? log = null)
	{
		string text = null;
		string text2 = null;
		foreach (string item in Directory.EnumerateDirectories(versionsDir))
		{
			string fileName = Path.GetFileName(item);
			if (fileName.IndexOf("元素芝士", StringComparison.Ordinal) >= 0)
			{
				continue;
			}
			if (!Directory.Exists(Path.Combine(item, "mods")) && !Directory.Exists(Path.Combine(item, "config")) && !Directory.Exists(Path.Combine(item, "resourcepacks")))
			{
				text = text ?? item;
				continue;
			}
			if (fileName.IndexOf("失落", StringComparison.Ordinal) >= 0)
			{
				log?.Invoke("[浏览] versions 下识别出失落实例：" + item);
				return item;
			}
			text2 = text2 ?? item;
		}
		return text2 ?? text;
	}

	public static string? ResolvePclClientRoot()
	{
		try
		{
			string remembered = SettingsManager.Instance.PclClientRootDir;
			if (!string.IsNullOrWhiteSpace(remembered) && Directory.Exists(remembered))
			{
				return remembered;
			}
			string fallback = null;
			foreach (string mcRoot in PclLocator.GetMinecraftRoots())
			{
				string versionsDir = Path.Combine(mcRoot, "versions");
				if (!Directory.Exists(versionsDir))
				{
					continue;
				}
				string firstVersion = null;
				foreach (string item in Directory.EnumerateDirectories(versionsDir))
				{
					string fileName = Path.GetFileName(item);
					if (fileName.IndexOf("元素芝士", StringComparison.Ordinal) >= 0)
					{
						continue;
					}
					bool flag = Directory.Exists(Path.Combine(item, "mods"));
					bool flag2 = Directory.Exists(Path.Combine(item, "config"));
					if (!flag && !flag2)
					{
						firstVersion = firstVersion ?? item;
						continue;
					}
					if (fileName.IndexOf("失落", StringComparison.Ordinal) >= 0)
					{
						return item;
					}
					fallback = fallback ?? item;
				}
				if (fallback == null && (Directory.Exists(Path.Combine(mcRoot, "mods")) || Directory.Exists(Path.Combine(mcRoot, "config"))))
				{
					fallback = mcRoot;
				}
				if (fallback == null)
				{
					fallback = firstVersion;
				}
			}
			return fallback;
		}
		catch
		{
			return null;
		}
	}

	private static List<string> FindDragonCoreDirs(string root)
	{
		List<string> list = new List<string>();
		try
		{
			foreach (string item in Directory.EnumerateDirectories(root))
			{
				if (item.EndsWith("DragonCore", StringComparison.OrdinalIgnoreCase))
				{
					list.Add(item);
				}
				else
				{
					list.AddRange(FindDragonCoreDirs(item));
				}
			}
		}
		catch
		{
		}
		return list;
	}

	private static List<(string SrcFile, string RelPath)> MergeChangedTree(string src, string dst)
	{
		List<(string, string)> list = new List<(string, string)>();
		Directory.CreateDirectory(dst);
		foreach (string item in Directory.EnumerateFiles(src, "*", SearchOption.AllDirectories))
		{
			string relPath = Path.GetRelativePath(src, item);
			string text2 = Path.Combine(dst, relPath);
			Directory.CreateDirectory(Path.GetDirectoryName(text2));
			FileInfo fileInfo = new FileInfo(item);
			FileInfo fileInfo2 = new FileInfo(text2);
			if (!fileInfo2.Exists)
			{
				File.Copy(item, text2, overwrite: true);
				list.Add((item, relPath));
			}
			else if (fileInfo2.Length != fileInfo.Length || !string.Equals(Md5File(text2), Md5File(item), StringComparison.OrdinalIgnoreCase))
			{
				File.Copy(item, text2, overwrite: true);
				list.Add((item, relPath));
			}
		}
		return list;
	}

	private static int MoveRedundantToBackup(string dragonTarget, HashSet<string> pkgRel, Action<string> log)
	{
		List<string> list = (from f in Directory.EnumerateFiles(dragonTarget, "*", SearchOption.AllDirectories)
			select Path.GetRelativePath(dragonTarget, f) into rel
			where !pkgRel.Contains(rel)
			select rel).ToList();
		if (list.Count == 0)
		{
			return 0;
		}
		string text = Path.Combine(Directory.GetParent(dragonTarget).FullName, "DragonCore_冗余备份_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
		foreach (string relPath in list)
		{
			string text2 = Path.Combine(text, relPath);
			Directory.CreateDirectory(Path.GetDirectoryName(text2));
			File.Move(Path.Combine(dragonTarget, relPath), text2);
		}
		L(log, $"冗余清理：{list.Count} 个最新包里已不存在的旧文件移入备份目录（可回滚）：{text}");
		CleanupHelper.PurgeRedundantBackups(Directory.GetParent(dragonTarget).FullName, SettingsManager.Instance.RedundantBackupKeepDays, log);
		return list.Count;
	}

	private static void ExportIncrementalZipToDesktop(List<(string SrcFile, string RelPath)> changed, string pkg, Action<string> log)
	{
		try
		{
			if (changed.Count == 0)
			{
				L(log, "本次无新增/变更文件，跳过增量包导出");
				return;
			}
			Match match = Regex.Match(Path.GetFileName(pkg), "_v(\\d+)_");
			string text = ((match.Success && match.Groups[1].Success) ? ("_v" + match.Groups[1].Value) : "");
			string desktopPath = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
			string path = Path.Combine(desktopPath, "元素之诗_DragonCore增量" + text + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".zip");
			string text2 = Path.Combine(Path.GetTempPath(), "mhyunbox_dragoncore_export_" + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(text2);
			try
			{
				foreach (var item in changed)
				{
					string text3 = Path.Combine(text2, "DragonCore", item.RelPath);
					Directory.CreateDirectory(Path.GetDirectoryName(text3));
					File.Copy(item.SrcFile, text3, overwrite: true);
				}
				File.WriteAllText(Path.Combine(text2, "_mhy_incremental_manifest.json"), JsonSerializer.Serialize(new
				{
					generated = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
					files = changed.Count,
					bytes = changed.Sum(((string SrcFile, string RelPath) c) => new FileInfo(c.SrcFile).Length),
					usage = "用法一：解压本 zip 得到 DragonCore 文件夹，直接拖进资源包文件夹（resourcepacks）里；用法二：用 MhyUnBox 的「合并增量包」功能解压覆盖进已有 DragonCore 目录"
				}, new JsonSerializerOptions
				{
					WriteIndented = true
				}));
				string text4 = path + ".tmp";
				if (File.Exists(text4))
				{
					File.Delete(text4);
				}
				ZipFile.CreateFromDirectory(text2, text4, CompressionLevel.Optimal, includeBaseDirectory: false);
				if (File.Exists(path))
				{
					File.Delete(path);
				}
				File.Move(text4, path);
				L(log, $"增量资源包已导出到桌面：{path}（{changed.Count} 个文件，可发给其他用户合并）");
			}
			finally
			{
				try
				{
					Directory.Delete(text2, recursive: true);
				}
				catch
				{
				}
			}
		}
		catch (Exception ex)
		{
			L(log, "增量包导出失败（不影响本次更新）: " + ex.Message);
		}
	}

	private static async Task<bool> TryElementPoetryTrimAsync(string sevenZip, string pkg, string work, string dragonTarget, string neteaseMc, Action<string> log, CancellationToken ct)
	{
		try
		{
			L(log, "元素之诗：进入 DragonCore 裁剪更新路径（只合并模型贴图，跳过 800MB 全量合并）");
			List<string> entries = await ListArchiveAsync(sevenZip, pkg, ct);
			if (!entries.Any((string e) => e.IndexOf("DragonCore", StringComparison.OrdinalIgnoreCase) >= 0))
			{
				L(log, "包内未发现 DragonCore 条目");
				return false;
			}
			string text = Path.Combine(work, "stage_dragon");
			if (Directory.Exists(text))
			{
				Directory.Delete(text, recursive: true);
			}
			Directory.CreateDirectory(text);
			List<string> dragonMasks = new List<string>();
			foreach (string entry in entries)
			{
				string entryPath = entry.Replace('/', '\\');
				if (entryPath.StartsWith("DragonCore", StringComparison.OrdinalIgnoreCase) && (entryPath.Length == 10 || entryPath[10] == '\\'))
				{
					dragonMasks.Add("DragonCore\\*");
					continue;
				}
				int idx = entryPath.IndexOf("\\DragonCore", StringComparison.OrdinalIgnoreCase);
				while (idx >= 0)
				{
					int end = idx + "\\DragonCore".Length;
					if (end == entryPath.Length || entryPath[end] == '\\')
					{
						dragonMasks.Add(entryPath.Substring(0, end) + "\\*");
						break;
					}
					idx = entryPath.IndexOf("\\DragonCore", end, StringComparison.OrdinalIgnoreCase);
				}
			}
			string[] includes = dragonMasks.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
			if (includes.Length == 0)
			{
				L(log, "包内未发现 DragonCore 目录前缀，回退全量合并");
				return false;
			}
			L(log, $"只提取包内 DragonCore 部分（{includes.Length} 个前缀掩码）…");
			await ExtractAsync(sevenZip, pkg, text, includes, ct);
			List<(string SrcFile, string RelPath)> changed = new List<(string, string)>();
			List<string> list2 = FindDragonCoreDirs(text).ToList();
			if (list2.Count == 0)
			{
				L(log, "DragonCore 通配提取未产出目录，回退全量合并");
				return false;
			}
			HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			string[] array = list2.ToArray();
			string[] array2 = array;
			foreach (string text2 in array2)
			{
				changed.AddRange(MergeChangedTree(text2, dragonTarget));
				foreach (string item in Directory.EnumerateFiles(text2, "*", SearchOption.AllDirectories))
				{
					hashSet.Add(Path.GetRelativePath(text2, item));
				}
			}
			L(log, $"DragonCore 裁剪合并完成：{changed.Count} 个新增/变更文件 → {dragonTarget}（进服后 O+P 重新加载模型生效）");
			try
			{
				MoveRedundantToBackup(dragonTarget, hashSet, log);
			}
			catch (Exception ex)
			{
				L(log, "冗余清理失败（不影响更新）: " + ex.Message);
			}
			ExportIncrementalZipToDesktop(changed, pkg, log);
			string text3 = Path.Combine(work, "stage_rest");
			string[] array3 = new string[7] { "mods", "config", "scripts", "server-resource-packs", "shaderpacks", "particles", "structures" };
			string[] array4 = array3;
			string[] array5 = array4;
			foreach (string text4 in array5)
			{
				if (!entries.Any((string e) => e.Equals(text4, StringComparison.OrdinalIgnoreCase) || e.StartsWith(text4 + "\\", StringComparison.OrdinalIgnoreCase)))
				{
					continue;
				}
				if (Directory.Exists(text3))
				{
					Directory.Delete(text3, recursive: true);
				}
				Directory.CreateDirectory(text3);
				try
				{
					await ExtractAsync(sevenZip, pkg, text3, new string[2]
					{
						text4,
						text4 + "\\*"
					}, ct);
					string text5 = FindDir(text3, text4, 0);
					if (text5 != null)
					{
						int num3 = MergeCopy(text5, Path.Combine(neteaseMc, text4), neteaseMc, work, "trim");
						L(log, $"  {text4}: {num3} files → 网易实例");
					}
				}
				catch (Exception ex2)
				{
					L(log, "  " + text4 + " 提取失败（不影响贴图更新）: " + ex2.Message);
				}
			}
			return true;
		}
		catch (OperationCanceledException)
		{
			throw;
		}
		catch (Exception ex4)
		{
			Exception ex5 = ex4;
			L(log, "裁剪路径异常: " + ex5.GetType().Name + ": " + ex5.Message);
			return false;
		}
	}

	private static List<(string, string)> MergeDirs(string stage, string destMc, string hash)
	{
		string[] array = new string[8] { "mods", "resourcepacks", "config", "scripts", "server-resource-packs", "shaderpacks", "particles", "structures" };
		List<(string, string)> list = new List<(string, string)>();
		HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		string[] array2 = array;
		string[] array3 = array2;
		string[] array4 = array3;
		foreach (string text in array4)
		{
			string text2 = FindDir(stage, text, 0);
			if (text2 != null && hashSet.Add(Path.GetFileName(text2)))
			{
				list.Add((text2, Path.Combine(destMc, text)));
			}
		}
		return list;
	}

	private static string? FindDir(string root, string name, int depth)
	{
		if (depth > 4 || !Directory.Exists(root))
		{
			return null;
		}
		string text = Path.Combine(root, name);
		if (Directory.Exists(text) && Path.GetFileName(text).Equals(name, StringComparison.OrdinalIgnoreCase))
		{
			return text;
		}
		foreach (string item in Directory.EnumerateDirectories(root))
		{
			string text2 = FindDir(item, name, depth + 1);
			if (text2 != null)
			{
				return text2;
			}
		}
		return null;
	}

	private static int MergeCopy(string src, string dst, string target, string work, string hash)
	{
		int num = 0;
		if (!Directory.Exists(src))
		{
			return 0;
		}
		Directory.CreateDirectory(dst);
		string text = Path.Combine(target, ".mhyunbox_respkg_bak_" + hash);
		Directory.CreateDirectory(text);
		foreach (string item in Directory.EnumerateFiles(src, "*", SearchOption.AllDirectories))
		{
			string relativePath = Path.GetRelativePath(src, item);
			string text2 = Path.Combine(dst, relativePath);
			Directory.CreateDirectory(Path.GetDirectoryName(text2));
			if (File.Exists(text2))
			{
				string text3 = Path.Combine(text, relativePath);
				Directory.CreateDirectory(Path.GetDirectoryName(text3));
				File.Copy(text2, text3, overwrite: true);
			}
			File.Copy(item, text2, overwrite: true);
			num++;
		}
		return num;
	}

	private static int MergeLoose(string stage, string destMc, string hash)
	{
		int num = 0;
		string[] array = new string[2]
		{
			stage,
			Path.Combine(stage, ".minecraft")
		};
		string[] array2 = array;
		string[] array3 = array2;
		foreach (string path in array3)
		{
			if (!Directory.Exists(path))
			{
				continue;
			}
			foreach (string item in Directory.EnumerateFiles(path))
			{
				string fileName = Path.GetFileName(item);
				string text = Path.Combine(destMc, fileName);
				if (fileName.Equals("options.txt", StringComparison.OrdinalIgnoreCase) || fileName.Equals("optionsof.txt", StringComparison.OrdinalIgnoreCase) || fileName.EndsWith(".dat", StringComparison.OrdinalIgnoreCase) || fileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || fileName.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) || fileName.EndsWith(".cfg", StringComparison.OrdinalIgnoreCase))
				{
					if (File.Exists(text))
					{
						string text2 = Path.Combine(destMc, ".mhyunbox_respkg_bak_" + hash);
						Directory.CreateDirectory(text2);
						File.Copy(text, Path.Combine(text2, fileName), overwrite: true);
					}
					File.Copy(item, text, overwrite: true);
					num++;
				}
			}
		}
		return num;
	}

	private static void WriteSnapshot(string instanceMc, string packageName)
	{
		string directoryName = Path.GetDirectoryName(instanceMc);
		if (directoryName != null)
		{
			string text = Path.Combine(Path.GetTempPath(), "mhyunbox_respkg", Path.GetFileName(directoryName), packageName);
			if (File.Exists(text))
			{
				FileInfo fileInfo = new FileInfo(text);
				var value = new
				{
					md5 = Md5File(text),
					size = fileInfo.Length
				};
				File.WriteAllText(Path.Combine(directoryName, Path.GetFileName(directoryName) + ".json"), JsonSerializer.Serialize(value, new JsonSerializerOptions
				{
					WriteIndented = true
				}));
			}
		}
	}

	private static string Md5File(string path)
	{
		using MD5 mD = MD5.Create();
		using FileStream inputStream = File.OpenRead(path);
		return Convert.ToHexString(mD.ComputeHash(inputStream)).ToLowerInvariant();
	}
}
