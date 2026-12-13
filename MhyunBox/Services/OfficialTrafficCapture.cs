using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace MhyunBox.Services;

public static class OfficialTrafficCapture
{
	public const string LoopbackInterface = "\\Device\\NPF_Loopback";

	private static readonly string[] TsharkCandidates = new string[4]
	{
		"J:\\RE_Tools\\Wireshark\\tshark.exe",
		Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Wireshark", "tshark.exe"),
		Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Wireshark", "tshark.exe"),
		"C:\\Program Files\\Wireshark\\tshark.exe"
	};

	private static Process? _currentProcess;

	private static CancellationTokenSource? _currentCts;

	public static bool IsCapturing => _currentProcess != null && !_currentProcess.HasExited;

	public static string? FindTshark()
	{
		string[] tsharkCandidates = TsharkCandidates;
		foreach (string c in tsharkCandidates)
		{
			try
			{
				if (!string.IsNullOrEmpty(c) && File.Exists(c))
				{
					return c;
				}
			}
			catch
			{
			}
		}
		return null;
	}

	public static void StopCapture()
	{
		try
		{
			_currentCts?.Cancel();
		}
		catch
		{
		}
		try
		{
			Process p = _currentProcess;
			if (p != null && !p.HasExited)
			{
				p.Kill(entireProcessTree: true);
				LogHelper.Salt("[抓包] 已主动停止（用户点击停止）");
			}
		}
		catch
		{
		}
	}

	public static async Task<CaptureResult> CaptureAsync(int port, int seconds, CancellationToken ct = default(CancellationToken))
	{
		CaptureResult result = new CaptureResult
		{
			Port = port
		};
		string tshark = FindTshark();
		if (tshark == null)
		{
			result.Ok = false;
			result.Message = "未找到 tshark.exe（已试 J:\\RE_Tools\\Wireshark 与 Program Files\\Wireshark）。请确认 Wireshark 已安装，或在「调试」里手动指定路径。";
			return result;
		}
		if (port <= 0)
		{
			LogHelper.Salt("[抓包] 未指定端口，将抓取全部 127.0.0.1 回环流量");
		}
		string pcap;
		try
		{
			string dir = Path.Combine(Path.GetTempPath(), "MhyunBoxCapture");
			Directory.CreateDirectory(dir);
			pcap = Path.Combine(dir, $"official_{port}_{DateTime.Now:yyyyMMdd_HHmmss}.pcap");
		}
		catch (Exception ex)
		{
			result.Ok = false;
			result.Message = "无法创建抓包输出目录: " + ex.Message;
			return result;
		}
		result.PcapPath = pcap;
		LogHelper.Salt($"[抓包] 开始：tshark={tshark} 接口={"\\Device\\NPF_Loopback"} 端口={((port > 0) ? port.ToString() : "(全部)")} 时长={seconds}s -> {pcap}");
		try
		{
			ProcessStartInfo psi = new ProcessStartInfo(tshark)
			{
				RedirectStandardError = true,
				RedirectStandardOutput = true,
				UseShellExecute = false,
				CreateNoWindow = true
			};
			psi.ArgumentList.Add("-i");
			psi.ArgumentList.Add("\\Device\\NPF_Loopback");
			psi.ArgumentList.Add("-f");
			psi.ArgumentList.Add("host 127.0.0.1");
			psi.ArgumentList.Add("-a");
			psi.ArgumentList.Add($"duration:{seconds}");
			psi.ArgumentList.Add("-w");
			psi.ArgumentList.Add(pcap);
			Process p = Process.Start(psi);
			if (p == null)
			{
				result.Ok = false;
				result.Message = "启动 tshark 失败。";
				return result;
			}
			using CancellationTokenSource localCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
			_currentProcess = p;
			_currentCts = localCts;
			try
			{
				for (int i = 0; i < 40; i++)
				{
					if (File.Exists(pcap))
					{
						break;
					}
					await Task.Delay(150, CancellationToken.None).ConfigureAwait(continueOnCapturedContext: false);
				}
				string err = await p.StandardError.ReadToEndAsync().ConfigureAwait(continueOnCapturedContext: false);
				try
				{
					await p.WaitForExitAsync(localCts.Token).ConfigureAwait(continueOnCapturedContext: false);
				}
				catch (OperationCanceledException)
				{
					LogHelper.Salt("[抓包] 收到停止信号，读取已抓取部分");
					try
					{
						p.WaitForExit(3000);
					}
					catch
					{
					}
				}
				if (!string.IsNullOrWhiteSpace(err))
				{
					LogHelper.Salt("[抓包] tshark stderr: " + err.Trim().Replace("\n", " | "));
				}
			}
			finally
			{
				_currentProcess = null;
				_currentCts = null;
				try
				{
					p.Dispose();
				}
				catch
				{
				}
			}
		}
		catch (Exception ex3)
		{
			result.Ok = false;
			result.Message = "抓包失败: " + ex3.GetType().Name + ": " + ex3.Message + "（tshark 抓包通常需要管理员权限，可尝试以管理员运行本程序）";
			return result;
		}
		if (!File.Exists(pcap))
		{
			string detail = "";
			try
			{
				string dir2 = Path.GetDirectoryName(pcap);
				if (dir2 != null && Directory.Exists(dir2))
				{
					string[] files = Directory.GetFiles(dir2, "*.pcap");
					detail = "（输出目录已有 " + files.Length + " 个 pcap）";
				}
			}
			catch
			{
			}
			result.Ok = false;
			result.Message = "抓包结束但没有生成文件（多半是权限不足或接口不可用）。\n预期路径：" + pcap + detail + "\n若本机有多个 tshark/接口冲突，可先停止其他抓包进程再试。";
			LogHelper.Salt("[抓包] 未生成 pcap: " + pcap + " " + detail);
			return result;
		}
		try
		{
			CaptureResult captureResult = result;
			captureResult.Payloads = await ReadPayloadsAsync(tshark, pcap, port, ct).ConfigureAwait(continueOnCapturedContext: false);
		}
		catch (Exception ex4)
		{
			result.Message = "抓到了包，但读取载荷失败: " + ex4.Message;
			return result;
		}
		result.Ok = true;
		result.Message = $"抓取完成：{seconds}s，端口 {((port > 0) ? port.ToString() : "全部回环")}，带载荷的报文 {result.Payloads.Count} 个。文件：{pcap}";
		LogHelper.Salt("[抓包] " + result.Message);
		return result;
	}

