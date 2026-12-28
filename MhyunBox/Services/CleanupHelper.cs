using System;
using System.IO;
using System.Runtime.InteropServices;
using MhyunBox.Settings;

namespace MhyunBox.Services;

public static class CleanupHelper
{
	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct SHFILEOPSTRUCT
	{
		public nint hwnd;

		public uint wFunc;

		[MarshalAs(UnmanagedType.LPWStr)]
		public string pFrom;

		[MarshalAs(UnmanagedType.LPWStr)]
		public string pTo;

		public ushort fFlags;

		public int fAnyOperationsAborted;

		public nint hNameMappings;

		[MarshalAs(UnmanagedType.LPWStr)]
		public string lpszProgressTitle;
	}

	private const uint FO_DELETE = 3u;

	private const ushort FOF_SILENT = 4;

	private const ushort FOF_NOCONFIRMATION = 16;

	private const ushort FOF_ALLOWUNDO = 64;

	private const ushort FOF_NOERRORUI = 1024;

	public static bool Enabled => SettingsManager.Instance.AutoCleanupEnabled;

	[DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern int SHFileOperation(ref SHFILEOPSTRUCT lpFileOp);

	public static bool ToRecycleBin(string path)
	{
		try
		{
			if (string.IsNullOrWhiteSpace(path) || (!File.Exists(path) && !Directory.Exists(path)))
			{
				return false;
			}
			SHFILEOPSTRUCT lpFileOp = new SHFILEOPSTRUCT
			{
				wFunc = 3u,
				pFrom = Path.GetFullPath(path) + "\0\0",
				fFlags = 1108
			};
			return SHFileOperation(ref lpFileOp) == 0;
		}
		catch
		{
			return false;
		}
	}

	public static bool RecycleIfEnabled(string path, Action<string>? log, string what)
	{
		if (!Enabled)
		{
			log?.Invoke("[自动清理] 已保留" + what + "（如需自动清理，请在设置里开启「更新后自动清理」）；路径：" + path);
			return false;
		}
		return Recycle(path, log, what);
	}

	public static bool RecycleAfterInstall(string path, Action<string>? log)
	{
		if (!SettingsManager.Instance.AutoDeleteResPkgAfterInstall)
		{
			log?.Invoke("[自动清理] 已保留已安装的资源包（未勾选「安装完成后自动删除下载的资源包」）；路径：" + path);
			return false;
		}
		return Recycle(path, log, "已安装的资源包");
	}

	private static bool Recycle(string path, Action<string>? log, string what)
	{
		if (!ToRecycleBin(path))
		{
			log?.Invoke("[自动清理] 移入回收站失败，已保留" + what + "：" + path);
			return false;
		}
		log?.Invoke("[自动清理] 已移入回收站（可还原）：" + what + " —— " + path);
		return true;
	}

	public static void RemoveTempDir(string dir, Action<string>? log)
	{
		try
		{
			if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
			{
				Directory.Delete(dir, recursive: true);
				log?.Invoke("[清理] 已删除解压暂存目录：" + dir);
			}
		}
		catch (Exception ex)
		{
			log?.Invoke("[清理] 删除暂存目录失败（可忽略）：" + ex.Message);
		}
	}

	public static int PurgeRedundantBackups(string parentDir, int keepDays, Action<string>? log)
	{
		int num = 0;
		try
		{
			if (keepDays <= 0 || string.IsNullOrWhiteSpace(parentDir) || !Directory.Exists(parentDir))
			{
				return 0;
			}
			DateTime threshold = DateTime.Now.AddDays(-keepDays);
			foreach (string dir in Directory.EnumerateDirectories(parentDir, "DragonCore_冗余备份_*"))
			{
				try
				{
					DirectoryInfo directoryInfo = new DirectoryInfo(dir);
					if (!(directoryInfo.LastWriteTime >= threshold))
					{
						if (!Enabled)
						{
							log?.Invoke("[自动清理] 冗余备份已超期 " + keepDays + " 天：" + directoryInfo.Name + "（开启「更新后自动清理」后会自动移入回收站）");
						}
						else if (ToRecycleBin(dir))
						{
							num++;
							log?.Invoke("[自动清理] 冗余备份超期已移入回收站：" + directoryInfo.Name);
						}
					}
				}
				catch
				{
				}
			}
		}
		catch
		{
		}
		return num;
	}
}
