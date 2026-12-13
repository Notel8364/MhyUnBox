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
/// 假「网易发烧启动器」IPC 服务端（脱盒用）。
///
/// 协议来源（2026-12-09 修订，以字节码 + 实机日志为准）：
///   com.netease.mc.mod.network.message.request.MessageRequest#send
///   com.netease.mc.mod.network.socket.NetworkSocket$Sender / NetworkSocket$Receiver
///
/// ★ 帧格式（逐字节验证；SMID 是**大端**，此前实现写成小端是错的）：
///   [u16 LE 长度 = payload 字节数] [u16 **BE** SMID] [字段…]
///   - Sender:   dos.writeShort(LittleEndian.littleShort(payload.length)); dos.write(payload);
///               → 大端写入、值本身小端序，等价于 LE u16 长度
///   - Receiver: len = readUnsignedByte() | (readUnsignedByte() << 8);   → LE u16 长度
///   - MessageRequest.send: dos.writeShort(smid);   // 无 littleShort 转换 → **BE** SMID
///   - 字段：byte 直写；short/int/long 走 littleShort/littleInt/littleLong；
///           String 由反射挑 writeShort(+getShort) 或 writeUTF(+getUTF)
///
/// 已观察消息（2026-12-08 官方启动器实机基线，logs\latest.log）：
///   0    C→L 登录：short gameid + 空字符串        （[ME]: 0 0 6）
///   530  C→L 心跳                                （[ME]: 18 2 2）
///   261  C→L 阶段握手 short=1                    （[ME]: 5 1 4）
///   1799 L→C ReplyJoinGame：string ip + int port + string room（实测 48 字节）
///   1799 C→L 回执：byte ret + short gameid        （实测 5 字节；ret=0 进房 / ret=1 未进房）
///   2064 C→L "loadworld"                         （[ME]: 16 8 13）
///   520  C→L/C→L 皮肤请求/回复                    （[ME]/[SERVER]: 8 2 n）
///   1    L→C ReplyCloseMinecraft（会让客户端关游戏）
///
/// 服务端职责：接受客户端连接、回应登录（延迟后下发房间信息）、静默心跳、记录请求；
/// 对无法解析的连接（例如 native 认证的私有协议）转入原始字节记录模式，便于继续逆向。
/// </summary>
public sealed class FakeLauncherService
{
	private static readonly object Gate = new object();
	// 允许同时存在多个假启动器（每个多开的客户端一个），不再强行只保留最后一个。
	private static readonly List<FakeLauncherService> _instances = new List<FakeLauncherService>();

	private TcpListener? _listener;
	private CancellationTokenSource? _cts;
	private readonly List<string> _log = new List<string>();
	private readonly object _logLock = new object();

	/// <summary>监听端口（127.0.0.1）。</summary>
	public int Port { get; private set; }

	/// <summary>下发给客户端的房间地址（一般指向本地认证代理）。</summary>
	public string RoomHost { get; private set; } = "127.0.0.1";

	public int RoomPort { get; private set; }

	public string RoomName { get; private set; } = "MhyunBox";

	public bool IsRunning
	{
		get
		{
			TcpListener? l = _listener;
			return l != null && _cts != null && !_cts.IsCancellationRequested;
		}
	}

	public static bool IsAnyRunning
	{
		get
		{
			lock (Gate)
			{
				return _instances.Any((FakeLauncherService i) => i.IsRunning);
			}
		}
	}

	/// <summary>当前在跑（或多开中）的假启动器数量。</summary>
	public static int RunningCount
	{
		get
		{
			lock (Gate)
			{
				return _instances.Count((FakeLauncherService i) => i.IsRunning);
			}
		}
	}

	public static FakeLauncherService? Current
	{
		get
		{
			lock (Gate)
			{
				return _instances.LastOrDefault((FakeLauncherService i) => i.IsRunning);
			}
		}
	}

	private void AddLog(string s)
	{
		string line = DateTime.Now.ToString("HH:mm:ss.fff") + " " + s;
		lock (_logLock)
		{
			_log.Add(line);
			if (_log.Count > 4000)
			{
				_log.RemoveRange(0, 1000);
			}
		}
		LogHelper.Log("[假启动器] " + s);
	}

