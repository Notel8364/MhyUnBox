using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace MhyunBox.Services;

public static class GameMemoryScanner
{
	private struct MEMORY_BASIC_INFORMATION
	{
		public nint BaseAddress;

		public nint AllocationBase;

		public int AllocationProtect;

		public nint RegionSize;

		public int State;

		public int Protect;

		public int Type;
	}

	private const uint PROCESS_QUERY_INFORMATION = 1024u;

	private const uint PROCESS_VM_READ = 16u;

	private const uint PROCESS_VM_OPERATION = 8u;

	private const int PAGE_NOACCESS = 1;

	private const int MEM_COMMIT = 4096;

	private const int ChunkSize = 4194304;

	private const long MaxScanBytes = 3221225472L;

	private static readonly Regex Hex32 = new Regex("(?<![0-9A-Za-z])([0-9A-Fa-f]{32})(?![0-9A-Za-z])", RegexOptions.Compiled);

	public static int FilteredCount;

	public static readonly Dictionary<string, int> FilterReasons = new Dictionary<string, int>();

	private static readonly string[] BuiltinBlacklist = new string[9] { "00000000000000000000000000000000", "FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF", "11111111111111111111111111111111", "0123456789ABCDEF0123456789ABCDEF", "ABCDEF0123456789ABCDEF0123456789", "A1B2C3D4E5F60718293A4B5C6D7E8F9", "DEADBEEFDEADBEEFDEADBEEFDEADBEEF", "CAFEBABECAFEBABECAFEBABECAFEBABE", "12345678123456781234567812345678" };

