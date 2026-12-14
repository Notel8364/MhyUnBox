using System;
using System.Collections.Generic;
using System.Linq;

namespace MhyunBox.Services;

/// <summary>
/// <see cref="BjdSinglePortRouter"/> 的进程级单例包装，供 UI 层调用。
///
/// 职责：
///   · 持有唯一实例，避免重复绑定 25565；
///   · 角色映射变化时重建（同一端口不能重复监听）；
///   · 统一日志前缀与状态查询。
/// </summary>
public static class BjdRouterService
{
	private static readonly object Gate = new object();
	private static BjdSinglePortRouter? _current;
	private static string _lastMapKey = "";

	/// <summary>分发器是否在运行。</summary>
	public static bool IsRunning
	{
		get
		{
			lock (Gate) { return _current?.IsRunning == true; }
		}
	}

	/// <summary>最近一次分流的 (角色, 目标端口)。</summary>
	public static (string Role, int Port)? LastRouted
	{
		get
		{
			lock (Gate) { return _current?.LastRouted; }
		}
	}

	/// <summary>当前活跃连接数。</summary>
	public static int ActiveConnections
	{
		get
		{
			lock (Gate) { return _current?.ActiveConnections ?? 0; }
		}
	}

	/// <summary>状态描述（UI 用）。</summary>
	public static string Describe()
	{
		lock (Gate)
		{
			if (_current == null || !_current.IsRunning)
			{
				return "分发器未运行";
			}
			string last = _current.LastRouted.HasValue
				? "最近分流：" + _current.LastRouted.Value.Role + " → :" + _current.LastRouted.Value.Port
				: "尚无分流";
			return "分发器运行中 127.0.0.1:" + _current.ListenPort
				+ " · 活跃 " + _current.ActiveConnections + " · " + last;
		}
	}

	/// <summary>
	/// 确保分发器按给定「角色名→代理端口」映射运行。
	/// 映射未变化时复用现有实例；变化时重建。
	/// </summary>
	public static (bool Ok, string Message) EnsureStarted(int listenPort, Dictionary<string, int> roleToPort)
	{
		if (roleToPort == null || roleToPort.Count == 0)
		{
			return (false, "角色映射为空，无法启动分发器");
		}

		string mapKey = listenPort + "|" + string.Join(";", roleToPort
			.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
			.Select(kv => kv.Key + "=" + kv.Value));

		lock (Gate)
		{
			if (_current != null && _current.IsRunning && _lastMapKey == mapKey)
			{
				return (true, "分发器已按当前映射运行：" + Describe());
			}
			// 映射变了或没在跑：先停旧的
			if (_current != null)
			{
				_current.Stop();
				_current = null;
			}
			BjdSinglePortRouter router = new BjdSinglePortRouter(listenPort, roleToPort);
			var (ok, msg) = router.Start();
			if (!ok)
			{
				LogHelper.Force("[BJD-分发] 启动失败：" + msg);
				return (false, msg);
			}
			_current = router;
			_lastMapKey = mapKey;
			LogHelper.Force("[BJD-分发] 角色映射：" + string.Join(" / ",
				roleToPort.Select(kv => kv.Key + "→" + kv.Value)));
			return (true, msg);
		}
	}

	/// <summary>停止分发器（并可选还原 hosts）。</summary>
	public static void Stop(bool restoreHosts = true)
	{
		lock (Gate)
		{
			_current?.Stop();
			_current = null;
			_lastMapKey = "";
		}
		if (restoreHosts)
		{
			try
			{
				var (ok, msg) = BjdHostsRedirect.Restore();
				LogHelper.Log("[BJD-hosts] " + msg);
			}
			catch (Exception ex)
			{
				LogHelper.Log("[BJD-hosts] 还原异常：" + ex.Message);
			}
		}
	}
}
