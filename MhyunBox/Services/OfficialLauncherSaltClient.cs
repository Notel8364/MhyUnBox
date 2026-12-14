using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using MhyunBox.Settings;
using Org.BouncyCastle.Crypto.Engines;
using Org.BouncyCastle.Crypto.Parameters;

namespace MhyunBox.Services;

public static class OfficialLauncherSaltClient
{
	private static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(6.0);

	private static readonly TimeSpan PerAttemptTimeout = TimeSpan.FromSeconds(2.0);

	private static readonly Dictionary<int, Task<List<MemoryHit>>> MemoryScans = new Dictionary<int, Task<List<MemoryHit>>>();

	private static readonly Dictionary<int, Task<List<MemoryHit>>> MemoryBinScans = new Dictionary<int, Task<List<MemoryHit>>>();

	public static Dictionary<int, Task<List<MemoryHit>>> LastMemoryScans => MemoryScans;

	public static byte[] ComputeDynamicToken(int gamePid, byte[]? random16 = null)
	{
		byte[] rand = random16 ?? RandomNumberGenerator.GetBytes(16);
		if (rand.Length != 16)
		{
			throw new ArgumentException("random block must be 16 bytes", "random16");
		}
		byte[] key = new byte[16];
		BinaryPrimitives.WriteUInt32LittleEndian(key.AsSpan(0, 4), (uint)gamePid);
		byte[] token = new byte[32];
		Array.Copy(rand, 0, token, 0, 16);
		using Aes aes = Aes.Create();
		aes.Key = key;
		aes.Mode = CipherMode.ECB;
		aes.Padding = PaddingMode.None;
		using ICryptoTransform enc = aes.CreateEncryptor();
		byte[] second = enc.TransformFinalBlock(rand, 0, 16);
		Array.Copy(second, 0, token, 16, 16);
		return token;
	}

	public static bool SelfCheck()
	{
		try
		{
			byte[] rand = new byte[16];
			for (int i = 0; i < 16; i++)
			{
				rand[i] = (byte)(i * 7 + 3);
			}
			byte[] token = ComputeDynamicToken(12345, rand);
			byte[] key = new byte[16];
			BinaryPrimitives.WriteUInt32LittleEndian(key.AsSpan(0, 4), 12345u);
			using Aes aes = Aes.Create();
			aes.Key = key;
			aes.Mode = CipherMode.ECB;
			aes.Padding = PaddingMode.None;
			using ICryptoTransform dec = aes.CreateDecryptor();
			byte[] back = dec.TransformFinalBlock(token, 16, 16);
			return back.AsSpan().SequenceEqual(rand);
		}
		catch
		{
			return false;
		}
	}

