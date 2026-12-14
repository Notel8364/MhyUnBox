using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MhyunBox.Services;

public static class PclLauncherService
{
	public const string MemoryJvmArgs = "-XX:MaxMetaspaceSize=384m -XX:ReservedCodeCacheSize=128m -XX:MaxDirectMemorySize=2560M -Xss512k -Dio.netty.allocator.pageSize=8192 -Dio.netty.allocator.maxOrder=7 -Dio.netty.allocator.numDirectArenas=2";

	public static string WriteServerAddress(string pclExePath, string serverAddress, out bool written)
	{
		written = false;
		try
		{
			string text = Path.Combine(Path.GetDirectoryName(pclExePath) ?? "", ".minecraft");
			if (!Directory.Exists(text))
			{
				return "未找到 PCL 的 .minecraft 目录";
			}
			string text2 = Path.Combine(text, "PCL", "config.json");
			if (File.Exists(text2))
			{
				if (JsonNode.Parse(File.ReadAllText(text2)) is JsonObject jsonObject)
				{
					jsonObject["ServerIp"] = serverAddress;
					File.WriteAllText(text2, jsonObject.ToJsonString(new JsonSerializerOptions
					{
						WriteIndented = true
					}));
					written = true;
					return "已写入直连服务器 " + serverAddress + " -> " + text2;
				}
				return "无法解析 PCL 配置文件 config.json，未修改";
			}
			string text3 = Path.Combine(text, "PCL.ini");
			if (File.Exists(text3))
			{
				List<string> list = new List<string>(File.ReadAllLines(text3));
				bool flag = false;
				for (int i = 0; i < list.Count; i++)
				{
					string text4 = list[i].TrimStart();
					if (text4.StartsWith("ServerIp:", StringComparison.OrdinalIgnoreCase) || text4.StartsWith("ServerIp=", StringComparison.OrdinalIgnoreCase))
					{
						list[i] = "ServerIp:" + serverAddress;
						flag = true;
						break;
					}
				}
				if (!flag)
				{
					list.Add("ServerIp:" + serverAddress);
				}
				File.WriteAllLines(text3, list);
				written = true;
				return "已写入直连服务器 " + serverAddress + " -> " + text3;
			}
			return "未找到 PCL 配置文件（config.json / PCL.ini）";
		}
		catch (Exception ex)
		{
			return "写入 PCL 配置失败：" + ex.Message;
		}
	}

	public static bool Launch(string pclExePath)
	{
		try
		{
			Process.Start(new ProcessStartInfo(pclExePath)
			{
				WorkingDirectory = Path.GetDirectoryName(pclExePath),
				UseShellExecute = true
			});
			return true;
		}
		catch (Exception ex)
		{
			LogHelper.LogError(ex, "[PCL] 启动失败: " + pclExePath);
			return false;
		}
	}

	public static string WriteJvmArgs(string pclExePath, out bool written)
	{
		written = false;
		try
		{
			string dir = Path.GetDirectoryName(pclExePath) ?? "";
			string ini = Path.Combine(dir, "PCL", "Setup.ini");
			if (!File.Exists(ini))
			{
				return "未找到 PCL 配置 Setup.ini";
			}
			List<string> lines = new List<string>(File.ReadAllLines(ini));
			string wanted = MergeJvmArgs(ExistingJvmArgs(lines), "-XX:MaxMetaspaceSize=384m -XX:ReservedCodeCacheSize=128m -XX:MaxDirectMemorySize=2560M -Xss512k -Dio.netty.allocator.pageSize=8192 -Dio.netty.allocator.maxOrder=7 -Dio.netty.allocator.numDirectArenas=2");
			int idx = -1;
			for (int i = 0; i < lines.Count; i++)
			{
				string t = lines[i].TrimStart();
				if (t.StartsWith("LaunchAdvanceJvm:", StringComparison.OrdinalIgnoreCase))
				{
					idx = i;
					break;
				}
			}
			string current = ExistingJvmArgs(lines);
			if (string.Equals(current, wanted, StringComparison.Ordinal))
			{
				return "PCL JVM 参数已是最新 -> " + ini;
			}
			string line = "LaunchAdvanceJvm:" + wanted;
			if (idx >= 0)
			{
				lines[idx] = line;
			}
			else
			{
				lines.Add(line);
			}
			File.WriteAllLines(ini, lines);
			written = true;
			return "已写入 PCL JVM 参数 -> " + ini + " (" + wanted + ")";
		}
		catch (Exception ex)
		{
			return "写入 PCL JVM 参数失败：" + ex.Message;
		}
	}

	private static string ExistingJvmArgs(List<string> lines)
	{
		foreach (string raw in lines)
		{
			string t = raw.TrimStart();
			if (t.StartsWith("LaunchAdvanceJvm:", StringComparison.OrdinalIgnoreCase))
			{
				return t.Substring("LaunchAdvanceJvm:".Length).Trim();
			}
		}
		return "";
	}

	private static string MergeJvmArgs(string existing, string wanted)
	{
		HashSet<string> wantedNames = new HashSet<string>(StringComparer.Ordinal);
		string[] array = wanted.Split(' ', StringSplitOptions.RemoveEmptyEntries);
		foreach (string part in array)
		{
			wantedNames.Add(NameOf(part));
		}
		HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
		List<string> outArgs = new List<string>();
		string[] array2 = existing.Split(' ', StringSplitOptions.RemoveEmptyEntries);
		foreach (string part2 in array2)
		{
			if (!wantedNames.Contains(NameOf(part2)) && seen.Add(part2))
			{
				outArgs.Add(part2);
			}
		}
		string[] array3 = wanted.Split(' ', StringSplitOptions.RemoveEmptyEntries);
		foreach (string part3 in array3)
		{
			if (seen.Add(part3))
			{
				outArgs.Add(part3);
			}
		}
		return string.Join(" ", outArgs);
		static string NameOf(string token)
		{
			int eq = token.IndexOf('=');
			return (eq > 0) ? token.Substring(0, eq) : token;
		}
	}
}
