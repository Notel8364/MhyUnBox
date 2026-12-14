using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace MhyunBox.Services.BjdProxy.Native;

internal sealed class RemoteProcess : IDisposable
{
	private nint _handle;

	public int ProcessId { get; }

	public nint Handle => _handle;

	private RemoteProcess(nint handle, int processId)
	{
		_handle = handle;
		ProcessId = processId;
	}

	public static RemoteProcess? Open(int processId, out string error)
	{
		error = "";
		EnableDebugPrivilege();
		uint access = 1082u;
		nint handle = NativeApi.OpenProcess(access, inheritHandle: false, processId);
		if (handle == IntPtr.Zero)
		{
			error = $"OpenProcess({processId}) 失败，Win32 错误 {Marshal.GetLastWin32Error()}";
			return null;
		}
		return new RemoteProcess(handle, processId);
	}

	private static void EnableDebugPrivilege()
	{
		if (!NativeApi.OpenProcessToken(Process.GetCurrentProcess().Handle, 40u, out var token))
		{
			return;
		}
		try
		{
			NativeApi.TokenPrivileges privileges = new NativeApi.TokenPrivileges
			{
				PrivilegeCount = 1u,
				Attributes = 2u
			};
			if (NativeApi.LookupPrivilegeValueW(null, "SeDebugPrivilege", out var luid))
			{
				privileges.Luid.Low = (uint)luid;
				privileges.Luid.High = (int)(luid >> 32);
				NativeApi.AdjustTokenPrivileges(token, disableAll: false, ref privileges, 0u, IntPtr.Zero, IntPtr.Zero);
			}
		}
		finally
		{
			NativeApi.CloseHandle(token);
		}
	}

	public nint Allocate(uint size, uint protect = 64u)
	{
		return NativeApi.VirtualAllocEx(_handle, IntPtr.Zero, size, 12288u, protect);
	}

	public void Free(nint address)
	{
		if (address != IntPtr.Zero)
		{
			NativeApi.VirtualFreeEx(_handle, address, 0u, 32768u);
		}
	}

	public bool Write(nint address, byte[] buffer, int count)
	{
		nuint written;
		return NativeApi.WriteProcessMemory(_handle, address, buffer, (nuint)count, out written) && written == (nuint)count;
	}

	public byte[]? Read(nint address, int size)
	{
		byte[] buffer = new byte[size];
		if (!NativeApi.ReadProcessMemory(_handle, address, buffer, (nuint)size, out var read))
		{
			return null;
		}
		if (read == 0)
		{
			return null;
		}
		return (read == (nuint)size) ? buffer : buffer[..(int)read];
	}

	public ulong ReadUInt64(nint address)
	{
		byte[] bytes = Read(address, 8);
		return (bytes != null && bytes.Length == 8) ? BinaryPrimitives.ReadUInt64LittleEndian(bytes) : 0;
	}

	public bool Protect(nint address, int size, uint newProtect, out uint oldProtect)
	{
		return NativeApi.VirtualProtectEx(_handle, address, (nuint)size, newProtect, out oldProtect);
	}

	public nint CreateThread(nint start, nint parameter, out int threadId)
	{
		return NativeApi.CreateRemoteThread(_handle, IntPtr.Zero, 0u, start, parameter, 0u, out threadId);
	}

	public bool WaitThread(nint thread, int milliseconds, out uint exitCode)
	{
		exitCode = 0u;
		uint wait = NativeApi.WaitForSingleObject(thread, (uint)milliseconds);
		if (wait != 0)
		{
			return false;
		}
		return NativeApi.GetExitCodeThread(thread, out exitCode);
	}

	public nint GetModuleBase(string moduleName)
	{
		nint snapshot = NativeApi.CreateToolhelp32Snapshot(24u, ProcessId);
		if (snapshot == new IntPtr(-1))
		{
			return IntPtr.Zero;
		}
		try
		{
			NativeApi.ModuleEntry32W entry = new NativeApi.ModuleEntry32W
			{
				dwSize = (uint)Marshal.SizeOf<NativeApi.ModuleEntry32W>()
			};
			if (!NativeApi.Module32FirstW(snapshot, ref entry))
			{
				return IntPtr.Zero;
			}
			do
			{
				if (string.Equals(entry.szModule, moduleName, StringComparison.OrdinalIgnoreCase))
				{
					return entry.modBaseAddr;
				}
			}
			while (NativeApi.Module32NextW(snapshot, ref entry));
			return IntPtr.Zero;
		}
		finally
		{
			NativeApi.CloseHandle(snapshot);
		}
	}

