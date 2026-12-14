using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace MhyunBox.Services;

public static class GameSessionWatcher
{
	private sealed class ClientState
	{
		public string Dir = "";

		public long Offset;

		public bool Running;

		public bool Connected;

		public long StartedMs;

		public long ConnectedMs;

		public string LastCrash = "";
	}

	private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(3.0);

	private const int IdleToStopMs = 20000;

	private static readonly string[] ConnectMarkers = new string[4] { "joined server:", "Client side vanilla connection established", "Joined the game", "[CHAT]" };

	private static readonly string[] DisconnectMarkers = new string[2] { "Disconnected from server", "Stopping!" };

	private static readonly object Sync = new object();

	private static readonly Dictionary<string, ClientState> States = new Dictionary<string, ClientState>(StringComparer.OrdinalIgnoreCase);

	private static int _started;

	public static void Start()
	{
		if (Interlocked.Exchange(ref _started, 1) != 1)
		{
			Task.Run((Func<Task?>)LoopAsync);
			LogHelper.Log("[游戏监听] 已启动：按客户端 logs/latest.log 判断游戏是否运行 / 是否已进服");
		}
	}

	private static async Task LoopAsync()
	{
		await Task.Delay(4000).ConfigureAwait(continueOnCapturedContext: false);
		while (true)
		{
			try
			{
				Poll();
			}
			catch (Exception ex)
			{
				Exception ex2 = ex;
				LogHelper.Log("[游戏监听] 轮询失败：" + ex2.Message);
			}
			try
			{
				await Task.Delay(PollInterval).ConfigureAwait(continueOnCapturedContext: false);
			}
			catch
			{
				break;
			}
		}
	}

	private static void Poll()
	{
		List<string> dirs = NexusEndpointService.EnumerateClientDirs();
		if (dirs.Count == 0)
		{
			return;
		}
		HashSet<string> alive = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (string dir in dirs)
		{
			alive.Add(dir);
			try
			{
				PollClient(dir);
			}
			catch (Exception ex)
			{
				LogHelper.Log("[游戏监听] 读取 " + Path.GetFileName(dir) + " 失败：" + ex.Message);
			}
		}
		lock (Sync)
		{
			List<string> stale = new List<string>();
			foreach (string key in States.Keys)
			{
				if (!alive.Contains(key))
				{
					stale.Add(key);
				}
			}
			foreach (string key2 in stale)
			{
				States.Remove(key2);
			}
		}
		try
		{
			NexusEndpointService.DetectUserDeletedBots();
		}
		catch (Exception ex2)
		{
			LogHelper.Log("[游戏监听] 检查已删机器人失败：" + ex2.Message);
		}
	}

	private static void PollClient(string dir)
	{
		string name = Path.GetFileName(dir) ?? "";
		if (name.IndexOf("挂号版", StringComparison.OrdinalIgnoreCase) < 0)
		{
			return;
		}
		string logPath = Path.Combine(dir, "logs", "latest.log");
		if (!File.Exists(logPath))
		{
			return;
		}
		bool firstPoll = false;
		ClientState state;
		lock (Sync)
		{
			if (!States.TryGetValue(dir, out var found))
			{
				found = new ClientState
				{
					Dir = dir
				};
				States[dir] = found;
				firstPoll = true;
			}
			state = found;
		}
		long now = DateTimeOffset.Now.ToUnixTimeMilliseconds();
		DateTime writeTime;
		long length;
		try
		{
			FileInfo info = new FileInfo(logPath);
			writeTime = info.LastWriteTime;
			length = info.Length;
		}
		catch
		{
			return;
		}
		bool writing = (DateTime.Now - writeTime).TotalMilliseconds < 20000.0;
		if (firstPoll)
		{
			if (!writing)
			{
				state.Offset = length;
				return;
			}
			state.Offset = Math.Max(0L, length - 65536);
		}
		if (length < state.Offset)
		{
			state.Offset = 0L;
			state.Connected = false;
			state.ConnectedMs = 0L;
			state.Running = false;
			LogHelper.Log("[游戏监听] " + name + " 的 latest.log 已重建（游戏重启）");
		}
		bool justConnected = false;
		bool justDisconnected = false;
		if (writing)
		{
			string chunk = ReadNew(logPath, state);
			if (chunk != null && chunk.Length > 0)
			{
				string[] connectMarkers = ConnectMarkers;
				foreach (string marker in connectMarkers)
				{
					if (chunk.IndexOf(marker, StringComparison.Ordinal) >= 0)
					{
						justConnected = true;
						break;
					}
				}
				string[] disconnectMarkers = DisconnectMarkers;
				foreach (string marker2 in disconnectMarkers)
				{
					if (chunk.IndexOf(marker2, StringComparison.Ordinal) >= 0)
					{
						justDisconnected = true;
						break;
					}
				}
				if (chunk.IndexOf("Game crashed! Crash report saved", StringComparison.Ordinal) >= 0)
				{
					string report = ExtractCrashReport(chunk);
					if (!string.Equals(state.LastCrash, report, StringComparison.OrdinalIgnoreCase))
					{
						state.LastCrash = report;
						LogHelper.Log("[实例多开] 宿主客户端崩溃：" + name + " → " + report);
						PostToUi(() =>
						{
							MainWindow.Instance?.ShowToast("宿主客户端崩溃，机器人已全部掉线；崩溃报告：" + report, false);
						});
					}
				}
			}
		}
		if (writing && !state.Running)
		{
			state.Running = true;
			state.StartedMs = now;
			LogHelper.Log("[游戏监听] 检测到游戏实例启动：" + name);
			OnGameStarted(dir);
		}
		else if (!writing && state.Running)
		{
			state.Running = false;
			state.Connected = false;
			state.ConnectedMs = 0L;
			LogHelper.Log("[游戏监听] 游戏实例已退出：" + name);
		}
		if (justDisconnected && state.Connected)
		{
			state.Connected = false;
			state.ConnectedMs = 0L;
			LogHelper.Log("[游戏监听] " + name + " 已离开服务器");
			PostToUi(() =>
			{
				try
				{
					NexusEndpointService.RecreateBotCardsForClient(dir);
					NexusEndpointService.RestartAutoStartBotsForClient(dir);
				}
				catch (Exception ex)
				{
					LogHelper.Log("[游戏监听] 掉线自愈失败：" + ex.Message);
				}
			});
		}
		if (justConnected && !state.Connected && state.Running)
		{
			state.Connected = true;
			state.ConnectedMs = now;
			LogHelper.Log("[游戏监听] " + name + " 已对上服务器");
			OnGameConnected(dir);
		}
		if (!state.Running || state.Connected || state.StartedMs <= 0 || now - state.StartedMs <= 25000)
		{
			return;
		}
		state.Connected = true;
		state.ConnectedMs = now;
		LogHelper.Log("[游戏监听] " + name + " 未读到进服标记，按超时兜底补写机器人代理卡片");
		PostToUi(() =>
		{
			try
			{
				NexusEndpointService.RecreateBotCardsForClient(dir);
				NexusEndpointService.RestartAutoStartBotsForClient(dir);
			}
			catch (Exception ex)
			{
				LogHelper.Log("[游戏监听] 超时兜底补写卡片失败：" + ex.Message);
			}
		});
	}

