using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MhyunBox.Settings;

namespace MhyunBox.Services;

public static class AccountAutoLoginService
{
	private static readonly Dictionary<string, int> RetryCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

	// 设计原则（2026-11-11 修订）：登录环境异常问题已不复存在，按用户要求移除风控冷静期、
	// 自动链路禁发闸门与「连续失败 3 次暂停 30 分钟」等全部自设门槛；会话失效照常重登。

	// 同一账号同一时间只允许一个重登任务，避免 S003/S004 两路连接同时失败时各登一次、重复请求。
	private static readonly Dictionary<string, Task<bool>> InFlight = new Dictionary<string, Task<bool>>(StringComparer.OrdinalIgnoreCase);

	// 兼容字段：连续失败暂停机制已移除（2026-11-11），以下常量/字典保留供旧代码引用，
	// 但不再产生任何暂停行为。
	private const int MaxConsecutiveAutoFailures = 3;

	private static readonly TimeSpan AutoSuspendDuration = TimeSpan.FromMinutes(30.0);

	private static readonly Dictionary<string, int> ConsecutiveAutoFailures = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

	private static readonly Dictionary<string, DateTimeOffset> AutoSuspendedUntil = new Dictionary<string, DateTimeOffset>(StringComparer.OrdinalIgnoreCase);

	private static readonly object InFlightSync = new object();

	/// <summary>
	/// 本次进程内「Cookie 已确认不可用」的账号（channel|account）。
	/// 命中后直接走明文账密换新 token，不再每轮拿过期 Cookie 白撞一次——
	/// 旧 Cookie 反复拉 token 正是 login-otp 登录环境异常（code=32）的常见诱因。
	/// 明文重登成功即移除（已换到新 Cookie）。
	/// </summary>
	private static readonly HashSet<string> CookieExpired = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	/// <summary>
	/// 手动登录窗口（channel|account → 截止时间）。用户在账号绑定页用新账密点登录期间，
	/// 该账号的自动重登必须让路：两条登录链路并发会被网易判成「登录环境异常」（code=32），
	/// 表现就是「明明输对了新账密，却报环境异常登不上」。
	/// </summary>
	private static readonly Dictionary<string, DateTimeOffset> ManualLoginUntil = new Dictionary<string, DateTimeOffset>(StringComparer.OrdinalIgnoreCase);

	private static readonly TimeSpan ManualLoginWindow = TimeSpan.FromMinutes(3);

	/// <summary>手动登录开始：置窗口 + 让旧 Cookie 失效，避免自动链路拿旧凭据同时再登一次。</summary>
	public static void BeginManualLogin(string? channel, string? account)
	{
		try
		{
			string key = (channel ?? "") + "|" + (account ?? "").Trim();
			lock (InFlightSync)
			{
				ManualLoginUntil[key] = DateTimeOffset.UtcNow + ManualLoginWindow;
				CookieExpired.Add(key);
				// 正在进行中的自动重登直接丢弃引用，让 AwaitAndClear 之后不会复用它
				InFlight.Remove(key);
			}
			LogHelper.Log("[账号绑定] 手动登录开始，已挂起该账号的自动重登：" + Mask(account));
		}
		catch
		{
		}
	}

	/// <summary>结束手动登录窗口：修复登录环境/手动补登完成后调用，避免自动链路被长时间挂起。</summary>
	public static void EndManualLogin(string? channel, string? account)
	{
		string key = (channel ?? "") + "|" + (account ?? "").Trim();
		lock (InFlightSync)
		{
			ManualLoginUntil.Remove(key);
		}
	}

	private static bool IsManualLoginInProgress(string key)
	{
		lock (InFlightSync)
		{
			if (!ManualLoginUntil.TryGetValue(key, out DateTimeOffset until))
			{
				return false;
			}
			if (until > DateTimeOffset.UtcNow)
			{
				return true;
			}
			ManualLoginUntil.Remove(key);
			return false;
		}
	}

	// 2026-11-15 用户定版：自动登录链路命中 login-otp 登录环境异常（code=32 / login abnormally）时，
	// 自动用保存的明文账密发起一次登录请求。
	// 2026-12-02 修正：原先是**进程级**一次性标志，多开场景下第一个账号吃掉这次机会后，
	// 其余 9 个会话再命中 code=32 就全被跳过（"本次启动已触发过兜底"），等于只有一个能自愈。
	// 改为按账号（channel|account）各一次：既保留单账号防抖（同一账号不反复明文撞风控），
	// 又让每个机器人会话都有一次自动换新会话的机会。
	private static readonly HashSet<string> EnvironmentBlockPlaintextFired = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
	private static readonly object EnvironmentBlockSync = new object();

	private static bool TryConsumeEnvironmentBlockTicket(string channel, string account)
	{
		string key = (channel ?? "") + "|" + (account ?? "").Trim();
		lock (EnvironmentBlockSync)
		{
			return EnvironmentBlockPlaintextFired.Add(key);
		}
	}

	private static readonly Random DelayRandom = new Random();

	private static CancellationTokenSource? _cts;

	public static string StatusText { get; private set; } = "";

