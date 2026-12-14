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
