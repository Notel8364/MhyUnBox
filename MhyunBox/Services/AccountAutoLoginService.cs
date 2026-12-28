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

	private static readonly Dictionary<string, Task<bool>> InFlight = new Dictionary<string, Task<bool>>(StringComparer.OrdinalIgnoreCase);

	private const int MaxConsecutiveAutoFailures = 3;

	private static readonly TimeSpan AutoSuspendDuration = TimeSpan.FromMinutes(30.0);

	private static readonly Dictionary<string, int> ConsecutiveAutoFailures = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

	private static readonly Dictionary<string, DateTimeOffset> AutoSuspendedUntil = new Dictionary<string, DateTimeOffset>(StringComparer.OrdinalIgnoreCase);

	private static readonly object InFlightSync = new object();

	private static readonly HashSet<string> CookieExpired = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private static readonly Dictionary<string, DateTimeOffset> ManualLoginUntil = new Dictionary<string, DateTimeOffset>(StringComparer.OrdinalIgnoreCase);

	private static readonly TimeSpan ManualLoginWindow = TimeSpan.FromMinutes(3.0);

	private static readonly HashSet<string> EnvironmentBlockPlaintextFired = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private static readonly object EnvironmentBlockSync = new object();

	private static readonly Random DelayRandom = new Random();

	private static CancellationTokenSource? _cts;

	private static bool _credentialStarted;

	public static string StatusText { get; private set; } = "";

	public static string LastReloginMessage { get; private set; } = "";

	public static event Action? StatusChanged;

	public static void BeginManualLogin(string? channel, string? account)
	{
		try
		{
			string key = channel + "|" + (account ?? "").Trim();
			lock (InFlightSync)
			{
				ManualLoginUntil[key] = DateTimeOffset.UtcNow + ManualLoginWindow;
				CookieExpired.Add(key);
				InFlight.Remove(key);
			}
			LogHelper.Log("[账号绑定] 手动登录开始，已挂起该账号的自动重登：" + Mask(account));
		}
		catch
		{
		}
	}

	public static void EndManualLogin(string? channel, string? account)
	{
		string key = channel + "|" + (account ?? "").Trim();
		lock (InFlightSync)
		{
			ManualLoginUntil.Remove(key);
			// 手动登录结束后，刚写入/校验过的 Cookie 不应再被当作“已失效”，
			// 否则后续自动链路会跳过 Cookie 校验直接走账密重登。
			CookieExpired.Remove(key);
		}
	}

	private static bool IsManualLoginInProgress(string key)
	{
		lock (InFlightSync)
		{
			if (!ManualLoginUntil.TryGetValue(key, out var until))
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

	private static bool TryConsumeEnvironmentBlockTicket(string channel, string account)
	{
		string key = channel + "|" + (account ?? "").Trim();
		lock (EnvironmentBlockSync)
		{
			return EnvironmentBlockPlaintextFired.Add(key);
		}
	}

	public static void Start()
	{
		StartCredentialRefresh();
	}

	public static void StartCredentialRefresh()
	{
		if (_credentialStarted)
		{
			return;
		}
		_credentialStarted = true;
		LogHelper.Log("[自动登录] 账密定时保活已启动：每 " + Math.Max(60, SettingsManager.Instance.CredentialRefreshMinutes) + " 分钟检查一次（仅对开启自动登录且保存了账密的账号重登）");
		Task.Run(async () =>
		{
			while (true)
			{
				try
				{
					int credMinutes = Math.Max(60, SettingsManager.Instance.CredentialRefreshMinutes);
					await Task.Delay(TimeSpan.FromMinutes(credMinutes)).ConfigureAwait(continueOnCapturedContext: false);
					if (SettingsManager.Instance.CompatNeteaseLauncher)
					{
						LogHelper.Log("[自动登录] 兼容网易发烧启动器已开启，跳过本轮账密保活（不建立新会话）");
					}
					else if (GameProcessDetector.IsOfficialLauncherRunning())
					{
						LogHelper.Log("[自动登录] 检测到官方启动器正在运行，跳过本轮账密保活（避免顶号）");
					}
					else
					{
						List<AccountStore.LocalAccount> accounts = AccountStore.All.Where((AccountStore.LocalAccount a) => a.AutoLogin && a.HasCredentials).ToList();
						LogHelper.Log("[自动登录] 账密保活检查（每 " + credMinutes + " 分钟）：有账密账号 " + accounts.Count + " 个");
						if (accounts.Count > 0)
						{
							foreach (AccountStore.LocalAccount acc in accounts)
							{
								try
								{
									if (ProxyCaptureService.IsAccountInGame(acc.Channel, acc.Account))
									{
										LogHelper.Log("[自动登录] " + Mask(acc.Account) + " 正在游戏内，跳过账密保活");
									}
									else
									{
										bool flag = ((!acc.Is4399) ? (await ReloginViaNeteasePasswordAsync(acc).ConfigureAwait(continueOnCapturedContext: false)) : (await ReloginVia4399Async(acc, default).ConfigureAwait(continueOnCapturedContext: false)));
										bool flag2 = flag;
										ResetRetry(acc);
										if (flag2)
										{
											AccountStore.SetLoginState(acc.Channel, acc.Account, loggedIn: true);
										}
										await Task.Delay(RandomDelay()).ConfigureAwait(continueOnCapturedContext: false);
									}
								}
								catch (Exception ex)
								{
									LogHelper.LogError(ex, "[自动登录] 账密保活单账号异常: " + Mask(acc.Account));
								}
							}
						}
					}
				}
				catch (Exception ex2)
				{
					Exception ex3 = ex2;
					LogHelper.LogError(ex3, "[自动登录] 账密保活异常");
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
			Exception ex4 = ex3;
			LogHelper.LogError(ex4, "[自动登录] 会话拉取异常");
		}
		finally
		{
			SetStatus("会话拉取完成：成功 " + ok + " 个" + ((fail > 0) ? ("，失败 " + fail + " 个") : "") + ((skip > 0) ? ("，跳过 " + skip + " 个") : ""));
			LogHelper.Log("[自动登录] 会话拉取结束：成功 " + ok + "，失败 " + fail + "，跳过 " + skip);
		}
	}

	public static async Task<bool> ManualReloginAsync(AccountStore.LocalAccount acc, CancellationToken token = default(CancellationToken))
	{
		if (acc == null)
		{
			return false;
		}
		if (acc.HasCredentials)
		{
			return acc.Is4399
				? await ReloginVia4399Async(acc, token).ConfigureAwait(continueOnCapturedContext: false)
				: await ReloginViaNeteasePasswordAsync(acc, token).ConfigureAwait(continueOnCapturedContext: false);
		}
		return await ReloginViaCookieAsync(acc, token).ConfigureAwait(continueOnCapturedContext: false);
	}

	public static async Task<bool> ReloginAsync(AccountStore.LocalAccount acc, CancellationToken token = default(CancellationToken))
	{
		try
		{
			string cookieKey = acc.Channel + "|" + acc.Account;
			bool skipCookie = acc.HasCredentials && CookieExpired.Contains(cookieKey);
			bool flag = !skipCookie;
			bool flag2 = flag;
			if (flag2)
			{
				flag2 = await ReloginViaCookieAsync(acc, token).ConfigureAwait(continueOnCapturedContext: false);
			}
			if (flag2)
			{
				CookieExpired.Remove(cookieKey);
				return true;
			}
			LogHelper.Log("[自动登录] 拉取失败: " + acc.Channel + " " + Mask(acc.Account) + " => " + LastReloginMessage);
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
			if (acc.HasCredentials)
			{
				CookieExpired.Add(cookieKey);
				bool ok = await (acc.Is4399 ? ReloginVia4399Async(acc, token) : ReloginViaNeteasePasswordAsync(acc, token)).ConfigureAwait(continueOnCapturedContext: false);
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
			Exception ex4 = ex3;
			LogHelper.LogError(ex4, "[自动登录] 拉取异常: " + acc.Channel + " " + Mask(acc.Account));
			return false;
		}
	}

	public static bool IsLoginEnvironmentBlockText(string? message)
	{
		if (string.IsNullOrWhiteSpace(message))
		{
			return false;
		}
		if (!message.Contains("login-otp", StringComparison.OrdinalIgnoreCase) && !message.Contains("登录环境异常", StringComparison.Ordinal) && !message.Contains("login abnormally", StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}
		return message.Contains("code=32", StringComparison.OrdinalIgnoreCase) || message.Contains("登录环境异常", StringComparison.Ordinal) || message.Contains("login abnormally", StringComparison.OrdinalIgnoreCase);
	}

	public static async Task<bool> TryPlaintextLoginOnceOnEnvironmentBlockAsync(string channel, string account, string message, CancellationToken token = default(CancellationToken), bool allowSessionCreation = false)
	{
		if (!IsLoginEnvironmentBlockText(message))
		{
			return false;
		}
		AccountStore.LocalAccount acc = AccountStore.All.FirstOrDefault((AccountStore.LocalAccount a) => string.Equals(a.Channel, channel, StringComparison.Ordinal) && string.Equals(a.Account, account, StringComparison.OrdinalIgnoreCase));
		if (acc == null)
		{
			return false;
		}
		if (!allowSessionCreation)
		{
			LogHelper.Force("[自动登录] " + Mask(account) + " 命中登录环境异常，仅检测会话（不建会话、不顶号）");
			try
			{
				NeteaseLoginResult probe;
				using (NeteaseLogin login = new NeteaseLogin())
				{
					probe = await login.LoginWithCookieAsync(acc.CookieJson, acc.Channel, createSession: false).ConfigureAwait(continueOnCapturedContext: false);
				}
				bool ok = probe.Success && !string.IsNullOrWhiteSpace(acc.EntityId) && !string.IsNullOrWhiteSpace(acc.Token);
				LastReloginMessage = (ok ? "" : (probe.Message ?? "本机会话字段不完整"));
				SetStatus(ok ? ("会话检测通过（未建会话）：" + Mask(acc.Account)) : ("会话检测失败：" + LastReloginMessage));
				return ok;
			}
			catch (OperationCanceledException)
			{
				return false;
			}
			catch (Exception ex2)
			{
				Exception ex3 = ex2;
				LogHelper.LogError(ex3, "[自动登录] 环境异常会话检测异常: " + Mask(account));
				return false;
			}
		}
		if (!acc.HasCredentials)
		{
			LogHelper.Force("[自动登录] " + Mask(account) + " 命中 login-otp 登录环境异常（" + message + "），但未保存明文账密，无法发起明文登录");
			return false;
		}
		if (!TryConsumeEnvironmentBlockTicket(channel, account))
		{
			LogHelper.Log("[自动登录] " + Mask(account) + " 命中 login-otp 登录环境异常，但本账号本次启动已触发过兜底，跳过");
			return false;
		}
		LogHelper.Force("[自动登录] " + Mask(account) + " 命中 login-otp 登录环境异常（" + message + "），自动用明文账密登录一次");
		try
		{
			bool flag = ((!acc.Is4399) ? (await ReloginViaNeteasePasswordAsync(acc, token).ConfigureAwait(continueOnCapturedContext: false)) : (await ReloginVia4399Async(acc, token).ConfigureAwait(continueOnCapturedContext: false)));
			bool ok2 = flag;
			if (ok2)
			{
				SetStatus("登录环境异常，明文登录成功：" + Mask(acc.Account));
				LogHelper.Force("[自动登录] " + Mask(acc.Account) + " 环境异常明文兜底成功，已换新会话");
			}
			else
			{
				LogHelper.Force("[自动登录] " + Mask(acc.Account) + " 环境异常明文兜底未成功：" + LastReloginMessage);
			}
			return ok2;
		}
		catch (OperationCanceledException)
		{
			return false;
		}
		catch (Exception ex5)
		{
			LogHelper.LogError(ex5, "[自动登录] 环境异常明文兜底异常: " + Mask(account));
			return false;
		}
	}

	private static async Task<bool> ReloginVia4399Async(AccountStore.LocalAccount acc, CancellationToken token)
	{
		try
		{
			LogHelper.Log("[自动登录] " + Mask(acc.Account) + " 本地会话已失效，改用保存的 4399 账密直接重登换新 Cookie");
			Login4399Service svc = new Login4399Service();
			string cookie;
			try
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
			finally
			{
				if (svc != null)
				{
					((IDisposable)svc).Dispose();
				}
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
		catch (Exception ex2)
		{
			Exception ex3 = ex2;
			LogHelper.LogError(ex3, "[自动登录] 4399 账密重登异常: " + acc.Channel + " " + Mask(acc.Account));
			return false;
		}
	}

	private static async Task<bool> ReloginViaNeteasePasswordAsync(AccountStore.LocalAccount acc, CancellationToken token = default(CancellationToken))
	{
		try
		{
			LogHelper.Log("[自动登录] " + Mask(acc.Account) + " 用保存的网易账密重新登录换新会话");
			NeteaseLogin login = new NeteaseLogin();
			NeteaseLoginResult result;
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
		catch (Exception ex2)
		{
			Exception ex3 = ex2;
			LogHelper.LogError(ex3, "[自动登录] 网易账密重登异常: " + acc.Channel + " " + Mask(acc.Account));
			return false;
		}
	}

	public static Task<bool> EnsureLoginForAsync(string channel, string account, CancellationToken token = default(CancellationToken), bool allowInCompatMode = false)
	{
		string key = channel + "|" + (account ?? "").Trim();
		if (IsManualLoginInProgress(key))
		{
			LogHelper.Log("[自动登录] " + Mask(account) + " 手动登录进行中，跳过本次自动重登");
			return Task.FromResult(result: false);
		}
		if (SettingsManager.Instance.CompatNeteaseLauncher && !allowInCompatMode)
		{
			LogHelper.Log("[自动登录] 兼容网易发烧启动器已开启，跳过自动重登：" + Mask(account));
			return Task.FromResult(result: false);
		}
		if (GameProcessDetector.IsOfficialLauncherRunning() && !allowInCompatMode)
		{
			LogHelper.Log("[自动登录] 检测到官方启动器正在运行，跳过自动重登以避免顶号：" + Mask(account));
			return Task.FromResult(result: false);
		}
		lock (InFlightSync)
		{
			if (InFlight.TryGetValue(key, out var running) && !running.IsCompleted)
			{
				LogHelper.Log("[自动登录] " + Mask(account) + " 已有重登请求进行中，复用本次结果");
				return running;
			}
			Task<bool> task = EnsureLoginForAsyncCore(channel, account, token);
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
					ConsecutiveAutoFailures.TryGetValue(key, out var failures);
					failures++;
					ConsecutiveAutoFailures[key] = failures;
				}
			}
			return ok;
		}
		finally
		{
			lock (InFlightSync)
			{
				if (InFlight.TryGetValue(key, out var current) && current == task)
				{
					InFlight.Remove(key);
				}
			}
		}
	}

	private static async Task<bool> EnsureLoginForAsyncCore(string channel, string account, CancellationToken token)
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
		SetStatus("会话检测中（不建会话，第 " + value + " 次）：" + Mask(acc.Account));
		if (!string.IsNullOrWhiteSpace(acc.CookieJson))
		{
			bool ok = await ReloginViaCookieAsync(acc, token, allowSessionCreation: false).ConfigureAwait(continueOnCapturedContext: false);
			if (ok)
			{
				ResetRetry(acc);
				SetStatus("会话检测通过：" + Mask(acc.Account));
				return true;
			}
		}
		if (!acc.HasCredentials)
		{
			if (string.IsNullOrWhiteSpace(acc.CookieJson))
			{
				LastReloginMessage = "无本地会话，无法只检测（请到账号绑定页重新验证绑定；为防顶号不会自动建会话）";
				LogHelper.Log("[自动登录] " + Mask(acc.Account) + " 无本地会话，跳过自动建会话");
			}
			return false;
		}
		SetStatus("会话已失效，正在用保存的账密重登：" + Mask(acc.Account));
		bool reloggedIn = await (acc.Is4399
			? ReloginVia4399Async(acc, token)
			: ReloginViaNeteasePasswordAsync(acc, token)).ConfigureAwait(continueOnCapturedContext: false);
		if (reloggedIn)
		{
			ResetRetry(acc);
			SetStatus("账密重登成功：" + Mask(acc.Account));
		}
		return reloggedIn;
	}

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
		catch (Exception ex2)
		{
			Exception ex3 = ex2;
			LogHelper.LogError(ex3, "[自动登录] Cookie 拉取异常: " + acc.Channel + " " + Mask(acc.Account));
			return false;
		}
	}

	public static void MarkEnterSuccess(string channel, string account)
	{
		AccountStore.LocalAccount localAccount = AccountStore.All.FirstOrDefault((AccountStore.LocalAccount a) => string.Equals(a.Channel, channel, StringComparison.Ordinal) && string.Equals(a.Account, account, StringComparison.OrdinalIgnoreCase));
		if (localAccount != null)
		{
			ResetRetry(localAccount);
			ClearAutoLoginSuspension(channel, account);
		}
	}

	public static void ClearAutoLoginSuspension(string channel, string account)
	{
		string key = channel + "|" + (account ?? "").Trim();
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

	public static void ReportRiskControl(string channel, string account, string message)
	{
		string msg = message ?? "";
		bool risk = NeteaseLogin.IsRiskControlText(msg) || msg.Contains("code=32") || msg.Contains("服务器维护中");
		if (!string.IsNullOrWhiteSpace(account) && risk)
		{
			LogHelper.Force("[自动登录] " + Mask(account) + " 记录一次网易拦截: " + msg + "（仅记录，不设冷静期/不暂停自动链路）");
		}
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
	// ===== 2026-12-13 从 12/8 快照移植：EnsureSessionForResourceAsync =====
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

	// ===== 2026-12-13 从 12/8 快照移植：会话可用性检测 =====
	private static bool HasUsableSession(AccountStore.LocalAccount? acc)
	{
		return acc != null && !string.IsNullOrWhiteSpace(acc.EntityId) && !string.IsNullOrWhiteSpace(acc.Token);
	}

}
