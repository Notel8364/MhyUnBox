using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Threading;

namespace MhyunBox.Services.BjdProxy.Native;

public static class ProxyPortProbe
{
	public const int BasePort = 13337;

	public const int Span = 32;

	public static HashSet<int> Snapshot()
	{
		return Listening();
	}

	public static int? WaitForNew(HashSet<int> before, int timeoutMs = 15000)
	{
		DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
		while (DateTime.UtcNow < deadline)
		{
			foreach (int port in Listening())
			{
				if (port < 13337 || port >= 13369 || before.Contains(port))
				{
					continue;
				}
				return port;
			}
			Thread.Sleep(250);
		}
		return null;
	}

	public static bool IsListening(int port)
	{
		return Listening().Contains(port);
	}

	private static HashSet<int> Listening()
	{
		HashSet<int> ports = new HashSet<int>();
		try
		{
			IPEndPoint[] activeTcpListeners = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners();
			foreach (IPEndPoint endpoint in activeTcpListeners)
			{
				if (endpoint.Address.Equals(IPAddress.Any) || endpoint.Address.Equals(IPAddress.IPv6Any) || IPAddress.IsLoopback(endpoint.Address))
				{
					ports.Add(endpoint.Port);
				}
			}
		}
		catch (Exception ex)
		{
			LogHelper.Debug("[proxy] 枚举监听端口失败：" + ex.GetBaseException().Message);
		}
		return ports;
	}
}
