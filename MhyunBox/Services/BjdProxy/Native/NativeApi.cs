using System.Runtime.InteropServices;
using System.Text;

namespace MhyunBox.Services.BjdProxy.Native;

internal static class NativeApi
{
	internal delegate bool EnumWindowsProc(nint window, nint param);

	internal struct MibTcpRowOwnerPid
	{
		public uint dwState;

		public uint dwLocalAddr;

		public uint dwLocalPort;

		public uint dwRemoteAddr;

		public uint dwRemotePort;

		public uint dwOwningPid;
	}

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	internal struct ProcessEntry32W
	{
		public uint dwSize;

		public uint cntUsage;

		public uint th32ProcessID;

		public nint th32DefaultHeapID;

		public uint th32ModuleID;

		public uint cntThreads;

		public uint th32ParentProcessID;

		public int pcPriClassBase;

		public uint dwFlags;

		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
		public string szExeFile;
	}

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	internal struct ModuleEntry32W
	{
		public uint dwSize;

		public uint th32ModuleID;

		public uint th32ProcessID;

		public uint GlblcntUsage;

		public uint ProccntUsage;

		public nint modBaseAddr;

		public uint modBaseSize;

		public nint hModule;

		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
		public string szModule;

		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
		public string szExePath;
	}

	internal struct Luid
	{
		public uint Low;

		public int High;
	}

	internal struct TokenPrivileges
	{
		public uint PrivilegeCount;

		public Luid Luid;

		public uint Attributes;
	}

	internal const uint PageNoAccess = 1u;

	internal const uint PageReadOnly = 2u;

	internal const uint PageReadWrite = 4u;

	internal const uint PageExecuteRead = 32u;

	internal const uint PageExecuteReadWrite = 64u;

	internal const uint PageGuard = 256u;

	internal const uint MemCommit = 4096u;

	internal const uint MemReserve = 8192u;

	internal const uint MemRelease = 32768u;

	internal const uint ProcessCreateThread = 2u;

	internal const uint ProcessQueryInformation = 1024u;

	internal const uint ProcessVmOperation = 8u;

	internal const uint ProcessVmWrite = 32u;

	internal const uint ProcessVmRead = 16u;

	internal const uint TokenAdjustPrivileges = 32u;

	internal const uint TokenQuery = 8u;

	internal const uint SePrivilegeEnabled = 2u;

	internal const uint Th32csSnapProcess = 2u;

	internal const uint Th32csSnapModule = 8u;

	internal const uint Th32csSnapModule32 = 16u;

	internal const uint Infinite = uint.MaxValue;

	internal const uint DllProcessAttach = 1u;

	internal const uint DllProcessDetach = 0u;

	internal const ushort ImageFileMachineAmd64 = 34404;

	internal const ushort ImageFileMachineArm64 = 43620;

	internal const ushort ImageFileMachineUnknown = 0;

	internal const uint LoadLibrarySearchDllLoadDir = 256u;

	internal const uint LoadLibrarySearchDefaultDirs = 4096u;

	internal const int AfInet = 2;

	internal const int TcpTableOwnerPidAll = 5;

	internal const uint TcpStateEstablished = 5u;

	internal const uint ErrorInsufficientBuffer = 122u;

	internal const int MibTcpRowOwnerPidSize = 24;

	[DllImport("kernel32", SetLastError = true)]
	internal static extern nint OpenProcess(uint access, bool inheritHandle, int processId);

	[DllImport("kernel32", SetLastError = true)]
	internal static extern bool CloseHandle(nint handle);

	[DllImport("kernel32", SetLastError = true)]
	internal static extern nint VirtualAllocEx(nint process, nint address, nuint size, uint type, uint protect);

	[DllImport("kernel32", SetLastError = true)]
	internal static extern bool VirtualFreeEx(nint process, nint address, nuint size, uint type);

	[DllImport("kernel32", SetLastError = true)]
	internal static extern bool VirtualProtectEx(nint process, nint address, nuint size, uint newProtect, out uint oldProtect);

	[DllImport("kernel32", SetLastError = true)]
	internal static extern bool ReadProcessMemory(nint process, nint address, byte[] buffer, nuint size, out nuint read);

	[DllImport("kernel32", SetLastError = true)]
	internal static extern bool WriteProcessMemory(nint process, nint address, byte[] buffer, nuint size, out nuint written);

