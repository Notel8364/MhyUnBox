using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace MhyunBox.Services;

/// <summary>
/// 布吉岛「单端口多角色分发器」。
///
/// 解决的问题（2026-12-11 白端抓包确认）：
///   白端 IPC 的 ReplyJoinGame 下发 host="pc.bjdmc.net" port=25565，
///   客户端直连该地址。脱盒若下发 127.0.0.1:&lt;角色端口&gt; 就与白端指纹不一致
///   （环境登录方式异常的来源之一）。
///
/// 方案：
///   1. hosts 把 pc.bjdmc.net → 127.0.0.1
///   2. 本分发器监听 127.0.0.1:25565（白端同端口）
///   3. 客户端连进来后，读 handshake + LoginStart，按**用户名**决定该走哪个角色代理
///      （每个角色仍由 ProxyCaptureService 在 25571/25572/... 独立监听并做认证改写）
///   4. 把首包原样转发给对应角色代理，之后双向盲转
///
/// 为什么能按用户名分流：
///   Minecraft 1.21.11 的 LoginStart 在 Compression/Encryption 之前发送，是明文。
///   协议： VarInt packetLen | VarInt packetId(0x00) | String(16) name | UUID
///   （1.21.9+ 起 LoginStart 结构为 name + UUID）
///
/// 与 mc-router / infrared 的对比：
///   · mc-router 只按 handshake hostname 路由，不解析用户名；
///   · infrared 解析 LoginStart 但只做静态路由。
///   我们两者都做：hostname 必须是 pc.bjdmc.net（白端一致），再用用户名选角色代理。
/// </summary>
public sealed class BjdSinglePortRouter
{
	/// <summary>分发器监听端口（= 白端 1799 下发端口）。</summary>
	public int ListenPort { get; }

	/// <summary>角色名 → 该角色代理的本地端口（ProxyCaptureService 的监听端口）。</summary>
	private readonly Dictionary<string, int> _roleToPort;

	/// <summary>未识别用户名时的兜底代理端口（0 = 拒绝）。</summary>
	private readonly int _fallbackPort;

	private TcpListener? _listener;
	private CancellationTokenSource? _cts;

	/// <summary>当前活跃连接数（UI 展示用）。</summary>
	public int ActiveConnections => Volatile.Read(ref _active);
	private int _active;

	/// <summary>每次成功分流的记录（角色名, 目标端口）。</summary>
	public (string Role, int Port)? LastRouted { get; private set; }

	public bool IsRunning => _listener != null && _cts != null && !_cts.IsCancellationRequested;

	public BjdSinglePortRouter(int listenPort, Dictionary<string, int> roleToPort, int fallbackPort = 0)
	{
		ListenPort = listenPort;
		_roleToPort = new Dictionary<string, int>(roleToPort, StringComparer.OrdinalIgnoreCase);
		_fallbackPort = fallbackPort;
	}

	/// <summary>启动分发器。返回 (Ok, Message)。</summary>
	public (bool Ok, string Message) Start()
	{
		if (IsRunning)
		{
			return (true, "分发器已在运行");
		}
		try
		{
			_listener = new TcpListener(IPAddress.Loopback, ListenPort);
			_listener.Start();
			_cts = new CancellationTokenSource();
			CancellationToken ct = _cts.Token;
			_ = Task.Run(() => AcceptLoopAsync(_listener!, ct), ct);
			string msg = "BJD 单端口分发器已启动：127.0.0.1:" + ListenPort
				+ "（角色 " + _roleToPort.Count + " 个）";
			LogHelper.Force("[BJD-分发] " + msg);
			return (true, msg);
		}
		catch (Exception ex)
		{
			string msg = "启动分发器失败（127.0.0.1:" + ListenPort + "）：" + ex.Message;
			LogHelper.Log("[BJD-分发] " + msg);
			Stop();
			return (false, msg);
		}
	}

	public void Stop()
	{
		try { _cts?.Cancel(); } catch { }
		try { _listener?.Stop(); } catch { }
		_listener = null;
		_cts = null;
		LogHelper.Log("[BJD-分发] 已停止");
	}

