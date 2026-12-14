using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MhyunBox.Services.BjdProxy.Native;

namespace MhyunBox.Services.BjdProxy;

public static class BjdProxyService
{
	private static readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);

	private static volatile bool _active;

	private static volatile int _port;

	private static volatile int _pid;

	private static volatile string _lastMessage = "";

	private static volatile bool _gameFrozen;

	private static volatile int _injectedPid;

	private static volatile bool _capturedLive;

	public const string StopHint = "payload 常驻在 A 客户端进程内，程序无法远程卸载。正常共享（mid-session 捕获）时，把 A 客户端窗口切到前台、松开再按一次 DEL 可停用；但若 payload 已把 Render 线程挂起（画面卡死），按 DEL 不会解除，只能让 B 连上代理端口或结束游戏进程。";

	public static bool IsActive => _active;

	public static int ActivePort => _port;

	public static int ActivePid => _pid;

	public static string LastMessage => _lastMessage;

	public static bool IsGameFrozen => _gameFrozen;

	public static bool BConnected
	{
		get
		{
			if (!_active)
			{
				return false;
			}
			return BjdPayloadLog.CountSinceBaseline("login: B in PLAY") > 0 || BjdPayloadLog.CountSinceBaseline("[MAIN-GATE] B reached PLAY") > 0;
		}
	}

	public static int AConnectionCount => _active ? BjdPayloadLog.CountSinceBaseline("Native_onChannelActive fired") : 0;

	public static bool CapturedLiveSession => _capturedLive;

	public static event Action? StateChanged;

	public static bool CanUse(ServerPreset? preset, out string reason)
	{
		if (!BjdGate.IsBjd(preset))
		{
			reason = "「布吉岛 A/B 会话共享代理」只对布吉岛服务器开放（GameId " + 4661334467366178884L + "），当前选择的是「" + (preset?.Name ?? "未选择服务器") + "」。";
			return false;
		}
		reason = "";
		return true;
	}

	public static async Task<(bool Ok, string Message)> StartAsync(ServerPreset? preset, bool forceInject = false, bool reInject = false, Action<string>? log = null, CancellationToken ct = default(CancellationToken))
	{
		await _gate.WaitAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
		try
		{
			if (!CanUse(preset, out var gateReason))
			{
				LogHelper.Log("[布吉岛代理] 拒绝启动：" + gateReason);
				return (Ok: false, Message: gateReason);
			}
			int existing = ProbeExistingPort();
			if (existing > 0 && !reInject)
			{
				MarkActive(_pid, existing, _gameFrozen);
				string already = "布吉岛代理已在运行：127.0.0.1:" + existing + (_gameFrozen ? "（⚠ 游戏主线程处于挂起等待，B 连上后自动恢复）" : "（直接让第二个客户端连这个地址即可）") + "。若要重新挂载，请点「重新注入（唤醒/恢复）」。";
				LogHelper.Force("[布吉岛代理] " + already);
				return (Ok: true, Message: already);
			}
			if (existing > 0)
			{
				LogHelper.Force("[布吉岛代理] 代理已在运行（端口 " + existing + "），按用户要求重新注入以唤醒/恢复");
				log?.Invoke("已在运行，重新注入以唤醒/恢复…");
			}
			string payloadPath = BjdInjector.ResolvePayloadPath(out var payloadDetail);
			if (payloadPath == null)
			{
				LogHelper.Log("[布吉岛代理] " + payloadDetail);
				return (Ok: false, Message: payloadDetail);
			}
			LogHelper.Log("[布吉岛代理] " + payloadDetail);
			log?.Invoke(payloadDetail);
			var (target, locateDetail) = await BjdProcessLocator.WaitAsync(TimeSpan.FromSeconds(180.0), log, ct).ConfigureAwait(continueOnCapturedContext: false);
			if (target == null)
			{
				LogHelper.Log("[布吉岛代理] " + locateDetail + "；当前候选：" + BjdProcessLocator.Describe());
				return (Ok: false, Message: locateDetail);
			}
			if (!BjdProcessLocator.MatchesBjdWindow(target))
			{
				string mismatch = "目标进程复核未通过（不是布吉岛 java 客户端），已取消注入：" + locateDetail;
				LogHelper.Log("[布吉岛代理] " + mismatch);
				return (Ok: false, Message: mismatch);
			}
			LogHelper.Log("[布吉岛代理] 目标客户端：" + locateDetail);
			log?.Invoke("目标客户端：" + locateDetail);
			int pid = target.ProcessId;
			bool inGame = BjdConnectionProbe.IsLikelyInGame(pid, out var inGameDetail);
			LogHelper.Log("[布吉岛代理] 入服检查：" + (inGame ? "通过 — " : "未通过 — ") + inGameDetail);
			if (!inGame && !forceInject)
			{
				string blocked = "已拒绝注入：没有检测到 A 客户端已进入服务器。" + inGameDetail + " 此时注入会让 payload 在游戏 Render 线程上无限期等待 B（画面卡死），而且该等待没有超时，按 DEL 也解不开，只能结束游戏进程。请先用 A 进入布吉岛服务器、看到游戏世界后再点注入；若你确认已在游戏世界内（例如检测不到代理链路），请勾选「强制注入」再试。";
				LogHelper.Force("[布吉岛代理] " + blocked);
				return (Ok: false, Message: blocked);
			}
			if (!inGame)
			{
				LogHelper.Force("[布吉岛代理] 用户选择强制注入（入服检查未通过）：" + inGameDetail);
				log?.Invoke("⚠ 入服检查未通过，按用户要求强制注入 —— 若画面卡住，让 B 连代理端口即可恢复。");
			}
			if (reInject || _injectedPid == pid)
			{
				string refuse = "已阻止重复注入：该版本 payload 不能对同一进程二次注入 —— 实测二次 DllMain 会重复安装 Hook / Relay，触发 Forge 网络过滤器重复注册（Duplicate handler name: forge:vanilla_filter），导致进服失败、服务端反作弊验证超时。正确做法：重启客户端 → 先进入布吉岛服务器 → 再点「注入布吉岛代理」。";
				LogHelper.Force("[布吉岛代理] " + refuse);
				return (Ok: false, Message: refuse);
			}
			HashSet<int> before = ProxyPortProbe.Snapshot();
			BjdPayloadLog.MarkInjectionStart();
			BjdPayloadLog.StartMirror();
			Action<string> injectLog = (string m) =>
			{
				log?.Invoke(m);
			};
			InjectionOptions options = new InjectionOptions
			{
				Strategy = InjectionStrategy.Auto,
				FallbackToLoadLibrary = true,
				WaitMs = 20000,
				Log = injectLog
			};
			InjectionResult result = await Task.Run(() => BjdInjector.Inject(pid, payloadPath, options), ct).ConfigureAwait(continueOnCapturedContext: false);
			if (!result.Success)
			{
				string injectFail = "注入失败：" + result.Detail;
				LogHelper.Log("[布吉岛代理] " + injectFail);
				return (Ok: false, Message: injectFail);
			}
			LogHelper.Log("[布吉岛代理] " + result.ToString());
			log?.Invoke(result.ToString());
			if (!BjdPayloadLog.WaitForMarker("DllMain entry", TimeSpan.FromSeconds(3.0), out var dllMainLine))
			{
				LogHelper.Force("[布吉岛代理] 注入返回成功，但 payload 未写出 DllMain 日志（反射/映射可能静默失败），改用 LoadLibrary 重试…");
				log?.Invoke("注入未生效（无 DllMain 日志），改用 LoadLibrary 重试…");
				InjectionOptions fallbackOptions = new InjectionOptions
				{
					Strategy = InjectionStrategy.LoadLibrary,
					FallbackToLoadLibrary = false,
					WaitMs = 20000,
					Log = injectLog
				};
				InjectionResult fallbackResult = await Task.Run(() => BjdInjector.Inject(pid, payloadPath, fallbackOptions), ct).ConfigureAwait(continueOnCapturedContext: false);
				if (!fallbackResult.Success)
				{
					return (Ok: false, Message: "注入未生效（ManualMap/Reflective 与 LoadLibrary 均未启动 payload）：" + fallbackResult.Detail);
				}
				result = fallbackResult;
				LogHelper.Log("[布吉岛代理] " + result.ToString());
				log?.Invoke(result.ToString());
			}
			else
			{
				LogHelper.Log("[布吉岛代理] payload 已启动：" + dllMainLine);
			}
			int port;
			if (existing > 0)
			{
				await Task.Delay(1500, ct).ConfigureAwait(continueOnCapturedContext: false);
				port = ProbeExistingPort();
			}
			else
			{
				port = await WaitForNewPortAsync(before, TimeSpan.FromSeconds(120.0), log, ct).ConfigureAwait(continueOnCapturedContext: false);
			}
			if (port <= 0)
			{
				string timeout = "注入已返回成功，但 " + 13337 + " 起 " + 32 + " 个端口内没有出现新监听。常见原因：客户端还在加载（可稍后重试本按钮确认）、payload 版本与客户端不匹配、或被安全软件拦截。";
				LogHelper.Log("[布吉岛代理] " + timeout);
				return (Ok: false, Message: timeout);
			}
			bool frozen = DetectRenderGate(out var gateEvidence, out var capturedLive);
			_injectedPid = pid;
			_capturedLive = capturedLive;
			MarkActive(pid, port, frozen);
			if (frozen)
			{
				string warn = "⚠ 已注入，但 payload 判定 A 尚未进入服务器，游戏 Render 线程已被挂起（画面卡住）。这不是崩溃，也不是注入失败。恢复方式：立刻用第二个客户端连 127.0.0.1:" + port + "（到达 PLAY 后 A 会自动恢复）。注意：在游戏里按 DEL 无法解除该等待。若无法恢复，只能结束游戏进程。证据：" + gateEvidence;
				LogHelper.Force("[布吉岛代理] " + warn);
				return (Ok: true, Message: warn);
			}
			string ok = "布吉岛 A/B 会话共享代理已就绪（mid-session 捕获成功，未阻塞游戏）：127.0.0.1:" + port + "。第二个客户端在游戏内添加服务器填 127.0.0.1，端口 " + port + "。";
			LogHelper.Force("[布吉岛代理] " + ok);
			return (Ok: true, Message: ok);
		}
		catch (OperationCanceledException)
		{
			LogHelper.Log("[布吉岛代理] 启动已取消");
			return (Ok: false, Message: "启动已取消");
		}
		catch (Exception ex2)
		{
			Exception ex3 = ex2;
			LogHelper.LogError(ex3, "[布吉岛代理] 启动异常");
			return (Ok: false, Message: "启动异常：" + ex3.Message);
		}
		finally
		{
			_gate.Release();
		}
	}

	private static bool DetectRenderGate(out string evidence, out bool capturedLive)
	{
		evidence = "";
		capturedLive = false;
		if (BjdPayloadLog.WaitForMarker("MAIN-GATE] blocking A Render thread", TimeSpan.FromSeconds(3.0), out var gateLine))
		{
			evidence = gateLine;
			return true;
		}
		if (BjdPayloadLog.WaitForMarker("mid-session: captured A's live connection", TimeSpan.FromMilliseconds(800.0), out var capturedLine))
		{
			evidence = capturedLine;
			capturedLive = true;
			return false;
		}
		evidence = "未在 payload 日志中找到 MAIN-GATE / mid-session 标记";
		return false;
	}

	public static void AdoptExistingSession()
	{
		if (!_active)
		{
			int port = ProbeExistingPort();
			if (port > 0)
			{
				MarkActive(0, port, frozen: false, "检测到已有代理端口 127.0.0.1:" + port + "（可能是上次注入的 payload 仍存活）。若状态不符（例如游戏画面卡住），请点「重新注入（唤醒 / 恢复）」或查看 payload 日志。");
				LogHelper.Force("[布吉岛代理] " + _lastMessage);
			}
		}
	}

	public static int ProbeExistingPort()
	{
		int remembered = _port;
		if (remembered > 0 && ProxyPortProbe.IsListening(remembered))
		{
			return remembered;
		}
		foreach (int candidate in ProxyPortProbe.Snapshot())
		{
			if (candidate >= 13337 && candidate < 13369)
			{
				return candidate;
			}
		}
		return 0;
	}

	public static void Refresh()
	{
		if (_active && ProbeExistingPort() <= 0)
		{
			Clear("布吉岛代理端口已关闭（客户端可能已退出，或在游戏内按 DEL 停用了代理）");
		}
	}

	public static string DescribeStatus()
	{
		if (!_active)
		{
			return "未运行";
		}
		string mode = (_gameFrozen ? "⚠ 游戏主线程挂起等待 B" : "运行中（未阻塞游戏）");
		string bState = (BConnected ? "B 已接入" : ("B 未接入 —— 在 B 连上 127.0.0.1:" + _port + " 之前不会有任何共享效果"));
		string aState = ((AConnectionCount > 0) ? ("A 已重新建连 " + AConnectionCount + " 次（payload 会在新连接上重挂 Relay，可能触发 Forge 重复注册）") : "A 未重连");
		return mode + " · " + bState + " · " + aState + " · 127.0.0.1:" + _port + ((_pid > 0) ? ("（A pid " + _pid + "）") : "");
	}

	private static async Task<int> WaitForNewPortAsync(HashSet<int> before, TimeSpan timeout, Action<string>? log, CancellationToken ct)
	{
		DateTime deadline = DateTime.UtcNow + timeout;
		bool announced = false;
		while (DateTime.UtcNow < deadline)
		{
			ct.ThrowIfCancellationRequested();
			foreach (int candidate in ProxyPortProbe.Snapshot())
			{
				if (candidate < 13337 || candidate >= 13369 || before.Contains(candidate))
				{
					continue;
				}
				return candidate;
			}
			if (!announced)
			{
				announced = true;
				log?.Invoke("已注入，等待代理端口（" + 13337 + " 起）就绪…");
			}
			try
			{
				await Task.Delay(500, ct).ConfigureAwait(continueOnCapturedContext: false);
			}
			catch (OperationCanceledException)
			{
				throw;
			}
		}
		return 0;
	}

	private static void MarkActive(int pid, int port, bool frozen, string? message = null)
	{
		_pid = pid;
		_port = port;
		_active = true;
		_gameFrozen = frozen;
		_lastMessage = message ?? ((frozen ? "⚠ 运行中但游戏被挂起：" : "运行中：") + "127.0.0.1:" + port + ((pid > 0) ? ("（A 客户端 pid " + pid + "）") : ""));
		StateChanged?.Invoke();
	}

	private static void Clear(string message)
	{
		_pid = 0;
		_port = 0;
		_active = false;
		_gameFrozen = false;
		_lastMessage = message;
		StateChanged?.Invoke();
	}
}
