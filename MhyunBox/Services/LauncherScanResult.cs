using System.Collections.Generic;
using System.Linq;

namespace MhyunBox.Services;

public sealed class LauncherScanResult
{
	public List<OfficialLauncherInfo> Launchers = new List<OfficialLauncherInfo>();

	public List<RunningGameInfo> RunningGames = new List<RunningGameInfo>();

	public string PatchlistVersion = "";

	public string Summary = "";

	public OfficialLauncherInfo? FirstLauncher => Launchers.FirstOrDefault();

	public RunningGameInfo? FirstGameWithPort => RunningGames.FirstOrDefault((RunningGameInfo g) => g.LauncherPort > 0);
}