	private async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)
	{
		while (!ct.IsCancellationRequested)
		{
			TcpClient client;
			try
			{
				client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
			}
			catch (OperationCanceledException) { break; }
			catch (ObjectDisposedException) { break; }
			catch (Exception ex)
			{
				LogHelper.Log("[BJD-分发] accept 异常：" + ex.Message);
				break;
			}
			_ = Task.Run(() => HandleAsync(client, ct), ct);
		}
	}

	private async Task HandleAsync(TcpClient client, CancellationToken ct)
	{
		Interlocked.Increment(ref _active);
		string remote = client.Client.RemoteEndPoint?.ToString() ?? "?";
		try
		{
			client.NoDelay = true;
			using NetworkStream cs = client.GetStream();

			// 1) 读 handshake（含 hostname/protocol/nextState）
			var hs = await TryReadHandshakeAsync(cs, ct).ConfigureAwait(false);
			if (!hs.Ok)
			{
				LogHelper.Log("[BJD-分发] " + remote + " handshake 读取失败，直接关闭");
				return;
			}
			byte[] handshakeBytes = hs.Handshake;
			string host = hs.Host;
			int nextState = hs.NextState;

			LogHelper.Log("[BJD-分发] " + remote + " handshake host=" + host
				+ " nextState=" + nextState + " 字节=" + handshakeBytes.Length);

			// 2) status 请求（服务器列表 ping）原样转发到兜底/首个角色端口即可
			if (nextState != 3)
			{
				int statusPort = _fallbackPort > 0
					? _fallbackPort
					: (_roleToPort.Values.FirstOrDefault());
				if (statusPort <= 0)
				{
					LogHelper.Log("[BJD-分发] status 请求无可用后端，关闭");
					return;
				}
				await PumpToBackendAsync(cs, statusPort, handshakeBytes, ct, remote, "(status)").ConfigureAwait(false);
				return;
			}

			// 3) Login 流程：继续读 LoginStart，取用户名
			var ls = await TryReadLoginStartAsync(cs, ct).ConfigureAwait(false);
			if (!ls.Ok)
			{
				LogHelper.Log("[BJD-分发] " + remote + " LoginStart 读取失败，直接关闭");
				return;
			}
			byte[] loginStartBytes = ls.LoginStart;
			string userName = ls.UserName;

			LogHelper.Log("[BJD-分发] " + remote + " LoginStart name=" + userName);

			// 4) 按用户名选角色端口
			int targetPort;
			if (!_roleToPort.TryGetValue(userName ?? "", out targetPort) || targetPort <= 0)
			{
				if (_fallbackPort > 0)
				{
					targetPort = _fallbackPort;
					LogHelper.Force("[BJD-分发] 用户名「" + userName + "」没有对应角色，回退到 "
						+ targetPort + "（可能被改写为错误角色）");
				}
				else
				{
					LogHelper.Force("[BJD-分发] 用户名「" + userName + "」没有对应角色，已拒绝。"
						+ "已知角色：" + string.Join(" / ", _roleToPort.Keys));
					return;
				}
			}

			LastRouted = (userName ?? "", targetPort);
			LogHelper.Force("[BJD-分发] 角色「" + userName + "」→ 127.0.0.1:" + targetPort);

			// 5) 把 handshake + LoginStart 一起转给角色代理，之后盲转
			byte[] first = Concat(handshakeBytes, loginStartBytes);
			await PumpToBackendAsync(cs, targetPort, first, ct, remote, userName ?? "?").ConfigureAwait(false);
		}
		catch (OperationCanceledException) { }
		catch (Exception ex)
		{
			LogHelper.Log("[BJD-分发] " + remote + " 异常：" + ex.GetType().Name + ": " + ex.Message);
		}
		finally
		{
			Interlocked.Decrement(ref _active);
			try { client.Close(); } catch { }
		}
	}

	/// <summary>
	/// 连后端、写入首包（handshake[+LoginStart]），然后双向盲转直到任一方关闭。
	/// </summary>
	private async Task PumpToBackendAsync(NetworkStream clientStream, int backendPort,
		byte[] firstBytes, CancellationToken ct, string remote, string who)
	{
		using TcpClient backend = new TcpClient();
		backend.NoDelay = true;
		try
		{
			await backend.ConnectAsync(IPAddress.Loopback, backendPort, ct).ConfigureAwait(false);
		}
		catch (Exception ex)
		{
			LogHelper.Log("[BJD-分发] " + remote + " 连后端 127.0.0.1:" + backendPort + " 失败：" + ex.Message);
			return;
		}

		using NetworkStream bs = backend.GetStream();
		if (firstBytes.Length > 0)
		{
			await bs.WriteAsync(firstBytes, ct).ConfigureAwait(false);
			await bs.FlushAsync(ct).ConfigureAwait(false);
		}
		LogHelper.Log("[BJD-分发] " + remote + "（" + who + "）已接入 127.0.0.1:" + backendPort
			+ "，首包 " + firstBytes.Length + " 字节");

		using CancellationTokenSource linked =
			CancellationTokenSource.CreateLinkedTokenSource(ct);
		Task up = PumpAsync(clientStream, bs, linked.Token);
		Task down = PumpAsync(bs, clientStream, linked.Token);
		await Task.WhenAny(up, down).ConfigureAwait(false);
		linked.Cancel();
		try { await Task.WhenAll(up, down).ConfigureAwait(false); } catch { }
		LogHelper.Log("[BJD-分发] " + remote + "（" + who + "）会话结束");
	}

	private static async Task PumpAsync(NetworkStream from, NetworkStream to, CancellationToken ct)
	{
		byte[] buf = new byte[16384];
		try
		{
			while (!ct.IsCancellationRequested)
			{
				int n = await from.ReadAsync(buf, ct).ConfigureAwait(false);
				if (n <= 0) break;
				await to.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
				await to.FlushAsync(ct).ConfigureAwait(false);
			}
		}
		catch (OperationCanceledException) { }
		catch (IOException) { }
		catch (ObjectDisposedException) { }
	}

	// ---------------- 协议解析 ----------------

	/// <summary>读一个完整包：[VarInt len][payload]，返回 payload 原始字节（含 len 前缀，便于原样转发）。</summary>
	private static async Task<byte[]?> ReadPacketAsync(NetworkStream s, CancellationToken ct)
	{
		int len = await ReadVarIntAsync(s, ct).ConfigureAwait(false);
		if (len <= 0 || len > 2 * 1024 * 1024)
		{
			return null;
		}
		byte[] body = new byte[len];
		int got = 0;
		while (got < len)
		{
			int n = await s.ReadAsync(body.AsMemory(got, len - got), ct).ConfigureAwait(false);
			if (n <= 0) return null;
			got += n;
		}
		// 重新拼出带长度前缀的原始字节
		byte[] full = new byte[VarIntSize(len) + len];
		int p = 0;
		p = WriteVarInt(full, p, len);
		Buffer.BlockCopy(body, 0, full, p, len);
		return full;
	}

	private static async Task<(bool Ok, byte[] Handshake, string Host, int NextState)> TryReadHandshakeAsync(
		NetworkStream s, CancellationToken ct)
	{
		byte[]? pkt = await ReadPacketAsync(s, ct).ConfigureAwait(false);
		if (pkt == null) return (false, Array.Empty<byte>(), "", 0);

		// 解 payload：VarInt packetId, VarInt protocol, String host, UShort port, VarInt nextState
		int p = 0;
		p = SkipVarInt(pkt, p);            // packetId
		p = SkipVarInt(pkt, p);            // protocol
		int hlen = 0;
		p = ReadVarIntAt(pkt, p, out hlen); // host 长度
		if (hlen < 0 || p + hlen > pkt.Length) return (false, pkt, "", 0);
		string host = Encoding.UTF8.GetString(pkt, p, hlen);
		p += hlen;
		p += 2;                            // port (ushort)
		int ns = 0;
		ReadVarIntAt(pkt, p, out ns);
		return (true, pkt, host, ns);
	}

	private static async Task<(bool Ok, byte[] LoginStart, string UserName)> TryReadLoginStartAsync(
		NetworkStream s, CancellationToken ct)
	{
		byte[]? pkt = await ReadPacketAsync(s, ct).ConfigureAwait(false);
		if (pkt == null) return (false, Array.Empty<byte>(), "");

		// payload: VarInt packetId(0x00) + String(16) name + UUID
		int p = 0;
		p = SkipVarInt(pkt, p);
		int nlen = 0;
		p = ReadVarIntAt(pkt, p, out nlen);
		if (nlen <= 0 || nlen > 16 || p + nlen > pkt.Length) return (false, pkt, "");
		string userName = Encoding.UTF8.GetString(pkt, p, nlen);
		return (true, pkt, userName);
	}

	private static async Task<int> ReadVarIntAsync(NetworkStream s, CancellationToken ct)
	{
		int value = 0;
		int pos = 0;
		byte[] one = new byte[1];
		while (true)
		{
			int n = await s.ReadAsync(one.AsMemory(0, 1), ct).ConfigureAwait(false);
			if (n <= 0) return -1;
			byte b = one[0];
			value |= (b & 0x7F) << pos;
			if ((b & 0x80) == 0) break;
			pos += 7;
			if (pos >= 35) return -1;
		}
		return value;
	}

	private static int VarIntSize(int v)
	{
		int n = 1;
		while ((v >>= 7) != 0) n++;
		return n;
	}

	private static int WriteVarInt(byte[] buf, int off, int v)
	{
		while (true)
		{
			if ((v & ~0x7F) == 0)
			{
				buf[off++] = (byte)v;
				return off;
			}
			buf[off++] = (byte)((v & 0x7F) | 0x80);
			v = (int)((uint)v >> 7);
		}
	}

	private static int VarIntSizeOf(byte[] buf, int off) => SkipVarInt(buf, off);

	private static int SkipVarInt(byte[] buf, int off)
	{
		while (off < buf.Length)
		{
			if ((buf[off++] & 0x80) == 0) break;
		}
		return off;
	}

	private static int ReadVarIntAt(byte[] buf, int off, out int value)
	{
		value = 0;
		int pos = 0;
		while (off < buf.Length)
		{
			byte b = buf[off++];
			value |= (b & 0x7F) << pos;
			if ((b & 0x80) == 0) break;
			pos += 7;
			if (pos >= 35) break;
		}
		return off;
	}

	private static byte[] Concat(byte[] a, byte[] b)
	{
		byte[] r = new byte[a.Length + b.Length];
		Buffer.BlockCopy(a, 0, r, 0, a.Length);
		Buffer.BlockCopy(b, 0, r, a.Length, b.Length);
		return r;
	}
}
