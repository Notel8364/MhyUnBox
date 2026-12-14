namespace MhyunBox.Services;

public sealed class OfficialLauncherInfo
{
	public string LauncherExe = "";

	public string Directory = "";

	public string Version = "";

	public bool HasMclCommon;

	public bool HasAuthBridgeDll;

	public bool IsRunning;

	public override string ToString()
	{
		return $"{LauncherExe} (版本 {Version}{(HasMclCommon ? ", mcl.common" : "")}{(HasAuthBridgeDll ? ", authdll" : "")})";
	}
}
