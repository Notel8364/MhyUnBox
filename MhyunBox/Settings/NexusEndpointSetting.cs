namespace MhyunBox.Settings;

public sealed class NexusEndpointSetting
{
	public string Key { get; set; } = "";

	public string RoleName { get; set; } = "";

	public int ListenPort { get; set; }

	public bool Enabled { get; set; } = true;

	public bool AutoStart { get; set; }

	public string ClientDir { get; set; } = "";
}