	public static async Task<OfficialSaltResult> WatchAndAcquireAsync(int waitSeconds, Action<string>? log = null, CancellationToken ct = default(CancellationToken))
	{
		OfficialSaltResult result = new OfficialSaltResult
		{
			AlgorithmSelfCheck = SelfCheck()
		};
		DateTime deadline = DateTime.UtcNow.AddSeconds(waitSeconds);
		LogHelper.Salt($"[官方守候] 开始守候 {waitSeconds}s，等待游戏进程出现");
		log?.Invoke($"[官方守候] 已启动，最长等 {waitSeconds} 秒。现在请去启动游戏。");
		int seenPid = 0;
		while (DateTime.UtcNow < deadline && !ct.IsCancellationRequested)
		{
			RunningGameInfo game = (await LauncherScanner.ScanProcessesOnlyAsync(ct).ConfigureAwait(continueOnCapturedContext: false)).FirstGameWithPort;
			if (game != null && (game.LauncherPort > 0 || game.ControlPort > 0))
			{
				if (game.Pid != seenPid)
				{
					seenPid = game.Pid;
					LogHelper.Salt($"[官方守候] 发现游戏进程 pid={game.Pid} {game.ProcessName} 端口候选=[{game.LauncherPort},{game.ControlPort}] gameid={game.GameIdShort}(已解析={game.HasGameId})");
					log?.Invoke($"[官方守候] 捕捉到游戏进程 pid={game.Pid}，立即抢连控制端口…");
					if (!MemoryScans.ContainsKey(game.Pid))
					{
						int scanPid = game.Pid;
						MemoryScans[scanPid] = GameMemoryScanner.ScanForSaltAsync(scanPid, 3221225472L);
						MemoryBinScans[scanPid] = GameMemoryScanner.ScanForBinarySaltAsync(scanPid, GetKnownSalts(), 3221225472L);
						LogHelper.Salt($"[官方守候] 已对 pid={scanPid} 启动内存扫描（文本 + 二进制，后台）");
					}
				}
				for (int attempt = 1; attempt <= 3; attempt++)
				{
					OfficialSaltResult r = await TryAcquireAsync(ct, log).ConfigureAwait(continueOnCapturedContext: false);
					if (r.Salt != null)
					{
						LogHelper.Salt($"[官方守候] 第 {attempt} 次抢连成功，盐值={r.Salt} 端口={r.ControlPort}");
						r.WatchHitPid = game.Pid;
						return r;
					}
					result = r;
					if (r.HandshakeDone)
					{
						await Task.Delay(300, ct).ConfigureAwait(continueOnCapturedContext: false);
					}
					else
					{
						await Task.Delay(120, ct).ConfigureAwait(continueOnCapturedContext: false);
					}
				}
			}
			await Task.Delay(150, ct).ConfigureAwait(continueOnCapturedContext: false);
		}
		result.Message = "守候结束（" + waitSeconds + "s）未取到盐值：" + ((seenPid == 0) ? "期间没有捕捉到任何游戏进程，请确认已在守候期间启动游戏并进入服务器。" : "捕捉到了游戏进程但抢连未成功，端口可能在进程出现前就已完成握手。可把守候时间再缩短、或先开抓包再启动游戏。");
		LogHelper.Salt("[官方守候] " + result.Message);
		return result;
	}

	public static List<string> GetKnownSalts()
	{
		List<string> known = new List<string>();
		try
		{
			string lastGood = SettingsManager.Instance.LastGoodCrcSalt;
			if (!string.IsNullOrWhiteSpace(lastGood))
			{
				known.Add(lastGood.Trim().ToUpperInvariant());
			}
		}
		catch
		{
		}
		try
		{
			if (!string.IsNullOrWhiteSpace(NeteaseYggdrasil.CrcSalt))
			{
				known.Add(NeteaseYggdrasil.CrcSalt.Trim().ToUpperInvariant());
			}
		}
		catch
		{
		}
		return known;
	}

