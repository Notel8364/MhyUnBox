using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MhyunBox.Services.BjdProxy.Native;

namespace MhyunBox.Services.BjdProxy;

public static class BjdProcessLocator
{
	public static ProcessCandidate? Find()
	{
		IReadOnlyList<ProcessCandidate> found = ProcessTarget.FindByWindow(new string[1] { "布吉岛" }, requireJava: true);
		return ProcessTarget.Newest(found);
	}

	public static async Task<(ProcessCandidate? Target, string Detail)> WaitAsync(TimeSpan timeout, Action<string>? log = null, CancellationToken ct = default(CancellationToken))
	{
		DateTime deadline = DateTime.UtcNow + timeout;
		bool announced = false;
		while (DateTime.UtcNow < deadline)
		{
			ct.ThrowIfCancellationRequested();
			ProcessCandidate candidate = Find();
			if (candidate != null)
			{
				return (Target: candidate, Detail: $"pid {candidate.ProcessId}「{candidate.Title}」{candidate.Executable}");
			}
			if (!announced)
			{
				announced = true;
				log?.Invoke("等待布吉岛客户端：需要可见窗口标题含「布吉岛」的 java/javaw 进程");
			}
			try
			{
				await Task.Delay(500, ct).ConfigureAwait(continueOnCapturedContext: false);
			}
			catch (OperationCanceledException)
			{
				throw;
			}
		}
		return (Target: null, Detail: $"等了 {timeout.TotalSeconds:F0} 秒仍没找到布吉岛客户端窗口（标题需含「{"布吉岛"}」）");
	}

	public static bool MatchesBjdWindow(ProcessCandidate candidate)
	{
		if (candidate == null || candidate.ProcessId <= 0)
		{
			return false;
		}
		if (!ProcessTarget.IsJava(candidate.Executable))
		{
			return false;
		}
		return !string.IsNullOrEmpty(candidate.Title) && candidate.Title.IndexOf("布吉岛", StringComparison.OrdinalIgnoreCase) >= 0;
	}

	public static string Describe()
	{
		IReadOnlyList<ProcessCandidate> found = ProcessTarget.FindByWindow(new string[1] { "布吉岛" }, requireJava: true);
		if (found.Count == 0)
		{
			return "当前没有标题含「布吉岛」的 java 窗口";
		}
		List<string> parts = new List<string>();
		foreach (ProcessCandidate candidate in found)
		{
			parts.Add($"pid {candidate.ProcessId}「{candidate.Title}」{candidate.Executable}");
		}
		return string.Join("；", parts);
	}
}
