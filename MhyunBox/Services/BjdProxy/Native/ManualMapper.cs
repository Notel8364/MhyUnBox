using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace MhyunBox.Services.BjdProxy.Native;

internal static class ManualMapper
{
	private sealed class ImportResolver(RemoteProcess process, Action<string> log)
	{
		private sealed record LocalModule(nint Base, string Name, uint Size);

		private readonly Dictionary<string, nint> _remoteModules = new Dictionary<string, nint>(StringComparer.OrdinalIgnoreCase);

		private readonly Dictionary<string, nint> _localModules = new Dictionary<string, nint>(StringComparer.OrdinalIgnoreCase);

		private readonly List<LocalModule> _localList = ListLocalModules();

		public bool Apply(PeImage pe, byte[] image)
		{
			IReadOnlyList<PeImport> imports = pe.ReadImports();
			if (imports.Count == 0)
			{
				log("导入表为空");
				return true;
			}
			int resolved = 0;
			int failed = 0;
			foreach (PeImport import in imports)
			{
				PeImportSymbol[] symbols = import.Symbols;
				for (int i = 0; i < symbols.Length; i++)
				{
					PeImportSymbol symbol = symbols[i];
					ulong target = Resolve(import.Module, symbol);
					if (target == 0)
					{
						failed++;
						if (failed <= 8)
						{
							log("导入未解析：" + import.Module + "!" + (symbol.Name ?? $"#{symbol.Ordinal}"));
						}
					}
					else
					{
						long at = symbol.IatRva;
						if (at + 8 <= image.Length)
						{
							BitConverter.GetBytes(target).CopyTo(image, at);
							resolved++;
						}
					}
				}
			}
			log($"导入：解析 {resolved} 项，失败 {failed} 项");
			return failed == 0;
		}

		private ulong Resolve(string moduleName, PeImportSymbol symbol)
		{
			try
			{
				nint local = LoadLocal(moduleName);
				if (local == IntPtr.Zero)
				{
					nint remote = RemoteLoadLibrary(moduleName);
					return (remote == IntPtr.Zero) ? 0 : RemoteGetProcAddress((ulong)remote, symbol);
				}
				nint address = (symbol.ByOrdinal ? NativeApi.GetProcAddressOrdinal(local, symbol.Ordinal) : NativeApi.GetProcAddress(local, symbol.Name));
				if (address == IntPtr.Zero)
				{
					return 0uL;
				}
				LocalModule owner = LocalModuleOf(address);
				if ((object)owner == null)
				{
					uint rvaFallback = (uint)(address - local);
					return (ulong)(RemoteModule(moduleName) + rvaFallback);
				}
				nint remoteOwner = RemoteModule(owner.Name);
				if (remoteOwner == IntPtr.Zero)
				{
					return 0uL;
				}
				return (ulong)remoteOwner + (ulong)(address - owner.Base);
			}
			catch (Exception ex)
			{
				log("导入 " + moduleName + " 异常：" + ex.Message);
				return 0uL;
			}
		}

		private nint LoadLocal(string moduleName)
		{
			if (_localModules.TryGetValue(moduleName, out var cached))
			{
				return cached;
			}
			nint handle = NativeApi.LoadLibraryW(moduleName);
			if (handle == IntPtr.Zero)
			{
				handle = NativeApi.LoadLibraryExW(moduleName, IntPtr.Zero, 4352u);
			}
			if (handle != IntPtr.Zero)
			{
				_localModules[moduleName] = handle;
			}
			return handle;
		}

		private nint RemoteModule(string moduleName)
		{
			if (_remoteModules.TryGetValue(moduleName, out var cached))
			{
				return cached;
			}
			nint remote = process.GetModuleBase(moduleName);
			if (remote == IntPtr.Zero)
			{
				remote = RemoteLoadLibrary(moduleName);
			}
			if (remote != IntPtr.Zero)
			{
				_remoteModules[moduleName] = remote;
				log($"远程模块 {moduleName} = 0x{(ulong)remote:x}");
			}
			return remote;
		}

