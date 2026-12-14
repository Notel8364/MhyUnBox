using System.Threading;

namespace MhyunBox.Services;

public static class ServerAutoDiscovery
{
	private static int _reported;

	public static void Start(int delaySeconds = 8)
	{
		if (Interlocked.Exchange(ref _reported, 1) == 0)
		{
			LogHelper.Log("[服务器自动发现] 已停用：预设只保留「元素之诗 / 失落世界」，不再后台主动添加其它服务器。");
		}
	}
}
