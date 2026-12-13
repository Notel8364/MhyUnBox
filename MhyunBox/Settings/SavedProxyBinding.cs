namespace MhyunBox.Settings;

public sealed class SavedProxyBinding
{
	public string ServerName { get; set; } = "";

	public string Channel { get; set; } = "";

	public string Account { get; set; } = "";

	public string RoleName { get; set; } = "";

	public int ListenPort { get; set; }

	/// <summary>上次实际连接的目标地址/端口/GameId。预设被删或数据目录换位置时，
	/// 自启仍可据此拉起代理（用户定版 2026-12-11：登录与代理不加限制）。</summary>
	public string Host { get; set; } = "";

	public int Port { get; set; }

	public long GameId { get; set; }
}