		private nint RemoteLoadLibrary(string moduleName)
		{
			nint remoteKernel32 = process.GetModuleBase("kernel32.dll");
			nint localKernel32 = NativeApi.GetModuleHandleW("kernel32.dll");
			if (remoteKernel32 == IntPtr.Zero || localKernel32 == IntPtr.Zero)
			{
				return IntPtr.Zero;
			}
			nint localLoadLibraryA = NativeApi.GetProcAddress(localKernel32, "LoadLibraryA");
			if (localLoadLibraryA == IntPtr.Zero)
			{
				return IntPtr.Zero;
			}
			nint remoteLoadLibraryA = remoteKernel32 + (int)((long)localLoadLibraryA - (long)localKernel32);
			byte[] name = Encoding.ASCII.GetBytes(moduleName + "\0");
			nint buffer = process.Allocate((uint)name.Length, 4u);
			if (buffer == IntPtr.Zero)
			{
				return IntPtr.Zero;
			}
			nint result = IntPtr.Zero;
			try
			{
				if (!process.Write(buffer, name, name.Length))
				{
					return IntPtr.Zero;
				}
				if (!process.TryInvoke(remoteLoadLibraryA, new ulong[1] { (ulong)buffer }, 10000, out var value, out var error))
				{
					log("远程 LoadLibrary(" + moduleName + ") 失败：" + error);
					return IntPtr.Zero;
				}
				result = (nint)value;
			}
			finally
			{
				process.Free(buffer);
			}
			if (result != IntPtr.Zero)
			{
				log($"远程 LoadLibrary({moduleName}) = 0x{(ulong)result:x}");
			}
			return result;
		}

		private ulong RemoteGetProcAddress(ulong remoteModule, PeImportSymbol symbol)
		{
			nint remoteKernel32 = process.GetModuleBase("kernel32.dll");
			nint localKernel32 = NativeApi.GetModuleHandleW("kernel32.dll");
			if (remoteKernel32 == IntPtr.Zero || localKernel32 == IntPtr.Zero)
			{
				return 0uL;
			}
			nint localGetProcAddress = NativeApi.GetProcAddress(localKernel32, "GetProcAddress");
			if (localGetProcAddress == IntPtr.Zero)
			{
				return 0uL;
			}
			nint remoteGetProcAddress = remoteKernel32 + (int)((long)localGetProcAddress - (long)localKernel32);
			ulong ordinalResult;
			string error;
			if (symbol.ByOrdinal)
			{
				return process.TryInvoke(remoteGetProcAddress, new ulong[2] { remoteModule, symbol.Ordinal }, 10000, out ordinalResult, out error) ? ordinalResult : 0;
			}
			byte[] name = Encoding.ASCII.GetBytes(symbol.Name + "\0");
			nint buffer = process.Allocate((uint)name.Length, 4u);
			if (buffer == IntPtr.Zero)
			{
				return 0uL;
			}
			try
			{
				if (!process.Write(buffer, name, name.Length))
				{
					return 0uL;
				}
				ulong value;
				return process.TryInvoke(remoteGetProcAddress, new ulong[2]
				{
					remoteModule,
					(ulong)buffer
				}, 10000, out value, out error) ? value : 0;
			}
			finally
			{
				process.Free(buffer);
			}
		}

		private LocalModule? LocalModuleOf(nint address)
		{
			ulong value = (ulong)address;
			foreach (LocalModule module in _localList)
			{
				ulong start = (ulong)module.Base;
				if (value >= start && value < start + Math.Max(module.Size, 4096u))
				{
					return module;
				}
			}
			return null;
		}

		private static List<LocalModule> ListLocalModules()
		{
			List<LocalModule> result = new List<LocalModule>();
			nint snapshot = NativeApi.CreateToolhelp32Snapshot(24u, Environment.ProcessId);
			if (snapshot == new IntPtr(-1))
			{
				return result;
			}
			try
			{
				NativeApi.ModuleEntry32W entry = new NativeApi.ModuleEntry32W
				{
					dwSize = (uint)Marshal.SizeOf<NativeApi.ModuleEntry32W>()
				};
				if (!NativeApi.Module32FirstW(snapshot, ref entry))
				{
					return result;
				}
				do
				{
					result.Add(new LocalModule(entry.modBaseAddr, entry.szModule, entry.modBaseSize));
				}
				while (NativeApi.Module32NextW(snapshot, ref entry));
			}
			finally
			{
				NativeApi.CloseHandle(snapshot);
			}
			return result;
		}
	}

