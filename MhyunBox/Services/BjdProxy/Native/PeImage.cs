using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;

namespace MhyunBox.Services.BjdProxy.Native;

internal sealed class PeImage
{
	internal const uint ScnMemExecute = 536870912u;

	internal const uint ScnMemRead = 1073741824u;

	internal const uint ScnMemWrite = 2147483648u;

	private const ushort DosSignature = 23117;

	private const uint NtSignature = 17744u;

	private const ushort Pe32Magic = 267;

	private const ushort Pe32PlusMagic = 523;

	public byte[] Bytes { get; }

	public uint NtOffset { get; }

	public ushort Machine { get; }

	public ushort Characteristics { get; }

	public ushort NumberOfSections { get; }

	public ushort SizeOfOptionalHeader { get; }

	public bool Is64Bit { get; }

	public bool IsDll => (Characteristics & 0x2000) != 0;

	public ulong ImageBase { get; }

	public uint EntryPointRva { get; }

	public uint SectionAlignment { get; }

	public uint SizeOfImage { get; }

	public uint SizeOfHeaders { get; }

	public PeSection[] Sections { get; }

	public (uint Rva, uint Size)[] Directories { get; }

	public string ArchName
	{
		get
		{
			ushort machine = Machine;
			if (1 == 0)
			{
			}
			string result = machine switch
			{
				34404 => "x64 (64-bit)", 
				332 => "x86 (32-bit)", 
				43620 => "arm64", 
				452 => "arm", 
				_ => $"unknown(0x{Machine:x4})", 
			};
			if (1 == 0)
			{
			}
			return result;
		}
	}