	// 最近一次 ReloginAsync 的失败原因（成功时清空），供自动兜底判断是否为"会话已死"类确定性失败
	public static string LastReloginMessage { get; private set; } = "";

	public static event Action? StatusChanged;

	public static void Start()
	{
		// 用户定版（2026-11-07）：自动登录的保活机制统一改为「账密定时保活」。
		// 原先每 60 分钟用本地 Cookie 重拉 token，叠加进服刷新后会形成 login-otp 风暴，
		// 且新 token 会顶掉官方启动器/游戏内正在用的会话；改为每 6 小时用保存的明文账密
		// 重登一次（无账密的账号不参与，进服时按需现拉 token 即可）。
		StartCredentialRefresh();
	}

	private static bool _credentialStarted;

	// 账密保活：自动登录开启后默认启用（用户定版 2026-11-07，不再提供开关）。
	// 每 6 小时用保存的明文账密重登一次；账号多时网易可能视为批量登录，
	// 因此仍保留风控冷静期、官方启动器检测、游戏内跳过与连续失败暂停。
	public static void StartCredentialRefresh()
	{
		if (_credentialStarted)
		{
			return;
		}
		_credentialStarted = true;
		// 2026-12-13 用户定版：不再启动定时账密保活线程（后台 login-otp 会顶掉其它电脑上的同账号会话）。
		// 需要新会话时由「进服」或「资源接口 code=10/22」按需触发。
		LogHelper.Log("[自动登录] 定时账密保活已停用（不再后台建立新会话；进服/接口失效时按需刷新）");
		return;
		Task.Run(async () =>
		{
			while (true)
			{
				try
				{
				int credMinutes = Math.Max(60, SettingsManager.Instance.CredentialRefreshMinutes);
				await Task.Delay(TimeSpan.FromMinutes(credMinutes)).ConfigureAwait(continueOnCapturedContext: false);
				// 2026-12-13 用户定版：定时账密保活一律不发起 login-otp。
				// login-otp 会签发新会话，把同一账号在其它电脑上的会话顶掉（谁有 Cookie 谁都能进，
				// 只有同账号+同角色+同服务器才允许角色互顶）。真正需要新会话时由「进服/资源接口 code=10/22」按需触发。
				List<AccountStore.LocalAccount> accounts = AccountStore.All.Where((AccountStore.LocalAccount a) => a.AutoLogin && a.HasCredentials).ToList();
				LogHelper.Log("[自动登录] 定时账密保活已跳过本轮：不再后台建立新会话（候选账号 " + accounts.Count + " 个，避免顶掉其它电脑）");
				continue;
				LogHelper.Log("[自动登录] 账密保活检查（每 " + credMinutes + " 分钟）：有账密账号 " + accounts.Count + " 个");
					if (accounts.Count > 0)
					{
						foreach (AccountStore.LocalAccount acc in accounts)
						{
							try
							{
								if (ProxyCaptureService.IsAccountInGame(acc.Channel, acc.Account))
								{
									LogHelper.Log("[自动登录] " + Mask(acc.Account) + " 正在游戏内，仍按用户定版执行账密保活（不加限制）");
								}
								bool flag = acc.Is4399
									? await ReloginVia4399Async(acc, default(CancellationToken)).ConfigureAwait(continueOnCapturedContext: false)
									: await ReloginViaNeteasePasswordAsync(acc, default(CancellationToken)).ConfigureAwait(continueOnCapturedContext: false);
								ResetRetry(acc);
								if (flag)
								{
									AccountStore.SetLoginState(acc.Channel, acc.Account, loggedIn: true);
								}
								await Task.Delay(RandomDelay()).ConfigureAwait(continueOnCapturedContext: false);
							}
							catch (Exception ex2)
							{
								LogHelper.LogError(ex2, "[自动登录] 账密保活单账号异常: " + Mask(acc.Account));
							}
						}
					}
				}
				catch (Exception ex)
				{
					LogHelper.LogError(ex, "[自动登录] 账密保活异常");
				}
			}
		});
	}

	public static void Cancel()
	{
		try
		{
			_cts?.Cancel();
		}
		catch
		{
		}
	}

