using System;
using System.Collections.Generic;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace MhyunBox.Services;

using MhyunBox.Settings;

/// <summary>
/// 全项目统一主题解析中心。
/// 背景：WinUI3 里代码后置（C# 构建 UI）拿不到元素级主题解析——
/// RootGrid.RequestedTheme 只影响 XAML 的 {ThemeResource}，
/// 而 Application.Current.Resources 的代码查找停留在应用级（启动时）主题，
/// 且 Application.Resources.ThemeDictionaries 在 App.xaml 未定义时为空。
/// 因此代码构建的页面必须经过这里按“当前生效主题”取色。
/// </summary>
internal static class ThemeHelper
{
	private static readonly Dictionary<string, ThemeColorPair> Palette = new Dictionary<string, ThemeColorPair>
	{
		// 卡片 / 容器填充：用不透明实色。原先与 WinUI 主题资源一致的半透明值
		// （0xB3/0x0D 等）在壁纸/视频背景上会被直接穿透，面板文字与背景糊在一起。
		// 整体「透明感」由 MainWindow 的 ContentCard 单独控制，内部面板必须实色。
		{ "CardBackgroundFillColorDefaultBrush", new ThemeColorPair(0xFAFFFFFFu, 0xF0222222u) },
		{ "CardBackgroundFillColorSecondaryBrush", new ThemeColorPair(0xF2F6F6F6u, 0xF0282828u) },
		{ "LayerFillColorDefaultBrush", new ThemeColorPair(0xFAFFFFFFu, 0xF02C2C2Cu) },
		{ "AcrylicBackgroundFillColorDefaultBrush", new ThemeColorPair(0xFAF9F9F9u, 0xF02C2C2Cu) },
		// 边框 / 描边
		{ "CardStrokeColorDefaultBrush", new ThemeColorPair(0x0F000000u, 0x19FFFFFFu) },
		{ "ControlStrokeColorDefaultBrush", new ThemeColorPair(0x0F000000u, 0x12FFFFFFu) },
		// 控件填充
		{ "ControlFillColorSecondaryBrush", new ThemeColorPair(0x80F9F9F9u, 0x15FFFFFFu) },
		{ "SubtleFillColorSecondaryBrush", new ThemeColorPair(0x09000000u, 0x0FFFFFFF) },
		// 状态色
		{ "SystemFillColorCautionBrush", new ThemeColorPair(0xFF9D5D00u, 0xFFFCE100) },
		// 文本（代码后置 Foreground 兜底用）
		{ "TextFillColorPrimaryBrush", new ThemeColorPair(0xE4000000u, 0xFFFFFFFFu) },
		{ "TextFillColorSecondaryBrush", new ThemeColorPair(0x9B000000u, 0xC5FFFFFF) },
		// 页面背景
		{ "ApplicationPageBackgroundThemeBrush", new ThemeColorPair(0xFFF3F3F3u, 0xFF202020) },
		{ "SolidBackgroundFillColorBase", new ThemeColorPair(0xFFF3F3F3u, 0xFF202020) }
	};

	/// <summary>当前是否深色主题（跟随 RootGrid 实际生效主题）。</summary>
	public static bool IsDark
	{
		get
		{
			try
			{
				ElementTheme theme = MainWindow.Instance?.AppElementTheme ?? ElementTheme.Default;
				if (theme != ElementTheme.Default)
				{
					return theme == ElementTheme.Dark;
				}
			}
			catch
			{
			}
			try
			{
				return Application.Current?.RequestedTheme == ApplicationTheme.Dark;
			}
			catch
			{
				return false;
			}
		}
	}

	/// <summary>当前是否黑底深色主题（ThemeMode = black，深色的不透明变体：内容块/选项全黑底，文字清晰）。</summary>
	public static bool IsBlack
	{
		get
		{
			try
			{
				return string.Equals(SettingsManager.Instance?.ThemeMode, "black", StringComparison.OrdinalIgnoreCase);
			}
			catch
			{
				return false;
			}
		}
	}