	public static async Task<string> WatchWithCaptureAsync(int waitSeconds, Action<string>? log = null, CancellationToken ct = default(CancellationToken))
	{
		StringBuilder sb = new StringBuilder();
		string tshark = OfficialTrafficCapture.FindTshark();
		if (tshark == null)
		{
			return "未找到 tshark，只做守候。";
		}
		Task<CaptureResult> capTask = OfficialTrafficCapture.CaptureAsync(0, waitSeconds + 20, ct);
		log?.Invoke("[官方守候] 抓包已同步启动，现在请去启动游戏");
		sb.Append("抓包已同步启动（").Append(waitSeconds + 20).Append("s 全回环）。现在请去启动游戏。\n");
		OfficialSaltResult r = await WatchAndAcquireAsync(waitSeconds, log, ct).ConfigureAwait(continueOnCapturedContext: false);
		CaptureResult cap;
		try
		{
			cap = await capTask.ConfigureAwait(continueOnCapturedContext: false);
		}
		catch (Exception ex)
		{
			cap = new CaptureResult
			{
				Message = "抓包异常: " + ex.Message
			};
		}
		sb.Append('\n');
		if (r.Salt != null)
		{
			sb.Append("✅ 守候抢连成功，盐值 = ").Append(r.Salt).Append("（端口 ")
				.Append(r.ControlPort)
				.Append("）\n");
		}
		else
		{
			sb.Append("❌ 抢连未成功：").Append(r.Message).Append('\n');
		}
		sb.Append("抓包：").Append(cap.Message).Append('\n');
		sb.Append('\n');
		if (MemoryScans.Count == 0)
		{
			sb.Append("内存扫描：未捕捉到游戏进程，未执行。\n");
		}
		foreach (KeyValuePair<int, Task<List<MemoryHit>>> kv in MemoryScans)
		{
			sb.Append("--- 内存扫描 pid=").Append(kv.Key).Append(" ---\n");
			Task<List<MemoryHit>> scanTask = kv.Value;
			List<MemoryHit> hits;
			try
			{
				hits = await scanTask.ConfigureAwait(continueOnCapturedContext: false);
			}
			catch (Exception ex2)
			{
				hits = new List<MemoryHit>();
				sb.Append("内存扫描异常: ").Append(ex2.Message).Append('\n');
			}
			sb.Append("内存扫描：命中 ").Append(hits.Count).Append(" 个 32 位十六进制候选。\n");
			List<string> known = new List<string>();
			string lastGood = SettingsManager.Instance.LastGoodCrcSalt;
			if (!string.IsNullOrWhiteSpace(lastGood))
			{
				known.Add(lastGood);
			}
			if (!string.IsNullOrWhiteSpace(NeteaseYggdrasil.CrcSalt))
			{
				known.Add(NeteaseYggdrasil.CrcSalt);
			}
			List<MemoryHit> matched = GameMemoryScanner.MatchKnown(hits, known);
			LogHelper.Salt($"[内存] 已知盐值比对：候选 {hits.Count} 个，比对 [{string.Join(",", known)}]，命中 {matched.Count} 处");
			if (matched.Count > 0)
			{
				sb.Append("\n★★★ 在游戏内存里找到了已知有效盐值！\n");
				foreach (MemoryHit mh in matched)
				{
					sb.Append("  ").Append(mh.ToString()).Append('\n');
					LogHelper.Salt("[内存] ★★★ 命中已知有效盐值: " + mh);
				}
				sb.Append("→ 证明 CrcSalt 确实驻留在游戏进程内存中，且不通过控制端口的 TCP 通道下发。\n");
			}
			else
			{
				sb.Append("（文本形态未命中；看**二进制形态**结果）\n");
				List<MemoryHit> binHits = ((!MemoryBinScans.TryGetValue(kv.Key, out var binTask)) ? (await GameMemoryScanner.ScanForBinarySaltAsync(kv.Key, known, 3221225472L, ct).ConfigureAwait(continueOnCapturedContext: false)) : (await binTask.ConfigureAwait(continueOnCapturedContext: false)));
				LogHelper.Salt($"[内存-二进制] pid={kv.Key} 命中 {binHits.Count} 处");
				if (binHits.Count > 0)
				{
					sb.Append("\n★★★ 二进制形态命中已知盐值！\n");
					foreach (MemoryHit bh in binHits.Take(10))
					{
						sb.Append("  ").Append(bh.ToString()).Append('\n');
						LogHelper.Salt("[内存-二进制] ★★★ " + bh);
					}
					sb.Append("→ 盐值以 byte[16] 形式驻留在游戏内存，可据此定位其来源。\n");
				}
				else
				{
					sb.Append("（二进制形态也未命中：盐值可能从未以明文驻留内存，或游戏拿到后立即使用/加密保存，未保留副本）\n");
				}
				binTask = null;
			}
			try
			{
				string dumpPath = GameMemoryScanner.SaveHits(hits, kv.Key);
				sb.Append("候选清单已保存到：").Append(dumpPath).Append('\n');
			}
			catch (Exception ex3)
			{
				sb.Append("候选清单保存失败: ").Append(ex3.Message).Append('\n');
			}
			foreach (MemoryHit h in hits.Take(12))
			{
				sb.Append("  · ").Append(h.ToString()).Append('\n');
			}
		}
		int port = r.ControlPort;
		if (port > 0 && cap.Payloads.Count > 0)
		{
			List<CapturedPayload> hits2 = cap.Payloads.Where((CapturedPayload p) => p.SrcPort == port || p.DstPort == port).ToList();
			sb.Append("\n--- 控制端口 ").Append(port).Append(" 上的真实报文：")
				.Append(hits2.Count)
				.Append(" 个 ---\n");
			if (hits2.Count == 0)
			{
				sb.Append("（该端口上完全没有流量 —— 说明握手发生在抓包开始之前，或根本不走 TCP）\n");
			}
			CaptureResult sub = new CaptureResult
			{
				Port = port,
				Payloads = hits2,
				PcapPath = cap.PcapPath
			};
			List<string> toks = OfficialTrafficCapture.ExtractTokenCandidates(sub);
			string[] tokenPatterns = toks.Distinct().ToArray();
			foreach (CapturedPayload h2 in hits2.Take(15))
			{
				string dir = ((h2.DstPort == port) ? "游戏→启动器" : "启动器→游戏");
				List<string> framePatterns = new List<string>(tokenPatterns);
				if (h2.DstPort == port && h2.Hex.Length > 12)
				{
					framePatterns.Add(h2.Hex.Substring(12, Math.Min(256, h2.Hex.Length - 12)));
				}
				string shown = SecretRedaction.HexText(h2.Hex, 120, framePatterns.ToArray());
				sb.Append(dir).Append(' ').Append(h2.SrcPort)
					.Append("->")
					.Append(h2.DstPort)
					.Append(' ')
					.Append(h2.Length)
					.Append("B: ")
					.Append(shown)
					.Append('\n');
			}
			if (toks.Count > 0)
			{
				sb.Append("\n★★ 抓到真实令牌候选（已脱敏，仅显示指纹）：\n");
				foreach (string t in toks.Distinct())
				{
					sb.Append("  ").Append(SecretRedaction.TokenFingerprint(t)).Append('\n');
				}
			}
			if (r.Salt == null)
			{
				sb.Append("\n--- 真实帧重放 ---\n");
				var (okR, msgR) = await ReplayCapturedFramesAsync(port, hits2, log, ct).ConfigureAwait(continueOnCapturedContext: false);
				sb.Append(okR ? "★ " : "  ").Append(msgR).Append('\n');
				if (okR)
				{
					Match m = Regex.Match(msgR, "(?<![0-9A-Za-z])([0-9A-F]{32})(?![0-9A-Za-z])");
					if (m.Success)
					{
						sb.Append("\n✅✅ 通过真实帧重放取得盐值 = ").Append(m.Groups[1].Value).Append('\n');
					}
				}
			}
		}
		else if (cap.Payloads.Count > 0)
		{
			sb.Append('\n').Append(OfficialTrafficCapture.BuildReport(cap));
		}
		return sb.ToString();
	}

