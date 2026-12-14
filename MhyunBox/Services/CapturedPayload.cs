namespace MhyunBox.Services;

public sealed class CapturedPayload
{
	public string Hex = "";

	public int SrcPort;

	public int DstPort;

	public int Length => (Hex.Length + 1) / 2;

	public string BodyHex
	{
		get
		{
			if (Length < 2)
			{
				return "";
			}
			return Hex.Substring(4);
		}
	}
}