	private static async Task<List<CapturedPayload>> ReadPayloadsAsync(string tshark, string pcap, int port, CancellationToken ct)
	{
		ProcessStartInfo psi = new ProcessStartInfo(tshark)
		{
			RedirectStandardOutput = true,
			RedirectStandardError = true,
			UseShellExecute = false,
			CreateNoWindow = true
		};
		psi.ArgumentList.Add("-r");
		psi.ArgumentList.Add(pcap);
		if (port > 0)
		{
			psi.ArgumentList.Add("-Y");
			psi.ArgumentList.Add($"tcp.port=={port}");
		}
		psi.ArgumentList.Add("-T");
		psi.ArgumentList.Add("fields");
		psi.ArgumentList.Add("-e");
		psi.ArgumentList.Add("tcp.srcport");
		psi.ArgumentList.Add("-e");
		psi.ArgumentList.Add("tcp.dstport");
		psi.ArgumentList.Add("-e");
		psi.ArgumentList.Add("tcp.payload");
		using Process p = Process.Start(psi);
		if (p == null)
		{
			return new List<CapturedPayload>();
		}
		string outp = await p.StandardOutput.ReadToEndAsync().ConfigureAwait(continueOnCapturedContext: false);
		p.WaitForExit(15000);
		List<CapturedPayload> list = new List<CapturedPayload>();
		string[] array = outp.Split('\n');
		foreach (string raw in array)
		{
			string line = raw.Trim();
			if (line.Length == 0)
			{
				continue;
			}
			string[] parts = line.Split('\t');
			if (parts.Length >= 3)
			{
				string hex = parts[2].Replace(":", "").Trim();
				if (hex.Length != 0)
				{
					int.TryParse(parts[0], out var sp);
					int.TryParse(parts[1], out var dp);
					list.Add(new CapturedPayload
					{
						Hex = hex,
						SrcPort = sp,
						DstPort = dp
					});
				}
			}
		}
		return list;
	}

	public static List<string> ExtractTokenCandidates(CaptureResult result)
	{
		List<string> found = new List<string>();
		if (result?.Payloads == null)
		{
			return found;
		}
		foreach (CapturedPayload pl in result.Payloads)
		{
			if (pl.DstPort != result.Port)
			{
				continue;
			}
			byte[] body;
			try
			{
				body = Convert.FromHexString(pl.BodyHex);
			}
			catch
			{
				continue;
			}
			if (body.Length < 6)
			{
				continue;
			}
			int len = body[4] | (body[5] << 8);
			if (len > 0 && len <= body.Length - 6)
			{
				byte[] token = body.Skip(6).Take(len).ToArray();
				if (token.Length >= 32)
				{
					found.Add(Convert.ToHexString(token));
				}
			}
		}
		return found;
	}

