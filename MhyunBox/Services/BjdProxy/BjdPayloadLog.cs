using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace MhyunBox.Services.BjdProxy;

public static class BjdPayloadLog
{
	private static readonly object Sync = new object();

	private static Thread? _thread;

	private static volatile bool _running;

	private static long _offset;

	private static long _baselineOffset;

	private static string _currentPath = "";

	private static int _mirroredLines;

	private static readonly string[] NoisePrefixes = new string[3] { "[C2S ", "[S2C ", "[VIEW] S2C" };

	private static long _noiseSkipped;

	private static long _noiseReported;

	private static DateTime _noiseLastReportUtc;

	private const int MaxForwardPerPump = 200;

	public static long FilteredPacketLines => Interlocked.Read(in _noiseSkipped);

	public static string LogDir
	{
		get
		{
			try
			{
				string env = Environment.GetEnvironmentVariable("WTFNEL_LOG_DIR");
				if (!string.IsNullOrWhiteSpace(env))
				{
					return env.Trim();
				}
			}
			catch
			{
			}
			return Path.Combine(Path.GetTempPath(), "WtfNel", "logs");
		}
	}

	public static string? CurrentPath
	{
		get
		{
			try
			{
				if (!Directory.Exists(LogDir))
				{
					return null;
				}
				FileInfo newest = null;
				foreach (FileInfo fi in new DirectoryInfo(LogDir).EnumerateFiles("proxy-*.log"))
				{
					if (newest == null || fi.LastWriteTimeUtc > newest.LastWriteTimeUtc)
					{
						newest = fi;
					}
				}
				return newest?.FullName;
			}
			catch
			{
				return null;
			}
		}
	}

	public static int MirroredLines => _mirroredLines;

	public static bool IsMirroring => _running;

	public static void MarkInjectionStart()
	{
		lock (Sync)
		{
			_currentPath = CurrentPath ?? "";
			_offset = 0L;
			_baselineOffset = 0L;
			if (!string.IsNullOrEmpty(_currentPath))
			{
				try
				{
					_offset = new FileInfo(_currentPath).Length;
				}
				catch
				{
					_offset = 0L;
				}
			}
			_baselineOffset = _offset;
			_mirroredLines = 0;
			Interlocked.Exchange(ref _noiseSkipped, 0L);
			Interlocked.Exchange(ref _noiseReported, 0L);
			_noiseLastReportUtc = DateTime.MinValue;
		}
	}

	public static void StartMirror()
	{
		lock (Sync)
		{
			if (!_running)
			{
				_running = true;
				_thread = new Thread(MirrorLoop)
				{
					IsBackground = true,
					Name = "BjdPayloadLogMirror"
				};
				_thread.Start();
			}
		}
	}

	public static void StopMirror()
	{
		Thread thread;
		lock (Sync)
		{
			_running = false;
			thread = _thread;
			_thread = null;
		}
		try
		{
			thread?.Join(TimeSpan.FromSeconds(2.0));
		}
		catch
		{
		}
	}

	public static void SetEnabled(bool enabled)
	{
		if (enabled)
		{
			StartMirror();
			LogHelper.Log("[布吉岛代理/payload] 日志目录: " + LogDir + "（当前文件: " + (CurrentPath ?? "暂无") + "）");
		}
		else
		{
			StopMirror();
		}
	}

	private static void MirrorLoop()
	{
		while (_running)
		{
			try
			{
				PumpOnce();
			}
			catch
			{
			}
			try
			{
				Thread.Sleep(700);
			}
			catch
			{
				break;
			}
		}
	}