	/// <summary>启动假启动器。端口传 0 时自动挑选空闲端口。允许多开（不复用/不停掉已有实例）。</summary>
	public static FakeLauncherService Start(int port, string roomHost, int roomPort, string roomName)
	{
		FakeLauncherService svc = new FakeLauncherService
		{
			RoomHost = string.IsNullOrWhiteSpace(roomHost) ? "127.0.0.1" : roomHost,
			RoomPort = roomPort,
			RoomName = string.IsNullOrWhiteSpace(roomName) ? "MhyunBox" : roomName
		};
		svc.Bind(port);
		lock (Gate)
		{
			_instances.Add(svc);
		}
		return svc;
	}

	/// <summary>关闭所有假启动器实例（旧接口语义）。</summary>
	public static void StopCurrent()
	{
		List<FakeLauncherService> all;
		lock (Gate)
		{
			all = _instances.ToList();
			_instances.Clear();
		}
		foreach (FakeLauncherService svc in all)
		{
			svc.Stop();
		}
	}

	/// <summary>只关闭指定的假启动器实例（启动失败回滚用）。</summary>
	public static void StopInstance(FakeLauncherService? svc)
	{
		if (svc == null)
		{
			return;
		}
		lock (Gate)
		{
			_instances.Remove(svc);
		}
		svc.Stop();
	}

	/// <summary>
	/// 绑定监听端口。
	///
	/// 2026-12-12 修复（双客户端根因）：固定端口（布吉岛 9876）被占用时，
	/// 旧实现会**静默回退到随机端口**（实测 56446 / 60335 / 56676 / 57332 各一次），
	/// 而客户端永远连 9876 —— 于是：
	///   · 旧实例继续在 9876 上服务（旧的假启动器，房间地址还是 127.0.0.1:角色端口）
	///   · 新实例在随机端口空等，一个登录帧都收不到
	///   · 用户看到的「点一次启动，出现两个客户端且其中一个连接无效」就是这个
	/// 现在改为：固定端口被占用时**先尝试复用同端口上已有的本进程实例**，
	/// 复用不了就报错（由调用方决定是否强杀旧客户端），**绝不静默换端口**。
	/// </summary>
	private void Bind(int port)
	{
		TcpListener listener;
		try
		{
			listener = new TcpListener(IPAddress.Loopback, port);
			listener.Start();
		}
		catch (System.Net.Sockets.SocketException ex)
		{
			if (port == 0)
			{
				throw;
			}
			// 固定端口被占用：先清理本进程内同端口的旧实例再重试一次，绝不换端口
			LogHelper.Force("[假启动器] 端口 " + port + " 被占用（" + ex.Message + "），先清理同端口旧实例后重试");
			StopInstancesOnPort(port);
			try
			{
				System.Threading.Thread.Sleep(300);
				listener = new TcpListener(IPAddress.Loopback, port);
				listener.Start();
			}
			catch (System.Net.Sockets.SocketException ex2)
			{
				throw new InvalidOperationException(
					"假启动器无法绑定 127.0.0.1:" + port + "（" + ex2.Message + "）。"
					+ "该端口被其它进程占用；客户端固定连这个端口，换端口会导致"
					+ "「启动两个客户端、其中一个连接无效」。请先结束占用该端口的进程"
					+ "（通常是上一次未退出的 MhyunBox 或残留 java 客户端）后重试。", ex2);
			}
		}
		Port = ((IPEndPoint)listener.LocalEndpoint).Port;
		_listener = listener;
		_cts = new CancellationTokenSource();
		AddLog("监听 127.0.0.1:" + Port + "，房间下发 " + RoomHost + ":" + RoomPort + " / " + RoomName);
		CancellationToken token = _cts.Token;
		_ = Task.Run(() => AcceptLoopAsync(listener, token), token);
	}

	/// <summary>停止本进程内监听指定端口的所有假启动器实例（用于端口冲突自愈）。</summary>
	private static void StopInstancesOnPort(int port)
	{
		List<FakeLauncherService> victims;
		lock (Gate)
		{
			victims = _instances.Where(i => i.Port == port).ToList();
			foreach (FakeLauncherService v in victims)
			{
				_instances.Remove(v);
			}
		}
		foreach (FakeLauncherService v in victims)
		{
			try
			{
				LogHelper.Force("[假启动器] 清理占用 " + port + " 的旧实例");
				v.Stop();
			}
			catch
			{
			}
		}
	}

