namespace MhyunBox.Services;

public sealed class OfficialSaltResult
{
	public bool Ok;

	public string Message = "";

	public string? Salt;

	public string? Version;

	public string? LauncherPath;

	public int ControlPort;

	public bool HandshakeDone;

	public bool AlgorithmSelfCheck;

	public int WatchHitPid;
}