	public static async Task RunAsync(CancellationToken token = default(CancellationToken))
	{
		int ok = 0;
		int fail = 0;
		int skip = 0;
		try
		{
			List<AccountStore.LocalAccount> accounts = AccountStore.All.Where((AccountStore.LocalAccount a) => !string.IsNullOrWhiteSpace(a.CookieJson)).ToList();
			LogHelper.Log("[自动登录] 会话拉取开始，共 " + accounts.Count + " 个账号（手动触发或按需拉取）");
			int index = 0;
			foreach (AccountStore.LocalAccount acc in accounts)
			{
				if (!token.IsCancellationRequested)
				{
					index++;
					SetStatus("自动登录 " + index + "/" + accounts.Count + "：" + Mask(acc.Account));
					if (string.IsNullOrWhiteSpace(acc.CookieJson))
					{
						skip++;
						LogHelper.Log("[自动登录] " + acc.Channel + " " + Mask(acc.Account) + " 无本地凭证，跳过");
					}
					else if (await ReloginAsync(acc, token).ConfigureAwait(continueOnCapturedContext: false))
					{
						AccountStore.SetLoginState(acc.Channel, acc.Account, loggedIn: true);
						// 手动会话拉取成功同样解除自动登录暂停（手动不受限，成功即说明会话已恢复）
						ClearAutoLoginSuspension(acc.Channel, acc.Account);
						ok++;
					}
					else
					{
						fail++;
					}
					ResetRetry(acc);
					if (index < accounts.Count && !token.IsCancellationRequested)
					{
						await Task.Delay(RandomDelay(), token).ConfigureAwait(continueOnCapturedContext: false);
					}
					continue;
				}
				break;
			}
		}
		catch (OperationCanceledException)
		{
		}
		catch (Exception ex2)
		{
			Exception ex3 = ex2;
			LogHelper.LogError(ex3, "[自动登录] 会话拉取异常");
		}
		finally
		{
			SetStatus("会话拉取完成：成功 " + ok + " 个" + ((fail > 0) ? ("，失败 " + fail + " 个") : "") + ((skip > 0) ? ("，跳过 " + skip + " 个") : ""));
			LogHelper.Log("[自动登录] 会话拉取结束：成功 " + ok + "，失败 " + fail + "，跳过 " + skip);
		}
	}

	public static async Task<bool> ReloginAsync(AccountStore.LocalAccount acc, CancellationToken token = default(CancellationToken))
	{
		try
		{
			string cookieKey = (acc.Channel ?? "") + "|" + (acc.Account ?? "");
			// Cookie 已判定过期（或上轮拉取失败）：直接走明文账密换新 token。
			// 旧凭据反复拉 token 既是无效请求，也会被网易判成异常登录环境（code=32）。
			bool skipCookie = acc.HasCredentials && CookieExpired.Contains(cookieKey);
			// 先用本地 Cookie 拉一次会话；成功路径与 ReloginViaCookieAsync 完全一致，直接复用不重复实现
			if (!skipCookie && await ReloginViaCookieAsync(acc, token).ConfigureAwait(continueOnCapturedContext: false))
			{
				CookieExpired.Remove(cookieKey);
				return true;
			}
			// 拉取失败只记日志：不自动取消登录态、不标记失效（账号可能仍可用，由实际进入会话失败时按需重登兜底）
			LogHelper.Log("[自动登录] 拉取失败: " + acc.Channel + " " + Mask(acc.Account) + " => " + LastReloginMessage);
			// 2026-11-07 修复：命中网易登录环境风控时不再把一次拒绝放大成一轮登录风暴。
			// 2026-11-15 用户定版：唯独 login-otp 登录环境异常（code=32 / login abnormally）例外——
			// 出现该报错时自动用保存的明文账密请求一次登录，每次程序启动只触发一次。
			if (NeteaseLogin.IsRiskControlText(LastReloginMessage))
			{
				ReportRiskControl(acc.Channel, acc.Account, LastReloginMessage);
				if (IsLoginEnvironmentBlockText(LastReloginMessage))
				{
					bool okOnBlock = await TryPlaintextLoginOnceOnEnvironmentBlockAsync(acc.Channel, acc.Account, LastReloginMessage, token, allowSessionCreation: true).ConfigureAwait(continueOnCapturedContext: false);
					if (okOnBlock)
					{
						CookieExpired.Remove(cookieKey);
					}
					else
					{
						CookieExpired.Add(cookieKey);
					}
					return okOnBlock;
				}
				LogHelper.Force("[自动登录] " + Mask(acc.Account) + " Cookie 拉取命中网易登录环境风控，跳过账密重登");
				if (acc.HasCredentials)
				{
					CookieExpired.Add(cookieKey);
				}
				return false;
			}
			// 保存了明文账密的账号：Cookie 级拉取失败才用账密重登换新会话
			//（4399=重登 4399 换新 Cookie；网易云=账密重新登录网易）。
			if (acc.HasCredentials)
			{
				// 本轮 Cookie 已确认不可用：后续重登直接走明文，不再每轮白撞一次。
				CookieExpired.Add(cookieKey);
				bool ok = await (acc.Is4399
					? ReloginVia4399Async(acc, token)
					: ReloginViaNeteasePasswordAsync(acc, token)).ConfigureAwait(continueOnCapturedContext: false);
				if (ok)
				{
					CookieExpired.Remove(cookieKey);
				}
				return ok;
			}
			return false;
		}
		catch (OperationCanceledException)
		{
			return false;
		}
		catch (Exception ex2)
		{
			Exception ex3 = ex2;
			LogHelper.LogError(ex3, "[自动登录] 拉取异常: " + acc.Channel + " " + Mask(acc.Account));
			return false;
		}
	}

