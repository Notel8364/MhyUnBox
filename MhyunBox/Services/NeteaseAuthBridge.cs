using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MhyunBox.Settings;
using MhyunBox.Services.BjdProxy;

namespace MhyunBox.Services;

public sealed class NeteaseAuthBridge
{
	public const long DefaultGameId = 4658261307332877912L;

	private string _serverIdStr = "";

	private byte[]? _realPubDer;

	private byte[]? _verifyToken;

	private byte[]? _ownSecret;

	private static string? _modsCache;

	private static DateTime _modsCacheAt;

	private string _failChannel = "";

	private string _failAccount = "";

	private string _failNickname = "";

	public long GameId { get; set; } = 4658261307332877912L;

	/// <summary>
	/// join 指纹集中构造（2026-12-07）：三处 join 原本各自硬编码 1.12.2 指纹。
	///
	/// 2026-12-12 修订：**布吉岛强制使用 1.21.11 官方真值**，不再看设置开关。
	/// 原因（用户确认）：1.12.2 历史指纹对布吉岛 1.21.11 没有意义 —— 该服务器的 Native/join
	/// 校验要求 GameVersion/DatFileMd5/BootstrapMd5 全部匹配 1.21.11 客户端真值，
	/// 用 1.12.2 指纹必然产生「Auth fail」/「会话校验失败」。原开关只会被误关，故移除。
	/// 其它服务器（1.12.2 时代的失落世界/元素之诗）维持 1.12.2 历史值不变。
	/// </summary>
	public static YggdrasilGameProfile BuildJoinProfile(long gameId, string entityId, string token, string modsJson)
	{
		bool use1211 = gameId == BjdGate.GameId;
		if (use1211)
		{
			return new YggdrasilGameProfile
			{
				GameId = gameId.ToString(),
				GameVersion = "1.21.11",
				BootstrapMd5 = "1C752FEE9812E10096BCFEBD1DFE0A06",
				DatFileMd5 = "AEEA6416F00E6ECDE4B21FAB15882043",
				ModsJson = modsJson,
				UserId = int.Parse(entityId),
				UserToken = token
			};
		}
		return new YggdrasilGameProfile
		{
			GameId = gameId.ToString(),
			GameVersion = "1.12.2",
			BootstrapMd5 = "A895FE657915D58F55919CEACD30209D",
			DatFileMd5 = "51581ADD89B8AC5A0D8CCDD0E33EE1DE",
			ModsJson = modsJson,
			UserId = int.Parse(entityId),
			UserToken = token
		};
	}

	public string? ServerName { get; set; }

	public byte[] OwnSecret => _ownSecret ?? Array.Empty<byte>();

	public int AccountIndex { get; set; } = -1;

	/// <summary>认证账号键 Channel|Account：账号列表增删会让下标漂移，按键定位才不会拿错登录态。</summary>
	public string AccountKey { get; set; } = "";

	public string LastFailReason { get; private set; } = "";

	public bool ParseEncryptionRequest(byte[] packet)
	{
		try
		{
			int pos = 0;
			if (NetShared.ReadVarInt(packet, ref pos) != 1)
			{
				return false;
			}
			_serverIdStr = NetShared.ReadString(packet, ref pos);
			_realPubDer = NetShared.ReadBytes(packet, ref pos);
			_verifyToken = NetShared.ReadBytes(packet, ref pos);
			LogHelper.Log($"[认证] 已拦截解析 EncryptionRequest: serverId={SecretRedaction.Fingerprint(_serverIdStr)} pubKey={_realPubDer.Length}B verifyToken={_verifyToken.Length}B 包尾随={packet.Length - pos}B");
			return true;
		}
		catch
		{
			return false;
		}
	}

	public byte[] GenerateOwnSecret()
	{
		_ownSecret = new byte[16];
		RandomNumberGenerator.Fill(_ownSecret);
		string text = Convert.ToHexString(_ownSecret);
		LogHelper.Log("[认证] 代理自生成共享密钥 " + text.Length + " 位");
		return _ownSecret;
	}

