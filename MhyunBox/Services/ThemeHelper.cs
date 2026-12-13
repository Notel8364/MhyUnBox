using System;
using System.Collections.Generic;
using MhyunBox.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace MhyunBox.Services;

internal static class ThemeHelper
{
	private readonly struct ThemeColorPair(uint light, uint dark)
	{
		public readonly Color Light = Color.FromArgb((byte)(light >> 24), (byte)(light >> 16), (byte)(light >> 8), (byte)light);

		public readonly Color Dark = Color.FromArgb((byte)(dark >> 24), (byte)(dark >> 16), (byte)(dark >> 8), (byte)dark);
	}

	private static readonly Dictionary<string, ThemeColorPair> Palette = new Dictionary<string, ThemeColorPair>
	{
		{
			"CardBackgroundFillColorDefaultBrush",
			new ThemeColorPair(3019898879u, 234881023u)
		},
		{
			"CardBackgroundFillColorSecondaryBrush",
			new ThemeColorPair(2163668726u, 234881023u)
		},
		{
			"LayerFillColorDefaultBrush",
			new ThemeColorPair(3019898879u, 1073741823u)
		},
		{
			"AcrylicBackgroundFillColorDefaultBrush",
			new ThemeColorPair(3019504121u, 2616258800u)
		},
		{
			"CardStrokeColorDefaultBrush",
			new ThemeColorPair(251658240u, 436207615u)
		},
		{
			"ControlStrokeColorDefaultBrush",
			new ThemeColorPair(251658240u, 318767103u)
		},
		{
			"ControlFillColorSecondaryBrush",
			new ThemeColorPair(2163866105u, 369098751u)
		},
		{
			"SubtleFillColorSecondaryBrush",
			new ThemeColorPair(150994944u, 268435455u)
		},
		{
			"SystemFillColorCautionBrush",
			new ThemeColorPair(4288503040u, 4294762752u)
		},
		{
			"TextFillColorPrimaryBrush",
			new ThemeColorPair(3825205248u, uint.MaxValue)
		},
		{
			"TextFillColorSecondaryBrush",
			new ThemeColorPair(2600468480u, 3321888767u)
		},
		{
			"ApplicationPageBackgroundThemeBrush",
			new ThemeColorPair(4294177779u, 4280295456u)
		},
		{
			"SolidBackgroundFillColorBase",
			new ThemeColorPair(4294177779u, 4280295456u)
		}
	};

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
				Application current = Application.Current;
				return (object)current != null && current.RequestedTheme == ApplicationTheme.Dark;
			}
			catch
			{
				return false;
			}
		}
	}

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
		if (Palette.TryGetValue(key, out var pair))
		{
			Color color = (dark ? pair.Dark : pair.Light);
			if (dark && IsBlack)
			{
				color = BlackModeColor(key, color);
			}
			return new SolidColorBrush(color);
		}
		try
		{
			if (Application.Current.Resources.TryGetValue(key, out var value) && value is Brush result && (!dark || !LooksLikeLightBrush(result)))
			{
				return result;
			}
		}
		catch
		{
		}
		return NeutralFill(key);
	}

	public static Brush CardBackground()
	{
		return Resolve("CardBackgroundFillColorDefaultBrush");
	}

	public static void ApplySolidComboPopup()
	{
		try
		{
			ResourceDictionary light = new ResourceDictionary
			{
				["ComboBoxDropDownBackground"] = new SolidColorBrush(Color.FromArgb(byte.MaxValue, 250, 250, 250)),
				["ComboBoxDropDownBorderBrush"] = new SolidColorBrush(Color.FromArgb(51, 0, 0, 0)),
				["AcrylicInAppFillColorDefaultBrush"] = new SolidColorBrush(Color.FromArgb(byte.MaxValue, 249, 249, 249)),
				["AcrylicInAppFillColorBaseBrush"] = new SolidColorBrush(Color.FromArgb(byte.MaxValue, 243, 243, 243))
			};
			ResourceDictionary dark = new ResourceDictionary
			{
				["ComboBoxDropDownBackground"] = new SolidColorBrush(Color.FromArgb(byte.MaxValue, 43, 43, 43)),
				["ComboBoxDropDownBorderBrush"] = new SolidColorBrush(Color.FromArgb(51, byte.MaxValue, byte.MaxValue, byte.MaxValue)),
				["AcrylicInAppFillColorDefaultBrush"] = new SolidColorBrush(Color.FromArgb(byte.MaxValue, 43, 43, 43)),
				["AcrylicInAppFillColorBaseBrush"] = new SolidColorBrush(Color.FromArgb(byte.MaxValue, 32, 32, 32))
			};
			ResourceDictionary defaultDict = new ResourceDictionary
			{
				["ComboBoxDropDownBackground"] = new SolidColorBrush(Color.FromArgb(byte.MaxValue, 250, 250, 250)),
				["ComboBoxDropDownBorderBrush"] = new SolidColorBrush(Color.FromArgb(51, 0, 0, 0)),
				["AcrylicInAppFillColorDefaultBrush"] = new SolidColorBrush(Color.FromArgb(byte.MaxValue, 249, 249, 249)),
				["AcrylicInAppFillColorBaseBrush"] = new SolidColorBrush(Color.FromArgb(byte.MaxValue, 243, 243, 243))
			};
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

	public static void SolidComboPopup(ComboBox? box)
	{
		try
		{
			if (!(box == null))
			{
				bool dark = IsDark;
				Color surface;
				if (dark && IsBlack)
				{
					surface = Color.FromArgb(byte.MaxValue, 12, 12, 12);
				}
				else
				{
					surface = (dark ? Color.FromArgb(byte.MaxValue, 43, 43, 43) : Color.FromArgb(byte.MaxValue, 250, 250, 250));
				}
				Color surfaceBase;
				if (dark && IsBlack)
				{
					surfaceBase = Color.FromArgb(byte.MaxValue, 8, 8, 8);
				}
				else
				{
					surfaceBase = (dark ? Color.FromArgb(byte.MaxValue, 32, 32, 32) : Color.FromArgb(byte.MaxValue, 243, 243, 243));
				}
				Color stroke = (dark ? Color.FromArgb(51, byte.MaxValue, byte.MaxValue, byte.MaxValue) : Color.FromArgb(51, 0, 0, 0));
				Color text = (dark ? Color.FromArgb(byte.MaxValue, byte.MaxValue, byte.MaxValue, byte.MaxValue) : Color.FromArgb(228, 0, 0, 0));
				Color subtle = (dark ? Color.FromArgb(15, byte.MaxValue, byte.MaxValue, byte.MaxValue) : Color.FromArgb(9, 0, 0, 0));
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
				box.DropDownOpened -= ForceOpaqueDropDown;
				box.DropDownOpened += ForceOpaqueDropDown;
			}
		}
		catch
		{
		}
	}

	private static void ForceOpaqueDropDown(object? sender, object e)
	{
		try
		{
			if (sender is ComboBox box)
			{
				bool dark = IsDark;
				Color surface;
				if (dark && IsBlack)
				{
					surface = Color.FromArgb(byte.MaxValue, 12, 12, 12);
				}
				else
				{
					surface = (dark ? Color.FromArgb(byte.MaxValue, 43, 43, 43) : Color.FromArgb(byte.MaxValue, 250, 250, 250));
				}
				Color stroke = (dark ? Color.FromArgb(51, byte.MaxValue, byte.MaxValue, byte.MaxValue) : Color.FromArgb(51, 0, 0, 0));
				Border border = FindBorder(FindPopup(box)?.Child);
				if (border != null)
				{
					border.Background = new SolidColorBrush(surface);
					border.BorderBrush = new SolidColorBrush(stroke);
				}
			}
		}
		catch
		{
		}
	}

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
			Popup nested = FindPopup(child);
			if (nested != null)
			{
				return nested;
			}
		}
		return null;
	}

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
			Border nested = FindBorder(child);
			if (nested != null)
			{
				return nested;
			}
		}
		return null;
	}

	public static Brush ListSurface()
	{
		if (IsDark)
		{
			return new SolidColorBrush(IsBlack ? Color.FromArgb(byte.MaxValue, 10, 10, 10) : Color.FromArgb(byte.MaxValue, 36, 36, 36));
		}
		return new SolidColorBrush(Color.FromArgb(byte.MaxValue, byte.MaxValue, byte.MaxValue, byte.MaxValue));
	}

	private static Color BlackModeColor(string key, Color dark)
	{
		if (1 == 0)
		{
		}
		Color result;
		switch (key)
		{
		case "CardBackgroundFillColorDefaultBrush":
		case "AcrylicBackgroundFillColorDefaultBrush":
		case "LayerFillColorDefaultBrush":
		case "ApplicationPageBackgroundThemeBrush":
		case "SolidBackgroundFillColorBase":
			result = Color.FromArgb(byte.MaxValue, 12, 12, 12);
			break;
		case "CardBackgroundFillColorSecondaryBrush":
			result = Color.FromArgb(byte.MaxValue, 18, 18, 18);
			break;
		case "ControlFillColorSecondaryBrush":
			result = Color.FromArgb(byte.MaxValue, 30, 30, 30);
			break;
		default:
			result = dark;
			break;
		}
		if (1 == 0)
		{
		}
		return result;
	}

	private static Brush NeutralFill(string key = null)
	{
		bool dark = IsDark;
		if (!string.IsNullOrEmpty(key) && key.IndexOf("Stroke", StringComparison.OrdinalIgnoreCase) >= 0)
		{
			return new SolidColorBrush(dark ? Color.FromArgb(25, byte.MaxValue, byte.MaxValue, byte.MaxValue) : Color.FromArgb(15, 0, 0, 0));
		}
		if (!string.IsNullOrEmpty(key) && key.IndexOf("Caution", StringComparison.OrdinalIgnoreCase) >= 0)
		{
			return new SolidColorBrush(dark ? Color.FromArgb(byte.MaxValue, 252, 225, 0) : Color.FromArgb(byte.MaxValue, 157, 93, 0));
		}
		if (!string.IsNullOrEmpty(key) && key.IndexOf("Text", StringComparison.OrdinalIgnoreCase) >= 0)
		{
			return new SolidColorBrush(dark ? Color.FromArgb(byte.MaxValue, byte.MaxValue, byte.MaxValue, byte.MaxValue) : Color.FromArgb(228, 0, 0, 0));
		}
		return new SolidColorBrush(dark ? Color.FromArgb(13, byte.MaxValue, byte.MaxValue, byte.MaxValue) : Color.FromArgb(179, byte.MaxValue, byte.MaxValue, byte.MaxValue));
	}

	private static bool LooksLikeLightBrush(Brush brush)
	{
		if (brush is SolidColorBrush { Color: var c })
		{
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
}
