using System;

namespace MhyunBox.Services;

public sealed class ShopPageResult
{
	public ShopItem[] Items { get; set; } = Array.Empty<ShopItem>();

	public int Total { get; set; }
}