	/// <summary>当前是否「透明浅色」主题（ThemeMode = light-glass）：浅色控件 + 半透明卡片浮在壁纸上。</summary>
	public static bool IsTransparentLight
	{
		get
		{
			try
			{
				return string.Equals(SettingsManager.Instance?.ThemeMode, "light-glass", StringComparison.OrdinalIgnoreCase);
			}
			catch
			{
				return false;
			}
		}
	}

	/// <summary>弹窗/对话框当前应使用的不透明底色：黑底深色=纯黑，普通深色=深灰，浅色=浅灰白。</summary>
	public static Color DialogSurfaceColor()
	{
		bool dark = IsDark;
		if (dark && IsBlack)
		{
			return Color.FromArgb(255, 12, 12, 12);
		}
		return dark ? Color.FromArgb(255, 32, 32, 32) : Color.FromArgb(255, 250, 250, 250);
	}

	/// <summary>
	/// 按当前主题解析主题资源键。返回的画笔始终非 null。
	/// 顺序：强调色特殊处理 → 内置调色板（深浅成对） → 框架资源查找 → 中性兜底。
	/// </summary>
	public static Brush Resolve(string key)
	{
		if (string.IsNullOrEmpty(key))
		{
			return NeutralFill();
		}
		bool dark = IsDark;
		if (string.Equals(key, "AccentFillColorDefaultBrush", StringComparison.Ordinal))
		{
			Brush accent = ResolveSystemColor(dark ? "SystemAccentColorLight2" : "SystemAccentColorDark1");
			if (accent != null)
			{
				return accent;
			}
		}
		if (Palette.TryGetValue(key, out ThemeColorPair pair))
		{
			Color color = dark ? pair.Dark : pair.Light;
			if (dark && IsBlack)
			{
				color = BlackModeColor(key, color);
			}
			return new SolidColorBrush(color);
		}
		// 框架资源兜底：浅色主题下代码查找与应用级主题一致，可直接用；
		// 深色主题下代码查找可能拿到浅色画笔（应用级主题不会跟随切换），只有结果明显是浅色系时才改用中性深色。
		try
		{
			if (Application.Current.Resources.TryGetValue(key, out var value) && value is Brush result)
			{
				if (!dark || !LooksLikeLightBrush(result))
				{
					return result;
				}
			}
		}
		catch
		{
		}
		return NeutralFill(key);
	}

	/// <summary>内容卡片（页面容器）背景，按当前主题实时解析。</summary>
	public static Brush CardBackground()
	{
		return Resolve("CardBackgroundFillColorDefaultBrush");
	}

	/// <summary>
	/// 全局修复下拉/弹层背景穿透：ComboBox 下拉默认用 AcrylicInAppFillColorDefaultBrush，
	/// 在部分环境（无系统级合成支持/深色主题）下几乎全透明，选项文字与页面内容糊在一起。
	/// 这里在应用级 ThemeDictionaries 里把弹层背景和 In-App Acrylic 本体都覆盖为不透明实色，
	/// 随主题切换自动生效。需在 App 启动早期调用一次。
	/// </summary>
	public static void ApplySolidComboPopup()
	{
		try
		{
			bool black = IsBlack;
			ResourceDictionary light = OpaqueLayerResources(false);
			ResourceDictionary dark = OpaqueLayerResources(true, black);
			// 黑底深色：浅色字典也刷成深灰系，防止系统主题探测异常时误用浅底弹窗。
			ResourceDictionary defaultDict = black ? OpaqueLayerResources(true, true) : OpaqueLayerResources(false);
			IDictionary<object, object> themeDictionaries = Application.Current.Resources.ThemeDictionaries;
			themeDictionaries["Light"] = light;
			themeDictionaries["Dark"] = dark;
			themeDictionaries["Default"] = defaultDict;
			LogHelper.Log("[主题] 已应用全局不透明弹层/列表背景覆盖（修复下拉与列表穿透）");
		}
		catch (Exception ex)
		{
			LogHelper.DebugError(ex, "[主题] 应用不透明弹层覆盖失败");
		}
	}