	public static InjectionResult Inject(RemoteProcess process, PeImage pe, InjectionOptions options, Stopwatch clock)
	{
		Action<string> log = options.Log ?? ((Action<string>)((string _) =>
		{
		}));
		if (!pe.Is64Bit)
		{
			return InjectionResult.Fail(InjectionStrategy.ManualMap, "手动映射只实现了 x64 路径（payload 是 32 位）", clock.Elapsed, 0uL);
		}
		int arch = process.TargetArch();
		if (arch == 1)
		{
			return InjectionResult.Fail(InjectionStrategy.ManualMap, "目标进程是 32 位，x64 注入器无法映射", clock.Elapsed, 0uL);
		}
		nint remoteBase = process.Allocate(pe.SizeOfImage);
		if (remoteBase == IntPtr.Zero)
		{
			return InjectionResult.Fail(InjectionStrategy.ManualMap, "VirtualAllocEx(SizeOfImage) 失败", clock.Elapsed, 0uL);
		}
		log($"手动映射：远程基址 0x{(ulong)remoteBase:x}，SizeOfImage 0x{pe.SizeOfImage:x}");
		try
		{
			byte[] image = BuildImage(pe, remoteBase, log);
			ImportResolver resolver = new ImportResolver(process, log);
			if (!resolver.Apply(pe, image))
			{
				return InjectionResult.Fail(InjectionStrategy.ManualMap, "导入表解析失败", clock.Elapsed, (ulong)remoteBase);
			}
			if (!process.Write(remoteBase, image, image.Length))
			{
				return InjectionResult.Fail(InjectionStrategy.ManualMap, "WriteProcessMemory(镜像) 失败", clock.Elapsed, (ulong)remoteBase);
			}
			ApplyProtections(process, pe, remoteBase, log);
			RegisterExceptionTable(process, pe, remoteBase, log);
			RunTlsCallbacks(process, pe, image, remoteBase, log);
			if (pe.EntryPointRva != 0)
			{
				nint entry = remoteBase + (int)pe.EntryPointRva;
				if (!process.TryInvoke(entry, new ulong[3]
				{
					(ulong)remoteBase,
					1uL,
					0uL
				}, options.WaitMs, out var reason, out var entryError))
				{
					log("DllMain 调用失败：" + entryError);
					return InjectionResult.Fail(InjectionStrategy.ManualMap, "远程 DllMain 调用失败：" + entryError, clock.Elapsed, (ulong)remoteBase);
				}
				log($"DllMain 返回 0x{reason:x}");
			}
			if (!string.IsNullOrWhiteSpace(options.InitExport))
			{
				if (!pe.TryGetExport(options.InitExport, out var initRva, out var _))
				{
					return InjectionResult.Fail(InjectionStrategy.ManualMap, "镜像里没有导出 " + options.InitExport, clock.Elapsed, (ulong)remoteBase);
				}
				nint init = remoteBase + (int)initRva;
				if (!process.TryInvoke(init, Array.Empty<ulong>(), options.WaitMs, out var initResult, out var initError))
				{
					return InjectionResult.Fail(InjectionStrategy.ManualMap, "调用 " + options.InitExport + " 失败：" + initError, clock.Elapsed, (ulong)remoteBase);
				}
				log($"{options.InitExport} 返回 0x{initResult:x}");
				if (initResult == 0)
				{
					return InjectionResult.Fail(InjectionStrategy.ManualMap, options.InitExport + " 返回 0（payload 内部初始化失败）", clock.Elapsed, (ulong)remoteBase);
				}
			}
			return InjectionResult.Ok(InjectionStrategy.ManualMap, $"已手动映射到 pid {process.ProcessId}，基址 0x{(ulong)remoteBase:x}", clock.Elapsed, (ulong)remoteBase);
		}
		catch (Exception ex)
		{
			process.Free(remoteBase);
			return InjectionResult.Fail(InjectionStrategy.ManualMap, "手动映射异常：" + ex.Message, clock.Elapsed, 0uL, ex);
		}
	}

