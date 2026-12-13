using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace MhyunBox.Services;

public static class DragonCoreTrimService
{
	public sealed class TrimProgress
	{
		public string Phase = "";

		public int Done;

		public int Total;

		public string CurrentFile = "";
	}

	public sealed class TrimResult
	{
		public bool Success;

		public string Error = "";

		public int BaselineFiles;

		public int CurrentFiles;

		public int Added;

		public int Changed;

		public long AddedBytes;

		public List<string> Samples = new List<string>();

		public string OutputZip = "";

		public TimeSpan Elapsed;
	}

	public sealed class MergeResult
	{
		public bool Success;

		public string Error = "";

		public int Extracted;

		public string TargetDir = "";
	}

	private static readonly ConcurrentDictionary<string, byte> TempDirs = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);

	public static string OutputDir => Path.Combine(AppContext.BaseDirectory, "DragonCorePacks");

	public static List<string> DefaultCandidateDirs()
	{
		List<string> list = new List<string>();
		string[] array = new string[3] { "E:", "G:", "D:" };
		string[] array2 = array;
		foreach (string text in array2)
		{
			string text2 = text + "\\PCL\\.minecraft\\versions\\元素芝士？启动！\\resourcepacks\\DragonCore";
			if (Directory.Exists(text2))
			{
				list.Add(text2);
			}
		}
		try
		{
			string best = null;
			foreach (string mcRoot in PclLocator.GetMinecraftRoots())
			{
				string versionsDir = Path.Combine(mcRoot, "versions");
				if (!Directory.Exists(versionsDir))
				{
					continue;
				}
				foreach (string item in Directory.EnumerateDirectories(versionsDir))
				{
					string candidate = Path.Combine(item, "resourcepacks", "DragonCore");
					if (Directory.Exists(candidate))
					{
						if (Path.GetFileName(item).IndexOf("元素芝士", StringComparison.Ordinal) >= 0)
						{
							best = candidate;
							break;
						}
						best = best ?? candidate;
					}
				}
				if (best == null)
				{
					continue;
				}
				break;
			}
			if (best != null && !list.Contains(best, StringComparer.OrdinalIgnoreCase))
			{
				list.Add(best);
			}
		}
		catch
		{
		}
		return list;
	}

	public static async Task<TrimResult> TrimAsync(string baselineDir, string currentDir, string? outputZipPath, Action<TrimProgress>? progress, CancellationToken ct)
	{
		TrimResult trimResult = new TrimResult();
		Stopwatch stopwatch = Stopwatch.StartNew();
		try
		{
			baselineDir = Path.GetFullPath(baselineDir);
			currentDir = Path.GetFullPath(currentDir);
			if (!Directory.Exists(baselineDir))
			{
				throw new DirectoryNotFoundException("基准包目录不存在：" + baselineDir);
			}
			if (!Directory.Exists(currentDir))
			{
				throw new DirectoryNotFoundException("当前包目录不存在：" + currentDir);
			}
			if (string.Equals(baselineDir.TrimEnd('\\'), currentDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
			{
				throw new InvalidOperationException("基准包与当前包不能是同一个目录");
			}
			Report(progress, "扫描基准包文件…", 0, 0, "");
			Dictionary<string, string> dictionary = await Task.Run(() => HashTree(baselineDir, progress, "基准包", ct), ct);
			trimResult.BaselineFiles = dictionary.Count;
			Report(progress, "扫描当前包并对比…", 0, 0, "");
			Dictionary<string, string> dictionary2 = await Task.Run(() => HashTree(currentDir, progress, "当前包", ct), ct);
			trimResult.CurrentFiles = dictionary2.Count;
			List<string> list = new List<string>();
			List<string> list2 = new List<string>();
			long num = 0L;
			foreach (KeyValuePair<string, string> item in dictionary2)
			{
				ct.ThrowIfCancellationRequested();
				if (!dictionary.TryGetValue(item.Key, out var value))
				{
					list.Add(item.Key);
				}
				else if (!string.Equals(value, item.Value, StringComparison.Ordinal))
				{
					list2.Add(item.Key);
				}
				value = null;
			}
			list.Sort(StringComparer.Ordinal);
			list2.Sort(StringComparer.Ordinal);
			trimResult.Added = list.Count;
			trimResult.Changed = list2.Count;
			using (List<string>.Enumerator enumerator2 = list.GetEnumerator())
			{
				while (enumerator2.MoveNext())
				{
					num += new FileInfo(Path.Combine(path2: enumerator2.Current, path1: currentDir)).Length;
				}
			}
			using (List<string>.Enumerator enumerator3 = list2.GetEnumerator())
			{
				while (enumerator3.MoveNext())
				{
					num += new FileInfo(Path.Combine(path2: enumerator3.Current, path1: currentDir)).Length;
				}
			}
			trimResult.AddedBytes = num;
			if (list.Count == 0 && list2.Count == 0)
			{
				throw new InvalidOperationException("对比完成：没有发现任何新增或变更的文件，无需生成增量包。");
			}
			trimResult.Samples = list.Concat(list2).Take(30).ToList();
			string text = outputZipPath;
			if (string.IsNullOrWhiteSpace(text))
			{
				Directory.CreateDirectory(OutputDir);
				text = Path.Combine(OutputDir, "DragonCore_增量_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".zip");
			}
			Report(progress, "打包增量文件…", 0, list.Count + list2.Count, "");
			string text2 = Path.Combine(Path.GetTempPath(), "mhyunbox_dragoncore_trim_" + Guid.NewGuid().ToString("N"));
			try
			{
				Directory.CreateDirectory(text2);
				int num2 = 0;
				int total = list.Count + list2.Count;
				foreach (string item4 in list.Concat(list2))
				{
					ct.ThrowIfCancellationRequested();
					string text3 = Path.Combine(currentDir, item4);
					string text4 = Path.Combine(text2, "DragonCore", item4);
					Directory.CreateDirectory(Path.GetDirectoryName(text4));
					File.Copy(text3, text4, overwrite: true);
					num2++;
					if (num2 % 50 == 0)
					{
						Report(progress, "打包增量文件…", num2, total, item4);
					}
				}
				File.WriteAllText(contents: JsonSerializer.Serialize(new
				{
					generated = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
					baseline = baselineDir,
					current = currentDir,
					baseline_files = trimResult.BaselineFiles,
					current_files = trimResult.CurrentFiles,
					added = trimResult.Added,
					changed = trimResult.Changed,
					bytes = trimResult.AddedBytes,
					usage = "用法一：解压本 zip 得到 DragonCore 文件夹，直接拖进资源包文件夹（resourcepacks）里；用法二：用 MhyUnBox 的「合并增量包」功能解压覆盖进已有 DragonCore 目录"
				}, new JsonSerializerOptions
				{
					WriteIndented = true
				}), path: Path.Combine(text2, "_mhy_incremental_manifest.json"));
				Report(progress, "压缩增量包…", 0, 0, "");
				string text5 = text + ".tmp";
				if (File.Exists(text5))
				{
					File.Delete(text5);
				}
				await Task.Run(() =>
				{
					ZipFile.CreateFromDirectory(text2, text5, CompressionLevel.Optimal, includeBaseDirectory: false);
				}, ct);
				if (File.Exists(text))
				{
					File.Delete(text);
				}
				File.Move(text5, text);
				trimResult.OutputZip = text;
				trimResult.Success = true;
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
		catch (OperationCanceledException)
		{
			trimResult.Error = "已取消";
		}
		catch (Exception ex2)
		{
			Exception ex3 = ex2;
			trimResult.Error = ex3.Message;
			LogHelper.LogError(ex3, "[DragonCore裁剪] 生成增量包失败");
		}
		stopwatch.Stop();
		trimResult.Elapsed = stopwatch.Elapsed;
		return trimResult;
	}

	private static Dictionary<string, string> HashTree(string rootDir, Action<TrimProgress>? progress, string label, CancellationToken ct)
	{
		Dictionary<string, string> dictionary = new Dictionary<string, string>(2048, StringComparer.Ordinal);
		List<string> list = Directory.EnumerateFiles(rootDir, "*", SearchOption.AllDirectories).ToList();
		int total = list.Count;
		int done = 0;
		object sync = new object();
		Parallel.ForEach(list, new ParallelOptions
		{
			CancellationToken = ct,
			MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount)
		}, (string file) =>
		{
			ct.ThrowIfCancellationRequested();
			string text = Path.GetRelativePath(rootDir, file).Replace('/', '\\');
			string value = Sha256(file);
			lock (sync)
			{
				dictionary[text] = value;
				done++;
				if (done % 200 == 0)
				{
					Report(progress, "扫描" + label + "并计算哈希…", done, total, text);
				}
			}
		});
		Report(progress, "扫描" + label + "完成", total, total, "");
		return dictionary;
	}

	private static string Sha256(string file)
	{
		FileStream fileStream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1048576, FileOptions.SequentialScan);
		try
		{
			using SHA256 sHA = SHA256.Create();
			return Convert.ToHexString(sHA.ComputeHash(fileStream));
		}
		finally
		{
			fileStream.Dispose();
		}
	}

	public static async Task<MergeResult> MergeAsync(string zipPath, string dragonCoreDir, CancellationToken ct)
	{
		MergeResult mergeResult = new MergeResult();
		try
		{
			if (!File.Exists(zipPath))
			{
				throw new FileNotFoundException("增量包不存在：" + zipPath);
			}
			if (!Directory.Exists(dragonCoreDir))
			{
				throw new DirectoryNotFoundException("DragonCore 目录不存在：" + dragonCoreDir);
			}
			int count = 0;
			long declaredBytes = 0L;
			await Task.Run(() =>
			{
				using ZipArchive zipArchive = ZipFile.OpenRead(zipPath);
				foreach (ZipArchiveEntry current in zipArchive.Entries)
				{
					if (!string.IsNullOrEmpty(current.Name))
					{
						string text = NormalizeMergeEntryName(current.FullName);
						if (text != null)
						{
							declaredBytes += current.Length;
							if (declaredBytes > 17179869184L)
							{
								throw new InvalidDataException("增量包解压后超过安全上限（疑似压缩炸弹）");
							}
							count++;
						}
					}
				}
			}, ct);
			if (count == 0)
			{
				throw new InvalidDataException("这个 zip 里没有可合并的资源文件（只有目录或说明清单），请确认选的是 DragonCore 增量包");
			}
			await Task.Run(() =>
			{
				long total = 0L;
				using ZipArchive zipArchive = ZipFile.OpenRead(zipPath);
				foreach (ZipArchiveEntry current in zipArchive.Entries)
				{
					if (!string.IsNullOrEmpty(current.Name))
					{
						string text = NormalizeMergeEntryName(current.FullName);
						if (text != null)
						{
							string safeDestination = ArchiveSafety.GetSafeDestination(dragonCoreDir, text);
							Directory.CreateDirectory(Path.GetDirectoryName(safeDestination));
							ArchiveSafety.ExtractEntry(current, safeDestination, overwrite: true, ref total);
						}
					}
				}
			}, ct);
			mergeResult.Extracted = count;
			mergeResult.TargetDir = dragonCoreDir;
			mergeResult.Success = true;
			LogHelper.Force("[DragonCore裁剪] 已合并增量包 " + Path.GetFileName(zipPath) + " => " + dragonCoreDir);
			CleanupHelper.RecycleIfEnabled(zipPath, (string m) =>
			{
				LogHelper.Force("[DragonCore裁剪] " + m);
			}, "已合并的增量包");
		}
		catch (Exception ex)
		{
			Exception ex2 = ex;
			mergeResult.Error = ex2.Message;
			LogHelper.LogError(ex2, "[DragonCore裁剪] 合并增量包失败");
		}
		return mergeResult;
	}

	private static string? NormalizeMergeEntryName(string fullName)
	{
		string rel = fullName.Replace('/', '\\');
		if (rel.StartsWith("DragonCore\\", StringComparison.OrdinalIgnoreCase))
		{
			rel = rel.Substring("DragonCore\\".Length);
		}
		if (string.IsNullOrWhiteSpace(rel))
		{
			return null;
		}
		if (string.Equals(rel, "_mhy_incremental_manifest.json", StringComparison.OrdinalIgnoreCase))
		{
			return null;
		}
		if (!ArchiveSafety.IsSafeEntryPath(rel))
		{
			throw new InvalidDataException("zip 内出现非法路径：" + fullName);
		}
		return rel;
	}

	private static void Report(Action<TrimProgress>? progress, string phase, int done, int total, string currentFile)
	{
		if (progress == null)
		{
			return;
		}
		try
		{
			progress(new TrimProgress
			{
				Phase = phase,
				Done = done,
				Total = total,
				CurrentFile = currentFile
			});
		}
		catch
		{
		}
	}

	public static bool LooksLikeDragonCoreDir(string dir)
	{
		try
		{
			if (!Directory.Exists(dir))
			{
				return false;
			}
			string[] markers = new string[3] { "gui", "models", "sound" };
			if (markers.Any((string m) => Directory.Exists(Path.Combine(dir, m))))
			{
				return true;
			}
			return Directory.EnumerateFiles(dir, "*.data", SearchOption.TopDirectoryOnly).Any();
		}
		catch
		{
			return false;
		}
	}

	public static async Task<string?> ResolvePackDirAsync(string? selected, Action<TrimProgress>? progress = null)
	{
		if (string.IsNullOrWhiteSpace(selected))
		{
			return null;
		}
		selected = selected.Trim().Trim('"');
		if (File.Exists(selected) && IsArchivePath(selected))
		{
			string tempDir = Path.Combine(Path.GetTempPath(), "MhyDragonTrim_" + Guid.NewGuid().ToString("N").Substring(0, 8));
			try
			{
				Directory.CreateDirectory(tempDir);
				TempDirs[tempDir] = 0;
				progress?.Invoke(new TrimProgress
				{
					Phase = "解压新包（zip / 7z / 自解压 exe）…"
				});
				if (string.Equals(Path.GetExtension(selected), ".zip", StringComparison.OrdinalIgnoreCase))
				{
					ArchiveSafety.ExtractZipToDirectory(selected, tempDir, overwrite: true);
				}
				else
				{
					string sevenZip = ClientUpdater.Resolve7z();
					if (ClientUpdater.IsLimited7zr(sevenZip) && !string.Equals(Path.GetExtension(selected), ".7z", StringComparison.OrdinalIgnoreCase))
					{
						throw new InvalidOperationException("当前只有内置 7zr.exe（仅支持 .7z），无法解压 " + Path.GetExtension(selected) + "：请安装完整版 7-Zip（或把 7z.exe 放到程序目录），也可以直接改用 .zip 包");
					}
					await ClientUpdater.EnsureArchiveEntriesSafeAsync(sevenZip, selected, CancellationToken.None);
					await ClientUpdater.ExtractAsync(sevenZip, selected, tempDir, null, CancellationToken.None);
				}
				if (LooksLikeDragonCoreDir(tempDir))
				{
					return tempDir;
				}
				string inner = Path.Combine(tempDir, "DragonCore");
				if (LooksLikeDragonCoreDir(inner))
				{
					return inner;
				}
				string nested = FindDragonCoreDir(tempDir, 4);
				if (nested != null)
				{
					return nested;
				}
				return tempDir;
			}
			catch (Exception ex)
			{
				Exception ex2 = ex;
				LogHelper.LogError(ex2, "[DragonCore裁剪] 解压所选资源包失败: " + Path.GetFileName(selected));
				CleanupTempDir(tempDir);
				return null;
			}
		}
		if (!Directory.Exists(selected))
		{
			return null;
		}
		if (LooksLikeDragonCoreDir(selected))
		{
			return selected;
		}
		string[] composed = new string[4]
		{
			Path.Combine(selected, "resourcepacks", "DragonCore"),
			Path.Combine(selected, ".minecraft", "resourcepacks", "DragonCore"),
			Path.Combine(selected, ".minecraft", "versions"),
			Path.Combine(selected, "versions")
		};
		string[] array = composed;
		foreach (string c in array)
		{
			if (LooksLikeDragonCoreDir(c))
			{
				return c;
			}
		}
		try
		{
			DirectoryInfo root = new DirectoryInfo(selected);
			foreach (DirectoryInfo l1 in root.EnumerateDirectories())
			{
				if (LooksLikeDragonCoreDir(Path.Combine(l1.FullName, "DragonCore")))
				{
					return Path.Combine(l1.FullName, "DragonCore");
				}
				if (LooksLikeDragonCoreDir(l1.FullName))
				{
					return l1.FullName;
				}
				foreach (DirectoryInfo l2 in SafeSubDirs(l1))
				{
					if (LooksLikeDragonCoreDir(Path.Combine(l2.FullName, "DragonCore")))
					{
						return Path.Combine(l2.FullName, "DragonCore");
					}
					if (LooksLikeDragonCoreDir(Path.Combine(l2.FullName, "resourcepacks", "DragonCore")))
					{
						return Path.Combine(l2.FullName, "resourcepacks", "DragonCore");
					}
				}
			}
		}
		catch
		{
		}
		return null;
	}

	public static bool IsArchivePath(string path)
	{
		string ext = Path.GetExtension(path);
		return string.Equals(ext, ".zip", StringComparison.OrdinalIgnoreCase) || string.Equals(ext, ".7z", StringComparison.OrdinalIgnoreCase) || string.Equals(ext, ".exe", StringComparison.OrdinalIgnoreCase);
	}

	private static string? FindDragonCoreDir(string root, int maxDepth)
	{
		try
		{
			if (maxDepth < 0)
			{
				return null;
			}
			foreach (string dir in Directory.EnumerateDirectories(root))
			{
				if (string.Equals(Path.GetFileName(dir), "DragonCore", StringComparison.OrdinalIgnoreCase) && LooksLikeDragonCoreDir(dir))
				{
					return dir;
				}
				string nested = FindDragonCoreDir(dir, maxDepth - 1);
				if (nested != null)
				{
					return nested;
				}
			}
		}
		catch
		{
		}
		return null;
	}

	private static IEnumerable<DirectoryInfo> SafeSubDirs(DirectoryInfo dir)
	{
		try
		{
			return dir.EnumerateDirectories();
		}
		catch
		{
			return Array.Empty<DirectoryInfo>();
		}
	}

	public static bool IsTempDir(string? dir)
	{
		if (string.IsNullOrWhiteSpace(dir))
		{
			return false;
		}
		try
		{
			string full = Path.GetFullPath(dir);
			foreach (string root in TempDirs.Keys)
			{
				string rootFull = Path.GetFullPath(root);
				if (string.Equals(full, rootFull, StringComparison.OrdinalIgnoreCase) || full.StartsWith(rootFull.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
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

	public static void CleanupTempDir(string? dir)
	{
		if (string.IsNullOrWhiteSpace(dir))
		{
			return;
		}
		try
		{
			string full = Path.GetFullPath(dir);
			foreach (string root in TempDirs.Keys)
			{
				string rootFull = Path.GetFullPath(root);
				string prefix = rootFull.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
				if (!string.Equals(full, rootFull, StringComparison.OrdinalIgnoreCase) && !full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
				{
					continue;
				}
				if (TempDirs.TryRemove(root, out var _) && Directory.Exists(rootFull))
				{
					Directory.Delete(rootFull, recursive: true);
				}
				return;
			}
			LogHelper.Debug("[DragonCore裁剪] 拒绝清理非本程序创建的临时目录: " + full);
		}
		catch
		{
		}
	}
}
