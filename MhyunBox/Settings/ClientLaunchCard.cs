namespace MhyunBox.Settings;

public sealed class ClientLaunchCard
{
	public string Name { get; set; } = "";

	public string PresetName { get; set; } = "";

	public string ClientRoot { get; set; } = "";

	public string VersionDir { get; set; } = "";

	public string DirectAddress { get; set; } = "";

	public string JavaHome { get; set; } = "";

	public bool AutoStart { get; set; }
}