	private PeImage(byte[] bytes)
	{
		Bytes = bytes;
		NtOffset = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(60));
		int opt;
		checked
		{
			int optional = (int)NtOffset + 24;
			ushort magic = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(optional));
			Is64Bit = magic == 523;
			Machine = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan((int)NtOffset + 4));
			Characteristics = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan((int)NtOffset + 22));
			NumberOfSections = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan((int)NtOffset + 6));
			SizeOfOptionalHeader = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan((int)NtOffset + 20));
			opt = optional;
		}
		EntryPointRva = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(opt + 16));
		ImageBase = (Is64Bit ? BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(opt + 24)) : BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(opt + 28)));
		SectionAlignment = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(opt + 32));
		SizeOfImage = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(opt + 56));
		SizeOfHeaders = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(opt + 60));
		int dirOffset = opt + (Is64Bit ? 112 : 96);
		(uint, uint)[] dirs = new (uint, uint)[16];
		for (int i = 0; i < 16; i++)
		{
			int p = dirOffset + i * 8;
			if (p + 8 > bytes.Length)
			{
				break;
			}
			dirs[i] = (BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(p)), BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(p + 4)));
		}
		Directories = dirs;
		int sectionTable = opt + SizeOfOptionalHeader;
		PeSection[] sections = new PeSection[NumberOfSections];
		for (int j = 0; j < NumberOfSections; j++)
		{
			int p2 = sectionTable + j * 40;
			if (p2 + 40 > bytes.Length)
			{
				break;
			}
			sections[j] = new PeSection(ReadName(bytes, p2, 8), BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(p2 + 12)), BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(p2 + 8)), BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(p2 + 20)), BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(p2 + 16)), BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(p2 + 36)));
		}
		Sections = sections;
	}

	public static bool TryParse(byte[] file, out PeImage image, out string error)
	{
		image = null;
		error = "";
		try
		{
			if (file.Length < 64)
			{
				error = "文件太小，不是 PE";
				return false;
			}
			if (BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(0)) != 23117)
			{
				error = "缺少 MZ 头";
				return false;
			}
			uint nt = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(60));
			if (nt == 0 || nt + 24 + 2 > file.Length)
			{
				error = "e_lfanew 越界";
				return false;
			}
			if (BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan((int)nt)) != 17744)
			{
				error = "缺少 PE 头";
				return false;
			}
			ushort magic = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan((int)(nt + 24)));
			if (magic != 267 && magic != 523)
			{
				error = $"可选头 Magic 0x{magic:x4} 不受支持";
				return false;
			}
			PeImage parsed = new PeImage(file);
			if (parsed.SizeOfImage == 0 || parsed.Sections.Length == 0)
			{
				error = "SizeOfImage/节表为空";
				return false;
			}
			image = parsed;
			return true;
		}
		catch (Exception ex)
		{
			error = "PE 解析异常: " + ex.Message;
			return false;
		}
	}

	public uint RvaToOffset(uint rva)
	{
		if (rva < SizeOfHeaders)
		{
			return rva;
		}
		PeSection[] sections = Sections;
		for (int i = 0; i < sections.Length; i++)
		{
			PeSection s = sections[i];
			if (rva >= s.VirtualAddress && rva < s.VirtualAddress + s.FileSpan)
			{
				return rva - s.VirtualAddress + s.RawOffset;
			}
		}
		return 0u;
	}

	public PeSection? SectionForRva(uint rva)
	{
		PeSection[] sections = Sections;
		for (int i = 0; i < sections.Length; i++)
		{
			PeSection s = sections[i];
			if (rva >= s.VirtualAddress && rva < s.VirtualAddress + Math.Max(s.MappedSpan, s.FileSpan))
			{
				return s;
			}
		}
		return null;
	}

	public bool TryGetExport(string name, out uint rva, out bool forwarder)
	{
		rva = 0u;
		forwarder = false;
		var (exportRva, exportSize) = Directories[0];
		if (exportRva == 0)
		{
			return false;
		}
		uint dirOff = RvaToOffset(exportRva);
		if (dirOff == 0)
		{
			return false;
		}
		uint numberOfNames = ReadU32(dirOff + 24);
		uint addressOfFunctions = ReadU32(dirOff + 28);
		uint addressOfNames = ReadU32(dirOff + 32);
		uint addressOfOrdinals = ReadU32(dirOff + 36);
		uint namesOff = RvaToOffset(addressOfNames);
		uint ordinalsOff = RvaToOffset(addressOfOrdinals);
		uint funcsOff = RvaToOffset(addressOfFunctions);
		if (namesOff == 0 || ordinalsOff == 0 || funcsOff == 0)
		{
			return false;
		}
		for (uint i = 0u; i < numberOfNames; i++)
		{
			uint nameRva = ReadU32(namesOff + i * 4);
			uint nameOff = RvaToOffset(nameRva);
			if (nameOff != 0 && string.Equals(ReadCString(nameOff), name, StringComparison.Ordinal))
			{
				int index = ReadU16(ordinalsOff + i * 2);
				rva = ReadU32(funcsOff + (uint)(index * 4));
				forwarder = rva >= exportRva && rva < exportRva + exportSize;
				return rva != 0;
			}
		}
		return false;
	}

	public IReadOnlyList<PeImport> ReadImports()
	{
		List<PeImport> list = new List<PeImport>();
		uint importRva = Directories[1].Rva;
		if (importRva == 0)
		{
			return list;
		}
		uint descOff = RvaToOffset(importRva);
		if (descOff == 0)
		{
			return list;
		}
		int thunkSize = (Is64Bit ? 8 : 4);
		ulong ordinalFlag = (Is64Bit ? 9223372036854775808uL : 2147483648u);
		uint i = 0u;
		while (true)
		{
			uint d = descOff + i * 20;
			if (d + 20 > Bytes.Length)
			{
				break;
			}
			uint nameRva = ReadU32(d + 12);
			uint firstThunk = ReadU32(d + 16);
			uint originalThunk = ReadU32(d);
			if (nameRva == 0 && firstThunk == 0)
			{
				break;
			}
			uint nameOff = RvaToOffset(nameRva);
			string module = ((nameOff != 0) ? ReadCString(nameOff) : $"<rva 0x{nameRva:x}>");
			uint thunkRva = ((originalThunk != 0) ? originalThunk : firstThunk);
			uint thunkOff = RvaToOffset(thunkRva);
			uint iatOff = RvaToOffset(firstThunk);
			List<PeImportSymbol> symbols = new List<PeImportSymbol>();
			if (thunkOff != 0)
			{
				uint k = 0u;
				while (true)
				{
					ulong value = (Is64Bit ? ReadU64(thunkOff + k * 8) : ReadU32(thunkOff + k * 4));
					if (value == 0)
					{
						break;
					}
					uint iatRva = firstThunk + (uint)((int)k * thunkSize);
					if ((value & ordinalFlag) != 0)
					{
						symbols.Add(new PeImportSymbol(null, (ushort)(value & 0xFFFF), ByOrdinal: true, iatRva));
					}
					else
					{
						uint hintNameOff = RvaToOffset((uint)value);
						string symbol = ((hintNameOff != 0) ? ReadCString(hintNameOff + 2) : $"<rva 0x{(uint)value:x}>");
						symbols.Add(new PeImportSymbol(symbol, 0, ByOrdinal: false, iatRva));
					}
					if (k > 65536)
					{
						break;
					}
					k++;
				}
			}
			list.Add(new PeImport(module, symbols.ToArray()));
			if (i > 4096)
			{
				break;
			}
			i++;
		}
		return list;
	}

	public IReadOnlyList<PeRelocationBlock> ReadRelocations()
	{
		List<PeRelocationBlock> list = new List<PeRelocationBlock>();
		var (relocRva, relocSize) = Directories[5];
		if (relocRva == 0 || relocSize == 0)
		{
			return list;
		}
		uint off = RvaToOffset(relocRva);
		if (off == 0)
		{
			return list;
		}
		uint blockSize;
		for (uint end = off + relocSize; off + 8 <= end && off + 8 <= Bytes.Length; off += blockSize)
		{
			uint pageRva = ReadU32(off);
			blockSize = ReadU32(off + 4);
			if (blockSize < 8 || off + blockSize > Bytes.Length)
			{
				break;
			}
			int count = (int)((blockSize - 8) / 2);
			ushort[] entries = new ushort[count];
			for (int i = 0; i < count; i++)
			{
				entries[i] = ReadU16(off + 8 + (uint)(i * 2));
			}
			list.Add(new PeRelocationBlock(pageRva, entries));
		}
		return list;
	}

	public PeTlsInfo? ReadTls()
	{
		var (tlsRva, tlsSize) = Directories[9];
		if (tlsRva == 0 || tlsSize == 0)
		{
			return null;
		}
		uint off = RvaToOffset(tlsRva);
		if (off == 0)
		{
			return null;
		}
		ulong callbacks = (Is64Bit ? ReadU64(off + 24) : ReadU32(off + 12));
		uint callbacksRva = (uint)((callbacks != 0L && callbacks >= ImageBase) ? (callbacks - ImageBase) : 0u);
		uint zeroFill = ReadU32(off + (uint)(Is64Bit ? 32 : 16));
		uint characteristics = ReadU32(off + (uint)(Is64Bit ? 36 : 20));
		return new PeTlsInfo(callbacks, callbacksRva, zeroFill, characteristics);
	}

	public static uint ProtectionFor(PeSection section)
	{
		uint result;
		if (section.IsExecutable)
		{
			if (section.IsWritable)
			{
				result = 64u;
			}
			else
			{
				result = (section.IsReadable ? 32u : 64u);
			}
		}
		else
		{
			result = (section.IsWritable ? 4u : 2u);
		}
		return result;
	}

	private static string ReadName(byte[] buffer, int offset, int max)
	{
		int end;
		for (end = offset; end < offset + max && end < buffer.Length && buffer[end] != 0; end++)
		{
		}
		return Encoding.ASCII.GetString(buffer, offset, end - offset);
	}

	private string ReadCString(uint offset)
	{
		if (offset >= Bytes.Length)
		{
			return "";
		}
		int end;
		for (end = (int)offset; end < Bytes.Length && Bytes[end] != 0; end++)
		{
		}
		return Encoding.ASCII.GetString(Bytes, (int)offset, end - (int)offset);
	}

	private ushort ReadU16(uint offset)
	{
		return (ushort)((offset + 2 <= Bytes.Length) ? BinaryPrimitives.ReadUInt16LittleEndian(Bytes.AsSpan((int)offset)) : 0);
	}

	private uint ReadU32(uint offset)
	{
		return (offset + 4 <= Bytes.Length) ? BinaryPrimitives.ReadUInt32LittleEndian(Bytes.AsSpan((int)offset)) : 0u;
	}

	private ulong ReadU64(uint offset)
	{
		return (offset + 8 <= Bytes.Length) ? BinaryPrimitives.ReadUInt64LittleEndian(Bytes.AsSpan((int)offset)) : 0;
	}
}
