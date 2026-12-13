using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace MhyunBox.Services;

/// <summary>
/// 布吉岛「白端指纹对齐」的 hosts 劫持管理器。
///
/// 背景（2026-12-11 白端抓包实证，127.0.0.1:12263）：
///   官方启动器在 ReplyJoinGame（SMID 1799）里下发的房间地址是
///       host = "pc.bjdmc.net"  port = 25565  room = "布吉岛·新玩法上线"
///   而脱盒方案此前下发 127.0.0.1:&lt;本地代理端口&gt; —— 这正是
///   「环境登录方式异常 / 反作弊验证超时」判定的指纹差异之一。
///
/// 本类的作用：让脱盒既能下发**与白端完全一致**的域名端口，又能把实际连接
/// 拦到本地代理：
///   1. 在 hosts 里写入  <loopback>  pc.bjdmc.net
///   2. 本地代理改为监听 25565（白端同端口）
///   → 客户端解析 pc.bjdmc.net 得到 127.0.0.1，连 25565 落到代理
///   → IPC 全程看到的是 pc.bjdmc.net:25565，与白端一致
///
/// 安全性：
///   · 写入的行带专用标记 <see cref="Marker"/>，只增删自己写的行，不碰用户其他条目；
///   · 支持一键还原（<see cref="Restore"/>）；
///   · 进程退出时由调用方保证调用 Restore。
/// </summary>
public static class BjdHostsRedirect
{
	/// <summary>被劫持的官方域名（白端 1799 下发值）。</summary>
	public const string BjdHost = "pc.bjdmc.net";

	/// <summary>白端 1799 下发的端口。</summary>
	public const int BjdPort = 25565;

	/// <summary>本程序写入行的标记，用于精确增删。</summary>
	private const string Marker = "# MhyunBox-BJD-Redirect";

	private static readonly object Gate = new object();
	private static bool _applied;