	public bool TryInvoke(nint function, ulong[] args, int timeoutMs, out ulong result, out string error)
	{
		result = 0uL;
		error = "";
		if (function == IntPtr.Zero)
		{
			error = "目标函数地址为 0";
			return false;
		}
		uint size = 512u;
		nint block = Allocate(size);
		if (block == IntPtr.Zero)
		{
			error = "远程分配调用桩失败";
			return false;
		}
		nint slot = block;
		nint code = block + 256;
		try
		{
			byte[] stub = BuildCallStub(function, slot, args);
			if (!Write(code, stub, stub.Length))
			{
				error = "写调用桩失败";
				return false;
			}
			byte[] zero = new byte[8];
			Write(slot, zero, 8);
			nint thread = CreateThread(code, IntPtr.Zero, out var tid);
			if (thread == IntPtr.Zero)
			{
				error = $"CreateRemoteThread 失败，Win32 错误 {Marshal.GetLastWin32Error()}";
				return false;
			}
			try
			{
				uint wait = NativeApi.WaitForSingleObject(thread, (uint)timeoutMs);
				if (wait != 0)
				{
					error = $"远程调用超时（{timeoutMs} ms，tid {tid}）";
					return false;
				}
				result = ReadUInt64(slot);
				return true;
			}
			finally
			{
				NativeApi.CloseHandle(thread);
			}
		}
		finally
		{
			Free(block);
		}
	}

	private byte[] BuildCallStub(nint function, nint slot, ulong[] args)
	{
		List<byte> code = new List<byte>(96);
		code.Add(83);
		code.AddRange(new _003C_003Ez__ReadOnlyArray<byte>(new byte[2] { 72, 187 }));
		code.AddRange(BitConverter.GetBytes((ulong)slot));
		code.AddRange(new _003C_003Ez__ReadOnlyArray<byte>(new byte[4] { 72, 131, 236, 32 }));
		byte[][] movs = new byte[4][]
		{
			new byte[2] { 72, 185 },
			new byte[2] { 72, 186 },
			new byte[2] { 73, 184 },
			new byte[2] { 73, 185 }
		};
		for (int i = 0; i < args.Length && i < movs.Length; i++)
		{
			code.AddRange(movs[i]);
			code.AddRange(BitConverter.GetBytes(args[i]));
		}
		code.AddRange(new _003C_003Ez__ReadOnlyArray<byte>(new byte[2] { 72, 184 }));
		code.AddRange(BitConverter.GetBytes((ulong)function));
		code.AddRange(new _003C_003Ez__ReadOnlyArray<byte>(new byte[2] { 255, 208 }));
		code.AddRange(new _003C_003Ez__ReadOnlyArray<byte>(new byte[3] { 72, 137, 3 }));
		code.AddRange(new _003C_003Ez__ReadOnlyArray<byte>(new byte[4] { 72, 131, 196, 32 }));
		code.Add(91);
		code.Add(195);
		byte[] bytes = code.ToArray();
		NativeApi.FlushInstructionCache(_handle, IntPtr.Zero, 0u);
		return bytes;
	}

	public int TargetArch()
	{
		if (NativeApi.IsWow64Process2(_handle, out var processMachine, out var nativeMachine))
		{
			bool flag;
			switch (processMachine)
			{
			case 0:
				flag = ((nativeMachine == 34404 || nativeMachine == 43620) ? true : false);
				return (!flag) ? 1 : 2;
			case 34404:
			case 43620:
				flag = true;
				break;
			default:
				flag = false;
				break;
			}
			return (!flag) ? 1 : 2;
		}
		if (NativeApi.IsWow64Process(_handle, out var wow64))
		{
			return wow64 ? 1 : 2;
		}
		return 0;
	}

	public string ImagePath()
	{
		StringBuilder buffer = new StringBuilder(1024);
		int size = buffer.Capacity;
		return NativeApi.QueryFullProcessImageNameW(_handle, 0u, buffer, ref size) ? buffer.ToString() : "";
	}

	public void Dispose()
	{
		if (_handle != IntPtr.Zero)
		{
			NativeApi.CloseHandle(_handle);
			_handle = IntPtr.Zero;
		}
	}
}
