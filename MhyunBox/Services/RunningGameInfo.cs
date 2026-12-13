namespace MhyunBox.Services;

public sealed class RunningGameInfo
{
	public int Pid;

	public string ProcessName = "";

	public int ControlPort;

	public int LauncherPort;

	public int GameIdShort;

	public bool HasGameId;

	public long LauncherGameId;

	public int UserId;

	public string Token = "";

	public string CommandLine = "";
}
