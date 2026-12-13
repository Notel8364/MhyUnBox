using System;

namespace MhyunBox.Services;

public static class ActivationService
{
	public static bool IsActivated => true;

	public static event Action? StateChanged;

	public static string FormatRemaining()
	{
		return "开源版本 · 永久可用";
	}

	public static (bool Ok, int Days, string Message) Activate(string cardKey)
	{
		return (Ok: true, Days: 0, Message: "开源版本无需激活，所有功能已开放");
	}
}