	private static string? ReadNew(string path, ClientState state)
	{
		try
		{
			using FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
			long length = fs.Length;
			if (length <= state.Offset)
			{
				return null;
			}
			long start = state.Offset;
			if (length - start > 262144)
			{
				start = length - 262144;
			}
			fs.Seek(start, SeekOrigin.Begin);
			byte[] buffer = new byte[length - start];
			int read = fs.Read(buffer, 0, buffer.Length);
			state.Offset = start + read;
			return Encoding.Latin1.GetString(buffer, 0, read);
		}
		catch
		{
			return null;
		}
	}

	private static void OnGameStarted(string dir)
	{
		PostToUi(() =>
		{
			try
			{
				LogHelper.Log("[游戏监听] 已按游戏实例补写机器人代理卡片 " + NexusEndpointService.RecreateBotCardsForClient(dir) + " 张 → " + Path.GetFileName(dir));
			}
			catch (Exception ex)
			{
				LogHelper.Log("[游戏监听] 补写机器人代理卡片失败：" + ex.Message);
			}
		});
	}

	private static void OnGameConnected(string dir)
	{
		PostToUi(() =>
		{
			try
			{
				NexusEndpointService.RecreateBotCardsForClient(dir);
				int num = NexusEndpointService.RestartAutoStartBotsForClient(dir);
				if (num > 0)
				{
					LogHelper.Log("[游戏监听] 游戏已进服，补起缺少监听的自启动机器人代理 " + num + " 个 → " + Path.GetFileName(dir));
				}
				else
				{
					LogHelper.Log("[游戏监听] 游戏已进服，" + Path.GetFileName(dir) + " 的自启动机器人代理都已在监听");
				}
			}
			catch (Exception ex)
			{
				LogHelper.Log("[游戏监听] 自动重启机器人代理失败：" + ex.Message);
			}
		});
	}

	private static string ExtractCrashReport(string chunk)
	{
		int i = chunk.LastIndexOf("crash-reports", StringComparison.OrdinalIgnoreCase);
		if (i < 0)
		{
			return "crash-reports";
		}
		int end;
		for (end = i + "crash-reports".Length; end < chunk.Length && chunk[end] != '\r' && chunk[end] != '\n'; end++)
		{
		}
		string tail = chunk.Substring(i + "crash-reports".Length, end - i - "crash-reports".Length).Trim('\\', '/', ' ');
		return (tail.Length == 0) ? "crash-reports" : tail;
	}

	private static void PostToUi(Action action)
	{
		try
		{
			MainWindow window = MainWindow.Instance;
			if (window?.DispatcherQueue != null && window.DispatcherQueue.TryEnqueue(() =>
			{
				action();
			}))
			{
				return;
			}
		}
		catch
		{
		}
		try
		{
			action();
		}
		catch (Exception ex)
		{
			LogHelper.Log("[游戏监听] 执行失败：" + ex.Message);
		}
	}
}