	public static async Task<(bool Ok, string Message)> ReplayCapturedFramesAsync(int port, List<CapturedPayload> frames, Action<string>? log = null, CancellationToken ct = default(CancellationToken))
	{
		if (port <= 0 || frames.Count == 0)
		{
			return (Ok: false, Message: "没有可重放的帧");
		}
		List<string> seen = new List<string>();
		List<byte[]> candidates = new List<byte[]>();
		foreach (CapturedPayload f in frames)
		{
			if (f.DstPort == port && f.Length >= 10 && f.Length <= 4096 && !seen.Contains(f.Hex))
			{
				seen.Add(f.Hex);
				try
				{
					candidates.Add(Convert.FromHexString(f.Hex));
				}
				catch
				{
				}
				if (candidates.Count >= 6)
				{
					break;
				}
			}
		}
		if (candidates.Count == 0)
		{
			return (Ok: false, Message: "抓包里没有发往控制端口 " + port + " 的帧");
		}
		log?.Invoke($"[官方重放] 准备重放 {candidates.Count} 条真实帧到 127.0.0.1:{port}");
		for (int i = 0; i < candidates.Count; i++)
		{
			byte[] raw = candidates[i];
			byte[] replaySecret = ((raw.Length > 6) ? raw[6..] : Array.Empty<byte>());
			LogHelper.Salt($"[官方重放] 第 {i + 1}/{candidates.Count} 条，{raw.Length}B = " + SecretRedaction.Hex(raw, 64, replaySecret));
			try
			{
				using TcpClient client = new TcpClient();
				using CancellationTokenSource cts = new CancellationTokenSource(2500);
				await client.ConnectAsync("127.0.0.1", port, cts.Token).ConfigureAwait(continueOnCapturedContext: false);
				NetworkStream stream = client.GetStream();
				await stream.WriteAsync(raw, cts.Token).ConfigureAwait(continueOnCapturedContext: false);
				await stream.FlushAsync(cts.Token).ConfigureAwait(continueOnCapturedContext: false);
				byte[] reply = await TryPeekAsync(stream, 2000).ConfigureAwait(continueOnCapturedContext: false);
				if (reply != null && reply.Length != 0)
				{
					string hex = SecretRedaction.Hex(reply, 96, replaySecret);
					LogHelper.Salt($"[官方重放] ★ 收到回包 {reply.Length}B = " + hex);
					string salt = TryExtractPlainSalt(reply);
					if (!string.IsNullOrEmpty(salt))
					{
						LogHelper.Salt("[官方重放] ★★ 回包中直接含盐值 = " + salt);
						return (Ok: true, Message: "重放真实帧成功，回包含明文盐值 " + salt + "（" + reply.Length + "B: " + hex + "）");
					}
					return (Ok: true, Message: "重放真实帧收到回包 " + reply.Length + "B = " + hex + "（未直接识别为盐值，需进一步解析）");
				}
				LogHelper.Salt("[官方重放] 无回包");
			}
			catch (Exception ex)
			{
				LogHelper.Salt($"[官方重放] 第 {i + 1} 条异常：{ex.GetType().Name}: {ex.Message}");
			}
		}
		return (Ok: false, Message: $"重放了 {candidates.Count} 条真实帧，启动器均未回应");
	}