	private static byte[] BuildImage(PeImage pe, nint remoteBase, Action<string> log)
	{
		byte[] image = new byte[pe.SizeOfImage];
		byte[] file = pe.Bytes;
		int headerLength = (int)Math.Min(pe.SizeOfHeaders, (uint)file.Length);
		Array.Copy(file, image, headerLength);
		PeSection[] sections = pe.Sections;
		for (int i = 0; i < sections.Length; i++)
		{
			PeSection section = sections[i];
			if (section.RawSize == 0)
			{
				continue;
			}
			long available = Math.Min(section.RawSize, file.Length - section.RawOffset);
			if (available > 0)
			{
				long room = image.Length - section.VirtualAddress;
				int copy = (int)Math.Min(available, Math.Max(0L, room));
				if (copy > 0)
				{
					Array.Copy(file, section.RawOffset, image, section.VirtualAddress, copy);
				}
			}
		}
		ulong delta = (ulong)remoteBase - pe.ImageBase;
		if (delta == 0)
		{
			log("重定位：远程基址与首选基址相同，跳过");
			return image;
		}
		int applied = 0;
		foreach (PeRelocationBlock block in pe.ReadRelocations())
		{
			ushort[] entries = block.Entries;
			foreach (ushort raw in entries)
			{
				int type = raw >> 12;
				int offset = raw & 0xFFF;
				long at = block.PageRva + offset;
				if (at < 0 || at + 8 > image.Length)
				{
					continue;
				}
				switch (type)
				{
				case 10:
				{
					ulong value2 = BitConverter.ToUInt64(image, (int)at);
					if (value2 != 0)
					{
						BitConverter.GetBytes(value2 + delta).CopyTo(image, at);
						applied++;
					}
					break;
				}
				case 3:
				{
					uint value = BitConverter.ToUInt32(image, (int)at);
					if (value != 0)
					{
						BitConverter.GetBytes(value + (uint)(int)delta).CopyTo(image, at);
						applied++;
					}
					break;
				}
				default:
					log($"重定位：跳过不支持的类型 {type}（page 0x{block.PageRva:x}）");
					break;
				case 0:
					break;
				}
			}
		}
		log($"重定位：应用 {applied} 项，delta 0x{delta:x}");
		return image;
	}

	private static void ApplyProtections(RemoteProcess process, PeImage pe, nint remoteBase, Action<string> log)
	{
		if (!process.Protect(remoteBase, (int)pe.SizeOfHeaders, 2u, out var oldProtect))
		{
			log("保护：头部改只读失败（继续）");
		}
		PeSection[] sections = pe.Sections;
		for (int i = 0; i < sections.Length; i++)
		{
			PeSection section = sections[i];
			if (section.MappedSpan != 0)
			{
				uint protect = PeImage.ProtectionFor(section);
				if (!process.Protect(remoteBase + (int)section.VirtualAddress, (int)section.MappedSpan, protect, out oldProtect))
				{
					log($"保护：节 {section.Name} 设置 0x{protect:x} 失败（继续）");
				}
			}
		}
	}

	private static void RegisterExceptionTable(RemoteProcess process, PeImage pe, nint remoteBase, Action<string> log)
	{
		var (tableRva, tableSize) = pe.Directories[3];
		if (tableRva == 0 || tableSize < 12)
		{
			return;
		}
		nint remoteNtdll = process.GetModuleBase("ntdll.dll");
		nint localNtdll = NativeApi.GetModuleHandleW("ntdll.dll");
		if (remoteNtdll == IntPtr.Zero || localNtdll == IntPtr.Zero)
		{
			log("异常表：定位 ntdll 失败");
			return;
		}
		nint localAdd = NativeApi.GetProcAddress(localNtdll, "RtlAddFunctionTable");
		if (localAdd != IntPtr.Zero)
		{
			nint remoteAdd = remoteNtdll + (int)((long)localAdd - (long)localNtdll);
			uint count = tableSize / 12;
			nint table = remoteBase + (int)tableRva;
			if (!process.TryInvoke(remoteAdd, new ulong[3]
			{
				(ulong)table,
				count,
				(ulong)remoteBase
			}, 10000, out var accepted, out var error))
			{
				log("异常表：RtlAddFunctionTable 调用失败：" + error);
				return;
			}
			log($"异常表：注册 {count} 项，返回 {accepted}");
		}
	}

	private static void RunTlsCallbacks(RemoteProcess process, PeImage pe, byte[] image, nint remoteBase, Action<string> log)
	{
		PeTlsInfo? peTlsInfo = pe.ReadTls();
		if (!peTlsInfo.HasValue)
		{
			return;
		}
		PeTlsInfo tls = peTlsInfo.GetValueOrDefault();
		if (tls.AddressOfCallbacksRva == 0)
		{
			return;
		}
		long at = tls.AddressOfCallbacksRva;
		int count = 0;
		for (; at + 8 <= image.Length; at += 8)
		{
			ulong callback = BitConverter.ToUInt64(image, (int)at);
			if (callback == 0)
			{
				break;
			}
			ulong remoteCallback = callback - pe.ImageBase + (ulong)remoteBase;
			if (!process.TryInvoke((nint)remoteCallback, new ulong[3]
			{
				(ulong)remoteBase,
				1uL,
				0uL
			}, 10000, out var _, out var error))
			{
				log($"TLS 回调 0x{remoteCallback:x} 失败：{error}");
				break;
			}
			count++;
		}
		log($"TLS 回调：执行 {count} 个");
	}
}
