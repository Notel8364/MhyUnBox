using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace MhyunBox.Services.BjdProxy.Native;

internal static class ProcessTarget
{
	public static IReadOnlyList<ProcessCandidate> FindByWindow(IEnumerable<string> keywords, bool requireJava)
	{
		string[] wanted = keywords.Where((string k) => !string.IsNullOrWhiteSpace(k)).ToArray();
		if (wanted.Length == 0)
		{
			return Array.Empty<ProcessCandidate>();
		}
		List<ProcessCandidate> found = new List<ProcessCandidate>();
		NativeApi.EnumWindows((nint window, nint _) =>
		{
			if (!NativeApi.IsWindowVisible(window))
			{
				return true;
			}
			int windowTextLengthW = NativeApi.GetWindowTextLengthW(window);
			if (windowTextLengthW <= 0)
			{
				return true;
			}
			StringBuilder stringBuilder = new StringBuilder(windowTextLengthW + 1);
			if (NativeApi.GetWindowTextW(window, stringBuilder, stringBuilder.Capacity) <= 0)
			{
				return true;
			}
			string title = stringBuilder.ToString();
			if (!wanted.Any((string k) => title.Contains(k, StringComparison.OrdinalIgnoreCase)))
			{
				return true;
			}
			NativeApi.GetWindowThreadProcessId(window, out var processId);
			if (processId == 0)
			{
				return true;
			}
			string executable = ProcessImageName(processId);
			if (requireJava && !IsJava(executable))
			{
				return true;
			}
			found.Add(new ProcessCandidate(processId, title, executable, GetCreationTime(processId)));
			return true;
		}, IntPtr.Zero);
		return found;
	}

	public static IReadOnlyList<ProcessCandidate> FindByProcessName(IEnumerable<string> names)
	{
		string[] wanted = (from n in names
			where !string.IsNullOrWhiteSpace(n)
			select n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? n : (n + ".exe")).ToArray();
		if (wanted.Length == 0)
		{
			return Array.Empty<ProcessCandidate>();
		}
		List<ProcessCandidate> found = new List<ProcessCandidate>();
		nint snapshot = NativeApi.CreateToolhelp32Snapshot(2u, 0);
		if (snapshot == new IntPtr(-1))
		{
			return found;
		}
		try
		{
			NativeApi.ProcessEntry32W entry = new NativeApi.ProcessEntry32W
			{
				dwSize = (uint)Marshal.SizeOf<NativeApi.ProcessEntry32W>()
			};
			if (!NativeApi.Process32FirstW(snapshot, ref entry))
			{
				return found;
			}
			do
			{
				if (wanted.Any((string n) => string.Equals(n, entry.szExeFile, StringComparison.OrdinalIgnoreCase)))
				{
					int pid = (int)entry.th32ProcessID;
					if (pid != Environment.ProcessId)
					{
						found.Add(new ProcessCandidate(pid, entry.szExeFile, ProcessImageName(pid), GetCreationTime(pid)));
					}
				}
			}
			while (NativeApi.Process32NextW(snapshot, ref entry));
		}
		finally
		{
			NativeApi.CloseHandle(snapshot);
		}
		return found;
	}

	public static ProcessCandidate? Newest(IEnumerable<ProcessCandidate> candidates)
	{
		return candidates.OrderByDescending((ProcessCandidate c) => c.CreationTime).FirstOrDefault();
	}

	public static bool IsJava(string executable)
	{
		string name = Path.GetFileName(executable);
		return name.Equals("java.exe", StringComparison.OrdinalIgnoreCase) || name.Equals("javaw.exe", StringComparison.OrdinalIgnoreCase);
	}

	public static long GetCreationTime(int pid)
	{
		using Process process = TryOpen(pid);
		return process?.StartTime.ToUniversalTime().Ticks ?? 0;
	}

	public static string ProcessImageName(int pid)
	{
		try
		{
			using Process process = Process.GetProcessById(pid);
			return process.MainModule?.FileName ?? (process.ProcessName + ".exe");
		}
		catch
		{
			return $"pid {pid}";
		}
	}

	public static int Arch(int pid)
	{
		string error;
		using RemoteProcess remote = RemoteProcess.Open(pid, out error);
		return remote?.TargetArch() ?? 0;
	}

	private static Process? TryOpen(int pid)
	{
		try
		{
			return Process.GetProcessById(pid);
		}
		catch
		{
			return null;
		}
	}
}