	public static async Task<OfficialSaltResult> TryAcquireAsync(CancellationToken ct, Action<string>? log = null)
	{
		OfficialSaltResult result = new OfficialSaltResult
		{
			AlgorithmSelfCheck = SelfCheck()
		};
		try
		{
			LauncherScanResult scan = await LauncherScanner.ScanAsync(ct, log).ConfigureAwait(continueOnCapturedContext: false);
			OfficialLauncherInfo launcher = scan.FirstLauncher;
			result.LauncherPath = launcher?.LauncherExe;
			LogHelper.Salt($"[官方] 扫盘：安装 {scan.Launchers.Count} 处，相关进程 {scan.RunningGames.Count} 个，patchlist 最新 {scan.PatchlistVersion}");
			foreach (OfficialLauncherInfo li in scan.Launchers)
			{
				LogHelper.Salt($"[官方]   安装 {li.LauncherExe} 版本={li.Version} mcl.common={li.HasMclCommon} authdll={li.HasAuthBridgeDll} 运行中={li.IsRunning}");
			}
			foreach (RunningGameInfo gi in scan.RunningGames)
			{
				LogHelper.Salt($"[官方]   进程 pid={gi.Pid} {gi.ProcessName} 控制端口={gi.LauncherPort} gameid={gi.GameIdShort} userId={gi.UserId}");
			}
			if (!string.IsNullOrEmpty(launcher?.Version))
			{
				result.Version = launcher.Version;
			}
			else
			{
				result.Version = scan.PatchlistVersion;
			}
			RunningGameInfo game = scan.FirstGameWithPort;
			if (game == null || !game.HasGameId)
			{
				result.Message = ((game == null) ? "未发现运行中的游戏进程，需要先让游戏真正跑起来：打开官方启动器 → 游戏中心 → 选一个服务器 → 点「跳转运行游戏」。注意：不要点启动器左下角的「开始游戏」，那样会直接和服务器断开连接。" : "游戏进程命令行里没有 userProperties.gameid 字段，无法构造登录消息");
				if (!string.IsNullOrEmpty(result.Version))
				{
					result.Message = result.Message + "（已取得启动器版本 " + result.Version + "，可用于版本配对）";
				}
				log?.Invoke("[官方盐值] " + result.Message);
				return result;
			}
			List<int> portCandidates = new List<int>();
			if (game.LauncherPort > 0)
			{
				portCandidates.Add(game.LauncherPort);
			}
			if (game.ControlPort > 0 && !portCandidates.Contains(game.ControlPort))
			{
				portCandidates.Add(game.ControlPort);
			}
			result.ControlPort = ((portCandidates.Count > 0) ? portCandidates[0] : game.LauncherPort);
			List<byte[]> tokens = new List<byte[]> { ComputeDynamicToken(game.Pid) };
			List<string> tokenTags = new List<string> { "复算GetToken" };
			if (game.Token.Length == 64)
			{
				try
				{
					tokens.Add(Convert.FromHexString(game.Token));
					tokenTags.Add("-DToken(启动器下发)");
				}
				catch
				{
				}
			}
			LogHelper.Salt($"[官方] 选中进程 pid={game.Pid} {game.ProcessName} 端口候选=[{string.Join(",", portCandidates)}] gameid={game.GameIdShort}(已解析={game.HasGameId}) userId={game.UserId} 令牌候选=[{string.Join(",", tokenTags)}]");
			log?.Invoke($"[官方盐值] 复算令牌完成（pid={game.Pid} gameid={game.GameIdShort}），开始控制端口握手");
			bool[] encodings = new bool[2] { true, false };
			for (int ti = 0; ti < tokens.Count; ti++)
			{
				byte[] token = tokens[ti];
				string tag = tokenTags[ti];
				LogHelper.Salt($"[官方] 试用令牌【{tag}】= {token.Length}B " + SecretRedaction.Hex(token, token.Length, token));
				bool[] array = encodings;
				foreach (bool raw in array)
				{
					byte[] login = BuildLoginMessage(game.GameIdShort, token, raw);
					string encTag = (raw ? "原始32B" : "UTF-8");
					LogHelper.Salt($"[官方] 登录消息 [{encTag}] ({login.Length}B) = " + SecretRedaction.Hex(login, login.Length, token));
					foreach (int candidate in portCandidates)
					{
						using TcpClient client = new TcpClient();
						using CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
						cts.CancelAfter(PerAttemptTimeout);
						try
						{
							LogHelper.Salt($"[官方] 正在连接 127.0.0.1:{candidate} …");
							await client.ConnectAsync("127.0.0.1", candidate, cts.Token).ConfigureAwait(continueOnCapturedContext: false);
							result.ControlPort = candidate;
							result.HandshakeDone = true;
							NetworkStream stream = client.GetStream();
							LogHelper.Salt($"[官方] TCP 已连接 127.0.0.1:{candidate}");
							byte[] pushed = await TryPeekAsync(stream, 900).ConfigureAwait(continueOnCapturedContext: false);
							if (pushed != null && pushed.Length != 0)
							{
								LogHelper.Salt($"[官方] ★ 服务端主动推送 {pushed.Length}B（未发任何请求）= " + SecretRedaction.Hex(pushed, 80, token));
								string salt0 = TryExtractPlainSalt(pushed);
								if (salt0 == null)
								{
									salt0 = ExtractSaltFromResponse(pushed, token);
								}
								if (!string.IsNullOrEmpty(salt0))
								{
									result.Salt = salt0;
									result.Ok = true;
									result.Message = $"控制端口索取成功（服务端主动推送，端口={candidate}）";
									LogHelper.Salt("[官方] 索取成功（被动模式），盐值 = " + salt0);
									return result;
								}
							}
							else
							{
								LogHelper.Salt("[官方] 被动探测：未收到服务端推送，改为主动发登录帧");
							}
							byte[] frame = new byte[2 + login.Length];
							frame[0] = (byte)login.Length;
							frame[1] = (byte)(login.Length >> 8);
							Array.Copy(login, 0, frame, 2, login.Length);
							LogHelper.Salt($"[官方] 发送帧 [{encTag}] ({frame.Length}B) = " + SecretRedaction.Hex(frame, frame.Length, token));
							await stream.WriteAsync(frame, cts.Token).ConfigureAwait(continueOnCapturedContext: false);
							await stream.FlushAsync(cts.Token).ConfigureAwait(continueOnCapturedContext: false);
							LogHelper.Salt("[官方] 登录帧已发送，等待回包");
							for (int attempt = 0; attempt < 2; attempt++)
							{
								byte[] payload = await ReadResponseFrameAsync(stream, cts.Token).ConfigureAwait(continueOnCapturedContext: false);
								if (payload == null || payload.Length == 0)
								{
									LogHelper.Salt($"[官方] 第 {attempt + 1} 帧：空/连接关闭（payload={((payload == null) ? "null" : (payload.Length + "B"))}）");
									break;
								}
								LogHelper.Salt($"[官方] 收到第 {attempt + 1} 帧 {payload.Length}B，明文扫描前 64B = " + SecretRedaction.Hex(payload, 64, token));
								string salt1 = TryExtractPlainSalt(payload);
								if (salt1 == null)
								{
									salt1 = ExtractSaltFromResponse(payload, token);
								}
								if (!string.IsNullOrEmpty(salt1))
								{
									result.Salt = salt1;
									result.Ok = true;
									result.Message = $"控制端口索取成功（令牌={tag}，编码={encTag}，端口={candidate}）";
									LogHelper.Salt("[官方] 索取成功，盐值 = " + salt1);
									log?.Invoke("[官方盐值] 索取成功: " + salt1);
									return result;
								}
								LogHelper.Salt($"[官方] 第 {attempt + 1} 帧未解析到盐值（已试明文 + 2 种密钥 × 3 种 nonce；若握手其实成功，怀疑 ChaCha 轮数不匹配）");
								log?.Invoke($"[官方盐值] 响应帧 {payload.Length}B 未解析到盐值（已尝试多种密钥排列）");
							}
							LogHelper.Salt($"[官方] 组合【{tag}/{encTag} @ {candidate}】未拿到盐值，换下一个");
						}
						catch (OperationCanceledException)
						{
							LogHelper.Salt($"[官方] 组合【{tag}/{encTag} @ {candidate}】等待回包超时（{PerAttemptTimeout.TotalSeconds:0}s），换下一个");
						}
						catch (Exception ex2)
						{
							Exception ex3 = ex2;
							LogHelper.Salt($"[官方] 组合【{tag}/{encTag} @ {candidate}】异常：{ex3.GetType().Name}: {ex3.Message}");
						}
					}
				}
			}
			result.Message = "已连上控制端口并发出登录帧（试过全部令牌/编码/端口组合，且先做过被动探测），但启动器始终没有回包。常见原因：该端口只服务游戏自己建立的会话，不响应后续连入的连接。";
			if (!string.IsNullOrEmpty(result.Version))
			{
				result.Message = result.Message + "（已取得启动器版本 " + result.Version + "）";
			}
			log?.Invoke("[官方盐值] " + result.Message);
		}
		catch (OperationCanceledException)
		{
			result.Message = "已连上控制端口并发出登录帧，但启动器在 " + HandshakeTimeout.TotalSeconds.ToString("0") + " 秒内没有回包。常见原因：该端口只服务游戏自己建立的会话，不响应后续连入的连接" + (result.HandshakeDone ? "；也可能是令牌与启动器期望的不一致" : "");
			LogHelper.Salt("[官方] 等待回包超时（OperationCanceledException）：" + result.Message);
			log?.Invoke("[官方盐值] " + result.Message);
		}
		catch (Exception ex2)
		{
			Exception ex5 = ex2;
			result.Message = "官方盐值索取失败: " + ex5.GetType().Name + ": " + ex5.Message;
			log?.Invoke("[官方盐值] " + result.Message);
		}
		return result;
	}

