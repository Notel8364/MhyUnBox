namespace MhyunBox.Services;

public sealed class SaltSourceComparison
{
	public SaltSourceKind Kind;

	public string Name = "";

	public string Address = "";

	public bool Ok;

	public string? Salt;

	public string Message = "";

	public string Version = "";

	public string StatusLine => Ok ? ("✅ " + Name + "：" + CrcSaltSourceManager.Mask(Salt ?? "")) : ("❌ " + Name + "：" + Message);
}