	/// <summary>
	/// 构造一套完全不透明的主题字典：下拉、ContentDialog、Flyout、导航窗格全部实色。
	/// 覆盖 ContentDialogBackground 等键，是从根上解决「透明主题下弹窗/面板被穿透」的关键——
	/// 这些键默认解析到 Acrylic 画笔，在壁纸/视频背景上几乎全透明。
	/// </summary>
	private static ResourceDictionary OpaqueLayerResources(bool dark, bool black = false)
	{
		Color surface = black ? Color.FromArgb(255, 12, 12, 12) : (dark ? Color.FromArgb(255, 32, 32, 32) : Color.FromArgb(255, 250, 250, 250));
		Color surfaceBase = black ? Color.FromArgb(255, 8, 8, 8) : (dark ? Color.FromArgb(255, 24, 24, 24) : Color.FromArgb(255, 243, 243, 243));
		Color stroke = dark || black ? Color.FromArgb(51, 255, 255, 255) : Color.FromArgb(51, 0, 0, 0);
		Color text = dark || black ? Color.FromArgb(255, 255, 255, 255) : Color.FromArgb(228, 0, 0, 0);
		return new ResourceDictionary
		{
			["ComboBoxDropDownBackground"] = new SolidColorBrush(surface),
			["ComboBoxDropDownBorderBrush"] = new SolidColorBrush(stroke),
			["ComboBoxDropDownForeground"] = new SolidColorBrush(text),
			["AcrylicInAppFillColorDefaultBrush"] = new SolidColorBrush(surface),
			["AcrylicInAppFillColorBaseBrush"] = new SolidColorBrush(surfaceBase),
			["AcrylicBackgroundFillColorDefaultBrush"] = new SolidColorBrush(surface),
			["ContentDialogBackground"] = new SolidColorBrush(surface),
			["ContentDialogBorderBrush"] = new SolidColorBrush(stroke),
			["ContentDialogForeground"] = new SolidColorBrush(text),
			["ContentDialogSeparatorBorderBrush"] = new SolidColorBrush(stroke),
			["FlyoutBackground"] = new SolidColorBrush(surface),
			["FlyoutPresenterBackground"] = new SolidColorBrush(surface),
			["FlyoutPresenterBorderBrush"] = new SolidColorBrush(stroke),
			["NavigationViewDefaultPaneBackground"] = new SolidColorBrush(surface),
			["NavigationViewExpandedPaneBackground"] = new SolidColorBrush(surface),
			["NavigationViewTopPaneBackground"] = new SolidColorBrush(surface)
		};
	}

	/// <summary>
	/// 黑底深色：把弹窗/面板进一步刷成纯黑。在 DialogGate 显示弹窗前调用，
	/// 覆盖全局字典的深灰值，实现「左侧导航栏黑、弹窗也是黑」的一致观感。
	/// </summary>
	public static void ApplyBlackDialogSurface(ContentDialog dialog)
	{
		try
		{
			if (dialog == null || !IsBlack || !IsDark)
			{
				return;
			}
			Color surface = Color.FromArgb(255, 12, 12, 12);
			Color stroke = Color.FromArgb(51, 255, 255, 255);
			dialog.Resources["ContentDialogBackground"] = new SolidColorBrush(surface);
			dialog.Resources["ContentDialogBorderBrush"] = new SolidColorBrush(stroke);
			dialog.Resources["ContentDialogForeground"] = new SolidColorBrush(Color.FromArgb(255, 255, 255, 255));
			dialog.Resources["AcrylicInAppFillColorDefaultBrush"] = new SolidColorBrush(surface);
			dialog.Resources["AcrylicInAppFillColorBaseBrush"] = new SolidColorBrush(Color.FromArgb(255, 8, 8, 8));
			dialog.Background = new SolidColorBrush(surface);
		}
		catch
		{
		}
	}