	public static string BuildReport(CaptureResult result)
	{
		StringBuilder sb = new StringBuilder();
		sb.Append(result.Message).Append('\n');
		if (result.Payloads.Count == 0)
		{
			sb.Append("\n没有抓到带载荷的报文。注意：\n").Append("· 必须在游戏**已经连上控制端口之后**再抓，才能看到后续交互；\n").Append("· 想抓到首条登录帧，需要先开始抓包、再启动游戏并进入服务器；\n")
				.Append("· 若一直抓不到，检查是否以管理员运行（tshark 抓包通常需要提权）。");
			return sb.ToString();
		}
		List<string> tokens = ExtractTokenCandidates(result);
		if (tokens.Count > 0)
		{
			sb.Append("\n★ 从登录帧里取到的真实令牌候选（已脱敏，仅显示指纹）：\n");
			foreach (string t in tokens.Distinct())
			{
				sb.Append("  ").Append(SecretRedaction.TokenFingerprint(t)).Append('\n');
			}
		}
		else
		{
			sb.Append("\n未从报文里识别出登录帧（可能只抓到握手之后的加密流量，或方向判断需调整）。");
		}
		Dictionary<string, int> sessions = new Dictionary<string, int>();
		foreach (CapturedPayload pl in result.Payloads)
		{
			int a = pl.SrcPort;
			int b = pl.DstPort;
			string key = ((a < b) ? (a + " <-> " + b) : (b + " <-> " + a));
			sessions[key] = ((!sessions.TryGetValue(key, out var n)) ? 1 : (n + 1));
		}
		if (sessions.Count > 0)
		{
			sb.Append("\n--- 本地会话（按报文数排序）---\n");
			foreach (KeyValuePair<string, int> kv in sessions.OrderByDescending((KeyValuePair<string, int> x) => x.Value).Take(12))
			{
				sb.Append("  ").Append(kv.Key).Append("   ")
					.Append(kv.Value)
					.Append(" 包\n");
			}
		}
		sb.Append("\n--- 报文清单（前 20 个）---\n");
		foreach (CapturedPayload pl2 in result.Payloads.Take(20))
		{
			string dir;
			if (result.Port > 0)
			{
				dir = ((pl2.DstPort == result.Port) ? "游戏→启动器" : "启动器→游戏");
			}
			else
			{
				dir = "本地";
			}
			List<string> framePatterns = new List<string>(tokens);
			if (((result.Port > 0 && pl2.DstPort == result.Port) || LooksLikeLoginFrame(pl2)) && pl2.Hex.Length > 12)
			{
				framePatterns.Add(pl2.Hex.Substring(12, Math.Min(256, pl2.Hex.Length - 12)));
			}
			string shown = SecretRedaction.HexText(pl2.Hex, 96, framePatterns.ToArray());
			int redactedAt = shown.IndexOf('[');
			string asciiHex = ((redactedAt >= 0) ? shown.Substring(0, redactedAt) : shown);
			StringBuilder stringBuilder = sb;
			StringBuilder.AppendInterpolatedStringHandler handler = new StringBuilder.AppendInterpolatedStringHandler(7, 4, stringBuilder);
			handler.AppendFormatted(dir);
			handler.AppendLiteral(" ");
			handler.AppendFormatted(pl2.SrcPort);
			handler.AppendLiteral("->");
			handler.AppendFormatted(pl2.DstPort);
			handler.AppendLiteral(" ");
			handler.AppendFormatted(pl2.Length);
			handler.AppendLiteral("B: ");
			stringBuilder.Append(ref handler).Append(shown).Append((pl2.Hex.Length > 96) ? "…" : "")
				.Append('\n')
				.Append("      txt: ")
				.Append(AsciiOf(asciiHex, 48))
				.Append('\n');
		}
		return sb.ToString();
	}

	private static bool LooksLikeLoginFrame(CapturedPayload pl)
	{
		if (pl.Length < 10 || pl.Hex.Length < 12)
		{
			return false;
		}
		try
		{
			int declared = Convert.ToByte(pl.Hex.Substring(0, 2), 16) | (Convert.ToByte(pl.Hex.Substring(2, 2), 16) << 8);
			return declared == pl.Length - 2;
		}
		catch
		{
			return false;
		}
	}

	private static string AsciiOf(string hex, int maxChars)
	{
		StringBuilder t = new StringBuilder();
		for (int i = 0; i + 1 < hex.Length; i += 2)
		{
			if (t.Length >= maxChars)
			{
				break;
			}
			int v = Convert.ToInt32(hex.Substring(i, 2), 16);
			t.Append((v >= 32 && v < 127) ? ((char)v) : '.');
		}
		return t.ToString();
	}
}
