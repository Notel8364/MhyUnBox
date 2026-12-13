namespace MhyunBox.Services.BjdProxy;

public static class BjdGate
{
	public const long GameId = 4661334467366178884L;

	public const string PresetName = "布吉岛·新玩法上线";

	public const string Host = "pc.bjdmc.net";

	public const int Port = 25565;

	public const string WindowKeyword = "布吉岛";

	public static bool IsBjd(long gameId)
	{
		return gameId == 4661334467366178884L;
	}

	public static bool IsBjd(ServerPreset? preset)
	{
		return preset != null && !preset.IsPending && IsBjd(preset.GameId);
	}
}
