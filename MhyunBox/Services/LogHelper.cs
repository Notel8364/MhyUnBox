using System;
using System.IO;
using System.Text;

namespace MhyunBox.Services;

public static class LogHelper
{
	private static readonly object Lock = new object();

	private static StreamWriter _writer;

	private static string _writerDate = "";

	private static string LogDir => Path.Combine(AppContext.BaseDirectory, "MhyUnBox_Logs");

	private static string LogPath => Path.Combine(LogDir, $"MhyUnBox-{DateTime.Now:yyyyMMdd}.log");

	public static bool DebugEnabled { get; set; }

	public static void Debug(string message)
	{
		if (DebugEnabled)
		{
			Log(message);
		}
	}

	public static void DebugError(Exception? ex, string message)
	{
		if (DebugEnabled)
		{
			LogError(ex, message);
		}
	}

	public static void ClearLogs()
	{
		try
		{
			lock (Lock)
			{
				_writer?.Dispose();
				_writer = null;
				if (Directory.Exists(LogDir))
				{
					Directory.Delete(LogDir, recursive: true);
				}
			}
		}
		catch
		{
		}
	}

	private static void EnsureWriter()
	{
		if (_writer == null || _writerDate != DateTime.Now.ToString("yyyyMMdd"))
		{
			_writer?.Dispose();
			string today = DateTime.Now.ToString("yyyyMMdd");
			_writerDate = today;
			Directory.CreateDirectory(LogDir);
			bool append = true;
			_writer = new StreamWriter(LogPath, append, Encoding.UTF8)
			{
				AutoFlush = true
			};
		}
	}

	public static void Log(string message)
	{
		if (DebugEnabled)
		{
			Write(message);
		}
	}

	private static void Write(string message)
	{
		try
		{
			lock (Lock)
			{
				EnsureWriter();
				_writer?.Write($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {message}{Environment.NewLine}");
			}
		}
		catch
		{
		}
	}

	public static void RiskAudit(string message)
	{
		if (!DebugEnabled)
		{
			return;
		}
		try
		{
			lock (Lock)
			{
				Directory.CreateDirectory(LogDir);
				string path = Path.Combine(LogDir, $"RiskAudit-{DateTime.Now:yyyyMMdd}.log");
				File.AppendAllText(path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {message}{Environment.NewLine}", Encoding.UTF8);
			}
		}
		catch
		{
		}
	}

	public static void FlushAndClose()
	{
		try
		{
			lock (Lock)
			{
				_writer?.Flush();
				_writer?.Dispose();
				_writer = null;
			}
		}
		catch
		{
		}
	}

	public static void LogError(Exception? ex, string message)
	{
		if (DebugEnabled)
		{
			Write($"{message} | {ex}");
		}
	}

	public static void Force(string message)
	{
		if (DebugEnabled)
		{
			Write(message);
		}
	}

	/// <summary>
	/// 致命/未处理异常日志：恒写，不受调试模式开关控制。
	/// 调试关闭时仍保留错误日志（对应设置页「仅保留错误日志」的承诺）。
	/// </summary>
	public static void CriticalError(Exception? ex, string message)
	{
		Write($"[ERROR] {message} | {ex}");
	}

	public static void Salt(string message)
	{
		if (DebugEnabled)
		{
			Write("[salt] " + message);
		}
	}

	public static void LogTransientError(Exception? ex, string message)
	{
		if (DebugEnabled)
		{
			Write($"{message} | {ex}");
		}
	}
}
