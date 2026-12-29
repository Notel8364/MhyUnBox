using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MhyunBox.Services.BjdProxy;
using MhyunBox.Settings;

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

	public string? ServerName { get; set; }

	public byte[] OwnSecret => _ownSecret ?? Array.Empty<byte>();

	public int AccountIndex { get; set; } = -1;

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

	/// <summary>
	/// join 指纹集中构造（2026-12-13 恢复 12/8 实现）：三处 join 原本各自硬编码 1.12.2 指纹。
	/// 「布吉岛 1.21.11 指纹拟真」开关（AppSettings.BjdFingerprint1211）开启且当前为布吉岛时
	/// 改用官方 1.21.11 真值（内存抓包实证）；其它服务器与默认状态保持 1.12.2 历史值。
	/// 该开关只影响布吉岛 1.21.11 客户端的 join 指纹，1.12.2 机器人（失落世界/元素之诗）不受影响。
	/// </summary>
	public static YggdrasilGameProfile BuildJoinProfile(long gameId, string entityId, string token, string modsJson)
	{
		// 2026-12-13：布吉岛 join 默认恒用 1.21.11 官方指纹（开关已按用户要求移除）。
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

	public static bool IsCompatCode10Message(string msg)
	{
		if (string.IsNullOrWhiteSpace(msg))
		{
			return false;
		}
		return msg.Contains("code=10", StringComparison.Ordinal) || msg.Contains("请先登录", StringComparison.Ordinal);
	}

	public static bool IsSessionInvalidMessage(string msg)
	{
		if (string.IsNullOrWhiteSpace(msg))
		{
			return false;
		}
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
		return msg.Contains("invalid token", StringComparison.OrdinalIgnoreCase) || (msg.Contains("session", StringComparison.OrdinalIgnoreCase) && msg.Contains("invalid", StringComparison.OrdinalIgnoreCase)) || msg.Contains("未登录", StringComparison.Ordinal) || msg.Contains("登录已失效", StringComparison.Ordinal);
	}

	private static AccountStore.LocalAccount? ResolveFreshAccount(string channel, string account, int accountIndex)
	{
		IReadOnlyList<AccountStore.LocalAccount> all = AccountStore.All;
		AccountStore.LocalAccount byName = all.FirstOrDefault((AccountStore.LocalAccount a) => string.Equals(a.Channel, channel, StringComparison.Ordinal) && string.Equals(a.Account, account, StringComparison.OrdinalIgnoreCase));
		if (byName != null && !string.IsNullOrWhiteSpace(byName.EntityId) && !string.IsNullOrWhiteSpace(byName.Token))
		{
			return byName;
		}
		if (accountIndex >= 0 && accountIndex < all.Count)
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
			LogHelper.Log($"[认证] 网易云认证启动: 账号索引={accountIndex} GameId={GameId}");
			IReadOnlyList<AccountStore.LocalAccount> list = AccountStore.All;
			if (accountIndex < 0 || accountIndex >= list.Count)
			{
				LastFailReason = "本地账号记录缺失（索引越界），请到账号绑定页重新绑定账号";
				LogHelper.Log($"[认证] 账号索引越界 {accountIndex}（可用 {list.Count} 个）");
				return false;
			}
			AccountStore.LocalAccount account = list[accountIndex];
			_failChannel = account.Channel;
			_failAccount = account.Account;
			_failNickname = account.Nickname;
			string entityId;
			string token;
			using (NeteaseLogin login = new NeteaseLogin())
			{
				// 2026-12-13 修复"无法进入元素之诗"：原实现 Cookie/EntityId/Token 任一缺失即整体
				// 失败且不尝试建会话，登录会话过期的账号永远连不上（12/12 日志 15 次拦截实录）。
				// 改为：仅 Cookie 缺失才拦截；EntityId/Token 缺失但 Cookie 在时，正处于实际进服
				// 阶段，直接用 Cookie 建立新会话继续（与下方 probe 失败的自愈路径同语义）。
				bool haveFullSession = !string.IsNullOrWhiteSpace(account.EntityId) && !string.IsNullOrWhiteSpace(account.Token);
				if (string.IsNullOrWhiteSpace(account.CookieJson))
				{
					LastFailReason = "本机未保存任何登录凭证（Cookie 缺失），请到「账号绑定」页重新验证账号";
					LogHelper.Log("[认证] Cookie 缺失，跳过登录层建会话: " + account.Account);
					return false;
				}
				NeteaseLoginResult probe = await login.LoginWithCookieAsync(account.CookieJson, account.Channel, createSession: !haveFullSession).ConfigureAwait(continueOnCapturedContext: false);
				string joinMsg;
				if (probe.Success)
				{
					entityId = haveFullSession ? account.EntityId : (probe.EntityId ?? "");
					token = haveFullSession ? account.Token : (probe.Token ?? "");
					LogHelper.Log("[认证] 保存的会话检测通过，复用本机会话: entityId已获取(" + entityId.Length + "位) token已获取(" + token.Length + "位)");
				}
				else
				{
					LogHelper.Force("[认证] 保存的会话检测失败（" + probe.Message + "），当前处于实际进服阶段，建立新会话继续");
					NeteaseLoginResult joined = await login.LoginWithCookieAsync(account.CookieJson, account.Channel).ConfigureAwait(continueOnCapturedContext: false);
					if (!joined.Success || string.IsNullOrWhiteSpace(joined.EntityId) || string.IsNullOrWhiteSpace(joined.Token))
					{
						joinMsg = joined.Message ?? "";
						LastFailReason = "进服时会话建立失败：" + joinMsg;
						if (!joined.RiskControl && !IsRiskControlMessage(joinMsg))
						{
							goto IL_06a4;
						}
						AccountAutoLoginService.ReportRiskControl(account.Channel, account.Account, joinMsg);
						if (!AccountAutoLoginService.IsLoginEnvironmentBlockText(joinMsg))
						{
							goto IL_06a4;
						}
						// 关键修复（2026-12-29 日志：login-otp code=32 → 旧 token 继续 → login-start code=10）：
						// 明文兜底失败/没换到新会话时绝不能用旧 EntityId/Token 继续进服，否则 login-start 必然返回
						// “请先登录 (code=10)”，把真正的登录环境异常(code=32)伪装成 code=10。
						bool envRecovered = await AccountAutoLoginService.TryPlaintextLoginOnEnvironmentBlockAsync(account.Channel, account.Account, joinMsg, ct, allowSessionCreation: true).ConfigureAwait(continueOnCapturedContext: false);
						AccountStore.LocalAccount? envFresh = (envRecovered ? ResolveFreshAccount(_failChannel, _failAccount, accountIndex) : null);
						if (!envRecovered || envFresh == null || string.IsNullOrWhiteSpace(envFresh.EntityId) || string.IsNullOrWhiteSpace(envFresh.Token))
						{
							LastFailReason = "进服时会话建立失败：" + joinMsg;
							LogHelper.Force("[认证] 会话建立失败且账密兜底未换到新会话（" + joinMsg + "），不再用旧会话继续，避免 login-start 误报 code=10");
							goto IL_06a4;
						}
						entityId = envFresh.EntityId;
						token = envFresh.Token;
						account = envFresh;
						LogHelper.Log("[认证] 登录环境异常经账密兜底已换到新会话，继续进服: entityId已获取(" + entityId.Length + "位) token已获取(" + token.Length + "位)");
					}
					else
					{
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
				goto end_IL_0241;
				IL_06a4:
				if (!IsSessionInvalidMessage(joinMsg) || !(await AccountAutoLoginService.ReloginAsync(account, ct).ConfigureAwait(continueOnCapturedContext: false)))
				{
					goto IL_07ed;
				}
				AccountStore.LocalAccount fresh = ResolveFreshAccount(_failChannel, _failAccount, accountIndex);
				if (fresh == null || string.IsNullOrWhiteSpace(fresh.EntityId) || string.IsNullOrWhiteSpace(fresh.Token))
				{
					goto IL_07ed;
				}
				entityId = fresh.EntityId;
				token = fresh.Token;
				account = fresh;
				goto end_IL_0241;
				IL_07ed:
				return false;
				end_IL_0241:;
			}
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
				if (IsRiskControlMessage(gsMsg))
				{
					LastFailReason = "网易返回登录环境异常：游戏会话启动失败，" + gsMsg + "（仅记录，不设冷静期）";
					LogHelper.Force($"[认证] 账号「{account.Nickname}」GameStart 阶段网易登录环境异常（{gsMsg}），仅记录，不设冷静期");
					AccountAutoLoginService.ReportRiskControl(account.Channel, account.Account, gsMsg);
					if (AccountAutoLoginService.IsLoginEnvironmentBlockText(gsMsg))
					{
						await AccountAutoLoginService.TryPlaintextLoginOnEnvironmentBlockAsync(account.Channel, account.Account, gsMsg, ct, allowSessionCreation: true).ConfigureAwait(continueOnCapturedContext: false);
					}
					return false;
				}
				LastFailReason = "服务器会话启动失败：" + gsMsg;
				LogHelper.Log("[认证] GameStart 失败: " + gsMsg);
				if (IsSessionInvalidMessage(gsMsg))
				{
					AccountInvalidationDetector.ReportInGameSessionFailure(_failChannel, _failAccount, _failNickname, gsMsg);
				}
				// code=10（请先登录）= 本次使用的 token 已失效/未登录，接入自动重登链：
				// 脱盒模式与兼容模式都先自动重登换新会话再重试 GameStart + JoinServer；重登失败再交给
				// AccountInvalidationDetector 的自动兜底重登（每账号 10 分钟冷却）。
				if (IsCompatCode10Message(gsMsg))
				{
					bool compatMode = SettingsManager.Instance.CompatNeteaseLauncher;
					LogHelper.Force("[会话提醒] 账号「" + account.Nickname + "」" + (compatMode ? "兼容模式下 " : "") + "login-start 报 code=10（请先登录），自动重登换取新会话并重试…");
					if (await AccountAutoLoginService.EnsureLoginForAsync(account.Channel, account.Account, ct, allowInCompatMode: compatMode).ConfigureAwait(continueOnCapturedContext: false))
					{
						AccountStore.LocalAccount fresh3 = ResolveFreshAccount(_failChannel, _failAccount, accountIndex);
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
									LogHelper.Log("[认证] code=10 自动重登后重试 joinServer 通过: 昵称=" + account.Nickname + " gameId=" + profile3.GameId);
									SyncRolesAfterJoin(fresh3, fresh3.EntityId, fresh3.Token);
									return true;
								}
								LastFailReason = "网易云认证未通过（code=10 自动重登后重试仍失败）：" + retryResult3.Message;
								LogHelper.Log("[认证] code=10 自动重登后重试 join 仍失败: " + retryResult3.Message);
							}
							else
							{
								LastFailReason = "服务器会话启动失败（code=10 自动重登后重试）：" + text7;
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
						LogHelper.Log("[认证] code=10 自动重登未成功（无账密或账号已失效，请到账号绑定页手动重新登录），按失败处理");
						AccountInvalidationDetector.ReportInGameSessionFailure(_failChannel, _failAccount, _failNickname, gsMsg);
					}
					return false;
				}
				return false;
			}
			LogHelper.Log("[认证] GameStart 成功: " + tuple.Item2);
			string modsJson4 = await GetModsJsonAsync(entityId, token, ct);
			YggdrasilGameProfile profile4 = BuildJoinProfile(GameId, entityId, token, modsJson4);
			YggdrasilResult yggdrasilResult = await NeteaseYggdrasil.JoinServerAsync(profile4, certification, null, null, ct);
			if (!yggdrasilResult.Success)
			{
				LastFailReason = "网易云认证未通过：" + yggdrasilResult.Message;
				LogHelper.Log("[认证] Yggdrasil join 失败: " + yggdrasilResult.Message);
				string yggMsg = yggdrasilResult.Message ?? "";
				if (IsRiskControlMessage(yggMsg))
				{
					LastFailReason = "登录被拒绝：" + yggMsg + "（仅记录，不设冷静期）";
					LogHelper.Force($"[认证] 账号「{account.Nickname}」join 阶段被拒绝（{yggMsg}），仅记录");
					AccountAutoLoginService.ReportRiskControl(account.Channel, account.Account, yggMsg);
					return false;
				}
				if (IsAuthFailMessage(yggMsg))
				{
					LogHelper.Force($"[会话提醒] 账号「{account.Nickname}」进入游戏时网易云 join 被拒（{yggMsg}），正在自动重登换取新会话并重试…");
					if (await AccountAutoLoginService.EnsureLoginForAsync(account.Channel, account.Account, ct).ConfigureAwait(continueOnCapturedContext: false))
					{
						AccountStore.LocalAccount fresh4 = ResolveFreshAccount(account.Channel, account.Account, accountIndex);
						if (fresh4 != null)
						{
							LogHelper.Log($"[认证] Auth fail 后自动重登成功，用新会话重试: entityId已获取({fresh4.EntityId.Length}位) token已获取({fresh4.Token.Length}位)");
							var (flag6, text8) = await NeteaseYggdrasil.StartGameSessionAsync(fresh4.EntityId, fresh4.Token, GameId.ToString()).ConfigureAwait(continueOnCapturedContext: false);
							if (flag6)
							{
								LogHelper.Log("[认证] GameStart 成功(重试): " + text8);
								string modsJson5 = await GetModsJsonAsync(fresh4.EntityId, fresh4.Token, ct);
								YggdrasilGameProfile profile5 = BuildJoinProfile(GameId, fresh4.EntityId, fresh4.Token, modsJson5);
								YggdrasilResult retryResult4 = await NeteaseYggdrasil.JoinServerAsync(profile5, certification, null, null, ct);
								if (retryResult4.Success)
								{
									LogHelper.Log("[认证] Auth fail 后重试 joinServer 通过: 昵称=" + account.Nickname + " gameId=" + profile5.GameId);
									SyncRolesAfterJoin(fresh4, fresh4.EntityId, fresh4.Token);
									return true;
								}
								LastFailReason = "网易云认证未通过（自动重登后重试仍失败）：" + retryResult4.Message;
								LogHelper.Log("[认证] 自动重登后重试 join 仍失败: " + retryResult4.Message + "（若为 join type=0x10 拒绝码，多为 ModsJson/服务器侧策略，重登修不了，需查盐值或服务器）");
							}
							else
							{
								string retryGsMsg = text8 ?? "";
								if (IsRiskControlMessage(retryGsMsg))
								{
									LastFailReason = "网易返回登录环境异常：自动重登后游戏会话启动仍失败，" + retryGsMsg + "（仅记录，不设冷静期）";
									LogHelper.Force($"[认证] 账号「{account.Nickname}」重登后 GameStart 阶段网易登录环境异常（{retryGsMsg}），仅记录，不设冷静期");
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
						AccountInvalidationDetector.ReportInGameSessionFailure(_failChannel, _failAccount, _failNickname, "验证失败: Auth fail");
					}
				}
				return false;
			}
			LogHelper.Log($"[认证] Yggdrasil joinServer 通过: 昵称={account.Nickname} gameId={profile4.GameId} modsJson={profile4.ModsJson.Length}B");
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
			Exception ex4 = ex3;
			LastFailReason = "认证流程异常：" + ex4.Message;
			LogHelper.LogError(ex4, "[认证] 认证流程异常");
			return false;
		}
	}

	private void SyncRolesAfterJoin(AccountStore.LocalAccount account, string entityId, string token)
	{
		if (string.IsNullOrWhiteSpace(entityId) || string.IsNullOrWhiteSpace(token))
		{
			return;
		}
		Task.Run(async () =>
		{
			try
			{
				IEnumerable<string> serverNames = ServerPresets.All.Select((ServerPreset p) => p.Name).ToList();
				(bool, Dictionary<string, List<string>>, string) tuple = await NeteaseRoleService.CaptureRolesAsync(entityId, token, serverNames);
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
				Exception ex3 = ex2;
				LogHelper.LogError(ex3, "[角色同步] 异常");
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