	public byte[] BuildOwnEncryptionResponse()
	{
		if (_ownSecret == null || _realPubDer == null || _verifyToken == null)
		{
			throw new InvalidOperationException("尚未解析 EncryptionRequest 或生成 secret");
		}
		byte[] bytes = EncryptWithRealPub(_ownSecret);
		byte[] bytes2 = EncryptWithRealPub(_verifyToken);
		using MemoryStream memoryStream = new MemoryStream();
		NetShared.WriteVarInt(memoryStream, 1);
		NetShared.WriteBytes(memoryStream, bytes);
		NetShared.WriteBytes(memoryStream, bytes2);
		byte[] array = memoryStream.ToArray();
		byte[] array2 = NetShared.WriteVarIntBytes(array.Length);
		byte[] array3 = new byte[array2.Length + array.Length];
		Array.Copy(array2, 0, array3, 0, array2.Length);
		Array.Copy(array, 0, array3, array2.Length, array.Length);
		return array3;
	}

	public string ComputeOwnCertification()
	{
		if (_ownSecret == null || _realPubDer == null)
		{
			throw new InvalidOperationException("尚未生成 secret 或解析公钥");
		}
		return ComputeSha1Hex(_serverIdStr, _ownSecret, _realPubDer);
	}

	public async Task<bool> JoinServerAsync(CancellationToken ct)
	{
		string text = ComputeOwnCertification();
		LogHelper.Log("[认证] certification 已生成(" + text.Length + "位)");
		return await AuthenticateAndJoinAsync(text, ct);
	}

	public static bool IsRiskControlMessage(string msg)
	{
		return NeteaseLogin.IsRiskControlText(msg);
	}

	// 2026-11-20 兼容模式 code=10 一次性自动重登标记：进程级只触发一次，
	// 兼容开关重新开启时经 ResetCompatCode10Relog 重置。
	private static bool _compatCode10RelogDone;

	/// <summary>兼容开关重新开启时重置 code=10 一次性自动重登标记（LoginPage 切换开关时调用）。</summary>
	public static void ResetCompatCode10Relog()
	{
		_compatCode10RelogDone = false;
	}

	/// <summary>
	/// login-start 返回「请先登录 (code=10)」：兼容模式下 uni_sauth 校验通过、但服务器侧
	/// 持有的会话与脱盒保存的不是同一张时出现（程序检测不到是否同源），按一次性自动重登信号处理。
	/// </summary>
	public static bool IsCompatCode10Message(string msg)
	{
		if (string.IsNullOrWhiteSpace(msg))
		{
			return false;
		}
		return msg.Contains("code=10", StringComparison.Ordinal) || msg.Contains("请先登录", StringComparison.Ordinal);
	}

	/// <summary>login-start 返回 code=22「您的帐号在另一处登录」：
	/// 脱盒侧不按双向互顶处理——只要本机还持有 Cookie，就用它强制换一张新会话继续进服；
	/// 真正会互顶的只有「同账号 + 同角色 + 同服务器」。
	/// </summary>
	public static bool IsSessionKickedMessage(string msg)
	{
		if (string.IsNullOrWhiteSpace(msg))
		{
			return false;
		}
		return msg.Contains("code=22", StringComparison.Ordinal)
			|| msg.Contains("另一处登录", StringComparison.Ordinal)
			|| msg.Contains("在别处登录", StringComparison.Ordinal);
	}

	public static bool IsSessionInvalidMessage(string msg)
	{
		if (string.IsNullOrWhiteSpace(msg))
		{
			return false;
		}
		// 2026-11-07 修复：风控 / 登录环境异常绝不能判为「会话失效」。
		// 旧逻辑返回 true，导致 code=32 伪装拒绝被当成会话过期，立即触发账密重登，
		// 重登又产生新的 login-otp，形成自我强化的风控闭环。
		// 风控由调用方 IsRiskControlMessage 单独分流（只记录 + 冷静期，不发新登录请求）。
		if (IsRiskControlMessage(msg))
		{
			return false;
		}
		if (msg.Contains("token expired", StringComparison.OrdinalIgnoreCase) || msg.Contains("token 过期", StringComparison.Ordinal) || msg.Contains("会话超时", StringComparison.Ordinal))
		{
			return true;
		}
		if (msg.Contains("auth fail", StringComparison.OrdinalIgnoreCase))
		{
			return true;
		}
		if (!msg.StartsWith("会话为空") && !msg.StartsWith("会话校验失败"))
		{
			if (msg.StartsWith("会话已失效"))
			{
				return !msg.Contains("网络异常");
			}
			return false;
		}
		return true;
	}

