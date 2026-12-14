using System.Collections.Generic;

namespace MhyunBox.Services;

public sealed class CaptureResult
{
	public bool Ok;

	public string Message = "";

	public int Port;

	public List<CapturedPayload> Payloads = new List<CapturedPayload>();

	public string PcapPath = "";
}
