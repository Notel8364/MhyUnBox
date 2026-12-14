using System;
using System.Buffers;
using System.IO;
using System.IO.Compression;

namespace MhyunBox.Services;

internal static class ArchiveSafety
{
	internal const long MaxTotalExtractedBytes = 17179869184L;

	private const int CopyBufferSize = 1048576;

	internal static bool IsSafeEntryPath(string? name)
	{
		if (string.IsNullOrWhiteSpace(name))
		{
			return false;
		}
		string normalized = name.Replace('/', '\\');
		if (normalized.IndexOf('\0') >= 0)
		{
			return false;
		}
		if (normalized.StartsWith("\\", StringComparison.Ordinal) || normalized.IndexOf(':') >= 0 || Path.IsPathRooted(normalized))
		{
			return false;
		}
		string[] array = normalized.Split('\\');
		foreach (string segment in array)
		{
			if (segment == "..")
			{
				return false;
			}
		}
		return true;
	}

	internal static string GetSafeDestination(string rootDir, string entryName)
	{
		if (!IsSafeEntryPath(entryName))
		{
			throw new InvalidDataException("压缩包内出现非法路径：" + entryName);
		}
		string root = Path.GetFullPath(rootDir);
		string dest = Path.GetFullPath(Path.Combine(root, entryName.Replace('/', Path.DirectorySeparatorChar)));
		string prefix = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
		if (!dest.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
		{
			throw new InvalidDataException("压缩包内出现越界路径：" + entryName);
		}
		return dest;
	}

	internal static void ExtractZipToDirectory(string zipPath, string destDir, bool overwrite)
	{
		Directory.CreateDirectory(destDir);
		long total = 0L;
		using ZipArchive archive = ZipFile.OpenRead(zipPath);
		foreach (ZipArchiveEntry entry in archive.Entries)
		{
			if (!string.IsNullOrEmpty(entry.Name))
			{
				string destPath = GetSafeDestination(destDir, entry.FullName);
				Directory.CreateDirectory(Path.GetDirectoryName(destPath));
				ExtractEntry(entry, destPath, overwrite, ref total);
			}
		}
	}

	internal static void ExtractEntry(ZipArchiveEntry entry, string destPath, bool overwrite, ref long total)
	{
		using Stream input = entry.Open();
		using FileStream output = new FileStream(destPath, (!overwrite) ? FileMode.CreateNew : FileMode.Create, FileAccess.Write, FileShare.None, 81920, FileOptions.SequentialScan);
		byte[] buffer = ArrayPool<byte>.Shared.Rent(1048576);
		try
		{
			int read;
			while ((read = input.Read(buffer, 0, 1048576)) > 0)
			{
				total += read;
				if (total > 17179869184L)
				{
					throw new InvalidDataException("压缩包解压后超过安全上限 " + 17179869184L + "B（疑似压缩炸弹）");
				}
				output.Write(buffer, 0, read);
			}
		}
		finally
		{
			ArrayPool<byte>.Shared.Return(buffer);
		}
	}
}