	/// <summary>
	/// 判断 joinServer 的失败报文是否属于「网易认证服务器拒绝本次会话」这一类确定性信号。
	/// 这类信号在客户端渲染为「验证失败: Auth fail」，说明本地会话被踢/过期，
	/// 靠刷盐修不好，只能换一张新会话（明文账密重登）。
	/// </summary>
	private static bool IsAuthFailMessage(string msg)
	{
		if (string.IsNullOrWhiteSpace(msg))
		{
			return false;
		}
		if (msg.IndexOf("Auth fail", StringComparison.OrdinalIgnoreCase) >= 0 || msg.Contains("验证失败", StringComparison.Ordinal) || msg.StartsWith("join type=", StringComparison.Ordinal))
		{
			return true;
		}
		// 认证服务器对已失效会话的其它常见回执，同样按「换会话」处理
		return msg.Contains("invalid token", StringComparison.OrdinalIgnoreCase)
			|| msg.Contains("session", StringComparison.OrdinalIgnoreCase) && msg.Contains("invalid", StringComparison.OrdinalIgnoreCase)
			|| msg.Contains("未登录", StringComparison.Ordinal)
			|| msg.Contains("登录已失效", StringComparison.Ordinal);
	}

	/// <summary>
	/// 重登后重新定位账号记录。
	/// 不能用建链时的 accountIndex 直接取：BindVerified 若按 EntityId 命中到另一条记录、
	/// 或判定为新账号追加到末尾，下标就会错位，导致重试时又用回那张已经死掉的旧会话
	/// （表现为「自动重登成功但重试 join 仍失败」）。这里优先按 渠道+账号名 精确回查，
	/// 查不到再退回下标，最后退回最后一条最新写入的记录。
	/// </summary>
	private AccountStore.LocalAccount? ResolveFreshAccount(string channel, string account, int accountIndex)
	{
		IReadOnlyList<AccountStore.LocalAccount> all = AccountStore.All;
		// 1) 账号键：最稳的定位方式（账号名可能被改名/合并，键不会）。
		if (!string.IsNullOrWhiteSpace(AccountKey))
		{
			AccountStore.LocalAccount? byKey = AccountStore.FindByKey(AccountKey);
			if (byKey != null && !string.IsNullOrWhiteSpace(byKey.EntityId) && !string.IsNullOrWhiteSpace(byKey.Token))
			{
				return byKey;
			}
		}
		// 2) 渠道 + 账号名。
		AccountStore.LocalAccount? byName = all.FirstOrDefault((AccountStore.LocalAccount a) => string.Equals(a.Channel, channel, StringComparison.Ordinal) && string.Equals(a.Account, account, StringComparison.OrdinalIgnoreCase));
		if (byName != null && !string.IsNullOrWhiteSpace(byName.EntityId) && !string.IsNullOrWhiteSpace(byName.Token))
		{
			return byName;
		}
		// 3) 旧记录没有键时才退回下标。
		if (string.IsNullOrWhiteSpace(AccountKey) && accountIndex >= 0 && accountIndex < all.Count)
		{
			AccountStore.LocalAccount localAccount = all[accountIndex];
			if (localAccount != null && !string.IsNullOrWhiteSpace(localAccount.EntityId) && !string.IsNullOrWhiteSpace(localAccount.Token))
			{
				return localAccount;
			}
		}
		return byName;
	}

