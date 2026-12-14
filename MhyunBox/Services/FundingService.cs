using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;

namespace MhyunBox.Services;

public static class FundingService
{
	public const string RemoteUrl = "https://raw.githubusercontent.com/Notel8364/MhyUnBox/funding/funding.txt";

	private static readonly object Sync = new object();

	private static List<string>? _cache;

	private static DateTime _cacheAt = DateTime.MinValue;

	public static async Task<List<string>> LoadAsync(bool force = false)
	{
		lock (Sync)
		{
			if (!force && _cache != null && (DateTime.Now - _cacheAt).TotalMinutes < 10.0)
			{
				return new List<string>(_cache);
			}
		}
		List<string> names = new List<string>();
		try
		{
			using HttpClient http = new HttpClient
			{
				Timeout = TimeSpan.FromSeconds(8.0)
			};
			http.DefaultRequestHeaders.UserAgent.ParseAdd("MhyunBox/v11.0.7");
			names = Parse(await http.GetStringAsync("https://raw.githubusercontent.com/Notel8364/MhyUnBox/funding/funding.txt").ConfigureAwait(continueOnCapturedContext: false));
		}
		catch (Exception ex)
		{
			LogHelper.DebugError(ex, "[资助名单] 远程拉取失败，尝试本地名单");
		}
		if (names.Count == 0)
		{
			try
			{
				string local = Path.Combine(AppContext.BaseDirectory, "Assets", "funding.txt");
				if (File.Exists(local))
				{
					names = Parse(File.ReadAllText(local));
				}
			}
			catch (Exception ex2)
			{
				Exception ex3 = ex2;
				LogHelper.DebugError(ex3, "[资助名单] 本地名单读取失败");
			}
		}
		lock (Sync)
		{
			_cache = new List<string>(names);
			_cacheAt = DateTime.Now;
		}
		return names;
	}

	private static List<string> Parse(string? text)
	{
		List<string> names = new List<string>();
		if (string.IsNullOrWhiteSpace(text))
		{
			return names;
		}
		string[] array = text.Split('\n');
		foreach (string raw in array)
		{
			string line = raw.Trim().TrimEnd('\r');
			if (line.Length != 0 && !line.StartsWith("#", StringComparison.Ordinal) && !line.StartsWith("//", StringComparison.Ordinal))
			{
				names.Add(line);
			}
		}
		return names;
	}
}