	private static string HostsPath
		=> Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
			"System32", "drivers", "etc", "hosts");

	/// <summary>hosts 当前是否已写入本程序的劫持行。</summary>
	public static bool IsApplied
	{
		get
		{
			lock (Gate)
			{
				try
				{
					return ReadLines().Any(L => L.Contains(Marker));
				}
				catch
				{
					return false;
				}
			}
		}
	}

	/// <summary>
	/// 写入劫持：pc.bjdmc.net → 127.0.0.1。
	/// 返回 (Ok, Message)。需要管理员权限（写 drivers\etc\hosts）。
	/// </summary>
	public static (bool Ok, string Message) Apply()
	{
		lock (Gate)
		{
			try
			{
				List<string> lines = ReadLines();
				// 已有本程序的行：先移除再重写（保证幂等、IP 正确）
				int removed = lines.RemoveAll(L => L.Contains(Marker));
				lines.Add("127.0.0.1 " + BjdHost + " " + Marker);
				WriteLines(lines);
				FlushDns();
				_applied = true;
				string msg = "已写入 hosts: 127.0.0.1 " + BjdHost
					+ (removed > 0 ? "（替换了 " + removed + " 条旧记录）" : "");
				LogHelper.Log("[BJD-hosts] " + msg);
				// 立刻回读校验
				bool ok = IsApplied && ResolvesToLoopback();
				return (ok, ok ? msg : msg + "；但解析校验未通过，可能被安全软件拦截");
			}
			catch (UnauthorizedAccessException)
			{
				string msg = "写 hosts 被拒绝：需要管理员权限。请以管理员身份运行本程序。";
				LogHelper.Log("[BJD-hosts] " + msg);
				return (false, msg);
			}
			catch (Exception ex)
			{
				string msg = "写 hosts 失败：" + ex.GetType().Name + ": " + ex.Message;
				LogHelper.Log("[BJD-hosts] " + msg);
				return (false, msg);
			}
		}
	}

	/// <summary>移除本程序写入的劫持行（只删带标记的行）。</summary>
	public static (bool Ok, string Message) Restore()
	{
		lock (Gate)
		{
			try
			{
				List<string> lines = ReadLines();
				int removed = lines.RemoveAll(L => L.Contains(Marker));
				if (removed == 0)
				{
					_applied = false;
					return (true, "hosts 里没有本程序的劫持记录，无需还原");
				}
				WriteLines(lines);
				FlushDns();
				_applied = false;
				string msg = "已还原 hosts（移除 " + removed + " 条 " + BjdHost + " 记录）";
				LogHelper.Log("[BJD-hosts] " + msg);
				return (true, msg);
			}
			catch (Exception ex)
			{
				string msg = "还原 hosts 失败：" + ex.Message;
				LogHelper.Log("[BJD-hosts] " + msg);
				return (false, msg);
			}
		}
	}

	/// <summary>
	/// 程序启动时的自愈：上次非正常退出可能留下 hosts 劫持项。
	/// 若设置要求退出时还原、但检测到残留，则清理掉，避免下次启动时
	/// pc.bjdmc.net 仍指向 127.0.0.1 而分发器未启动，导致整个客户端连不上服。
	///
	/// 返回 (HadResidue, Message)。
	/// </summary>
	public static (bool HadResidue, string Message) SelfHealOnStartup()
	{
		try
		{
			bool applied = IsApplied;
			if (!applied)
			{
				return (false, "hosts 无残留劫持项");
			}
			var (ok, msg) = Restore();
			string text = "检测到上次遗留的 hosts 劫持项，已自动清理：" + msg;
			LogHelper.Force("[BJD-hosts] " + text);
			return (true, text);
		}
		catch (Exception ex)
		{
			string text = "启动自愈检查 hosts 失败：" + ex.Message;
			LogHelper.Log("[BJD-hosts] " + text);
			return (false, text);
		}
	}

	/// <summary>校验 pc.bjdmc.net 目前是否解析到回环地址。</summary>
	public static bool ResolvesToLoopback()
	{
		try
		{
			IPHostEntry e = Dns.GetHostEntry(BjdHost);
			return e.AddressList.Any(a => IPAddress.IsLoopback(a));
		}
		catch
		{
			return false;
		}
	}

	/// <summary>
	/// 检查端口是否可绑定（用于启动前判断 25565 是否被别的程序占用）。
	/// 返回 (Free, Message)。
	/// </summary>
	public static (bool Free, string Message) CheckPort(int port)
	{
		try
		{
			using TcpListener l = new TcpListener(IPAddress.Loopback, port);
			l.Start();
			l.Stop();
			return (true, "127.0.0.1:" + port + " 可绑定");
		}
		catch (SocketException ex)
		{
			return (false, "127.0.0.1:" + port + " 已被占用：" + ex.Message
				+ "。请关闭占用该端口的程序（常见是上一轮没退干净的代理），或改用其它端口并调整 hosts。");
		}
		catch (Exception ex)
		{
			return (false, "检查 127.0.0.1:" + port + " 失败：" + ex.Message);
		}
	}

	private static List<string> ReadLines()
	{
		// hosts 可能是 UTF-8 无 BOM，也可能是 ANSI；用 DetectEncoding 兜底
		byte[] raw = File.ReadAllBytes(HostsPath);
		string text = DecodeHosts(raw);
		return text.Replace("\r\n", "\n").Split('\n').ToList();
	}

	private static void WriteLines(List<string> lines)
	{
		// 保持原编码风格：默认写 UTF-8 无 BOM（Windows 原生 hosts 是无 BOM）
		string text = string.Join("\r\n", lines);
		if (!text.EndsWith("\r\n"))
		{
			text += "\r\n";
		}
		byte[] bytes = new UTF8Encoding(false).GetBytes(text);
		// 原子写：先写临时文件再替换，避免写一半断电把 hosts 弄坏
		string tmp = HostsPath + ".mbx.tmp";
		File.WriteAllBytes(tmp, bytes);
		try
		{
			File.Replace(tmp, HostsPath, null);
		}
		catch
		{
			// File.Replace 在部分环境下不支持，退化为覆盖写
			File.Copy(tmp, HostsPath, true);
			try { File.Delete(tmp); } catch { }
		}
	}

	private static string DecodeHosts(byte[] raw)
	{
		try
		{
			// UTF-8 严格解码；失败则按系统默认（GBK）解
			return new UTF8Encoding(false, true).GetString(raw);
		}
		catch
		{
			return Encoding.Default.GetString(raw);
		}
	}

	private static void FlushDns()
	{
		try
		{
			// ipconfig /flushdns：让新 hosts 立即生效
			System.Diagnostics.ProcessStartInfo psi = new System.Diagnostics.ProcessStartInfo(
				"ipconfig", "/flushdns")
			{
				CreateNoWindow = true,
				UseShellExecute = false,
				RedirectStandardOutput = true,
				RedirectStandardError = true
			};
			using System.Diagnostics.Process p = System.Diagnostics.Process.Start(psi);
			p?.WaitForExit(3000);
		}
		catch
		{
		}
	}
}