	private async Task AcceptLoopAsync(TcpListener listener, CancellationToken token)
	{
		int connId = 0;
		while (!token.IsCancellationRequested)
		{
			TcpClient client;
			try
			{
				client = await listener.AcceptTcpClientAsync(token).ConfigureAwait(continueOnCapturedContext: false);
			}
			catch (OperationCanceledException)
			{
				break;
			}
			catch (Exception ex)
			{
				AddLog("accept 失败：" + ex.Message);
				break;
			}
			connId++;
			_ = Task.Run(() => HandleClientAsync(client, connId, token), token);
		}
	}

	private async Task HandleClientAsync(TcpClient client, int connId, CancellationToken token)
	{
		AddLog("连接 #" + connId + " 来自 " + client.Client.RemoteEndPoint);
		using (client)
		{
			try
			{
				using NetworkStream stream = client.GetStream();
				client.NoDelay = true;
				byte[] readBuf = new byte[65536];
				List<byte> pending = new List<byte>(8192);
				bool rawMode = false;
				bool[] roomSentBox = new bool[1];
				DateTime lastHeartbeat = DateTime.UtcNow;
				while (!token.IsCancellationRequested)
				{
					int n;
					try
					{
						n = await stream.ReadAsync(readBuf.AsMemory(0, readBuf.Length), token).ConfigureAwait(continueOnCapturedContext: false);
					}
					catch (OperationCanceledException)
					{
						break;
					}
					catch (IOException)
					{
						break;
					}
					if (n <= 0)
					{
						break;
					}
					if (rawMode)
					{
						AddLog("连接 #" + connId + " [raw] " + n + "B " + Hex(readBuf, n));
						continue;
					}
					for (int i = 0; i < n; i++)
					{
						pending.Add(readBuf[i]);
					}
					// 尝试解析帧
					while (pending.Count >= 2)
					{
						int len = pending[0] | (pending[1] << 8);
						if (len < 2 || len > 0x8000)
						{
							// 不是帧协议：可能是 native 认证私有协议，转原始记录
							rawMode = true;
							AddLog("连接 #" + connId + " 非帧数据（len=" + len + "），转原始记录：" + Hex(pending.ToArray(), pending.Count));
							pending.Clear();
							break;
						}
						if (pending.Count < 2 + len)
						{
							break;
						}
						byte[] payload = new byte[len];
						pending.CopyTo(2, payload, 0, len);
						pending.RemoveRange(0, 2 + len);
						// ★ SMID 是大端：NetworkSocket.getSidMid 里是 (b[0] << 8) | b[1]
						int smid = (payload[0] << 8) | payload[1];
						OnFrame(connId, stream, smid, payload, roomSentBox, ref lastHeartbeat, token);
					}
				}
			}
			catch (Exception ex)
			{
				AddLog("连接 #" + connId + " 异常：" + ex.Message);
			}
			finally
			{
				AddLog("连接 #" + connId + " 关闭");
			}
		}
	}

