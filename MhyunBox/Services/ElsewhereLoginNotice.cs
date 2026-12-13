using System;
using System.Collections.Generic;

namespace MhyunBox.Services;

public static class ElsewhereLoginNotice
{
	public sealed class Notice
	{
		public string Reason { get; set; } = "";

		public DateTime Time { get; set; }
	}

	private static readonly object Sync = new object();

	private static readonly Dictionary<string, Notice> Map = new Dictionary<string, Notice>(StringComparer.Ordinal);

	public static readonly string[] ElsewherePhrases = new string[13]
	{
		"别处", "其他设备", "其它设备", "异地", "顶号", "挤下线", "挤掉", "重复登录", "已在别", "new device",
		"another device", "logged in elsewhere", "elsewhere"
	};

	public static event Action? Changed;

	public static string Key(string channel, string account)
	{
		return channel + "|" + account;
	}

	public static void Mark(string channel, string account, string reason)
	{
		if (!string.IsNullOrWhiteSpace(account))
		{
			if (reason.Length > 120)
			{
				reason = reason.Substring(0, 120);
			}
			lock (Sync)
			{
				bool added = !Map.ContainsKey(Key(channel, account));
				Map[Key(channel, account)] = new Notice
				{
					Reason = reason,
					Time = DateTime.Now
				};
			}
			LogHelper.Force("[别处登录] 标记账号 " + channel + " " + account + "：" + reason);
			Changed?.Invoke();
		}
	}

	public static void Clear(string channel, string account)
	{
		bool removed;
		lock (Sync)
		{
			removed = Map.Remove(Key(channel, account));
		}
		if (removed)
		{
			LogHelper.Force("[别处登录] 清除标记 " + channel + " " + account);
			Changed?.Invoke();
		}
	}

	public static Notice? Get(string channel, string account)
	{
		lock (Sync)
		{
			Notice value;
			return Map.TryGetValue(Key(channel, account), out value) ? value : null;
		}
	}

	public static bool IsElsewhereMessage(string message)
	{
		if (string.IsNullOrWhiteSpace(message))
		{
			return false;
		}
		string lowered = message.ToLowerInvariant();
		string[] array = ElsewherePhrases;
		string[] array2 = array;
		foreach (string value in array2)
		{
			if (lowered.Contains(value))
			{
				return true;
			}
		}
		return false;
	}
}
