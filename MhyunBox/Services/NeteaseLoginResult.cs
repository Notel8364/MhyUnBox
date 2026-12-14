namespace MhyunBox.Services;

public sealed class NeteaseLoginResult
{
	public bool Success;

	public string Message = "";

	public string Nickname = "";

	public string EntityId = "";

	public string Token = "";

	public string Channel = "";

	public string CookieJson = "";

	public string VerifyUrl = "";

	public bool SessionExpired;

	public bool RiskControl;

	public string FailureStage = "";

	public string FailureStatus = "";
}