	private void OnFrame(int connId, NetworkStream stream, int smid, byte[] payload, bool[] roomSentBox, ref DateTime lastHeartbeat, CancellationToken token)
	{
		switch (smid)
		{
		case 0:
		{
			AddLog("连接 #" + connId + " 登录帧 " + Hex(payload, payload.Length));
			// 2026-12-11 白端抓包实证：
			//   登录(37.5s) → 心跳 → **261(84.697s)** → 1799(84.700s)
			//   1799 是「对 261 的应答」，不是凭登录帧主动推送。
			// 旧实现的 3s 兜底会抢在 261 之前硬塞 1799，客户端那时 gameState 还是 INIT，
			// 于是回执 ret=1（黑屋隔离的直接原因）。这里改为**只等 261**，不再兜底。
			break;
		}
		case 530:
			lastHeartbeat = DateTime.UtcNow;
			break;
		case 1281:
		{
			// 1281 = 建房请求（客户端首次进 TitleScreen 时发）。
			// 2026-12-11 白端抓包（127.0.0.1:12263）实证：
			//   白端全程**没有** 1281 帧 —— GuiOpenEventHandler 里 gameState=LOAD 在
			//   MessageRequest.send(1281,...) **之前**执行，若 send 抛异常，状态照样变 LOAD。
			// 所以我们这里只做幂等确认，**不再借 1281 触发 1799 下发**：
			//   1799 必须由 261 触发（白端 84.697 收 261 → 84.700 发 1799，间隔 3ms）。
			short gameId = 0;
			if (payload.Length >= 4)
			{
				gameId = (short)(payload[2] | (payload[3] << 8));
			}
			AddLog("连接 #" + connId + " 建房请求 1281 gameid=" + gameId + " raw=" + Hex(payload, payload.Length));
			SendNewClientAck(connId, stream, gameId);
			break;
		}
		case 261:
		{
			AddLog("连接 #" + connId + " 阶段握手 261 " + Hex(payload, payload.Length));
			if (!roomSentBox[0])
			{
				roomSentBox[0] = true;
				SendJoinGame(connId, stream);
			}
			break;
		}
		case 1799:
		{
			// ReplyJoinGame 回执：byte ret + short gameid
			//   ret=0 → 客户端认为进房成功（正常对局）
			//   ret=1 → 客户端 gameState 仍在 INIT，没进房（服务端会判定异常 → 黑屋隔离）
			int ret = payload.Length > 2 ? payload[2] : -1;
			short gid = 0;
			if (payload.Length >= 5)
			{
				gid = (short)(payload[3] | (payload[4] << 8));
			}
			AddLog("连接 #" + connId + " 客户端 1799 回执 ret=" + ret
				+ (ret == 0 ? "（已进房 ✅）" : "（未进房 ⚠️）")
				+ " gameid=" + gid + " raw=" + Hex(payload, payload.Length));
			break;
		}
		case 2064:
			AddLog("连接 #" + connId + " loadworld " + Hex(payload, payload.Length));
			break;
		case 520:
		{
			// 皮肤请求：smid + short + 玩家名 + uuid → 回 smid + 玩家名 + 路径 + 6 字节标记
			string name = ReadString(payload, 4, out int next);
			string uuid = ReadString(payload, next, out _);
			AddLog("连接 #" + connId + " 皮肤请求 name=" + name + " uuid=" + uuid);
			byte[] resp = Frame(520, Concat(EncString(name), EncString("C:\\MCLDownload\\cache\\skin\\skin_10000.png"), new byte[6]));
			try
			{
				stream.Write(resp, 0, resp.Length);
			}
			catch (Exception ex)
			{
				AddLog("连接 #" + connId + " 回皮肤失败：" + ex.Message);
			}
			break;
		}
		case 18:
		case 1298:
			AddLog("连接 #" + connId + " 杂项 smid=" + smid + " " + Hex(payload, payload.Length));
			break;
		default:
			AddLog("连接 #" + connId + " 未知 smid=" + smid + " " + Hex(payload, payload.Length));
			break;
		}
	}

	/// <summary>
	/// 回应 SMID 1281「请求启动器建房」。
	///
	/// 官方启动器在此之后会推进到「新建世界」流程，再通过 261 阶段握手把房间交给客户端。
	/// 本实现只需要让客户端知道请求已被受理：回一个同 SMID 的短确认帧。
	/// 注意：客户端 <c>NetworkSocket#pushRecvMsg</c> 只把**已注册** SMID 的帧入队
	/// （<c>replyHashMap</c> / <c>replyAsyncHashMap</c> 命中才收），未注册的会被静默丢弃，
	/// 因此这些确认帧本身不会被业务层消费，作用是维持时序、防止客户端重试。
	/// </summary>
	private void SendNewClientAck(int connId, NetworkStream stream, short gameId)
	{
		try
		{
			byte[] resp = Frame(1281, Concat(U16Le(gameId), new byte[1]));
			stream.Write(resp, 0, resp.Length);
			stream.Flush();
			AddLog("连接 #" + connId + " → 1281 确认 gameid=" + gameId);
		}
		catch (Exception ex)
		{
			AddLog("连接 #" + connId + " 回 1281 失败：" + ex.Message);
		}
	}