	/// <summary>
	/// 是否为 login-otp 登录环境异常（网易按网络出口/环境拒绝的伪装回执）：
	/// 典型文案「login-otp 登录环境异常（网易按环境拒绝，code=32）」或 login abnormally。
	/// </summary>
	public static bool IsLoginEnvironmentBlockText(string? message)
	{
		if (string.IsNullOrWhiteSpace(message))
		{
			return false;
		}
		string text = message!;
		bool isLoginStage = text.Contains("login-otp", StringComparison.OrdinalIgnoreCase)
			|| text.Contains("登录环境异常", StringComparison.Ordinal)
			|| text.Contains("login abnormally", StringComparison.OrdinalIgnoreCase);
		if (!isLoginStage)
		{
			return false;
		}
		return text.Contains("code=32", StringComparison.OrdinalIgnoreCase)
			|| text.Contains("登录环境异常", StringComparison.Ordinal)
			|| text.Contains("login abnormally", StringComparison.OrdinalIgnoreCase);
	}

	/// <summary>
	/// 登录环境异常（code=32）明文兜底：只在本次程序启动内触发一次，
	/// 用保存的明文账密重新登录换取新会话。返回是否换到可用会话。
	/// </summary>
	public static async Task<bool> TryPlaintextLoginOnceOnEnvironmentBlockAsync(string channel, string account, string message, CancellationToken token = default(CancellationToken), bool allowSessionCreation = false)
	{
		if (!IsLoginEnvironmentBlockText(message))
		{
			return false;
		}
		AccountStore.LocalAccount? acc = AccountStore.All.FirstOrDefault((AccountStore.LocalAccount a) => string.Equals(a.Channel, channel, StringComparison.Ordinal) && string.Equals(a.Account, account, StringComparison.OrdinalIgnoreCase));
		if (acc == null)
		{
			return false;
		}
		if (!allowSessionCreation)
		{
			// 仅检测分支不消耗明文兜底票：本分支不建会话，若先消耗掉票，
			// 真正需要换新会话的进服阶段就没机会了。
			// 环境异常自动兜底同样只检测：明文重登会建新会话，直接顶掉其它电脑上的同账号。
			LogHelper.Force("[自动登录] " + Mask(account) + " 命中登录环境异常，仅检测会话（不建会话、不顶号）");
			try
			{
				NeteaseLoginResult probe;
				using (NeteaseLogin login = new NeteaseLogin())
				{
					probe = await login.LoginWithCookieAsync(acc.CookieJson, acc.Channel, createSession: false).ConfigureAwait(false);
				}
				bool ok = probe.Success
					&& !string.IsNullOrWhiteSpace(acc.EntityId)
					&& !string.IsNullOrWhiteSpace(acc.Token);
				LastReloginMessage = ok ? "" : (probe.Message ?? "本机会话字段不完整");
				SetStatus(ok ? ("会话检测通过（未建会话）：" + Mask(acc.Account)) : ("会话检测失败：" + LastReloginMessage));
				return ok;
			}
			catch (OperationCanceledException)
			{
				return false;
			}
			catch (Exception ex)
			{
				LogHelper.LogError(ex, "[自动登录] 环境异常会话检测异常: " + Mask(account));
				return false;
			}
		}
		if (!acc.HasCredentials)
		{
			LogHelper.Force("[自动登录] " + Mask(account) + " 命中 login-otp 登录环境异常（" + message + "），但未保存明文账密，无法发起明文登录");
			return false;
		}
		// 真正要建新会话前才消耗本账号的明文兜底票（每账号每进程一次），防止同一账号反复明文撞风控。
		if (!TryConsumeEnvironmentBlockTicket(channel, account))
		{
			LogHelper.Log("[自动登录] " + Mask(account) + " 命中 login-otp 登录环境异常，但本账号本次启动已触发过兜底，跳过");
			return false;
		}
		LogHelper.Force("[自动登录] " + Mask(account) + " 命中 login-otp 登录环境异常（" + message + "），自动用明文账密登录一次");
		try
		{
			bool ok = (acc.Is4399
				? await ReloginVia4399Async(acc, token).ConfigureAwait(continueOnCapturedContext: false)
				: await ReloginViaNeteasePasswordAsync(acc, token).ConfigureAwait(continueOnCapturedContext: false));
			if (ok)
			{
				SetStatus("登录环境异常，明文登录成功：" + Mask(acc.Account));
				LogHelper.Force("[自动登录] " + Mask(acc.Account) + " 环境异常明文兜底成功，已换新会话");
			}
			else
			{
				LogHelper.Force("[自动登录] " + Mask(acc.Account) + " 环境异常明文兜底未成功：" + LastReloginMessage);
			}
			return ok;
		}
		catch (OperationCanceledException)
		{
			return false;
		}
		catch (Exception ex)
		{
			LogHelper.LogError(ex, "[自动登录] 环境异常明文兜底异常: " + Mask(account));
			return false;
		}
	}

