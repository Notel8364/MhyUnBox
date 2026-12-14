namespace MhyunBox.Services;

public sealed class ShopPurchaseResult
{
	public bool Success { get; set; }

	public string OrderId { get; set; } = "";

	public string Message { get; set; } = "";
}
