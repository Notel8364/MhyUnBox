using System;

namespace MhyunBox.Services;

public sealed class BuildStampInfo
{
	public string DllPath { get; init; } = "";

	public long LocalSize { get; init; }

	public string LocalSha256 { get; init; } = "";

	public long? RemoteSize { get; init; }

	public string? RemoteSha256 { get; init; }

	public string? RemoteVersion { get; init; }

	public DateTime? RemoteUpdatedUtc { get; init; }

	public BuildStampStatus Status { get; init; }

	public string StatusText { get; init; } = "";

	public string? RemoteError { get; init; }

	public bool HasLocal => LocalSize > 0 && LocalSha256.Length == 64;
}
