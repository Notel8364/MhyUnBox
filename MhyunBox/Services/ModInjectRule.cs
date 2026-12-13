using System.Collections.Generic;

namespace MhyunBox.Services;

public sealed class ModInjectRule
{
	public List<string> Keywords { get; } = new List<string>();

	public string SourceFileName { get; set; } = "";

	public string TargetFileName { get; set; } = "";

	public string ModId { get; set; } = "";

	public string ModVersion { get; set; } = "";

	public string Family { get; set; } = "";

	public string Kind { get; set; } = "";

	public string DownloadPage { get; set; } = "";
}
