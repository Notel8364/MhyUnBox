using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace MhyunBox.Services.BjdProxy.Native;

internal static class ReflectivePeLoader
{
	private delegate void ReflectiveLoaderFn();

	private const string ReflectiveLoaderExport = "ReflectiveLoader";

	public static bool HasReflectiveLoader(PeImage pe)
	{
		uint rva;
		bool forwarder;
		return pe.TryGetExport("ReflectiveLoader", out rva, out forwarder);
	}

	public static InjectionResult Inject(RemoteProcess process, PeImage pe, InjectionOptions options, Stopwatch clock)
	{
		if (!pe.TryGetExport("ReflectiveLoader", out var exportRva, out var _))
		{
			return InjectionResult.Fail(InjectionStrategy.Reflective, "payload 没有导出 ReflectiveLoader，无法走反射注入", clock.Elapsed, 0uL);
		}
		uint loaderOffset = pe.RvaToOffset(exportRva);
		if (loaderOffset == 0)
		{
			return InjectionResult.Fail(InjectionStrategy.Reflective, "ReflectiveLoader 导出的 RVA 无法映射回文件偏移", clock.Elapsed, 0uL);
		}
		int targetArch = process.TargetArch();
		int payloadArch = ((!pe.Is64Bit) ? 1 : 2);
		if (targetArch != 0 && targetArch != payloadArch)
		{
			return InjectionResult.Fail(InjectionStrategy.Reflective, $"位宽不匹配：目标 pid {process.ProcessId} 是 {ArchName(targetArch)}，payload 是 {ArchName(payloadArch)}", clock.Elapsed, 0uL);
		}
		uint allocateSize = Math.Max(pe.SizeOfImage, (uint)pe.Bytes.Length);
		nint remote = process.Allocate(allocateSize);
		if (remote == IntPtr.Zero)
		{
			return InjectionResult.Fail(InjectionStrategy.Reflective, "VirtualAllocEx 失败", clock.Elapsed, 0uL);
		}
		bool keepBuffer = false;
		try
		{
			if (!process.Write(remote, pe.Bytes, pe.Bytes.Length))
			{
				return InjectionResult.Fail(InjectionStrategy.Reflective, "WriteProcessMemory 失败", clock.Elapsed, 0uL);
			}
			nint start = remote + (int)loaderOffset;
			nint thread = process.CreateThread(start, options.Parameter, out var tid);
			if (thread == IntPtr.Zero)
			{
				return InjectionResult.Fail(InjectionStrategy.Reflective, $"CreateRemoteThread 失败，Win32 错误 {Marshal.GetLastWin32Error()}", clock.Elapsed, 0uL);
			}
			try
			{
				if (!process.WaitThread(thread, options.WaitMs, out var exitCode))
				{
					return InjectionResult.Ok(InjectionStrategy.Reflective, $"已注入 pid {process.ProcessId}，loader 仍在运行（tid {tid}，等满 {options.WaitMs} ms）", clock.Elapsed, (ulong)remote);
				}
				if (exitCode == 0)
				{
					return InjectionResult.Fail(InjectionStrategy.Reflective, $"远程线程已结束但 ReflectiveLoader 返回 0（目标内部映射失败：导入/TLS/重定位），tid {tid}", clock.Elapsed, (ulong)remote);
				}
				keepBuffer = true;
				return InjectionResult.Ok(InjectionStrategy.Reflective, $"已注入 pid {process.ProcessId}，loader 退出码 {exitCode}，镜像基址 0x{remote:x}", clock.Elapsed, (ulong)remote);
			}
			finally
			{
				NativeApi.CloseHandle(thread);
			}
		}
		finally
		{
			if (!keepBuffer)
			{
				process.Free(remote);
			}
		}
	}

	public static nint LoadInCurrentProcess(PeImage pe, out string detail)
	{
		detail = "";
		if (!pe.TryGetExport("ReflectiveLoader", out var exportRva, out var _))
		{
			detail = "没有 ReflectiveLoader 导出";
			return IntPtr.Zero;
		}
		uint offset = pe.RvaToOffset(exportRva);
		if (offset == 0)
		{
			detail = "无法映射导出偏移";
			return IntPtr.Zero;
		}
		nint buffer = Marshal.AllocHGlobal(pe.Bytes.Length);
		Marshal.Copy(pe.Bytes, 0, buffer, pe.Bytes.Length);
		try
		{
			if (!NativeApi.VirtualProtectRaw(buffer, (nuint)pe.Bytes.Length, 64u, out var _))
			{
				detail = "VirtualProtect 失败";
				return IntPtr.Zero;
			}
			ReflectiveLoaderFn loader = Marshal.GetDelegateForFunctionPointer<ReflectiveLoaderFn>(buffer + (int)offset);
			loader();
			detail = "本进程反射加载完成";
			return buffer;
		}
		catch (Exception ex)
		{
			detail = ex.Message;
			return IntPtr.Zero;
		}
	}

	private static string ArchName(int arch)
	{
		if (1 == 0)
		{
		}
		string result = arch switch
		{
			2 => "x64", 
			1 => "x86", 
			_ => "未知", 
		};
		if (1 == 0)
		{
		}
		return result;
	}
}
