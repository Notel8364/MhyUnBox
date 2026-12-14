using System;

namespace MhyunBox.Services.BjdProxy.Native;

public sealed record InjectionResult(bool Success, InjectionStrategy Strategy, string Detail, TimeSpan Elapsed, ulong RemoteModuleBase = 0uL, Exception? Error = null)
{
	internal static InjectionResult Fail(InjectionStrategy strategy, string detail, TimeSpan elapsed, ulong module = 0uL, Exception? error = null)
	{
		return new InjectionResult(Success: false, strategy, detail, elapsed, module, error);
	}

	internal static InjectionResult Ok(InjectionStrategy strategy, string detail, TimeSpan elapsed, ulong module = 0uL)
	{
		return new InjectionResult(Success: true, strategy, detail, elapsed, module);
	}

	public override string ToString()
	{
		return $"{(Success ? "成功" : "失败")} [{Strategy}] {Detail} ({Elapsed.TotalMilliseconds:F0} ms)";
	}
}