	private static void PumpOnce()
	{
		string path = CurrentPath;
		if (string.IsNullOrEmpty(path))
		{
			return;
		}
		lock (Sync)
		{
			if (!string.Equals(path, _currentPath, StringComparison.OrdinalIgnoreCase))
			{
				_currentPath = path;
				_offset = 0L;
				LogHelper.Log("[布吉岛代理/payload] 跟踪新日志文件: " + path);
			}
		}
		long offset;
		string current;
		lock (Sync)
		{
			offset = _offset;
			current = _currentPath;
		}
		byte[] bytes;
		try
		{
			using FileStream fs = new FileStream(current, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
			long length = fs.Length;
			if (length < offset)
			{
				offset = 0L;
			}
			if (length == offset)
			{
				return;
			}
			fs.Seek(offset, SeekOrigin.Begin);
			int take = (int)Math.Min(262144L, length - offset);
			bytes = new byte[take];
			int read = fs.Read(bytes, 0, take);
			if (read <= 0)
			{
				return;
			}
			if (read != bytes.Length)
			{
				Array.Resize(ref bytes, read);
			}
		}
		catch
		{
			return;
		}
		lock (Sync)
		{
			_offset = offset + bytes.Length;
		}
		string text = Encoding.UTF8.GetString(bytes);
		if (text.Length == 0)
		{
			return;
		}
		int forwarded = 0;
		string[] array = text.Split('\n');
		foreach (string raw in array)
		{
			string line = raw.TrimEnd('\r');
			if (line.Length != 0)
			{
				if (IsPacketNoise(line))
				{
					Interlocked.Increment(ref _noiseSkipped);
				}
				else if (forwarded < 200)
				{
					forwarded++;
					Interlocked.Increment(ref _mirroredLines);
					LogHelper.Log("[布吉岛代理/payload] " + line);
				}
			}
		}
		MaybeReportNoise();
	}

	private static bool IsPacketNoise(string line)
	{
		string[] noisePrefixes = NoisePrefixes;
		foreach (string prefix in noisePrefixes)
		{
			if (line.StartsWith(prefix, StringComparison.Ordinal))
			{
				return true;
			}
		}
		return false;
	}

	private static void MaybeReportNoise()
	{
		long skipped = Interlocked.Read(in _noiseSkipped);
		if (skipped - _noiseReported >= 20)
		{
			DateTime now = DateTime.UtcNow;
			if (!((now - _noiseLastReportUtc).TotalSeconds < 5.0))
			{
				long delta = skipped - _noiseReported;
				_noiseReported = skipped;
				_noiseLastReportUtc = now;
				LogHelper.Log($"[布吉岛代理/payload] 已过滤 {delta} 行逐包日志（C2S/S2C 刷屏行；累计 {skipped} 行）。" + "原始逐包日志仍在 payload 日志文件里。");
			}
		}
	}

	public static bool WaitForMarker(string marker, TimeSpan timeout, out string matchedLine)
	{
		matchedLine = "";
		DateTime deadline = DateTime.UtcNow + timeout;
		while (DateTime.UtcNow < deadline)
		{
			string path = CurrentPath;
			if (!string.IsNullOrEmpty(path))
			{
				string tail = ReadFromBaseline(path);
				int idx = tail.LastIndexOf(marker, StringComparison.Ordinal);
				if (idx >= 0)
				{
					int lineStart = tail.LastIndexOf('\n', idx) + 1;
					int lineEnd = tail.IndexOf('\n', idx);
					matchedLine = ((lineEnd < 0) ? tail.Substring(lineStart) : tail.Substring(lineStart, lineEnd - lineStart)).TrimEnd('\r');
					return true;
				}
			}
			Thread.Sleep(250);
		}
		return false;
	}

	private static string ReadFromBaseline(string path)
	{
		long baseline;
		string expected;
		lock (Sync)
		{
			baseline = _baselineOffset;
			expected = _currentPath;
		}
		if (!string.Equals(path, expected, StringComparison.OrdinalIgnoreCase))
		{
			baseline = 0L;
		}
		try
		{
			using FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
			if (fs.Length <= baseline)
			{
				return "";
			}
			fs.Seek(baseline, SeekOrigin.Begin);
			using StreamReader reader = new StreamReader(fs, Encoding.UTF8);
			return reader.ReadToEnd();
		}
		catch
		{
			return "";
		}
	}

	public static bool TryReadTail(int maxLines, out string text)
	{
		text = "";
		string path = CurrentPath;
		if (string.IsNullOrEmpty(path))
		{
			return false;
		}
		string content = ReadFileShareSafe(path);
		if (content.Length == 0)
		{
			return false;
		}
		string[] lines = content.Replace("\r\n", "\n").Split('\n');
		int take = Math.Min(Math.Max(0, maxLines), lines.Length);
		text = string.Join(Environment.NewLine, lines, lines.Length - take, take);
		return true;
	}

	public static IReadOnlyList<FileInfo> RecentFiles(int days)
	{
		List<FileInfo> list = new List<FileInfo>();
		try
		{
			if (!Directory.Exists(LogDir))
			{
				return list;
			}
			DateTime cutoff = DateTime.Now.AddDays(-Math.Abs(days));
			foreach (FileInfo fi in new DirectoryInfo(LogDir).EnumerateFiles("*.log"))
			{
				if (fi.LastWriteTime >= cutoff)
				{
					list.Add(fi);
				}
			}
		}
		catch
		{
		}
		return list;
	}

	public static int CountSinceBaseline(string marker)
	{
		if (string.IsNullOrEmpty(marker))
		{
			return 0;
		}
		string path = CurrentPath;
		if (string.IsNullOrEmpty(path))
		{
			return 0;
		}
		string text = ReadFromBaseline(path);
		if (text.Length == 0)
		{
			return 0;
		}
		int count = 0;
		int index = 0;
		while (true)
		{
			index = text.IndexOf(marker, index, StringComparison.Ordinal);
			if (index < 0)
			{
				break;
			}
			count++;
			index += marker.Length;
		}
		return count;
	}

	public static string DescribeStatus()
	{
		string path = CurrentPath ?? "（暂无日志文件）";
		string mirror = (_running ? ("镜像中，已转入 " + _mirroredLines + " 行，已过滤逐包行 " + FilteredPacketLines) : "镜像未启动");
		return "payload 日志：" + path + "；" + mirror;
	}

	private static string ReadFileShareSafe(string path)
	{
		try
		{
			using FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
			using StreamReader reader = new StreamReader(fs, Encoding.UTF8);
			return reader.ReadToEnd();
		}
		catch
		{
			return "";
		}
	}
}
