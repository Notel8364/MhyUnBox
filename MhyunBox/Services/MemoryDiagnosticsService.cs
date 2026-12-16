using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;

namespace MhyunBox.Services;

public static class MemoryDiagnosticsService
{
	private const int IntervalMs = 60000;

	private static readonly object Lock = new object();

	private static Thread? _thread;

	public static void Start()
	{
		// 注意：不在此处按调试模式跳过启动——用户在设置页中途打开调试时无二次 Start 调用，
		// 跳过会导致内存诊断永久不启动。门控放在 Run 与 Write 内（见下）。
		if (_thread == null)
		{
			_thread = new Thread(Run)
			{
				IsBackground = true,
				Name = "MemoryDiag"
			};
			_thread.Start();
		}
	}

	private static void Run()
	{
		Thread.Sleep(60000);
		while (true)
		{
			try
			{
				if (LogHelper.DebugEnabled)
				{
					Write(snapshot());
				}
			}
			catch
			{
			}
			Thread.Sleep(60000);
		}
	}

	private static string snapshot()
	{
		StringBuilder sb = new StringBuilder(400);
		using Process p = Process.GetCurrentProcess();
		sb.Append("ws=").Append(p.WorkingSet64 / 1048576).Append("MB");
		sb.Append(" private=").Append(p.PrivateMemorySize64 / 1048576).Append("MB");
		sb.Append(" threads=").Append(p.Threads.Count);
		sb.Append(" handles=").Append(p.HandleCount);
		GCMemoryInfo gi = GC.GetGCMemoryInfo();
		sb.Append(" gcHeap=").Append(gi.HeapSizeBytes / 1048576).Append("MB");
		sb.Append(" gcFrag=").Append(gi.FragmentedBytes / 1048576).Append("MB");
		sb.Append(" committed=").Append(gi.TotalCommittedBytes / 1048576).Append("MB");
		sb.Append(" pause%=").Append(gi.PauseTimePercentage.ToString("F2"));
		ReadOnlySpan<GCGenerationInfo> gens = gi.GenerationInfo;
		if (gens.Length > 0)
		{
			sb.Append(" gen=[");
			string[] names = new string[5] { "g0", "g1", "g2", "loh", "poh" };
			for (int i = 0; i < gens.Length && i < names.Length; i++)
			{
				sb.Append(names[i]).Append('=').Append(gens[i].SizeAfterBytes / 1048576)
					.Append("MB ");
			}
			sb.Append(']');
		}
		ThreadPool.GetAvailableThreads(out var worker, out var io);
		sb.Append(" pool(w/i)=").Append(worker).Append('/')
			.Append(io);
		sb.Append(" proxies: listeners=").Append(ProxyCaptureService.ActiveBindingsSnapshot().Count);
		sb.Append(" sessions=").Append(ProxyCaptureService.SessionsSnapshot().Count);
		return sb.ToString();
	}

	private static void Write(string line)
	{
		// 2026-12-16：恒写日志接入调试模式（防御性双保险，Run 内已有同样门控）。
		if (!LogHelper.DebugEnabled)
		{
			return;
		}
		try
		{
			lock (Lock)
			{
				string dir = Path.Combine(AppContext.BaseDirectory, "MhyUnBox_Logs");
				Directory.CreateDirectory(dir);
				string path = Path.Combine(dir, "MemoryDiag.log");
				FileInfo info = new FileInfo(path);
				if (info.Exists && info.Length > 2097152)
				{
					string old = Path.Combine(dir, "MemoryDiag.old.log");
					if (File.Exists(old))
					{
						File.Delete(old);
					}
					File.Move(path, old);
				}
				File.AppendAllText(path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {line}{Environment.NewLine}", Encoding.UTF8);
			}
		}
		catch
		{
		}
	}
}