	/// <summary>
	/// 元素级兜底：给单个 ComboBox 的下拉弹层强制不透明背景（应用级覆盖未生效时仍可靠）。
	/// 完整覆盖：弹层背景/边框/前景、In-App Acrylic 本体、选项悬停/选中底色 ——
	/// 半透明层叠在背景图片上就是用户看到的「弹层背景模糊」（DPI 缩放下雾感更明显）。
	/// </summary>
	public static void SolidComboPopup(ComboBox? box)
	{
		try
		{
			if (box == null)
			{
				return;
			}
			bool dark = IsDark;
			Color surface = (dark && IsBlack) ? Color.FromArgb(255, 12, 12, 12) : (dark ? Color.FromArgb(255, 43, 43, 43) : Color.FromArgb(255, 250, 250, 250));
			Color surfaceBase = (dark && IsBlack) ? Color.FromArgb(255, 8, 8, 8) : (dark ? Color.FromArgb(255, 32, 32, 32) : Color.FromArgb(255, 243, 243, 243));
			Color stroke = dark ? Color.FromArgb(51, 255, 255, 255) : Color.FromArgb(51, 0, 0, 0);
			Color text = dark ? Color.FromArgb(255, 255, 255, 255) : Color.FromArgb(228, 0, 0, 0);
			Color subtle = dark ? Color.FromArgb(15, 255, 255, 255) : Color.FromArgb(9, 0, 0, 0);
			box.Resources["ComboBoxDropDownBackground"] = new SolidColorBrush(surface);
			box.Resources["ComboBoxDropDownBorderBrush"] = new SolidColorBrush(stroke);
			box.Resources["AcrylicInAppFillColorDefaultBrush"] = new SolidColorBrush(surface);
			box.Resources["AcrylicInAppFillColorBaseBrush"] = new SolidColorBrush(surfaceBase);
			box.Resources["ComboBoxDropDownForeground"] = new SolidColorBrush(text);
			box.Resources["ComboBoxItemBackgroundPointerOver"] = new SolidColorBrush(subtle);
			box.Resources["ComboBoxItemBackgroundPressed"] = new SolidColorBrush(subtle);
			box.Resources["ComboBoxItemBackgroundSelected"] = new SolidColorBrush(subtle);
			box.Resources["ComboBoxItemBackgroundSelectedPointerOver"] = new SolidColorBrush(subtle);
			box.Resources["ComboBoxItemBackgroundSelectedPressed"] = new SolidColorBrush(subtle);
			// WinUI 3 的 ComboBox 弹层模板用的是 StaticResource 解析出来的 Acrylic 画笔，
			// 只改资源键在部分 DPI/主题下仍会保留毛玻璃（选项列表背景发糊）。
			// 弹层打开后直接改模板里的 PopupBorder 元素，彻底换成实色。
			box.DropDownOpened -= ForceOpaqueDropDown;
			box.DropDownOpened += ForceOpaqueDropDown;
		}
		catch
		{
		}
	}

	/// <summary>弹层打开时把模板 Border 的背景/边框刷成实色，消除 Acrylic 毛玻璃。</summary>
	private static void ForceOpaqueDropDown(object? sender, object e)
	{
		try
		{
			if (sender is not ComboBox box)
			{
				return;
			}
			bool dark = IsDark;
			Color surface = (dark && IsBlack) ? Color.FromArgb(255, 12, 12, 12) : (dark ? Color.FromArgb(255, 43, 43, 43) : Color.FromArgb(255, 250, 250, 250));
			Color stroke = dark ? Color.FromArgb(51, 255, 255, 255) : Color.FromArgb(51, 0, 0, 0);
			Popup? popup = FindPopup(box);
			// 模板里 Popup 的直接子元素是 Grid（PopupLayoutGrid），真正带背景的是
			// 里面的 PopupBorder，所以必须往下找 Border，不能只看 popup.Child。
			Border? border = FindBorder(popup?.Child);
			if (border != null)
			{
				border.Background = new SolidColorBrush(surface);
				border.BorderBrush = new SolidColorBrush(stroke);
			}
		}
		catch
		{
		}
	}

	/// <summary>在控件模板树里找 Popup（ComboBox 的弹层是模板的子元素，不是父级）。</summary>
	private static Popup? FindPopup(DependencyObject root)
	{
		int count = VisualTreeHelper.GetChildrenCount(root);
		for (int i = 0; i < count; i++)
		{
			DependencyObject child = VisualTreeHelper.GetChild(root, i);
			if (child is Popup popup)
			{
				return popup;
			}
			Popup? nested = FindPopup(child);
			if (nested != null)
			{
				return nested;
			}
		}
		return null;
	}