	// 用保存的 4399 明文账密重登 4399 换新 Cookie，再走一次网易会话拉取。
	// 成功则新 Cookie 已写回账号记录（BindVerified），后续拉取/进服直接用新会话。
	private static async Task<bool> ReloginVia4399Async(AccountStore.LocalAccount acc, CancellationToken token)
	{
		try
		{
			LogHelper.Log("[自动登录] " + Mask(acc.Account) + " 本地会话已失效，改用保存的 4399 账密直接重登换新 Cookie");
			string cookie;
			using (Login4399Service svc = new Login4399Service())
			{
				Login4399Result r = await Task.Run(() => svc.LoginAsync(acc.LoginUserPlain, acc.LoginPassPlain), token).ConfigureAwait(continueOnCapturedContext: false);
				if (!r.Success || string.IsNullOrWhiteSpace(r.CookieJson))
				{
					LastReloginMessage = "4399 重登失败：" + r.Message;
					LogHelper.Log("[自动登录] 4399 账密重登失败: " + Mask(acc.Account) + " => " + r.Message + "（请到账号绑定页重新验证）");
					return false;
				}
				cookie = r.CookieJson;
			}
			NeteaseLogin login = new NeteaseLogin();
			NeteaseLoginResult result;
			try
			{
				result = await Task.Run(() => login.LoginWithCookieAsync(cookie, acc.Channel), token).ConfigureAwait(continueOnCapturedContext: false);
			}
			finally
			{
				((IDisposable)login).Dispose();
			}
			if (!result.Success || string.IsNullOrWhiteSpace(result.EntityId) || string.IsNullOrWhiteSpace(result.Token))
			{
				LastReloginMessage = result.Message ?? "";
				if (result.RiskControl || NeteaseLogin.IsRiskControlText(LastReloginMessage))
				{
					LogHelper.Log("[自动登录] 4399 换新 Cookie 后仍被网易拦截: " + Mask(acc.Account) + " => " + LastReloginMessage + "（仅记录，不设冷静期，下次照常请求）");
					return false;
				}
				LogHelper.Log("[自动登录] 4399 换新 Cookie 后拉取仍失败: " + Mask(acc.Account) + " => " + LastReloginMessage);
				return false;
			}
			LastReloginMessage = "";
			result.CookieJson = cookie;
			if (string.IsNullOrWhiteSpace(result.Nickname))
			{
				result.Nickname = acc.Nickname;
			}
			AccountStore.BindVerified(acc.Channel, acc.Account, result);
			AccountStore.SetLoginState(acc.Channel, acc.Account, loggedIn: true);
			ClearRiskCooldown(acc);
			RiskNotice.Clear();
			ElsewhereLoginNotice.Clear(acc.Channel, acc.Account);
			LogHelper.Log("[自动登录] 4399 账密重登成功，已换新 Cookie 并拉取 token: " + acc.Channel + " " + Mask(acc.Account));
			return true;
		}
		catch (OperationCanceledException)
		{
			return false;
		}
		catch (Exception ex)
		{
			LogHelper.LogError(ex, "[自动登录] 4399 账密重登异常: " + acc.Channel + " " + Mask(acc.Account));
			return false;
		}
	}

	// 用保存的网易明文账密直接重新登录网易换新会话（网易云账号的持续挂机链路）。
	// 成功则新 Cookie 已写回账号记录（BindVerified），后续拉取/进服直接用新会话。
	private static async Task<bool> ReloginViaNeteasePasswordAsync(AccountStore.LocalAccount acc, CancellationToken token = default(CancellationToken))
	{
		try
		{
			LogHelper.Log("[自动登录] " + Mask(acc.Account) + " 用保存的网易账密重新登录换新会话");
			NeteaseLoginResult result;
			NeteaseLogin login = new NeteaseLogin();
			try
			{
				result = await Task.Run(() => login.LoginAsync(acc.LoginUserPlain, acc.LoginPassPlain), token).ConfigureAwait(continueOnCapturedContext: false);
			}
			finally
			{
				((IDisposable)login).Dispose();
			}
			if (!result.Success || string.IsNullOrWhiteSpace(result.EntityId) || string.IsNullOrWhiteSpace(result.Token))
			{
				LastReloginMessage = result.Message ?? "";
				if (result.RiskControl || NeteaseLogin.IsRiskControlText(LastReloginMessage))
				{
					LogHelper.Log("[自动登录] 网易账密重登被网易拦截: " + Mask(acc.Account) + " => " + LastReloginMessage + "（仅记录，不设冷静期，下次照常请求）");
					return false;
				}
				LogHelper.Log("[自动登录] 网易账密重登失败: " + Mask(acc.Account) + " => " + LastReloginMessage + "（请到账号绑定页重新验证）");
				return false;
			}
			LastReloginMessage = "";
			if (string.IsNullOrWhiteSpace(result.CookieJson))
			{
				LogHelper.Log("[自动登录] 网易账密重登成功但未返回 Cookie，保留旧 Cookie 继续使用");
				result.CookieJson = acc.CookieJson;
			}
			if (string.IsNullOrWhiteSpace(result.Nickname))
			{
				result.Nickname = acc.Nickname;
			}
			AccountStore.BindVerified(acc.Channel, acc.Account, result);
			AccountStore.SetLoginState(acc.Channel, acc.Account, loggedIn: true);
			ClearRiskCooldown(acc);
			RiskNotice.Clear();
			ElsewhereLoginNotice.Clear(acc.Channel, acc.Account);
			LogHelper.Log("[自动登录] 网易账密重登成功，已换新会话: " + acc.Channel + " " + Mask(acc.Account));
			return true;
		}
		catch (OperationCanceledException)
		{
			return false;
		}
		catch (Exception ex)
		{
			LogHelper.LogError(ex, "[自动登录] 网易账密重登异常: " + acc.Channel + " " + Mask(acc.Account));
			return false;
		}
	}

