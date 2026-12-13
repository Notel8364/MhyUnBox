using System;

namespace MhyunBox.Services.BjdProxy.Native;

public sealed class InjectionOptions
{
	public InjectionStrategy Strategy { get; init; } = InjectionStrategy.Auto;

	public int WaitMs { get; init; } = 15000;

	public nint Parameter { get; init; }

	public bool FallbackToLoadLibrary { get; init; } = true;

	public string? InitExport { get; init; }

	public Action<string>? Log { get; init; }
}