	private async Task<bool> AuthenticateAndJoinAsync(string certification, CancellationToken ct)
	{
		try
		{
			int accountIndex = AccountIndex;
			LogHelper.Log($"[认证] 网易云认证启动: 账号索引={accountIndex} 账号键={(string.IsNullOrWhiteSpace(AccountKey) ? "(旧记录)" : AccountKey)} GameId={GameId}");
			// 键优先：监听启动后账号列表可能增删，下标会漂移；键查不到说明账号已被删除，直接失败而不是拿别人的登录态。
			AccountStore.LocalAccount? account = AccountStore.ResolveByIndexOrKey(accountIndex, AccountKey);
			if (account == null)
			{
				if (!string.IsNullOrWhiteSpace(AccountKey))
				{
					LastFailReason = "绑定的本地账号记录已被删除（" + AccountKey + "），请到账号绑定页重新绑定账号";
					LogHelper.Log("[认证] 账号键在账号列表中已不存在，本次认证按无账号处理: " + AccountKey);
				}
				else
				{
					LastFailReason = "本地账号记录缺失（索引越界），请到账号绑定页重新绑定账号";
					LogHelper.Log($"[认证] 账号索引越界 {accountIndex}（可用 {AccountStore.All.Count} 个）");
				}
				return false;
			}
			_failChannel = account.Channel;
			_failAccount = account.Account;
			_failNickname = account.Nickname;
			string entityId;
			string token;
			using (NeteaseLogin login = new NeteaseLogin())
			{
				// 账号会话归每台电脑各自保存的 EntityId/Token 所有。
				// 进服前只做 uni_sauth 检测，不再走 login-otp 建新会话；
				// 否则另一台电脑同账号会被登录层顶掉，而不是网易服务端按同角色进服顶角色。
				if (string.IsNullOrWhiteSpace(account.CookieJson))
				{
					LastFailReason = "本机未保存登录凭证，请到「账号绑定」页重新验证";
					LogHelper.Log("[认证] 本机没有 Cookie，无法建立会话: " + account.Account);
					return false;
				}
				if (string.IsNullOrWhiteSpace(account.EntityId) || string.IsNullOrWhiteSpace(account.Token))
				{
					// 2026-12-13 用户定版：只要本机还持有 Cookie，就允许在进服阶段直接建会话
					//（旧版行为）。原来这里直接 return false，表现为客户端一直弹「无法连接至服务器」。
					LogHelper.Force("[认证] 本机会话字段不完整（有 Cookie），进服阶段直接用 Cookie 建立会话: " + account.Account);
					NeteaseLoginResult built = await login.LoginWithCookieAsync(account.CookieJson, account.Channel).ConfigureAwait(continueOnCapturedContext: false);
					if (!built.Success || string.IsNullOrWhiteSpace(built.EntityId) || string.IsNullOrWhiteSpace(built.Token))
					{
						LastFailReason = "进服阶段建会话失败：" + (built.Message ?? "");
						LogHelper.Log("[认证] 进服阶段建会话失败: " + (built.Message ?? ""));
						return false;
					}
					built.CookieJson = account.CookieJson;
					if (string.IsNullOrWhiteSpace(built.Nickname))
					{
						built.Nickname = account.Nickname;
					}
					AccountStore.BindVerified(account.Channel, account.Account, built);
					AccountStore.LocalAccount? freshInit = ResolveFreshAccount(account.Channel, account.Account, accountIndex);
					if (freshInit != null)
					{
						account = freshInit;
					}
					else
					{
						account.EntityId = built.EntityId;
						account.Token = built.Token;
					}
					entityId = built.EntityId;
					token = built.Token;
					LogHelper.Log("[认证] 进服阶段已用 Cookie 建立新会话: entityId已获取(" + entityId.Length + "位) token已获取(" + token.Length + "位)");
					goto GotSession;
				}
				NeteaseLoginResult probe = await login.LoginWithCookieAsync(account.CookieJson, account.Channel, createSession: false).ConfigureAwait(continueOnCapturedContext: false);
				if (probe.Success)
				{
					entityId = account.EntityId;
					token = account.Token;
					LogHelper.Log("[认证] 保存的会话检测通过，复用本机会话: entityId已获取(" + entityId.Length + "位) token已获取(" + token.Length + "位)");
				}
				else
				{
					// 真正进服阶段（MITM 收到 EncryptionRequest 后）才允许建会话。
					// 这正是网易服务端按同角色重复加入顶号的位置；启动页/自动刷新仍然只检测。
					LogHelper.Force("[认证] 保存的会话检测失败（" + probe.Message + "），当前处于实际进服阶段，建立新会话继续");
					NeteaseLoginResult joined = await login.LoginWithCookieAsync(account.CookieJson, account.Channel).ConfigureAwait(continueOnCapturedContext: false);
					if (!joined.Success || string.IsNullOrWhiteSpace(joined.EntityId) || string.IsNullOrWhiteSpace(joined.Token))
					{
						string joinMsg = joined.Message ?? "";
						LastFailReason = "进服时会话建立失败：" + joinMsg;
						if (joined.RiskControl || IsRiskControlMessage(joinMsg))
						{
							AccountAutoLoginService.ReportRiskControl(account.Channel, account.Account, joinMsg);
							if (AccountAutoLoginService.IsLoginEnvironmentBlockText(joinMsg))
							{
								await AccountAutoLoginService.TryPlaintextLoginOnceOnEnvironmentBlockAsync(account.Channel, account.Account, joinMsg, ct, allowSessionCreation: true).ConfigureAwait(continueOnCapturedContext: false);
								AccountStore.LocalAccount? envFresh = ResolveFreshAccount(_failChannel, _failAccount, accountIndex);
								if (envFresh != null && !string.IsNullOrWhiteSpace(envFresh.EntityId) && !string.IsNullOrWhiteSpace(envFresh.Token))
								{
									entityId = envFresh.EntityId;
									token = envFresh.Token;
									account = envFresh;
									goto GotSession;
								}
							}
						}
						if (IsSessionInvalidMessage(joinMsg))
						{
							bool relogined = await AccountAutoLoginService.ReloginAsync(account, ct).ConfigureAwait(continueOnCapturedContext: false);
							if (relogined)
							{
								AccountStore.LocalAccount? fresh = ResolveFreshAccount(_failChannel, _failAccount, accountIndex);
								if (fresh != null && !string.IsNullOrWhiteSpace(fresh.EntityId) && !string.IsNullOrWhiteSpace(fresh.Token))
								{
									entityId = fresh.EntityId;
									token = fresh.Token;
									account = fresh;
									goto GotSession;
								}
							}
						}
						return false;
					}
					joined.CookieJson = account.CookieJson;
					if (string.IsNullOrWhiteSpace(joined.Nickname))
					{
						joined.Nickname = account.Nickname;
					}
					AccountStore.BindVerified(account.Channel, account.Account, joined);
					AccountStore.SetLoginState(account.Channel, account.Account, loggedIn: true);
					entityId = joined.EntityId;
					token = joined.Token;
					LogHelper.Log("[认证] 进服阶段已建立新会话并写回本机会话: entityId已获取(" + entityId.Length + "位) token已获取(" + token.Length + "位)");
				}
			}
		GotSession:
		if (GameId <= 0 && !string.IsNullOrWhiteSpace(ServerName))
			{
				string text3 = await NeteaseRoleService.ResolveServerIdAsync(entityId, token, ServerName, ct).ConfigureAwait(continueOnCapturedContext: false);
				if (!string.IsNullOrWhiteSpace(text3) && long.TryParse(text3, out var result) && result > 0)
				{
					GameId = result;
					LogHelper.Log($"[认证] 动态解析 GameId 成功: ServerName={ServerName} => GameId={GameId}");
				}
				else
				{
					GameId = 4658261307332877912L;
					LogHelper.Log($"[认证] 动态解析 GameId 失败（ServerName={ServerName}），使用默认 GameId={GameId}");
				}
			}
			(bool, string) tuple = await NeteaseYggdrasil.StartGameSessionAsync(entityId, token, GameId.ToString()).ConfigureAwait(continueOnCapturedContext: false);
			if (!tuple.Item1)
			{
				string gsMsg = tuple.Item2 ?? "";
				// GameStart（login-start/start）阶段也可能直接返回 login abnormally（本次换到的会话刚被拒绝）：
				// 程序侧不设冷静期——记录并交后台兜底重登（90 秒后照常再请求）。
				if (IsRiskControlMessage(gsMsg))
				{
					LastFailReason = "网易返回登录环境异常：游戏会话启动失败，" + gsMsg + "。已进入冷静期，暂停自动重登";
					LogHelper.Force($"[认证] 账号「{account.Nickname}」GameStart 阶段网易登录环境异常（{gsMsg}），仅记录并进入冷静期");
					AccountAutoLoginService.ReportRiskControl(account.Channel, account.Account, gsMsg);
					// 2026-11-15 用户定版：login-otp 登录环境异常（code=32）时自动明文登录一次，
					// 为下一次进服换一张新会话。
					// 2026-12-02 修正：这里原来用默认 allowSessionCreation:false（只检测、不换会话），
					// 但 GameStart 已失败说明当前会话已不可用，只检测必然失败、等于没兜底。
					// GameStart 是真正进服阶段，改为 allowSessionCreation:true，用明文账密换一张新会话。
					if (AccountAutoLoginService.IsLoginEnvironmentBlockText(gsMsg))
					{
						await AccountAutoLoginService.TryPlaintextLoginOnceOnEnvironmentBlockAsync(account.Channel, account.Account, gsMsg, ct, allowSessionCreation: true).ConfigureAwait(continueOnCapturedContext: false);
					}
					return false;
				}
				LastFailReason = "服务器会话启动失败：" + gsMsg;
				LogHelper.Log("[认证] GameStart 失败: " + gsMsg);
				// 会话类确定性失效（auth fail / token expired / 会话已失效）：同样交后台兜底换新会话
				if (IsSessionInvalidMessage(gsMsg))
				{
					AccountInvalidationDetector.ReportInGameSessionFailure(_failChannel, _failAccount, _failNickname, gsMsg);
				}
				// 2026-12-13：code=10（请先登录）与 code=22（另一处登录）都按同一策略处理——
				// 直接拿本机 Cookie 强制重登换新会话并原地重试；只要还持有 Cookie 就允许继续进服。
				if (IsCompatCode10Message(gsMsg) || IsSessionKickedMessage(gsMsg))
				{
					LogHelper.Force($"[会话提醒] 账号「{account.Nickname}」login-start 报会话失效（{gsMsg}），用本机 Cookie 强制重登并重试…");
					bool relogined3 = await AccountAutoLoginService.EnsureLoginForAsync(account.Channel, account.Account, ct, allowSessionCreation: true).ConfigureAwait(continueOnCapturedContext: false);
					if (relogined3)
					{
						AccountStore.LocalAccount? fresh3 = ResolveFreshAccount(_failChannel, _failAccount, accountIndex);
						if (fresh3 != null)
						{
							var (flag5, text7) = await NeteaseYggdrasil.StartGameSessionAsync(fresh3.EntityId, fresh3.Token, GameId.ToString()).ConfigureAwait(continueOnCapturedContext: false);
							if (flag5)
							{
								LogHelper.Log("[认证] GameStart 成功(code=10重登重试): " + text7);
								string modsJson3 = await GetModsJsonAsync(fresh3.EntityId, fresh3.Token, ct);
								YggdrasilGameProfile profile3 = BuildJoinProfile(GameId, fresh3.EntityId, fresh3.Token, modsJson3);
								YggdrasilResult retryResult3 = await NeteaseYggdrasil.JoinServerAsync(profile3, certification, null, null, ct);
								if (retryResult3.Success)
								{
									LogHelper.Log($"[认证] code=10 自动重登后重试 joinServer 通过: 昵称={account.Nickname} gameId={profile3.GameId}");
									SyncRolesAfterJoin(fresh3, fresh3.EntityId, fresh3.Token);
									return true;
								}
								LastFailReason = "网易云认证未通过（code=10 自动重登后重试仍失败）：" + retryResult3.Message;
								LogHelper.Log("[认证] code=10 自动重登后重试 join 仍失败: " + retryResult3.Message);
							}
							else
							{
								LastFailReason = "服务器会话启动失败（code=10 自动重登后重试）：" + (text7 ?? "");
								LogHelper.Log("[认证] code=10 自动重登后 GameStart 仍失败: " + text7);
							}
						}
						else
						{
							LogHelper.Log("[认证] code=10 自动重登后未取到新会话字段，按失败处理");
						}
					}
					else
					{
						LogHelper.Log("[认证] code=10 兼容模式自动重登未成功（无账密或重试上限），按失败处理");
					}
					return false;
				}
				return false;
			}
			LogHelper.Log("[认证] GameStart 成功: " + tuple.Item2);
			string modsJson = await GetModsJsonAsync(entityId, token, ct);
			YggdrasilGameProfile profile = BuildJoinProfile(GameId, entityId, token, modsJson);
			YggdrasilResult yggdrasilResult = await NeteaseYggdrasil.JoinServerAsync(profile, certification, null, null, ct);
			if (!yggdrasilResult.Success)
			{
				LastFailReason = "网易云认证未通过：" + yggdrasilResult.Message;
				LogHelper.Log("[认证] Yggdrasil join 失败: " + yggdrasilResult.Message);
				// 只检测「验证失败: Auth fail」这一类确定性信号：它说明本次 join 被网易认证服务器拒绝
				//（join type= 拒绝码在游戏端即渲染为「验证失败: Auth fail」）。盐/版本家族的错误已在
				// JoinServerAsync 内部自愈（刷盐+版本梯子+盐值源轮换），走到这里多为会话被踢/过期。
				string yggMsg = yggdrasilResult.Message ?? "";
				// join 阶段的拒绝只做记录，不再进入冷静期/暂停自动链路（2026-11-11）。
				if (IsRiskControlMessage(yggMsg))
				{
					LastFailReason = "登录被拒绝：" + yggMsg + "（仅记录，不设冷静期）";
					LogHelper.Force($"[认证] 账号「{account.Nickname}」join 阶段被拒绝（{yggMsg}），仅记录");
					AccountAutoLoginService.ReportRiskControl(account.Channel, account.Account, yggMsg);
					return false;
				}
				bool authFail = IsAuthFailMessage(yggMsg);
				if (authFail)
				{
					// 与 token expired 同机制：原地等一次自动明文重登，成功后用新会话重试本次 join，
					// 玩家无需重连；重登成功就不再报后台兜底，避免并发账密登录撞「您的帐号在另一处登录」。
					LogHelper.Force($"[会话提醒] 账号「{account.Nickname}」进入游戏时网易云 join 被拒（{yggMsg}），正在自动重登换取新会话并重试…");
					bool relogined2 = await AccountAutoLoginService.EnsureLoginForAsync(account.Channel, account.Account, ct, allowSessionCreation: true).ConfigureAwait(continueOnCapturedContext: false);
					if (relogined2)
					{
						AccountStore.LocalAccount? fresh2 = ResolveFreshAccount(account.Channel, account.Account, accountIndex);
						if (fresh2 != null)
						{
							LogHelper.Log($"[认证] Auth fail 后自动重登成功，用新会话重试: entityId已获取({fresh2.EntityId.Length}位) token已获取({fresh2.Token.Length}位)");
							var (flag3, text5) = await NeteaseYggdrasil.StartGameSessionAsync(fresh2.EntityId, fresh2.Token, GameId.ToString()).ConfigureAwait(continueOnCapturedContext: false);
							if (flag3)
							{
								LogHelper.Log("[认证] GameStart 成功(重试): " + text5);
								string modsJson2 = await GetModsJsonAsync(fresh2.EntityId, fresh2.Token, ct);
								YggdrasilGameProfile profile2 = BuildJoinProfile(GameId, fresh2.EntityId, fresh2.Token, modsJson2);
								YggdrasilResult retryResult = await NeteaseYggdrasil.JoinServerAsync(profile2, certification, null, null, ct);
								if (retryResult.Success)
								{
									LogHelper.Log($"[认证] Auth fail 后重试 joinServer 通过: 昵称={account.Nickname} gameId={profile2.GameId}");
									SyncRolesAfterJoin(fresh2, fresh2.EntityId, fresh2.Token);
									return true;
								}
								LastFailReason = "网易云认证未通过（自动重登后重试仍失败）：" + retryResult.Message;
								LogHelper.Log("[认证] 自动重登后重试 join 仍失败: " + retryResult.Message + "（若为 join type=0x10 拒绝码，多为 ModsJson/服务器侧策略，重登修不了，需查盐值或服务器）");
							}
							else
							{
								string retryGsMsg = text5 ?? "";
								// 重登后 GameStart 仍失败：若为 login abnormally，记录并交后台兜底（照常再请求）；
								// 否则按普通会话启动失败记录。
								if (IsRiskControlMessage(retryGsMsg))
								{
									LastFailReason = "网易返回登录环境异常：自动重登后游戏会话启动仍失败，" + retryGsMsg + "。已进入冷静期";
									LogHelper.Force($"[认证] 账号「{account.Nickname}」重登后 GameStart 阶段网易登录环境异常（{retryGsMsg}），仅记录并进入冷静期");
									AccountAutoLoginService.ReportRiskControl(account.Channel, account.Account, retryGsMsg);
								}
								else
								{
									LastFailReason = "服务器会话启动失败（自动重登后重试）：" + retryGsMsg;
									LogHelper.Log("[认证] 自动重登后 GameStart 失败: " + retryGsMsg);
								}
							}
						}
						else
						{
							LogHelper.Log("[认证] 自动重登后未取到新会话字段，按失败处理");
						}
					}
					else
					{
						// 原地重登未成功（无账密/重试上限/账密也失效）：交账号检测器后台兜底，修下一次进入
						AccountInvalidationDetector.ReportInGameSessionFailure(_failChannel, _failAccount, _failNickname, "验证失败: Auth fail");
					}
				}
				return false;
			}
			LogHelper.Log($"[认证] Yggdrasil joinServer 通过: 昵称={account.Nickname} gameId={profile.GameId} modsJson={profile.ModsJson.Length}B");
			SyncRolesAfterJoin(account, entityId, token);
			return true;
		}
		catch (OperationCanceledException)
		{
			LastFailReason = "认证超时（已取消）";
			LogHelper.Log("[认证] 认证超时（已取消）");
			return false;
		}
		catch (Exception ex2)
		{
			Exception ex3 = ex2;
			LastFailReason = "认证流程异常：" + ex3.Message;
			LogHelper.LogError(ex3, "[认证] 认证流程异常");
			return false;
		}
	}

