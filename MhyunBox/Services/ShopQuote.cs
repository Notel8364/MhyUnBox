namespace MhyunBox.Services;

public sealed class ShopQuote
{
	public string ItemId { get; set; } = "";

	public string Name { get; set; } = "";

	public string Summary { get; set; } = "";

	public string ImageUrl { get; set; } = "";

	public int OriginalDiamonds { get; set; }

	public int FinalDiamonds { get; set; }

	public int OriginalPoints { get; set; }

	public int FinalPoints { get; set; }
}