	[DllImport("kernel32", SetLastError = true)]
	internal static extern nint CreateRemoteThread(nint process, nint attributes, nuint stackSize, nint start, nint parameter, uint flags, out int threadId);

	[DllImport("kernel32", SetLastError = true)]
	internal static extern uint WaitForSingleObject(nint handle, uint milliseconds);

	[DllImport("kernel32", SetLastError = true)]
	internal static extern bool GetExitCodeThread(nint thread, out uint exitCode);

	[DllImport("kernel32", SetLastError = true)]
	internal static extern bool GetExitCodeProcess(nint process, out uint exitCode);

	[DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
	internal static extern nint GetModuleHandleW(string moduleName);

	[DllImport("kernel32", BestFitMapping = false, CharSet = CharSet.Ansi, SetLastError = true)]
	internal static extern nint GetProcAddress(nint module, string procName);

	[DllImport("kernel32", EntryPoint = "GetProcAddress", SetLastError = true)]
	internal static extern nint GetProcAddressOrdinal(nint module, nint ordinal);

	[DllImport("kernel32", SetLastError = true)]
	internal static extern bool VirtualProtectRaw(nint address, nuint size, uint newProtect, out uint oldProtect);

	[DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
	internal static extern nint LoadLibraryW(string path);

	[DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
	internal static extern nint LoadLibraryExW(string path, nint file, uint flags);

	[DllImport("kernel32", SetLastError = true)]
	internal static extern bool FreeLibrary(nint module);

	[DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
	internal static extern bool GetModuleFileNameW(nint module, StringBuilder buffer, int size);

	[DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
	internal static extern bool QueryFullProcessImageNameW(nint process, uint flags, StringBuilder buffer, ref int size);

	[DllImport("kernel32", SetLastError = true)]
	internal static extern nint CreateToolhelp32Snapshot(uint flags, int processId);

	[DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
	internal static extern bool Process32FirstW(nint snapshot, ref ProcessEntry32W entry);

	[DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
	internal static extern bool Process32NextW(nint snapshot, ref ProcessEntry32W entry);

	[DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
	internal static extern bool Module32FirstW(nint snapshot, ref ModuleEntry32W entry);

	[DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
	internal static extern bool Module32NextW(nint snapshot, ref ModuleEntry32W entry);

	[DllImport("kernel32", SetLastError = true)]
	internal static extern bool GetProcessTimes(nint process, out long creation, out long exit, out long kernel, out long user);

	[DllImport("kernel32", SetLastError = true)]
	internal static extern bool IsWow64Process2(nint process, out ushort processMachine, out ushort nativeMachine);

	[DllImport("kernel32", SetLastError = true)]
	internal static extern bool IsWow64Process(nint process, out bool wow64);

	[DllImport("kernel32", SetLastError = true)]
	internal static extern bool OpenProcessToken(nint process, uint access, out nint token);

	[DllImport("kernel32", SetLastError = true)]
	internal static extern bool FlushInstructionCache(nint process, nint address, nuint size);

	[DllImport("advapi32", CharSet = CharSet.Unicode, SetLastError = true)]
	internal static extern bool LookupPrivilegeValueW(string? system, string name, out long luid);

	[DllImport("advapi32", SetLastError = true)]
	internal static extern bool AdjustTokenPrivileges(nint token, bool disableAll, ref TokenPrivileges newState, uint bufferLength, nint previous, nint returnLength);

	[DllImport("user32", CharSet = CharSet.Unicode)]
	internal static extern bool EnumWindows(EnumWindowsProc callback, nint param);

	[DllImport("user32", CharSet = CharSet.Unicode)]
	internal static extern int GetWindowTextW(nint window, StringBuilder text, int max);

	[DllImport("user32", CharSet = CharSet.Unicode)]
	internal static extern int GetWindowTextLengthW(nint window);

	[DllImport("user32")]
	internal static extern bool IsWindowVisible(nint window);

	[DllImport("user32")]
	internal static extern uint GetWindowThreadProcessId(nint window, out int processId);

	[DllImport("user32", CharSet = CharSet.Unicode)]
	internal static extern nint FindWindowW(string? className, string? windowName);

	[DllImport("iphlpapi.dll", SetLastError = true)]
	internal static extern uint GetExtendedTcpTable(nint table, ref int size, bool order, int af, int tableClass, uint reserved);
}
