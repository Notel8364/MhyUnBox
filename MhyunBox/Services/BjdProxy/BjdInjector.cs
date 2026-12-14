using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using MhyunBox.Services.BjdProxy.Native;

namespace MhyunBox.Services.BjdProxy;

internal static class BjdInjector
{
	internal const string PayloadFileName = "WtfNel.Payload.Proxy.dll";

	private const string PayloadEnvVar = "MHYUNBOX_BJD_PAYLOAD";

	internal static string? ResolvePayloadPath(out string detail)
	{
		List<string> candidates = new List<string>();
		try
		{
			string env = Environment.GetEnvironmentVariable("MHYUNBOX_BJD_PAYLOAD");
			if (!string.IsNullOrWhiteSpace(env))
			{
				candidates.Add(env.Trim());
			}
		}
		catch
		{
		}
		string baseDir = AppContext.BaseDirectory;
		candidates.Add(Path.Combine(baseDir, "payloads", "WtfNel.Payload.Proxy.dll"));
		candidates.Add(Path.Combine(baseDir, "WtfNel.Payload.Proxy.dll"));
		try
		{
			DirectoryInfo dir = new DirectoryInfo(baseDir);
			int depth = 0;
			while (depth < 6 && dir != null)
			{
				candidates.Add(Path.Combine(dir.FullName, "WtfNel", "native", "prebuilt", "WtfNel.Payload.Proxy.dll"));
				candidates.Add(Path.Combine(dir.FullName, "MhyunBox-v7.5.0_FULLVER_F", "WtfNel", "native", "prebuilt", "WtfNel.Payload.Proxy.dll"));
				depth++;
				dir = dir.Parent;
			}
		}
		catch
		{
		}
		foreach (string candidate in candidates)
		{
			try
			{
				if (!string.IsNullOrWhiteSpace(candidate) && File.Exists(candidate))
				{
					detail = "payload: " + candidate;
					return candidate;
				}
			}
			catch
			{
			}
		}
		detail = "未找到 WtfNel.Payload.Proxy.dll。已查找：" + string.Join(" | ", candidates) + "。可把它放到程序目录的 payloads\\ 下，或用环境变量 MHYUNBOX_BJD_PAYLOAD 指定完整路径。";
		return null;
	}

	internal static InjectionResult Inject(int processId, string payloadPath, InjectionOptions? options)
	{
		if (options == null)
		{
			options = new InjectionOptions();
		}
		Stopwatch clock = Stopwatch.StartNew();
		Action<string> log = options.Log ?? ((Action<string>)((string m) =>
		{
			LogHelper.Log("[布吉岛代理] " + m);
		}));
		if (!File.Exists(payloadPath))
		{
			return InjectionResult.Fail(options.Strategy, "payload 不存在: " + payloadPath, clock.Elapsed, 0uL);
		}
		byte[] bytes;
		try
		{
			bytes = File.ReadAllBytes(payloadPath);
		}
		catch (Exception ex)
		{
			return InjectionResult.Fail(options.Strategy, "读取 payload 失败: " + ex.Message, clock.Elapsed, 0uL, ex);
		}
		if (!PeImage.TryParse(bytes, out var pe, out var parseError))
		{
			return InjectionResult.Fail(options.Strategy, "payload 不是有效 PE: " + parseError, clock.Elapsed, 0uL);
		}
		InjectionStrategy strategy = options.Strategy;
		if (strategy == InjectionStrategy.Auto)
		{
			strategy = ((!pe.Is64Bit) ? InjectionStrategy.Reflective : InjectionStrategy.ManualMap);
		}
		log($"注入：pid {processId}，payload {Path.GetFileName(payloadPath)}（{pe.ArchName}，{pe.SizeOfImage / 1024} KB），策略 {strategy}");
		string openError;
		using RemoteProcess process = RemoteProcess.Open(processId, out openError);
		if (process == null)
		{
			return InjectionResult.Fail(strategy, openError, clock.Elapsed, 0uL);
		}
		int targetArch = process.TargetArch();
		int payloadArch = ((!pe.Is64Bit) ? 1 : 2);
		if (targetArch != 0 && targetArch != payloadArch)
		{
			return InjectionResult.Fail(strategy, $"位宽不匹配：目标 pid {processId} 是 {((targetArch == 2) ? "x64" : "x86")}，payload 是 {((payloadArch == 2) ? "x64" : "x86")}（请使用对应位宽的 payload）", clock.Elapsed, 0uL);
		}
		if (1 == 0)
		{
		}
		InjectionResult injectionResult = strategy switch
		{
			InjectionStrategy.Reflective => ReflectivePeLoader.Inject(process, pe, options, clock), 
			InjectionStrategy.ManualMap => ManualMapper.Inject(process, pe, options, clock), 
			_ => LoadFromDisk(process, payloadPath, options, clock), 
		};
		if (1 == 0)
		{
		}
		InjectionResult result = injectionResult;
		if (!result.Success && options.FallbackToLoadLibrary && strategy != InjectionStrategy.LoadLibrary)
		{
			log($"策略 {strategy} 失败（{result.Detail}），改用 LoadLibrary");
			InjectionResult fallback = LoadFromDisk(process, payloadPath, options, clock);
			if (fallback.Success)
			{
				return fallback;
			}
			return InjectionResult.Fail(fallback.Strategy, result.Detail + "；兜底 LoadLibrary 也失败：" + fallback.Detail, clock.Elapsed, 0uL);
		}
		return result;
	}

