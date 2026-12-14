using System;
using System.Collections.Generic;
using System.Reflection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MhyunBox;

internal static class XamlScope
{
	private const int MaxDepth = 32;

	public static void Bind(object root)
	{
		if (root == null)
		{
			return;
		}
		Dictionary<string, object> map = new Dictionary<string, object>(StringComparer.Ordinal);
		Collect(root, map, 0);
		if (map.Count == 0)
		{
			return;
		}
		Type type = root.GetType();
		int bound = 0;
		while (type != null)
		{
			FieldInfo[] fields = type.GetFields(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			FieldInfo[] array = fields;
			foreach (FieldInfo field in array)
			{
				if (map.TryGetValue(field.Name, out var value) && field.FieldType.IsInstanceOfType(value))
				{
					field.SetValue(root, value);
					bound++;
				}
			}
			type = type.BaseType;
		}
	}

	public static object Find(object root, string name)
	{
		if (root == null)
		{
			return null;
		}
		Dictionary<string, object> map = new Dictionary<string, object>(StringComparer.Ordinal);
		Collect(root, map, 0);
		map.TryGetValue(name, out var value);
		return value;
	}

	public static object FindByContent(object root, string content)
	{
		if (root == null || string.IsNullOrEmpty(content))
		{
			return null;
		}
		Dictionary<string, object> map = new Dictionary<string, object>(StringComparer.Ordinal);
		Collect(root, map, 0);
		foreach (object value in map.Values)
		{
			if (value is ContentControl { Content: string text } && text == content)
			{
				return value;
			}
		}
		return null;
	}

	public static void Wire(object target, string eventName, object owner, string methodName)
	{
		if (target == null || owner == null)
		{
			return;
		}
		EventInfo ei = target.GetType().GetEvent(eventName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.FlattenHierarchy);
		if (ei == null)
		{
			return;
		}
		MethodInfo mi = owner.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy);
		if (mi == null)
		{
			return;
		}
		Delegate handler;
		try
		{
			handler = Delegate.CreateDelegate(ei.EventHandlerType, owner, mi);
		}
		catch
		{
			return;
		}
		try
		{
			ei.RemoveEventHandler(target, handler);
			ei.AddEventHandler(target, handler);
		}
		catch
		{
		}
	}

	private static void Collect(object o, Dictionary<string, object> map, int depth)
	{
		if (o == null || depth > 32)
		{
			return;
		}
		if (o is FrameworkElement fe && !string.IsNullOrEmpty(fe.Name) && !map.ContainsKey(fe.Name))
		{
			map[fe.Name] = o;
		}
		if (!(o is Panel panel))
		{
			if (!(o is Border border))
			{
				if (!(o is ScrollViewer scrollViewer))
				{
					if (!(o is ContentControl contentControl))
					{
						if (!(o is Page page))
						{
							if (!(o is UserControl userControl))
							{
								if (o is Window window)
								{
									Collect(window.Content, map, depth + 1);
								}
							}
							else
							{
								Collect(userControl.Content, map, depth + 1);
							}
						}
						else
						{
							Collect(page.Content, map, depth + 1);
						}
					}
					else
					{
						Collect(contentControl.Content, map, depth + 1);
					}
				}
				else
				{
					Collect(scrollViewer.Content, map, depth + 1);
				}
			}
			else
			{
				Collect(border.Child, map, depth + 1);
			}
			return;
		}
		foreach (UIElement child in panel.Children)
		{
			Collect(child, map, depth + 1);
		}
	}
}