	/// <summary>
	/// 同一账号的自动重登做单飞合并：S003/S004 两路代理同时报会话失效时，
	/// 只发一次账密登录，另一路直接复用结果，避免把账号级 2 次重试额度瞬间耗尽。
	/// </summary>
	/// <param name="allowSessionCreation">false（默认）=只做只读校验/复用本地会话，绝不发 login-otp，避免顶掉其它电脑；
	/// true=真正进服或资源接口明确 code=10/22 需要新会话时才允许建立。</param>
	public static Task<bool> EnsureLoginForAsync(string channel, string account, CancellationToken token = default(CancellationToken), bool allowSessionCreation = false)
	{
		string key = (channel ?? "") + "|" + (account ?? "").Trim();
		// 用户正在账号绑定页手动登录同一账号：自动链路必须让路，否则两条登录并发
		// 会被网易判成登录环境异常（code=32），且先成功的一方会被后一方顶掉。
		if (IsManualLoginInProgress(key))
		{
			LogHelper.Log("[自动登录] " + Mask(account) + " 手动登录进行中，跳过本次自动重登");
			return Task.FromResult(false);
		}
		// 兼容模式：切断一切自动重登（自动重登=建立新会话=顶掉官方启动器同账号会话）。
		// 2026-12-11 用户定版：登录/代理不加任何锁与限制，此处不再拦截，直接按需重登。
		// 官方启动器运行时跳过自动重登：避免把同账号下官方启动器正在用的会话顶掉。
		// 2026-12-11 用户定版：同样不再拦截。
		// 风控冷静期已移除（2026-11-11）：自动重登不再受任何自设门槛限制。
		lock (InFlightSync)
		{
			if (InFlight.TryGetValue(key, out Task<bool>? running) && !running.IsCompleted)
			{
				LogHelper.Log("[自动登录] " + Mask(account) + " 已有重登请求进行中，复用本次结果");
				return running;
			}
			Task<bool> task = EnsureLoginForAsyncCore(channel, account, token, allowSessionCreation);
			InFlight[key] = task;
			return AwaitAndClearAsync(key, task);
		}
	}

	private static async Task<bool> AwaitAndClearAsync(string key, Task<bool> task)
	{
		try
		{
			bool ok = await task.ConfigureAwait(continueOnCapturedContext: false);
			lock (InFlightSync)
			{
				if (ok)
				{
					ConsecutiveAutoFailures.Remove(key);
				}
				else
				{
					ConsecutiveAutoFailures.TryGetValue(key, out int failures);
					failures++;
					ConsecutiveAutoFailures[key] = failures;
					// 连续失败暂停机制已移除（2026-11-11）：只记次数，不再暂停自动链路。
				}
			}
			return ok;
		}
		finally
		{
			lock (InFlightSync)
			{
				if (InFlight.TryGetValue(key, out Task<bool>? current) && current == task)
				{
					InFlight.Remove(key);
				}
			}
		}
	}

	private static async Task<bool> EnsureLoginForAsyncCore(string channel, string account, CancellationToken token, bool allowSessionCreation)
	{
		AccountStore.LocalAccount acc = AccountStore.All.FirstOrDefault((AccountStore.LocalAccount a) => string.Equals(a.Channel, channel, StringComparison.Ordinal) && string.Equals(a.Account, account, StringComparison.OrdinalIgnoreCase));
		if (acc == null)
		{
			return false;
		}
		LastReloginMessage = "";
		string key = Key(acc);
		RetryCounts.TryGetValue(key, out var value);
		value++;
		RetryCounts[key] = value;
		if (!allowSessionCreation)
		{
			// 默认只读校验：绝不发 login-otp。脱盒场景下谁持有 Cookie 谁都能进，
			// 后台/兜底链路签发新会话只会把同一账号在别的电脑上顶掉（用户定版 2026-12-13）。
			SetStatus("会话只读校验（第 " + value + " 次）：" + Mask(acc.Account));
			bool probeOk = string.IsNullOrWhiteSpace(acc.CookieJson)
				? (!string.IsNullOrWhiteSpace(acc.EntityId) && !string.IsNullOrWhiteSpace(acc.Token))
				: await ReloginViaCookieAsync(acc, token, allowSessionCreation: false).ConfigureAwait(continueOnCapturedContext: false);
			if (probeOk)
			{
				ResetRetry(acc);
			}
			return probeOk;
		}
		SetStatus("会话重登中（第 " + value + " 次）：" + Mask(acc.Account));
		LogHelper.Force("[自动登录] " + Mask(acc.Account) + " 需要新会话（进服/接口 code=10/22），按 Cookie/账密重登");
		bool ok = await ReloginAsync(acc, token).ConfigureAwait(continueOnCapturedContext: false);
		if (ok)
		{
			ResetRetry(acc);
			SetStatus("会话已换新：" + Mask(acc.Account));
		}
		return ok;
	}