	private static InjectionResult LoadFromDisk(RemoteProcess process, string payloadPath, InjectionOptions options, Stopwatch clock)
	{
		if (TryRemoteLoadLibrary(process, payloadPath, options, out var module, out var error))
		{
			return FinishLoad(process, payloadPath, module, options, clock);
		}
		try
		{
			string tempDir = Path.Combine(Path.GetTempPath(), "MhyunBox", "bjd-payloads");
			Directory.CreateDirectory(tempDir);
			string copy = Path.Combine(tempDir, Path.GetFileName(payloadPath));
			File.Copy(payloadPath, copy, overwrite: true);
			if (TryRemoteLoadLibrary(process, copy, options, out module, out var copyError))
			{
				return FinishLoad(process, copy, module, options, clock);
			}
			return InjectionResult.Fail(InjectionStrategy.LoadLibrary, "远程 LoadLibraryW 失败：" + error + "；临时副本也失败：" + copyError, clock.Elapsed, 0uL);
		}
		catch (Exception ex)
		{
			return InjectionResult.Fail(InjectionStrategy.LoadLibrary, "LoadLibrary 异常：" + ex.Message + "；原路径失败原因：" + error, clock.Elapsed, 0uL, ex);
		}
	}

	private static bool TryRemoteLoadLibrary(RemoteProcess process, string path, InjectionOptions options, out ulong module, out string error)
	{
		module = 0uL;
		error = "";
		byte[] pathBytes = Encoding.Unicode.GetBytes(path + "\0");
		nint buffer = process.Allocate((uint)pathBytes.Length, 4u);
		if (buffer == IntPtr.Zero)
		{
			error = "远程分配路径缓冲失败";
			return false;
		}
		try
		{
			if (!process.Write(buffer, pathBytes, pathBytes.Length))
			{
				error = "写路径缓冲失败";
				return false;
			}
			nint remoteKernel32 = process.GetModuleBase("kernel32.dll");
			nint localKernel32 = NativeApi.GetModuleHandleW("kernel32.dll");
			if (remoteKernel32 == IntPtr.Zero || localKernel32 == IntPtr.Zero)
			{
				error = "定位 kernel32 失败";
				return false;
			}
			nint localLoadLibrary = NativeApi.GetProcAddress(localKernel32, "LoadLibraryW");
			if (localLoadLibrary == IntPtr.Zero)
			{
				error = "找不到 LoadLibraryW";
				return false;
			}
			nint remoteLoadLibrary = remoteKernel32 + (int)((long)localLoadLibrary - (long)localKernel32);
			ulong[] args = new ulong[1] { (ulong)buffer };
			if (!process.TryInvoke(remoteLoadLibrary, args, options.WaitMs, out module, out error))
			{
				return false;
			}
			if (module == 0)
			{
				error = "LoadLibraryW 返回 0（模块被拒或依赖缺失）";
				return false;
			}
			return true;
		}
		finally
		{
			process.Free(buffer);
		}
	}

	private static InjectionResult FinishLoad(RemoteProcess process, string path, ulong module, InjectionOptions options, Stopwatch clock)
	{
		if (!string.IsNullOrWhiteSpace(options.InitExport))
		{
			if (!PeImage.TryParse(File.ReadAllBytes(path), out var pe, out var _) || !pe.TryGetExport(options.InitExport, out var initRva, out var _))
			{
				return InjectionResult.Fail(InjectionStrategy.LoadLibrary, "模块里没有导出 " + options.InitExport, clock.Elapsed, module);
			}
			nint init = (nint)(module + initRva);
			ulong[] noArgs = Array.Empty<ulong>();
			if (!process.TryInvoke(init, noArgs, options.WaitMs, out var initResult, out var initError))
			{
				return InjectionResult.Fail(InjectionStrategy.LoadLibrary, "调用 " + options.InitExport + " 失败：" + initError, clock.Elapsed, module);
			}
			(options.Log ?? ((Action<string>)((string m) =>
			{
				LogHelper.Log("[布吉岛代理] " + m);
			})))($"{options.InitExport} 返回 0x{initResult:x}");
			if (initResult == 0)
			{
				return InjectionResult.Fail(InjectionStrategy.LoadLibrary, options.InitExport + " 返回 0（payload 内部初始化失败）", clock.Elapsed, module);
			}
		}
		return InjectionResult.Ok(InjectionStrategy.LoadLibrary, $"已加载：{path}（模块 0x{module:x}）", clock.Elapsed, module);
	}
}