	public static byte[] BuildLoginMessage(int gameIdShort, byte[] token, bool rawBytes = false)
	{
		byte[] payload = (rawBytes ? token : Encoding.Convert(Encoding.GetEncoding("ISO-8859-1"), Encoding.UTF8, token));
		using MemoryStream ms = new MemoryStream();
		ms.WriteByte(0);
		ms.WriteByte(0);
		ms.WriteByte((byte)(gameIdShort & 0xFF));
		ms.WriteByte((byte)((gameIdShort >> 8) & 0xFF));
		ms.WriteByte((byte)(payload.Length & 0xFF));
		ms.WriteByte((byte)((payload.Length >> 8) & 0xFF));
		ms.Write(payload, 0, payload.Length);
		return ms.ToArray();
	}

	private static async Task<byte[]?> TryPeekAsync(NetworkStream stream, int millis)
	{
		try
		{
			using CancellationTokenSource cts = new CancellationTokenSource(millis);
			byte[] buf = new byte[8192];
			int n = await stream.ReadAsync(buf, cts.Token).AsTask().ConfigureAwait(continueOnCapturedContext: false);
			if (n > 0)
			{
				byte[] got = new byte[n];
				Array.Copy(buf, got, n);
				return got;
			}
			return null;
		}
		catch
		{
			return null;
		}
	}

