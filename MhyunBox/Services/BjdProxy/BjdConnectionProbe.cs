using System;
using System.Collections.Generic;
using System.Net;
using System.Runtime.InteropServices;
using MhyunBox.Services.BjdProxy.Native;

namespace MhyunBox.Services.BjdProxy;

public static class BjdConnectionProbe
{
	public readonly struct GameLink
	{
		public int LocalPort { get; init; }

		public int RemotePort { get; init; }

		public string RemoteAddress { get; init; }
	}

	public static IReadOnlyList<GameLink> Established(int pid)
	{
		List<GameLink> links = new List<GameLink>();
		if (pid <= 0)
		{
			return links;
		}
		int size = 0;
		uint rc = NativeApi.GetExtendedTcpTable(IntPtr.Zero, ref size, order: false, 2, 5, 0u);
		if (rc != 122 || size <= 0)
		{
			return links;
		}
		nint buffer = Marshal.AllocHGlobal(size);
		try
		{
			rc = NativeApi.GetExtendedTcpTable(buffer, ref size, order: false, 2, 5, 0u);
			if (rc != 0)
			{
				return links;
			}
			int count = Marshal.ReadInt32(buffer);
			for (int i = 0; i < count; i++)
			{
				nint rowPtr = buffer + 4 + i * 24;
				NativeApi.MibTcpRowOwnerPid row = Marshal.PtrToStructure<NativeApi.MibTcpRowOwnerPid>(rowPtr);
				if (row.dwOwningPid == (uint)pid && row.dwState == 5)
				{
					links.Add(new GameLink
					{
						LocalPort = HostPort(row.dwLocalPort),
						RemotePort = HostPort(row.dwRemotePort),
						RemoteAddress = new IPAddress(row.dwRemoteAddr).ToString()
					});
				}
			}
		}
		catch
		{
		}
		finally
		{
			Marshal.FreeHGlobal(buffer);
		}
		return links;
	}

	public static bool IsLikelyInGame(int pid, out string detail)
	{
		IReadOnlyList<GameLink> links = Established(pid);
		if (links.Count == 0)
		{
			detail = $"游戏进程 pid {pid} 当前没有任何 ESTABLISHED 连接 —— 说明客户端还没进服务器（大厅/主菜单）。";
			return false;
		}
		int[] proxyPorts = ProxyCaptureService.ActivePorts ?? Array.Empty<int>();
		List<string> matched = new List<string>();
		List<string> others = new List<string>();
		foreach (GameLink link in links)
		{
			bool isGame = link.RemotePort == 25565 || link.RemotePort == 13337 || Array.IndexOf(proxyPorts, link.RemotePort) >= 0;
			string text = link.RemoteAddress + ":" + link.RemotePort + " (本地 " + link.LocalPort + ")";
			if (isGame)
			{
				matched.Add(text);
			}
			else
			{
				others.Add(text);
			}
		}
		if (matched.Count > 0)
		{
			detail = "已检测到到服务器的连接：" + string.Join("；", matched);
			return true;
		}
		detail = $"游戏进程 pid {pid} 有 {links.Count} 条 ESTABLISHED 连接，但没有一条的远端端口等于 " + 25565 + " / 13337 / 本程序代理端口（可能是启动器/登录通道）：" + string.Join("；", others) + "。若你确信已在游戏世界内，请勾选「强制注入」。";
		return false;
	}

	public static string Describe(int pid)
	{
		IReadOnlyList<GameLink> links = Established(pid);
		if (links.Count != 0)
		{
			List<string> parts = new List<string>();
			foreach (GameLink link in links)
			{
				parts.Add(link.RemoteAddress + ":" + link.RemotePort + " (本地 " + link.LocalPort + ")");
			}
			return $"pid {pid}：{string.Join("；", parts)}";
		}
		return $"pid {pid}：无 ESTABLISHED 连接";
	}

	private static int HostPort(uint value)
	{
		uint port = value & 0xFFFF;
		return (int)(((port & 0xFF) << 8) | ((port >> 8) & 0xFF));
	}
}