	private void SyncRolesAfterJoin(AccountStore.LocalAccount account, string entityId, string token)
	{
		if (string.IsNullOrWhiteSpace(entityId) || string.IsNullOrWhiteSpace(token))
		{
			return;
		}
		Task.Run(async delegate
		{
			try
			{
				(bool, Dictionary<string, List<string>>, string) tuple = await NeteaseRoleService.CaptureRolesAsync(serverNames: ServerPresets.All.Select((ServerPreset p) => p.Name).ToList(), userId: entityId, userToken: token);
				if (tuple.Item1)
				{
					AccountStore.UpdateRoles(account.Channel, account.Account, tuple.Item2);
					account.EntityId = entityId;
					account.Token = token;
					AccountStore.Save(account);
					LogHelper.Log("[角色同步] 进服后已同步角色: " + tuple.Item3);
				}
				else
				{
					LogHelper.Log("[角色同步] 进服后角色同步失败: " + tuple.Item3);
				}
			}
			catch (Exception ex)
			{
				Exception ex2 = ex;
				LogHelper.LogError(ex2, "[角色同步] 异常");
			}
		});
	}

	private async Task<string> GetModsJsonAsync(string entityId, string userToken, CancellationToken ct)
	{
		string modsCache = _modsCache;
		if (modsCache != null && DateTime.UtcNow - _modsCacheAt < TimeSpan.FromHours(1.0))
		{
			return modsCache;
		}
		var (flag, text, text2) = await NeteaseYggdrasil.FetchGameModsAsync(entityId, userToken).ConfigureAwait(continueOnCapturedContext: false);
		if (flag && text != null)
		{
			_modsCache = text;
			_modsCacheAt = DateTime.UtcNow;
			LogHelper.Log($"[认证-mods] ModsJson({text.Length}B)");
			return text;
		}
		// 恒写：ModsJson 拉取失败走空列表兜底是 join 被拒(0x10)的头号嫌疑，非调试模式也要留痕
		LogHelper.Force("[认证] 官方 Mod 列表获取失败: " + text2 + "，使用空列表（服务器可能拒绝）");
		return "{\"mods\":[]}";
	}

	private byte[] EncryptWithRealPub(byte[] plain)
	{
		using RSA rSA = RSA.Create(1024);
		rSA.ImportSubjectPublicKeyInfo(_realPubDer, out var _);
		return rSA.Encrypt(plain, RSAEncryptionPadding.Pkcs1);
	}

	private static string ComputeSha1Hex(string serverId, byte[] secret, byte[] pubDer)
	{
		using SHA1 sHA = SHA1.Create();
		using MemoryStream memoryStream = new MemoryStream();
		byte[] bytes = Encoding.GetEncoding("ISO-8859-1").GetBytes(serverId);
		memoryStream.Write(bytes, 0, bytes.Length);
		memoryStream.Write(secret, 0, secret.Length);
		memoryStream.Write(pubDer, 0, pubDer.Length);
		memoryStream.Position = 0L;
		byte[] array = sHA.ComputeHash(memoryStream);
		Array.Reverse(array);
		BigInteger bigInteger = new BigInteger(array);
		return ((bigInteger < 0L) ? ("-" + (-bigInteger).ToString("x")) : bigInteger.ToString("x")).TrimStart('0');
	}
}
