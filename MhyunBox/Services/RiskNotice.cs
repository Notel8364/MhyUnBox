using System;

namespace MhyunBox.Services;

public static class RiskNotice
{
	public const int RecoveryMinutes = 0;

	public static DateTimeOffset? MarkedUntil => null;

	public static string? AccountMasked => null;

	public static string? Source => null;

	public static bool IsActive => false;

	public static bool ShouldBlockAutomaticRequests => false;

	public static TimeSpan Remaining => TimeSpan.Zero;

	public static event Action? Changed
	{
		add
		{
		}
		remove
		{
		}
	}

	public static void Mark(string maskedAccount, string source)
	{
	}

	public static void Clear()
	{
	}

	public static string? BannerText()
	{
		return null;
	}
}