	/// <summary>
	/// 资源类接口（item 资源包 / 服务器列表 / 商店）专用：本机 Token 已失效（code=10/22）时按需换一张新会话。
	/// 与 EnsureLoginForAsync（只检测、绝不建会话，防顶号）的区别：
	///   - 该账号正在本程序代理里游戏内 → 仍然只检测，绝不建会话（建了会把自己踢下线）；
	///   - 兼容网易发烧启动器 / 官方启动器在运行 → 仍然只检测，避免顶掉它的同账号会话；
	///   - 其它情况（没人占着这张会话）→ 允许 Cookie/账密重登换新会话，等价于旧版 7.5.0 的资源侧重连行为。
	/// 返回 true 表示账号记录里已有可用的 EntityId/Token，调用方按键重新取记录后重试一次接口。
	/// </summary>
	public static async Task<bool> EnsureSessionForResourceAsync(string channel, string account, CancellationToken token = default(CancellationToken))
	{
		AccountStore.LocalAccount? acc = AccountStore.All.FirstOrDefault((AccountStore.LocalAccount a) => string.Equals(a.Channel, channel, StringComparison.Ordinal) && string.Equals(a.Account, account, StringComparison.OrdinalIgnoreCase));
		if (acc == null)
		{
			return false;
		}
		// 注意：这里不能因为「本地已有 EntityId/Token」就直接返回 true——
		// 调用方正是在接口回了 code=10/22 之后才进来的，说明这张凭证已经失效，必须换新的。
		// 2026-12-11 用户定版：资源接口命中会话失效就直接换新会话，不做「游戏内/兼容模式/官方启动器」拦截。
		LogHelper.Force("[自动登录] " + Mask(acc.Account) + " 资源接口命中会话失效，按需重登换新会话");
		bool ok = await ReloginAsync(acc, token).ConfigureAwait(continueOnCapturedContext: false);
		if (!ok)
		{
			return false;
		}
		AccountStore.LocalAccount? fresh = AccountStore.All.FirstOrDefault((AccountStore.LocalAccount a) => string.Equals(a.Channel, acc.Channel, StringComparison.Ordinal) && string.Equals(a.Account, acc.Account, StringComparison.OrdinalIgnoreCase));
		return HasUsableSession(fresh);
	}

	private static bool HasUsableSession(AccountStore.LocalAccount? acc)
	{
		return acc != null && !string.IsNullOrWhiteSpace(acc.EntityId) && !string.IsNullOrWhiteSpace(acc.Token);
	}

	private static readonly HashSet<string> ProxyKeepAliveStarted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	/// <summary>
	/// 代理启动后的账号保活（2026-12-13 用户要求）：每 30 分钟只读探测一次，
	/// 失效才走 Cookie/账密换新会话；同一账号只挂一个循环，退出代理不影响循环（账号记录删掉会自动退出）。
	/// </summary>
	public static void StartProxyKeepAlive(string channel, string account)
	{
		string key = (channel ?? "") + "|" + (account ?? "").Trim();
		lock (InFlightSync)
		{
			if (!ProxyKeepAliveStarted.Add(key))
			{
				return;
			}
		}
		LogHelper.Log("[保活] 已为 " + Mask(account) + " 启动代理保活（30 分钟只读探测，失效自动换新会话）");
		_ = Task.Run(async delegate
		{
			while (true)
			{
				try
				{
					await Task.Delay(TimeSpan.FromMinutes(30)).ConfigureAwait(continueOnCapturedContext: false);
					AccountStore.LocalAccount? acc = AccountStore.All.FirstOrDefault((AccountStore.LocalAccount a) =>
						string.Equals(a.Channel, channel, StringComparison.Ordinal)
						&& string.Equals(a.Account, account, StringComparison.OrdinalIgnoreCase));
					if (acc == null)
					{
						lock (InFlightSync)
						{
							ProxyKeepAliveStarted.Remove(key);
						}
						return;
					}
					bool ok = await EnsureLoginForAsync(acc.Channel, acc.Account, default(CancellationToken), allowSessionCreation: false).ConfigureAwait(continueOnCapturedContext: false);
					if (!ok)
					{
						LogHelper.Force("[保活] " + Mask(acc.Account) + " 只读探测失败，按 Cookie/账密换新会话");
						await EnsureLoginForAsync(acc.Channel, acc.Account, default(CancellationToken), allowSessionCreation: true).ConfigureAwait(continueOnCapturedContext: false);
					}
				}
				catch (Exception ex)
				{
					LogHelper.LogError(ex, "[保活] 循环异常 " + Mask(account));
				}
			}
		});
	}

