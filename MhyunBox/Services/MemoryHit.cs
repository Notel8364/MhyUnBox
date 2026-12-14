namespace MhyunBox.Services;

public sealed class MemoryHit
{
	public string Value = "";

	public string Address = "";

	public string Encoding = "";

	public string Context = "";

	public string RegionBase = "";

	public long Offset;

	public long RegionSize;

	public override string ToString()
	{
		return $"{Value}  @{Address}  [{Encoding}]" + ((RegionBase.Length > 0) ? $"  base={RegionBase}+0x{Offset:X}" : "") + "  …" + Context + "…";
	}
}
