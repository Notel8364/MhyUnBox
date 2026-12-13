using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using MhyunBox.Services.BjdProxy;

namespace MhyunBox.Services;

public static class LogExporter
{
	private const string PayloadLogEntryDir = "布吉岛代理payload日志";

	public static string ExportToDesktop()
	{
		string logDir = Path.Combine(AppContext.BaseDirectory, "MhyUnBox_Logs");
		string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
		if (string.IsNullOrEmpty(desktop))
		{
			desktop = AppContext.BaseDirectory;
		}
		Directory.CreateDirectory(desktop);
		string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
		string zipPath = BuildUniquePath(desktop, "MhyUnBox_日志_" + stamp);
		try
		{
			LogHelper.FlushAndClose();
			DateTime cutoff = DateTime.Now.AddDays(-3.0);
			using ZipArchive zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);
			AddDirectory(zip, logDir, cutoff);
			AddPayloadLogs(zip, cutoff);
			AddText(zip, "环境信息.txt", BuildSummary());
		}
		catch (Exception ex)
		{
			try
			{
				if (File.Exists(zipPath))
				{
					File.Delete(zipPath);
				}
			}
			catch
			{
			}
			LogHelper.LogError(ex, "[日志导出] 导出失败");
			throw;
		}
		LogHelper.Force("[日志导出] 已导出问题日志: " + zipPath);
		return zipPath;
	}

	private static void AddDirectory(ZipArchive zip, string dir, DateTime cutoff)
	{
		if (!Directory.Exists(dir))
		{
			return;
		}
		foreach (FileInfo fi in from f in new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories)
			where f.LastWriteTime >= cutoff && IsWantedExtension(f.Extension)
			orderby f.FullName
			select f)
		{
			if (!fi.Name.StartsWith("server_list_cache", StringComparison.OrdinalIgnoreCase) && !fi.Name.StartsWith("discovered_servers", StringComparison.OrdinalIgnoreCase))
			{
				string rel;
				try
				{
					rel = Path.GetRelativePath(dir, fi.FullName);
				}
				catch
				{
					rel = fi.Name;
				}
				AddFileLockedSafe(zip, fi.FullName, rel);
			}
		}
	}

	private static void AddPayloadLogs(ZipArchive zip, DateTime cutoff)
	{
		foreach (FileInfo fi in BjdPayloadLog.RecentFiles(3))
		{
			if (!(fi.LastWriteTime < cutoff))
			{
				AddFileLockedSafe(zip, fi.FullName, "布吉岛代理payload日志/" + fi.Name);
			}
		}
	}

	private static void AddFileLockedSafe(ZipArchive zip, string sourcePath, string entryName)
	{
		try
		{
			using FileStream src = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
			ZipArchiveEntry entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
			using Stream dst = entry.Open();
			src.CopyTo(dst);
		}
		catch (Exception ex)
		{
			try
			{
				AddText(zip, entryName + ".读取失败.txt", sourcePath + Environment.NewLine + ex.GetType().Name + ": " + ex.Message + Environment.NewLine);
			}
			catch
			{
			}
		}
	}

	private static void AddText(ZipArchive zip, string entryName, string text)
	{
		ZipArchiveEntry entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
		using StreamWriter writer = new StreamWriter(entry.Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
		writer.Write(text);
	}

	private static bool IsWantedExtension(string ext)
	{
		return ext.Equals(".log", StringComparison.OrdinalIgnoreCase) || ext.Equals(".txt", StringComparison.OrdinalIgnoreCase) || ext.Equals(".json", StringComparison.OrdinalIgnoreCase);
	}

	private static string BuildUniquePath(string dir, string baseName)
	{
		string path = Path.Combine(dir, baseName + ".zip");
		int suffix = 2;
		while (File.Exists(path))
		{
			path = Path.Combine(dir, baseName + "_" + suffix + ".zip");
			suffix++;
			if (suffix > 99)
			{
				path = Path.Combine(dir, baseName + "_" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".zip");
				break;
			}
		}
		return path;
	}

	private static string BuildSummary()
	{
		StringBuilder sb = new StringBuilder();
		sb.AppendLine("程序版本: v11.0.7");
		sb.AppendLine("导出时间: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
		sb.AppendLine("系统: " + Environment.OSVersion.VersionString + " (" + (Environment.Is64BitProcess ? "x64" : "x86") + ")");
		sb.AppendLine("进程: pid " + Environment.ProcessId + "，程序目录 " + AppContext.BaseDirectory);
		sb.AppendLine("调试模式: " + (LogHelper.DebugEnabled ? "开启" : "关闭"));
		sb.AppendLine();
		sb.AppendLine("[布吉岛代理]");
		try
		{
			sb.AppendLine("状态: " + BjdProxyService.DescribeStatus());
			sb.AppendLine("最近结果: " + BjdProxyService.LastMessage);
			sb.AppendLine("主线程挂起: " + (BjdProxyService.IsGameFrozen ? "是（画面卡住，需 B 连端口恢复）" : "否"));
			sb.AppendLine("门禁 GameId: " + 4661334467366178884L + "（预设 布吉岛·新玩法上线）");
		}
		catch (Exception ex)
		{
			sb.AppendLine("状态读取失败: " + ex.Message);
		}
		sb.AppendLine();
		sb.AppendLine("[payload]");
		try
		{
			string payload = BjdInjector.ResolvePayloadPath(out var payloadDetail);
			sb.AppendLine(payloadDetail);
			if (payload != null)
			{
				FileInfo fi = new FileInfo(payload);
				sb.AppendLine("大小: " + fi.Length + " 字节");
				sb.AppendLine("SHA256: " + Sha256Of(payload));
			}
		}
		catch (Exception ex2)
		{
			sb.AppendLine("payload 解析失败: " + ex2.Message);
		}
		sb.AppendLine();
		sb.AppendLine("[payload 日志]");
		try
		{
			string path = BjdPayloadLog.CurrentPath;
			sb.AppendLine("目录: " + BjdPayloadLog.LogDir);
			sb.AppendLine("当前文件: " + (path ?? "（无）"));
			if (BjdPayloadLog.TryReadTail(40, out var tail))
			{
				sb.AppendLine("---- 末尾 40 行 ----");
				sb.AppendLine(tail);
			}
		}
		catch (Exception ex3)
		{
			sb.AppendLine("payload 日志读取失败: " + ex3.Message);
		}
		return sb.ToString();
	}

	private static string Sha256Of(string path)
	{
		try
		{
			using FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
			using SHA256 sha = SHA256.Create();
			return Convert.ToHexString(sha.ComputeHash(fs));
		}
		catch (Exception ex)
		{
			return "计算失败: " + ex.Message;
		}
	}
}