	/// <summary>在弹层模板里找真正承载背景的 Border（PopupBorder 优先）。</summary>
	private static Border? FindBorder(DependencyObject? root)
	{
		if (root == null)
		{
			return null;
		}
		int count = VisualTreeHelper.GetChildrenCount(root);
		for (int i = 0; i < count; i++)
		{
			DependencyObject child = VisualTreeHelper.GetChild(root, i);
			if (child is Border border)
			{
				return border;
			}
			Border? nested = FindBorder(child);
			if (nested != null)
			{
				return nested;
			}
		}
		return null;
	}

	/// <summary>列表容器（ListView/ListBox）的底色：必须不透明，否则深色下半透明层色与页面文字糊在一起。黑底深色下给纯黑底。</summary>
	public static Brush ListSurface()
	{
		if (IsDark)
		{
			return new SolidColorBrush(IsBlack ? Color.FromArgb(255, 10, 10, 10) : Color.FromArgb(255, 36, 36, 36));
		}
		return new SolidColorBrush(Color.FromArgb(255, 255, 255, 255));
	}

	/// <summary>
	/// 黑底深色模式的调色映射：把深色半透明卡片/容器换成不透明黑系，
	/// 内容块与选项背景都是实黑，白色文字对比清晰（用户定版 2026-10-29）。
	/// </summary>
	private static Color BlackModeColor(string key, Color dark)
	{
		return key switch
		{
			"CardBackgroundFillColorDefaultBrush"
			or "AcrylicBackgroundFillColorDefaultBrush"
			or "LayerFillColorDefaultBrush"
			or "ApplicationPageBackgroundThemeBrush"
			or "SolidBackgroundFillColorBase" => Color.FromArgb(255, 12, 12, 12),
			"CardBackgroundFillColorSecondaryBrush" => Color.FromArgb(255, 18, 18, 18),
			"ControlFillColorSecondaryBrush" => Color.FromArgb(255, 30, 30, 30),
			_ => dark
		};
	}

	private static Brush NeutralFill(string key = null)
	{
		// 未知键给一个与当前主题协调的中性色，避免出现刺眼的纯白/纯黑
		bool dark = IsDark;
		if (!string.IsNullOrEmpty(key) && key.IndexOf("Stroke", StringComparison.OrdinalIgnoreCase) >= 0)
		{
			return new SolidColorBrush(dark ? Color.FromArgb(25, 255, 255, 255) : Color.FromArgb(15, 0, 0, 0));
		}
		if (!string.IsNullOrEmpty(key) && key.IndexOf("Caution", StringComparison.OrdinalIgnoreCase) >= 0)
		{
			return new SolidColorBrush(dark ? Color.FromArgb(255, 252, 225, 0) : Color.FromArgb(255, 157, 93, 0));
		}
		if (!string.IsNullOrEmpty(key) && key.IndexOf("Text", StringComparison.OrdinalIgnoreCase) >= 0)
		{
			return new SolidColorBrush(dark ? Color.FromArgb(byte.MaxValue, byte.MaxValue, byte.MaxValue, byte.MaxValue) : Color.FromArgb(228, 0, 0, 0));
		}
		return new SolidColorBrush(dark ? Color.FromArgb(13, 255, 255, 255) : Color.FromArgb(179, 255, 255, 255));
	}

	private static bool LooksLikeLightBrush(Brush brush)
	{
		if (brush is SolidColorBrush solid)
		{
			Color c = solid.Color;
			// 透明度很低（深色磨砂层）不算浅色
			if (c.A <= 40)
			{
				return false;
			}
			return (c.R * 299 + c.G * 587 + c.B * 114) / 1000 > 160;
		}
		return false;
	}

	private static Brush ResolveSystemColor(string key)
	{
		try
		{
			if (Application.Current.Resources.TryGetValue(key, out var value) && value is Color color)
			{
				return new SolidColorBrush(color);
			}
		}
		catch
		{
		}
		return null;
	}

	private readonly struct ThemeColorPair
	{
		public readonly Color Light;

		public readonly Color Dark;

		public ThemeColorPair(uint light, uint dark)
		{
			Light = Color.FromArgb((byte)(light >> 24), (byte)(light >> 16), (byte)(light >> 8), (byte)light);
			Dark = Color.FromArgb((byte)(dark >> 24), (byte)(dark >> 16), (byte)(dark >> 8), (byte)dark);
		}
	}
}