	private static string? TryExtractPlainSalt(byte[] data)
	{
		string ascii = Encoding.ASCII.GetString(data);
		Match m = Regex.Match(ascii, "(?<![0-9A-Za-z])([0-9A-Fa-f]{32})(?![0-9A-Za-z])");
		if (m.Success)
		{
			return m.Groups[1].Value.ToUpperInvariant();
		}
		try
		{
			string u16 = Encoding.Unicode.GetString(data);
			Match m2 = Regex.Match(u16, "(?<![0-9A-Za-z])([0-9A-Fa-f]{32})(?![0-9A-Za-z])");
			if (m2.Success)
			{
				return m2.Groups[1].Value.ToUpperInvariant();
			}
		}
		catch
		{
		}
		return null;
	}

	private static async Task<byte[]?> ReadResponseFrameAsync(NetworkStream stream, CancellationToken ct)
	{
		byte[] len = new byte[2];
		if (await ReadExactAsync(stream, len, ct).ConfigureAwait(continueOnCapturedContext: false) < 2)
		{
			return null;
		}
		int n = len[0] | (len[1] << 8);
		if (n <= 0 || n > 65535)
		{
			return null;
		}
		byte[] body = new byte[n];
		if (await ReadExactAsync(stream, body, ct).ConfigureAwait(continueOnCapturedContext: false) < n)
		{
			return null;
		}
		return body;
	}