	/// <summary>
	/// 下发 ReplyJoinGame（SMID 1799）。
	///
	/// 字段（对齐 ReplyJoinGame#handler(String ip, int port, String room)）：
	///   [string ip][int port LE][string room]
	///
	/// 2026-12-11 白端抓包实证（127.0.0.1:12263，len=48）：
	///   07 07 | 0c 00 "pc.bjdmc.net" | dd 63 00 00 (25565) | 1a 00 "布吉岛·新玩法上线"
	///   → host 必须是官方域名、port 必须是 25565，这是**环境指纹**的一部分。
	///
	/// 那为什么还能走本地代理？靠 hosts / DNS 把 pc.bjdmc.net 解析到 127.0.0.1，
	/// 代理监听 25565 即可。这样：
	///   · IPC 里看到的是白端一致的 pc.bjdmc.net:25565（指纹对齐）
	///   · 实际连接落到本地代理（我们仍能拦包/转发）
	/// 见 <see cref="ReplyHostOverride"/>：非空时用它，用于极端情况强制回环。
	/// </summary>
	private void SendJoinGame(int connId, NetworkStream stream)
	{
		try
		{
			// 默认严格对齐白端：host=pc.bjdmc.net, port=25565
			string host = string.IsNullOrWhiteSpace(ReplyHostOverride) ? RoomHost : ReplyHostOverride;
			int port = string.IsNullOrWhiteSpace(ReplyHostOverride) ? RoomPort : ReplyPortOverride;
			byte[] body = Concat(EncString(host), I32Le(port), EncString(RoomName));
			byte[] room = Frame(1799, body);
			stream.Write(room, 0, room.Length);
			stream.Flush();
			AddLog("连接 #" + connId + " → ReplyJoinGame " + host + ":" + port + " / " + RoomName
				+ "（" + room.Length + " 字节，白端基线 48）");
		}
		catch (Exception ex)
		{
			AddLog("连接 #" + connId + " 发房间失败：" + ex.Message);
		}
	}

	/// <summary>
	/// 1799 里 host 的强制覆盖值。留空 = 严格用 <see cref="RoomHost"/>（白端对齐）。
	/// 仅在需要「必须回环、不能靠 hosts」时由调用方设置。
	/// </summary>
	public string ReplyHostOverride { get; set; } = "";

	/// <summary>1799 里 port 的强制覆盖值（配合 <see cref="ReplyHostOverride"/>）。</summary>
	public int ReplyPortOverride { get; set; }

	private static byte[] I32Le(int v)
	{
		return new byte[4]
		{
			(byte)(v & 0xFF),
			(byte)((v >> 8) & 0xFF),
			(byte)((v >> 16) & 0xFF),
			(byte)((v >> 24) & 0xFF)
		};
	}
	private void Stop()
	{
		try
		{
			_cts?.Cancel();
		}
		catch
		{
		}
		try
		{
			_listener?.Stop();
		}
		catch
		{
		}
		_listener = null;
		AddLog("已停止");
	}

	private static byte[] U16Le(int v)
	{
		return new byte[2]
		{
			(byte)(v & 0xFF),
			(byte)((v >> 8) & 0xFF)
		};
	}

	/// <summary>
	/// 大端 u16。SMID 走这个（见 MessageRequest#send 的 dos.writeShort(smid)）。
	/// </summary>
	private static byte[] U16Be(int v)
	{
		return new byte[2]
		{
			(byte)((v >> 8) & 0xFF),
			(byte)(v & 0xFF)
		};
	}

	private static byte[] EncString(string s)
	{
		byte[] b = Encoding.UTF8.GetBytes(s ?? "");
		return Concat(U16Le(b.Length), b);
	}

	/// <summary>
	/// 组装一帧：[u16 LE 长度][u16 BE SMID][body]。
	/// 长度字段 = 2(SMID) + body.Length，与 MessageRequest 的 payload 语义一致。
	/// </summary>
	private static byte[] Frame(int smid, byte[] body)
	{
		int len = 2 + body.Length;
		return Concat(U16Le(len), U16Be(smid), body);
	}

	private static byte[] Concat(params byte[][] parts)
	{
		int total = 0;
		foreach (byte[] p in parts)
		{
			total += p.Length;
		}
		byte[] result = new byte[total];
		int offset = 0;
		foreach (byte[] p in parts)
		{
			Buffer.BlockCopy(p, 0, result, offset, p.Length);
			offset += p.Length;
		}
		return result;
	}

	private static string ReadString(byte[] data, int offset, out int next)
	{
		next = offset;
		if (offset + 2 > data.Length)
		{
			return "";
		}
		int len = data[offset] | (data[offset + 1] << 8);
		next = offset + 2;
		if (len <= 0 || next + len > data.Length)
		{
			return "";
		}
		string s = Encoding.UTF8.GetString(data, next, len);
		next += len;
		return s;
	}

	private static string Hex(byte[] data, int count)
	{
		StringBuilder sb = new StringBuilder(count * 3);
		for (int i = 0; i < count && i < 256; i++)
		{
			sb.Append(data[i].ToString("X2")).Append(' ');
		}
		return sb.ToString().Trim();
	}
}