	public static HashSet<string> CustomBlacklist { get; set; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern nint OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool CloseHandle(nint hObject);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool ReadProcessMemory(nint hProcess, nint lpBaseAddress, byte[] lpBuffer, int dwSize, out int lpNumberOfBytesRead);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern int VirtualQueryEx(nint hProcess, nint lpAddress, out MEMORY_BASIC_INFORMATION lpBuffer, int dwLength);

	public static async Task<List<MemoryHit>> ScanForSaltAsync(int pid, long maxBytes = 3221225472L, CancellationToken ct = default(CancellationToken))
	{
		return await Task.Run(() => ScanTextCore(pid, maxBytes, ct));
	}

	private static List<MemoryHit> ScanTextCore(int pid, long maxBytes, CancellationToken ct)
	{
		List<MemoryHit> hits = new List<MemoryHit>();
		nint h = OpenProcess(1048u, bInheritHandle: false, pid);
		if (h == IntPtr.Zero)
		{
			int err = Marshal.GetLastWin32Error();
			LogHelper.Salt($"[内存] OpenProcess({pid}) 失败，Win32 错误 {err}" + ((err == 5) ? "（访问被拒绝 —— 需要以管理员运行本程序）" : ""));
			return hits;
		}
		try
		{
			long scanned = 0L;
			nint addr = IntPtr.Zero;
			byte[] buf = new byte[4194304];
			MEMORY_BASIC_INFORMATION mbi;
			while (scanned < maxBytes && !ct.IsCancellationRequested && VirtualQueryEx(h, addr, out mbi, Marshal.SizeOf(typeof(MEMORY_BASIC_INFORMATION))) != 0)
			{
				long region = ((IntPtr)mbi.RegionSize).ToInt64();
				if (region <= 0)
				{
					break;
				}
				if ((mbi.State & 0x1000) != 0 && (mbi.Protect & 1) == 0)
				{
					long toRead = Math.Min(region, maxBytes - scanned);
					for (long off = 0L; off < toRead; off += 4194304)
					{
						if (ct.IsCancellationRequested)
						{
							break;
						}
						int want = (int)Math.Min(4194304L, toRead - off);
						nint readAt = new IntPtr(((IntPtr)mbi.BaseAddress).ToInt64() + off);
						if (!ReadProcessMemory(h, readAt, buf, want, out var got) || got <= 0)
						{
							break;
						}
						scanned += got;
						FindInBlock(buf, got, ((IntPtr)readAt).ToInt64(), hits);
					}
				}
				addr = new IntPtr(((IntPtr)mbi.BaseAddress).ToInt64() + region);
			}
			LogHelper.Salt($"[内存] 扫描结束：扫描 {scanned / 1048576} MB，命中 {hits.Count} 个候选");
		}
		catch (Exception ex)
		{
			LogHelper.Salt("[内存] 扫描异常: " + ex.GetType().Name + ": " + ex.Message);
		}
		finally
		{
			CloseHandle(h);
		}
		return hits;
	}

	private static void FindInBlock(byte[] buf, int len, long blockAddr, List<MemoryHit> hits)
	{
		int limit = len - 32;
		for (int i = 0; i <= limit; i++)
		{
			if (IsHex(buf[i]) && IsHex(buf[i + 31]))
			{
				int k;
				for (k = 1; k < 32 && IsHex(buf[i + k]); k++)
				{
				}
				if (k >= 32 && (i <= 0 || !IsAlnum(buf[i - 1])) && (i + 32 >= len || !IsAlnum(buf[i + 32])))
				{
					AddHitBytes(hits, buf, i, 1, blockAddr + i, "ASCII");
					i += 31;
				}
			}
		}
		int limitU = len - 64;
		for (int j = 0; j <= limitU; j++)
		{
			if (buf[j + 1] == 0 && IsHex(buf[j]) && buf[j + 63] == 0 && IsHex(buf[j + 62]))
			{
				int l;
				for (l = 1; l < 32 && buf[j + l * 2 + 1] == 0 && IsHex(buf[j + l * 2]); l++)
				{
				}
				if (l >= 32 && (j < 2 || buf[j - 1] != 0 || !IsAlnum(buf[j - 2])) && (j + 64 >= len || buf[j + 65] != 0 || !IsAlnum(buf[j + 64])))
				{
					AddHitBytes(hits, buf, j, 2, blockAddr + j, "UTF-16LE");
					j += 63;
				}
			}
		}
	}

	private static bool IsHex(byte b)
	{
		return (b >= 48 && b <= 57) || (b >= 97 && b <= 102) || (b >= 65 && b <= 70);
	}

	private static bool IsAlnum(byte b)
	{
		return (b >= 48 && b <= 57) || (b >= 97 && b <= 122) || (b >= 65 && b <= 90);
	}

	private static void AddHitBytes(List<MemoryHit> hits, byte[] buf, int start, int stride, long addr, string enc)
	{
		StringBuilder val = new StringBuilder(32);
		for (int k = 0; k < 32; k++)
		{
			val.Append((char)buf[start + k * stride]);
		}
		string v = val.ToString().ToUpperInvariant();
		if (!IsPlausibleSalt(v))
		{
			return;
		}
		int same = 0;
		foreach (MemoryHit h in hits)
		{
			if (h.Value == v && h.Encoding == enc)
			{
				same++;
			}
		}
		if (same < 3)
		{
			StringBuilder ctx = new StringBuilder();
			int from = Math.Max(0, start - 40);
			int to = Math.Min(buf.Length, start + 32 * stride + 40);
			for (int p = from; p < to; p++)
			{
				byte c = buf[p];
				ctx.Append((char)((c >= 32 && c < 127) ? c : 46));
			}
			hits.Add(new MemoryHit
			{
				Value = v,
				Address = "0x" + addr.ToString("X"),
				Encoding = enc,
				Context = ctx.ToString()
			});
		}
	}

	private static void NoteFiltered(string reason)
	{
		FilteredCount++;
		FilterReasons[reason] = ((!FilterReasons.TryGetValue(reason, out var n)) ? 1 : (n + 1));
	}

	public static bool IsPlausibleSalt(string hex)
	{
		if (string.IsNullOrEmpty(hex) || hex.Length != 32)
		{
			return false;
		}
		string s = hex.ToUpperInvariant();
		string[] builtinBlacklist = BuiltinBlacklist;
		foreach (string b in builtinBlacklist)
		{
			if (s == b)
			{
				NoteFiltered("内置黑名单");
				return false;
			}
		}
		if (CustomBlacklist.Contains(s))
		{
			NoteFiltered("用户黑名单");
			return false;
		}
		bool allSame = true;
		for (int j = 1; j < 32; j++)
		{
			if (s[j] != s[0])
			{
				allSame = false;
				break;
			}
		}
		if (allSame)
		{
			NoteFiltered("全同字符");
			return false;
		}
		int[] periods = new int[4] { 2, 4, 8, 16 };
		int[] array = periods;
		for (int k = 0; k < array.Length; k++)
		{
			int p = array[k];
			bool repeat = true;
			for (int l = p; l < 32; l++)
			{
				if (s[l] != s[l % p])
				{
					repeat = false;
					break;
				}
			}
			if (repeat)
			{
				NoteFiltered("周期重复(" + p + ")");
				return false;
			}
		}
		int steps = 0;
		for (int m = 1; m < 32; m++)
		{
			int a = "0123456789ABCDEF".IndexOf(s[m - 1]);
			int b2 = "0123456789ABCDEF".IndexOf(s[m]);
			if (a >= 0 && b2 >= 0 && (a + 1) % 16 == b2)
			{
				steps++;
			}
		}
		if (steps >= 24)
		{
			NoteFiltered("连续步进");
			return false;
		}
		HashSet<char> kinds = new HashSet<char>();
		for (int n = 0; n < 32; n++)
		{
			kinds.Add(s[n]);
		}
		if (kinds.Count <= 8)
		{
			NoteFiltered("字符种类过少(" + kinds.Count + ")");
			return false;
		}
		return true;
	}

	public static async Task<List<MemoryHit>> ScanForBinarySaltAsync(int pid, IEnumerable<string> hexSalts, long maxBytes = 3221225472L, CancellationToken ct = default(CancellationToken))
	{
		return await Task.Run(() => ScanBinaryCore(pid, hexSalts, maxBytes, ct));
	}

	private static List<MemoryHit> ScanBinaryCore(int pid, IEnumerable<string> hexSalts, long maxBytes, CancellationToken ct)
	{
		List<MemoryHit> hits = new List<MemoryHit>();
		List<byte[]> patterns = new List<byte[]>();
		List<string> labels = new List<string>();
		foreach (string s in hexSalts)
		{
			string t = (s ?? "").Trim();
			if (t.Length == 32)
			{
				try
				{
					patterns.Add(Convert.FromHexString(t));
					labels.Add(t.ToUpperInvariant());
				}
				catch
				{
				}
			}
		}
		if (patterns.Count == 0)
		{
			return hits;
		}
		nint h = OpenProcess(1048u, bInheritHandle: false, pid);
		if (h == IntPtr.Zero)
		{
			int err = Marshal.GetLastWin32Error();
			LogHelper.Salt($"[内存-二进制] OpenProcess({pid}) 失败，Win32 错误 {err}");
			return hits;
		}
		try
		{
			long scanned = 0L;
			nint addr = IntPtr.Zero;
			byte[] buf = new byte[4194304];
			MEMORY_BASIC_INFORMATION mbi;
			while (scanned < maxBytes && !ct.IsCancellationRequested && VirtualQueryEx(h, addr, out mbi, Marshal.SizeOf(typeof(MEMORY_BASIC_INFORMATION))) != 0)
			{
				long region = ((IntPtr)mbi.RegionSize).ToInt64();
				if (region <= 0)
				{
					break;
				}
				if ((mbi.State & 0x1000) != 0 && (mbi.Protect & 1) == 0)
				{
					long toRead = Math.Min(region, maxBytes - scanned);
					for (long off = 0L; off < toRead; off += 4194304)
					{
						if (ct.IsCancellationRequested)
						{
							break;
						}
						int want = (int)Math.Min(4194304L, toRead - off);
						nint readAt = new IntPtr(((IntPtr)mbi.BaseAddress).ToInt64() + off);
						if (!ReadProcessMemory(h, readAt, buf, want, out var got) || got <= 0)
						{
							break;
						}
						scanned += got;
						FindBinary(buf, got, ((IntPtr)readAt).ToInt64(), ((IntPtr)mbi.BaseAddress).ToInt64(), region, patterns, labels, hits);
					}
				}
				addr = new IntPtr(((IntPtr)mbi.BaseAddress).ToInt64() + region);
			}
			LogHelper.Salt($"[内存-二进制] 扫描结束：{scanned / 1048576} MB，模式 {patterns.Count} 个，命中 {hits.Count} 处");
		}
		catch (Exception ex)
		{
			LogHelper.Salt("[内存-二进制] 扫描异常: " + ex.GetType().Name + ": " + ex.Message);
		}
		finally
		{
			CloseHandle(h);
		}
		return hits;
	}

	private static void FindBinary(byte[] buf, int len, long blockAddr, long regionBase, long regionSize, List<byte[]> patterns, List<string> labels, List<MemoryHit> hits)
	{
		for (int p = 0; p < patterns.Count; p++)
		{
			byte[] pat = patterns[p];
			if (pat.Length == 0 || pat.Length > len)
			{
				continue;
			}
			byte first = pat[0];
			byte last = pat[^1];
			int n = pat.Length;
			int limit = len - n;
			for (int i = 0; i <= limit; i++)
			{
				if (buf[i] != first || buf[i + n - 1] != last)
				{
					continue;
				}
				int k;
				for (k = 1; k < n - 1 && buf[i + k] == pat[k]; k++)
				{
				}
				if (k >= n - 1)
				{
					StringBuilder ctx = new StringBuilder();
					int from = Math.Max(0, i - 32);
					int to = Math.Min(len, i + n + 32);
					for (int q = from; q < to; q++)
					{
						byte c = buf[q];
						ctx.Append((char)((c >= 32 && c < 127) ? c : 46));
					}
					long hitAddr = blockAddr + i;
					hits.Add(new MemoryHit
					{
						Value = labels[p],
						Address = "0x" + hitAddr.ToString("X"),
						Encoding = "BIN(" + n + "B)",
						Context = ctx.ToString(),
						RegionBase = "0x" + regionBase.ToString("X"),
						Offset = hitAddr - regionBase,
						RegionSize = regionSize
					});
					if (hits.Count > 200)
					{
						return;
					}
				}
			}
		}
	}

	public static string SaveHits(List<MemoryHit> hits, int port = 0)
	{
		string dir = Path.Combine(Path.GetTempPath(), "MhyunBoxCapture");
		Directory.CreateDirectory(dir);
		CleanupOldHitFiles(dir);
		string file = Path.Combine(dir, $"memsalt_{port}_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
		using (StreamWriter w = new StreamWriter(file, append: false, Encoding.UTF8))
		{
			w.WriteLine($"# 内存扫描候选 {hits.Count} 个  pid={port}  {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
			w.WriteLine("# 列：值\t地址\t编码\t区域基址\t偏移(hex)\t区域大小\t上下文");
			foreach (MemoryHit h in hits)
			{
				w.WriteLine($"{h.Value}\t{h.Address}\t{h.Encoding}\t{h.RegionBase}\t0x{h.Offset:X}\t{h.RegionSize}\t{h.Context}");
			}
		}
		LogHelper.Salt("[内存] 候选清单已保存: " + file);
		return file;
	}

	private static void CleanupOldHitFiles(string dir)
	{
		try
		{
			DateTime threshold = DateTime.Now.AddDays(-7.0);
			FileInfo[] files = new DirectoryInfo(dir).GetFiles("memsalt_*.txt");
			foreach (FileInfo f in files)
			{
				if (f.LastWriteTime < threshold)
				{
					f.Delete();
				}
			}
		}
		catch
		{
		}
	}

	public static List<MemoryHit> MatchKnown(List<MemoryHit> hits, IEnumerable<string> knownSalts)
	{
		List<MemoryHit> matched = new List<MemoryHit>();
		HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (string s in knownSalts)
		{
			if (!string.IsNullOrWhiteSpace(s))
			{
				set.Add(s.Trim().ToUpperInvariant());
			}
		}
		foreach (MemoryHit h in hits)
		{
			if (set.Contains(h.Value))
			{
				matched.Add(h);
			}
		}
		return matched;
	}
}