	// 仅用本地 Cookie 拉取/检测一次会话（不做账密回退，账密路径由调用方决定）。
	// allowSessionCreation=false 时只走 uni_sauth 检测，不写回会话字段。
	private static async Task<bool> ReloginViaCookieAsync(AccountStore.LocalAccount acc, CancellationToken token = default(CancellationToken), bool allowSessionCreation = true)
	{
		try
		{
			NeteaseLogin login = new NeteaseLogin();
			NeteaseLoginResult result;
			try
			{
				result = await Task.Run(() => login.LoginWithCookieAsync(acc.CookieJson, acc.Channel, allowSessionCreation), token).ConfigureAwait(continueOnCapturedContext: false);
			}
			finally
			{
				((IDisposable)login).Dispose();
			}
			if (!allowSessionCreation)
			{
				if (!result.Success)
				{
					LastReloginMessage = result.Message ?? "";
					LogHelper.Log("[自动登录] Cookie 检测失败（未建会话）: " + acc.Channel + " " + Mask(acc.Account) + " => " + LastReloginMessage);
					return false;
				}
				if (string.IsNullOrWhiteSpace(acc.EntityId) || string.IsNullOrWhiteSpace(acc.Token))
				{
					LastReloginMessage = "会话有效但本机无 EntityId/Token，无法继续（未建会话）";
					LogHelper.Log("[自动登录] " + LastReloginMessage + ": " + Mask(acc.Account));
					return false;
				}
				LastReloginMessage = "";
				AccountStore.SetLoginState(acc.Channel, acc.Account, loggedIn: true);
				LogHelper.Log("[自动登录] Cookie 检测通过（未建会话）: " + acc.Channel + " " + Mask(acc.Account));
				return true;
			}
			if (!result.Success || string.IsNullOrWhiteSpace(result.EntityId) || string.IsNullOrWhiteSpace(result.Token))
			{
				LastReloginMessage = result.Message ?? "";
				LogHelper.Log("[自动登录] Cookie 拉取失败: " + acc.Channel + " " + Mask(acc.Account) + " => " + LastReloginMessage);
				return false;
			}
			LastReloginMessage = "";
			result.CookieJson = acc.CookieJson;
			if (string.IsNullOrWhiteSpace(result.Nickname))
			{
				result.Nickname = acc.Nickname;
			}
			AccountStore.BindVerified(acc.Channel, acc.Account, result);
			AccountStore.SetLoginState(acc.Channel, acc.Account, loggedIn: true);
			LogHelper.Log("[自动登录] Cookie 拉取成功: " + acc.Channel + " " + Mask(acc.Account));
			return true;
		}
		catch (OperationCanceledException)
		{
			return false;
		}
		catch (Exception ex)
		{
			LogHelper.LogError(ex, "[自动登录] Cookie 拉取异常: " + acc.Channel + " " + Mask(acc.Account));
			return false;
		}
	}

	public static void MarkEnterSuccess(string channel, string account)
	{
		AccountStore.LocalAccount localAccount = AccountStore.All.FirstOrDefault((AccountStore.LocalAccount a) => string.Equals(a.Channel, channel, StringComparison.Ordinal) && string.Equals(a.Account, account, StringComparison.OrdinalIgnoreCase));
		if (localAccount != null)
		{
			ResetRetry(localAccount);
			// 进服成功说明会话可用，解除自动登录暂停（如有）
			ClearAutoLoginSuspension(channel, account);
		}
	}


	/// <summary>
	/// 解除自动登录暂停并清零连续失败计数。手动登录/手动验证成功后调用——
	/// 手动能登上说明会话已恢复，没理由再让自动链路等满 30 分钟。
	/// </summary>
	public static void ClearAutoLoginSuspension(string channel, string account)
	{
		string key = (channel ?? "") + "|" + (account ?? "").Trim();
		lock (InFlightSync)
		{
			bool had = AutoSuspendedUntil.Remove(key);
			ConsecutiveAutoFailures.Remove(key);
			if (had)
			{
				LogHelper.Log("[自动登录] " + Mask(account) + " 手动登录成功，自动登录暂停已提前解除");
			}
		}
	}

	/// <summary>
	/// 供认证桥等外部链路记录一次网易拦截：仅写日志，不再进入冷静期/暂停自动链路（2026-11-11）。
	/// </summary>
	public static void ReportRiskControl(string channel, string account, string message)
	{
		string msg = message ?? "";
		bool risk = NeteaseLogin.IsRiskControlText(msg)
			|| msg.Contains("code=32")
			|| msg.Contains("服务器维护中");
		if (string.IsNullOrWhiteSpace(account) || !risk)
		{
			return;
		}
		LogHelper.Force("[自动登录] " + Mask(account) + " 记录一次网易拦截: " + msg + "（仅记录，不设冷静期/不暂停自动链路）");
	}

	private static void ClearRiskCooldown(AccountStore.LocalAccount acc)
	{
		RiskNotice.Clear();
	}

	private static void ResetRetry(AccountStore.LocalAccount acc)
	{
		RetryCounts.Remove(Key(acc));
	}

	private static string Key(AccountStore.LocalAccount acc)
	{
		return acc.Channel + "|" + acc.Account;
	}

	private static int RandomDelay()
	{
		lock (DelayRandom)
		{
			return DelayRandom.Next(100, 1001);
		}
	}

	private static string Mask(string value)
	{
		return AccountStore.Mask(value);
	}

	private static void SetStatus(string text)
	{
		StatusText = text ?? "";
		StatusChanged?.Invoke();
	}
}