	private static async Task<int> ReadExactAsync(NetworkStream stream, byte[] buffer, CancellationToken ct)
	{
		int total;
		int n;
		for (total = 0; total < buffer.Length; total += n)
		{
			n = await stream.ReadAsync(buffer.AsMemory(total), ct).ConfigureAwait(continueOnCapturedContext: false);
			if (n <= 0)
			{
				break;
			}
		}
		return total;
	}

	public static string? ExtractSaltFromResponse(byte[] payload, byte[] token)
	{
		string direct = FindSalt(payload);
		if (direct != null)
		{
			return direct;
		}
		byte[] swapped = new byte[32];
		Array.Copy(token, 16, swapped, 0, 16);
		Array.Copy(token, 0, swapped, 16, 16);
		byte[][] keys = new byte[2][] { token, swapped };
		List<byte[]> list = new List<byte[]>();
		list.Add(new byte[12]);
		list.Add(new byte[8]);
		List<byte[]> nonces = list;
		byte[] ietf = Encoding.ASCII.GetBytes("163 NetEase\n");
		if (ietf.Length == 12)
		{
			nonces.Add(ietf);
		}
		byte[][] array = keys;
		foreach (byte[] key in array)
		{
			foreach (byte[] nonce in nonces)
			{
				try
				{
					ChaCha7539Engine engine = new ChaCha7539Engine();
					engine.Init(forEncryption: false, new ParametersWithIV(new KeyParameter(key), nonce));
					byte[] plain = new byte[payload.Length];
					engine.ProcessBytes(payload, 0, payload.Length, plain, 0);
					string salt = FindSalt(plain);
					if (salt != null)
					{
						return salt;
					}
				}
				catch
				{
				}
			}
		}
		return null;
	}

	private static string? FindSalt(byte[] data)
	{
		if (data == null || data.Length < 32)
		{
			return null;
		}
		string ascii = Encoding.GetEncoding("ISO-8859-1").GetString(data);
		Match mj = Regex.Match(ascii, "\"salt\"\\s*:\\s*\"([0-9A-Fa-f]{32})\"", RegexOptions.IgnoreCase);
		if (mj.Success)
		{
			return mj.Groups[1].Value.ToUpperInvariant();
		}
		Match mc = Regex.Match(ascii, "\"crcSalt\"\\s*:\\s*\"([0-9A-Fa-f]{32})\"", RegexOptions.IgnoreCase);
		if (mc.Success)
		{
			return mc.Groups[1].Value.ToUpperInvariant();
		}
		Match mb = Regex.Match(ascii, "(?<![0-9A-Za-z])([0-9A-F]{32})(?![0-9A-Za-z])");
		if (mb.Success)
		{
			return mb.Groups[1].Value.ToUpperInvariant();
		}
		return null;
	}
}
