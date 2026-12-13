namespace MhyunBox.Services.BjdProxy.Native;

internal readonly record struct PeSection(string Name, uint VirtualAddress, uint VirtualSize, uint RawOffset, uint RawSize, uint Characteristics)
{
	public uint FileSpan => (RawSize != 0) ? RawSize : VirtualSize;

	public uint MappedSpan => (VirtualSize != 0) ? VirtualSize : RawSize;

	public bool IsExecutable => (Characteristics & 0x20000000) != 0;

	public bool IsWritable => (Characteristics & 0x80000000u) != 0;

	public bool IsReadable => (Characteristics & 0x40000000) != 0;
}
