using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using MhyunBox.Settings;

namespace MhyunBox.Services;

public sealed class NeteaseLogin : IDisposable
{
	private sealed class MpayUser
	{
		[JsonPropertyName("id")]
		public string Id { get; set; } = "";

		[JsonPropertyName("token")]
		public string Token { get; set; } = "";

		[JsonPropertyName("nickname")]
		public string Nickname { get; set; } = "";

		[JsonPropertyName("display_username")]
		public string DisplayUsername { get; set; } = "";

		[JsonPropertyName("login_channel")]
		public string LoginChannel { get; set; } = "";
	}

	private sealed class MpayUserResponse
	{
		[JsonPropertyName("user")]
		public MpayUser? User { get; set; }
	}

	private sealed class VerifyInfo
	{
		[JsonPropertyName("code")]
		public int Code { get; set; }

		[JsonPropertyName("reason")]
		public string Reason { get; set; } = "";

		[JsonPropertyName("message")]
		public string Message { get; set; } = "";

		[JsonPropertyName("verify_url")]
		public string VerifyUrl { get; set; } = "";
	}

	private sealed class EntitySmsTicket
	{
		[JsonPropertyName("ticket")]
		public string Ticket { get; set; } = "";

		[JsonPropertyName("guide_text")]
		public string GuideText { get; set; } = "";

		[JsonPropertyName("related_emails")]
		public string[] RelatedEmails { get; set; } = Array.Empty<string>();

		[JsonPropertyName("related_accounts")]
		public string[] RelatedAccounts { get; set; } = Array.Empty<string>();
	}

	private sealed class EntityWrap<T>
	{
		[JsonPropertyName("code")]
		public int Code { get; set; }

		[JsonPropertyName("message")]
		public string Message { get; set; } = "";

		[JsonPropertyName("entity")]
		public T? Data { get; set; }
	}

	private sealed class LoginOtp
	{
		[JsonPropertyName("otp_token")]
		public string OtpToken { get; set; } = "";

		[JsonPropertyName("aid")]
		public int Aid { get; set; }

		[JsonPropertyName("lock_time")]
		public int LockTime { get; set; }
	}

	private sealed class AuthOtp
	{
		[JsonPropertyName("entity_id")]
		public string EntityId { get; set; } = "";

		[JsonPropertyName("account")]
		public string Account { get; set; } = "";

		[JsonPropertyName("token")]
		public string Token { get; set; } = "";
	}

	private sealed class EntityUsersParameters
	{
		[JsonPropertyName("password")]
		public string Password { get; set; } = "";

		[JsonPropertyName("unique_id")]
		public string Unique { get; set; } = "";

		[JsonPropertyName("username")]
		public string Username { get; set; } = "";
	}

	private sealed class EntityX19Cookie
	{
		[JsonPropertyName("gameid")]
		public string GameId { get; set; } = "x19";

		[JsonPropertyName("login_channel")]
		public string LoginChannel { get; set; } = "netease";

		[JsonPropertyName("app_channel")]
		public string AppChannel { get; set; } = "netease";

		[JsonPropertyName("platform")]
		public string Platform { get; set; } = "pc";

		[JsonPropertyName("sdkuid")]
		public string SdkUid { get; set; } = "";

		[JsonPropertyName("sessionid")]
		public string SessionId { get; set; } = "";

		[JsonPropertyName("sdk_version")]
		public string SdkVersion { get; set; } = "4.2.0";

		[JsonPropertyName("udid")]
		public string Udid { get; set; } = "";

		[JsonPropertyName("deviceid")]
		public string DeviceId { get; set; } = "";

		[JsonPropertyName("aim_info")]
		public string AimInfo { get; set; } = "{\"aim\":\"127.0.0.1\",\"country\":\"CN\",\"tz\":\"+0800\",\"tzid\":\"\"}";
	}

	private sealed class EntityAuthenticationVersion
	{
		[JsonPropertyName("version")]
		public string Version { get; set; } = "";

		[JsonPropertyName("launcher_md5")]
		public string LauncherMd5 { get; set; } = "";

		[JsonPropertyName("updater_md5")]
		public string UpdaterMd5 { get; set; } = "";
	}

	private sealed class EntityAuthenticationDetail
	{
		[JsonPropertyName("os_name")]
		public string OsName { get; set; } = "windows";

		[JsonPropertyName("os_ver")]
		public string OsVer { get; set; } = "Microsoft Windows 11 专业版";

		[JsonPropertyName("mac_addr")]
		public string MacAddr { get; set; } = RandomMac();

		[JsonPropertyName("udid")]
		public string Udid { get; set; } = "";

		[JsonPropertyName("app_ver")]
		public string AppVersion { get; set; } = "";

		[JsonPropertyName("sdk_ver")]
		public string SdkVersion { get; set; } = "";

		[JsonPropertyName("network")]
		public string Network { get; set; } = "";

		[JsonPropertyName("disk")]
		public string Disk { get; set; } = "";

		[JsonPropertyName("is64bit")]
		public string Is64Bit { get; set; } = "1";

		[JsonPropertyName("video_card1")]
		public string VideoCard1 { get; set; } = "Microsoft Hyper-V 视频";

		[JsonPropertyName("video_card2")]
		public string VideoCard2 { get; set; } = "Microsoft Remote Display Adapter";

		[JsonPropertyName("video_card3")]
		public string VideoCard3 { get; set; } = "";

		[JsonPropertyName("video_card4")]
		public string VideoCard4 { get; set; } = "";

		[JsonPropertyName("launcher_type")]
		public string LauncherType { get; set; } = "PC_java";

		[JsonPropertyName("pay_channel")]
		public string PayChannel { get; set; } = "";

		[JsonPropertyName("dotnet_ver")]
		public string DotnetVersion { get; set; } = "4.8.0";

		[JsonPropertyName("cpu_type")]
		public string CpuType { get; set; } = "Intel(R) Core(TM) i9-14900KF";

		[JsonPropertyName("ram_size")]
		public string RamSize { get; set; } = "8589934592";

		[JsonPropertyName("device_width")]
		public string DeviceWidth { get; set; } = "1920";

		[JsonPropertyName("device_height")]
		public string DeviceHeight { get; set; } = "1080";

		[JsonPropertyName("os_detail")]
		public string OsDetail { get; set; } = "10.0.22621";
	}

	private sealed class EntityAuthenticationData
	{
		[JsonPropertyName("sa_data")]
		public string SaData { get; set; } = "";

		[JsonPropertyName("sauth_json")]
		public string AuthJson { get; set; } = "";

		[JsonPropertyName("version")]
		public EntityAuthenticationVersion? Version { get; set; }

		[JsonPropertyName("sdkuid")]
		public string? SdkUid { get; set; }

		[JsonPropertyName("aid")]
		public string Aid { get; set; } = "";

		[JsonPropertyName("hasMessage")]
		public bool HasMessage { get; set; }

		[JsonPropertyName("hasGmail")]
		public bool HasGmail { get; set; }

		[JsonPropertyName("otp_token")]
		public string OtpToken { get; set; } = "";

		[JsonPropertyName("otp_pwd")]
		public string? OtpPwd { get; set; }

		[JsonPropertyName("lock_time")]
		public int LockTime { get; set; }

		[JsonPropertyName("env")]
		public string? Env { get; set; }

		[JsonPropertyName("min_engine_version")]
		public string? MinEngineVersion { get; set; }

		[JsonPropertyName("min_patch_version")]
		public string? MinPatchVersion { get; set; }

		[JsonPropertyName("verify_status")]
		public int VerifyStatus { get; set; }

		[JsonPropertyName("unisdk_login_json")]
		public string? UniSdkLoginJson { get; set; }

		[JsonPropertyName("token")]
		public string? Token { get; set; }

		[JsonPropertyName("is_register")]
		public bool IsRegister { get; set; } = true;

		[JsonPropertyName("entity_id")]
		public string? EntityId { get; set; }
	}

	private const string GameId = "aecfrxodyqaaaajp-g-x19";

	private const string FallbackVersion = "2.4.1";

	private const string ServiceBase = "https://service.mkey.163.com";

	private const string CoreBase = "https://x19obtcore.nie.netease.com:8443";

	private const string PatchListUrl = "https://x19.update.netease.com/pl/x19_java_patchlist";

	private static readonly string BuiltinGuid = SecretBox.DecodeString("OmNuU2xfXANWRkQQSE8Z5DpnY1NrAAEHV0JFSk0ZGrc=");

	private static readonly string BuiltinDeviceJson = SecretBox.DecodeString("I3c/BSkPBgNMSw1QFR5eu3o0NgEoE1EPDxJDHgQVSOMqeD9Cc0QOAxdTTFBKQk+5bmFsUGlXU1JdQEETSk1LsW40bFhpX1JQWEBARV4HAQ==");

	private static readonly JsonSerializerOptions Relaxed = new JsonSerializerOptions
	{
		Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
	};

	private static readonly object _versionLock = new object();

	private static string? _cachedVersion;

	// 同一台机器上的 login-otp 串行化并保持最小间隔：
	// 多个账号同时进服/后台保活会在几百毫秒内连发多次登录请求，网易风控很容易判定为 login abnormally。
	private static readonly SemaphoreSlim SessionGate = new SemaphoreSlim(1, 1);

	private static DateTime _lastSessionRequestUtc = DateTime.MinValue;

	private const int MinSessionIntervalMs = 1200;

	/// <summary>单次会话最多尝试的接入点数（域名 + 至多 1 个解析 IP）。命中风控拒绝时立即停止，不再换点。</summary>
	private const int MaxCoreEndpoints = 2;

	// 2026-11-07 定版：出口 IP 与官方启动器保持一致，固定跟随系统代理。
	// v3.8.0 用 new HttpClient() 默认跟随系统代理，从未触发 IP 级风控；
	// 8.0.0 曾强制 UseProxy=false 直连，导致同一账号在「加速器出口 / 宽带出口」间交替登录被标记。
	// 用户已要求去掉「网易登录请求跟随系统代理」开关，此处不再读取设置，永远跟随系统代理。
	// 证书回调：允许用解析出的 IP 直连网关（Host 头仍是域名），校验证书主题确属网易域名，防止中间人。
	private readonly HttpClient _http = new HttpClient(new HttpClientHandler
	{
		UseProxy = true,
		ServerCertificateCustomValidationCallback = (req, cert, chain, errors) =>
		{
			if (errors == System.Net.Security.SslPolicyErrors.None)
			{
				return true;
			}
			string subject = cert?.Subject ?? "";
			return subject.Contains("nie.netease.com", StringComparison.OrdinalIgnoreCase)
				|| subject.Contains("netease.com", StringComparison.OrdinalIgnoreCase);
		}
	})
	{
		Timeout = TimeSpan.FromSeconds(45.0)
	};

	private string? _unique;

	private string? _deviceId;

	// ---------- 会话网关多接入点（缓解部分地区 login-otp 被拒 / 角色加载不出） ----------
	// 日志实证：部分地区用户 login-otp 返回 code=32 "服务器维护中，请稍候再试"（status=login abnormally）——
	// 并非真实维护，是该用户命中的接入节点按环境拒绝。DNS 解析出多个接入 IP，逐一尝试（Host 头仍是域名），
	// 哪个节点能过就用哪个；十分钟缓存避免每次登录都查 DNS。

	private const string CoreHost = "x19obtcore.nie.netease.com";

	private static List<string>? _coreEndpoints;

	private static DateTime _coreEndpointsAt = DateTime.MinValue;

	private static readonly object CoreEndpointsGate = new object();

	/// <summary>
	/// 账号绑定页可选的登录网关节点。value = 传给 GetCoreEndpoints 的 host（可带端口），
	/// 空 value = 自动（域名 + DNS 解析 IP 轮换）。这些 host 来自线上 release.json 与 SDK 二进制字符串，
	/// 均为网易官方域名，仅在请求 Host 头与 SNI 上切换，不改协议、不改账号凭据。
	/// </summary>
	public static readonly IReadOnlyList<KeyValuePair<string, string>> CoreNodeChoices =
		new List<KeyValuePair<string, string>>
		{
			new KeyValuePair<string, string>("自动（推荐）", ""),
			new KeyValuePair<string, string>("主网关 x19obtcore（默认）", CoreHost + ":8443"),
			new KeyValuePair<string, string>("主网关 x19obtcore · 443", CoreHost + ":443"),
			new KeyValuePair<string, string>("灰度 x19mclobtgray · 9443", "x19mclobtgray.nie.netease.com:9443"),
			new KeyValuePair<string, string>("备用 Web x19mclobt", "x19mclobt.nie.netease.com:8443"),
			new KeyValuePair<string, string>("认证 g79authobt", "g79authobt.nie.netease.com:8443")
		};

	/// <summary>
	/// Host 头：域名节点（含自选的灰度/备用域名）用自身 host，只有纯 IP 直连节点才回落到
	/// CoreHost（IP 直连必须带官方域名 Host/SNI，否则证书校验与风控都会失败）。
	/// </summary>
	private static string HostForEndpoint(string endpoint)
	{
		try
		{
			string noScheme = endpoint.Replace("https://", "").Replace("http://", "");
			int colon = noScheme.IndexOf(':');
			string host = colon >= 0 ? noScheme.Substring(0, colon) : noScheme;
			if (IPAddress.TryParse(host, out _))
			{
				return CoreHost;
			}
			return host;
		}
		catch
		{
			return CoreHost;
		}
	}

	private static string NormalizeNode(string node)
	{
		node = (node ?? "").Trim();
		if (node.Length == 0)
		{
			return "";
		}
		// 去掉用户可能粘贴的协议/路径，只留 host[:port]
		if (node.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
		{
			node = node.Substring("https://".Length);
		}
		else if (node.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
		{
			node = node.Substring("http://".Length);
		}
		int slash = node.IndexOf('/');
		if (slash >= 0)
		{
			node = node.Substring(0, slash);
		}
		return node.Trim();
	}

	/// <summary>手工指定节点后必须清缓存，否则十分钟内的旧节点列表会继续被使用。</summary>
	public static void ResetCoreEndpoints()
	{
		lock (CoreEndpointsGate)
		{
			_coreEndpoints = null;
			_coreEndpointsAt = DateTime.MinValue;
		}
		LogHelper.Log("[网易登录] 已清除接入点缓存，下次登录按当前自选节点重建");
	}

	private static List<string> GetCoreEndpoints()
	{
		// 2026-12-13 用户要求回退「账号侧」改动：恢复多接入点（自选节点 + 域名 + DNS 解析 IP）。
		// 单节点 x19obtcore:8443 在部分网络/地区不可达，会导致登录一直失败、客户端连不上。
		return GetCoreEndpointsLegacy();
	}

	private static List<string> GetCoreEndpointsLegacy()
	{
		lock (CoreEndpointsGate)
		{
			if (_coreEndpoints != null && DateTime.UtcNow - _coreEndpointsAt < TimeSpan.FromMinutes(10.0))
			{
				return _coreEndpoints;
			}
			// 自选节点：只用它一个，不再 DNS 展开其它 IP（否则等于没选）。
			string selected = NormalizeNode(SettingsManager.Instance?.LoginCoreNode ?? "");
			if (selected.Length > 0)
			{
				_coreEndpoints = new List<string> { "https://" + selected };
				_coreEndpointsAt = DateTime.UtcNow;
				LogHelper.Log("[网易登录] 使用账号绑定页自选登录节点：" + selected);
				return _coreEndpoints;
			}
			List<string> list = new List<string>
			{
				"https://" + CoreHost + ":8443"
			};
			try
			{
				// 同步 DNS（调用方都在 Task.Run 后台线程，不卡 UI）
				IPAddress[] addresses = Dns.GetHostEntry(CoreHost).AddressList;
				foreach (IPAddress ip in addresses)
				{
					if (ip.AddressFamily == AddressFamily.InterNetwork)
					{
						list.Add("https://" + ip + ":8443");
					}
				}
			}
			catch
			{
			}
			_coreEndpoints = list.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
			_coreEndpointsAt = DateTime.UtcNow;
			if (_coreEndpoints.Count > 1)
			{
				LogHelper.Log("[网易登录] 会话网关接入点 " + _coreEndpoints.Count + " 个（域名 + " + (_coreEndpoints.Count - 1) + " 个解析 IP），失败时自动换点重试");
			}
			return _coreEndpoints;
		}
	}

	// 是否为接入网关按环境拒绝（换接入点可能有用）：code=32（伪装"维护中"）等
	private static bool IsGatewayReject(int code, string? status, string? message)
	{
		if (code == 32)
		{
			return true;
		}
		return code != 0 && (IsRiskControlText(status) || IsRiskControlText(message));
	}

	private byte[]? _deviceKey;

	private string? _gameVersion;

	private string? _udid;

	private string? _macAddr;

	private string? _diskId;

	public void Dispose()
	{
		_http.Dispose();
		GC.SuppressFinalize(this);
	}

	public async Task<NeteaseLoginResult> LoginAsync(string email, string password, bool createSession = true)
	{
		if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
		{
			return new NeteaseLoginResult
			{
				Success = false,
				Message = "邮箱或密码不能为空"
			};
		}
		email = email.Trim();
		try
		{
			EnsureDevice();
			await EnsureVersionAsync();
			var (user, text, error) = await LoginEmailAsync(email, password);
			if (user == null)
			{
				if (!string.IsNullOrWhiteSpace(text))
				{
					return new NeteaseLoginResult
					{
						Success = false,
						Message = "该账号需要安全验证，请在浏览器中完成后再重试",
						VerifyUrl = text
					};
				}
				return new NeteaseLoginResult
				{
					Success = false,
					Message = FriendlyError(error)
				};
			}
			string cookie = GenerateCookie(user, _deviceId);
			if (!createSession)
			{
				return new NeteaseLoginResult
				{
					Success = true,
					Nickname = user.Nickname,
					Channel = "netease",
					CookieJson = cookie,
					Message = "邮箱账号校验通过（未建立游戏会话）"
				};
			}
			(AuthOtp, string) tuple2 = await LoginSessionAsync(cookie);
			AuthOtp item = tuple2.Item1;
			string item2 = tuple2.Item2;
			NeteaseLoginResult neteaseLoginResult = new NeteaseLoginResult
			{
				Success = true,
				Nickname = user.Nickname,
				Channel = "netease",
				CookieJson = cookie
			};
			if (item != null)
			{
				neteaseLoginResult.EntityId = item.EntityId;
				neteaseLoginResult.Token = item.Token;
				neteaseLoginResult.Message = "登录成功（网易账号校验通过）";
			}
			else
			{
				neteaseLoginResult.Message = "账号校验通过，但游戏会话获取失败：" + item2;
				neteaseLoginResult.RiskControl = IsRiskControlText(item2);
				neteaseLoginResult.SessionExpired = IsSessionExpiredText(item2);
				neteaseLoginResult.FailureStatus = item2 ?? "";
				neteaseLoginResult.FailureStage = "login-otp";
			}
			return neteaseLoginResult;
		}
		catch (Exception ex)
		{
			return new NeteaseLoginResult
			{
				Success = false,
				Message = "登录异常：" + FriendlyNetError(ex)
			};
		}
	}

	/// <summary>网络类异常时附带诊断提示（登录请求固定跟随系统代理，与官方启动器出口保持一致）。</summary>
	private static string FriendlyNetError(Exception ex)
	{
		string msg = ex.Message ?? "";
		bool isNet = ex is HttpRequestException
			|| ex is TimeoutException
			|| ex is System.Net.Sockets.SocketException
			|| msg.Contains("连接", StringComparison.Ordinal)
			|| msg.Contains("timeout", StringComparison.OrdinalIgnoreCase)
			|| msg.Contains("response", StringComparison.OrdinalIgnoreCase);
		return isNet
			? msg + "（登录请求固定跟随系统代理；若加速器劫持了登录接口，请暂时关闭加速器或改用规则模式后重试）"
			: msg;
	}

	public string GetDeviceUnique()
	{
		EnsureDevice();
		return _unique;
	}

	public async Task<NeteaseLoginResult> LoginWithCookieAsync(string cookieJson, string channel, bool createSession = true)
	{
		if (string.IsNullOrWhiteSpace(cookieJson))
		{
			return new NeteaseLoginResult
			{
				Success = false,
				Message = "会话为空，请重新验证"
			};
		}
		try
		{
			EnsureDevice();
			await EnsureVersionAsync();
			if (!createSession)
			{
				// 只检测模式：uni_sauth 是只读会话校验，不触发 login-otp/authentication-otp。
				// 所有通道都必须真校验一次；此前非 netease 通道直接判成功，等于假检测。
				bool valid = await AuthSessionAsync(cookieJson).ConfigureAwait(false);
				if (!valid)
				{
					return new NeteaseLoginResult
					{
						Success = false,
						Message = "会话校验失败（未建立游戏会话），请重新验证绑定",
						Channel = channel,
						CookieJson = cookieJson
					};
				}
				// 不返回 EntityId/Token：调用方必须继续使用本地已保存的会话字段，
				// 不能把这类探测结果写回账号，避免把另一台电脑的会话状态覆盖掉。
				return new NeteaseLoginResult
				{
					Success = true,
					Message = "会话有效（未建立游戏会话）",
					Channel = channel,
					CookieJson = cookieJson
				};
			}
			var (authOtp, text) = await LoginSessionAsync(cookieJson);
			if (authOtp == null)
			{
				bool risk = IsRiskControlText(text);
				// 文案按真实原因区分：风控拦截≠会话失效，不能一律写"会话已失效"误导用户去重新验证绑定
				string message = risk
					? (text ?? "login-otp 登录环境异常") + "。程序会自动重试；若持续出现，多为当前网络出口被网易风控拦截，建议更换网络环境"
					: "会话已失效，请重新验证：" + text;
				return new NeteaseLoginResult
				{
					Success = false,
					Message = message,
					SessionExpired = !risk,
					RiskControl = risk,
					FailureStage = "login-otp",
					FailureStatus = text ?? ""
				};
			}
			if (!string.Equals(channel, "netease", StringComparison.Ordinal))
			{
				// 2026-11-07 修复：此前 fire-and-forget，调用方 using 结束即 Dispose HttpClient，
				// uni_sauth 请求 2ms 内被取消（TaskCanceledException）。改为 await；结果不影响本流程。
				await AuthSessionAsync(cookieJson).ConfigureAwait(false);
			}
			return new NeteaseLoginResult
			{
				Success = true,
				Message = "已用保存的会话自动登录",
				EntityId = authOtp.EntityId,
				Token = authOtp.Token,
				Channel = channel
			};
		}
		catch (Exception ex)
		{
			return new NeteaseLoginResult
			{
				Success = false,
				Message = "自动登录异常：" + ex.Message
			};
		}
	}

	/// <summary>
	/// 登录链路 UA：拟真官方启动器（WPFLauncher/真实版本号）。0.0.0.0 是明显非官方特征，
	/// 网易登录环境风控（login abnormally）可能参考 UA 一致性。
	/// </summary>
	private string LauncherUserAgent => "WPFLauncher/" + (_gameVersion ?? "0.0.0.0");

	private async Task<bool> AuthSessionAsync(string cookieJson)
	{
		// 2026-12-12：改用 Force（不受 DebugMode 门控），并记录响应正文片段，
		// 便于直接判断「会话真的失效」还是「成功码不是 200 导致误判」。
		LogHelper.Force("[网易校验] uni_sauth 请求体: " + cookieJson.Length + "B");
		try
		{
			using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, "https://mgbsdk.matrix.netease.com/x19/sdk/uni_sauth");
			request.Headers.TryAddWithoutValidation("User-Agent", LauncherUserAgent);
			request.Content = new StringContent(cookieJson, Encoding.UTF8, "application/json");
			using HttpResponseMessage response = await _http.SendAsync(request);
			string text = await response.Content.ReadAsStringAsync();
			LogHelper.Force("[网易校验] uni_sauth HTTP " + (int)response.StatusCode
				+ "  响应 " + text.Length + "B: "
				+ (text.Length > 240 ? text.Substring(0, 240) + "..." : text));
			if (!response.IsSuccessStatusCode)
			{
				return false;
			}
			using JsonDocument jsonDocument = JsonDocument.Parse(text);
			if (!jsonDocument.RootElement.TryGetProperty("code", out var value))
			{
				LogHelper.Force("[网易校验] uni_sauth 响应无 code 字段，判为失败");
				return false;
			}
			// 2026-12-12 兼容：网易不同接口/版本的成功码可能是 200 或 0，
			// 也可能是字符串形式。这里统一按「200 或 0」判成功，避免误判。
			int codeNum = -1;
			bool isNum = value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out codeNum);
			bool isStr = value.ValueKind == JsonValueKind.String
				&& int.TryParse(value.GetString(), out codeNum);
			bool ok = (isNum || isStr) && (codeNum == 200 || codeNum == 0);
			if (!ok)
			{
				string sub = jsonDocument.RootElement.TryGetProperty("subcode", out var sc)
					? (" subcode=" + sc.ToString()) : "";
				string status = jsonDocument.RootElement.TryGetProperty("status", out var st)
					? st.ToString() : "";
				LogHelper.Force("[网易校验] uni_sauth 判失败: code="
					+ (isNum || isStr ? codeNum.ToString() : value.ToString()) + sub + " status=" + status);

				// ★ 2026-12-12：参数类错误**不算会话失效**。
				// 实测 {"code":400,"subcode":1,"status":"invalid param: client_login_sn"}：
				// uni_sauth 要求 client_login_sn（客户端登录序列号）而我们没有这个字段，
				// 这是**我们请求构造缺参**，不是用户的会话过期。
				// 若据此把会话判失效，会连锁导致：
				//   · 认证链路每轮都打「保存的会话检测失败，建立新会话继续」（浪费一次 login-otp）
				//   · 更新客户端页「已绑定账号全部试过，均未获取到最新地址」
				// 现在：参数类错误按「未知」处理 —— 返回 true（不阻断），
				// 真正的会话有效性由后续 login-otp / user-item-download-v2 的 code=10/22 判定。
				bool isParamError = codeNum == 400
					&& (status.IndexOf("invalid param", StringComparison.OrdinalIgnoreCase) >= 0
						|| status.IndexOf("client_login_sn", StringComparison.OrdinalIgnoreCase) >= 0);
				if (isParamError)
				{
					LogHelper.Force("[网易校验] uni_sauth 缺 client_login_sn（请求构造差异，非会话失效），不判失效、继续走真实登录");
					return true;
				}
			}
			return ok;
		}
		catch (Exception ex)
		{
			LogHelper.Force("[网易校验] uni_sauth 异常: " + ex.GetType().Name + ": " + ex.Message);
			return false;
		}
	}

	public async Task<NeteaseLoginResult> LoginWithSmsCodeAsync(string phone, string smsCode, bool createSession = true)
	{
		if (string.IsNullOrWhiteSpace(phone) || string.IsNullOrWhiteSpace(smsCode))
		{
			return new NeteaseLoginResult
			{
				Success = false,
				Message = "手机号或验证码不能为空"
			};
		}
		phone = phone.Trim();
		smsCode = smsCode.Trim();
		try
		{
			EnsureDevice();
			await EnsureVersionAsync();
			EntitySmsTicket entitySmsTicket = await VerifySmsCodeAsync(phone, smsCode);
			if (entitySmsTicket == null || string.IsNullOrWhiteSpace(entitySmsTicket.Ticket))
			{
				return new NeteaseLoginResult
				{
					Success = false,
					Message = "验证码校验失败，请检查后重试"
				};
			}
			MpayUser user = await FinishSmsCodeAsync(phone, entitySmsTicket.Ticket);
			if (user == null)
			{
				return new NeteaseLoginResult
				{
					Success = false,
					Message = "验证码登录失败，请重试"
				};
			}
			string cookie = GenerateCookie(user, _deviceId);
			if (!createSession)
			{
				return new NeteaseLoginResult
				{
					Success = true,
					Nickname = user.Nickname,
					Channel = "netease-mobile",
					CookieJson = cookie,
					Message = "手机号校验通过（未建立游戏会话）"
				};
			}
			(AuthOtp, string) tuple = await LoginSessionAsync(cookie);
			AuthOtp item = tuple.Item1;
			string item2 = tuple.Item2;
			NeteaseLoginResult neteaseLoginResult = new NeteaseLoginResult
			{
				Success = true,
				Nickname = user.Nickname,
				Channel = "netease-mobile",
				CookieJson = cookie
			};
			if (item != null)
			{
				neteaseLoginResult.EntityId = item.EntityId;
				neteaseLoginResult.Token = item.Token;
				neteaseLoginResult.Message = "手机号验证码登录成功";
			}
			else
			{
				neteaseLoginResult.Message = "账号校验通过，但游戏会话获取失败：" + item2;
				neteaseLoginResult.RiskControl = IsRiskControlText(item2);
				neteaseLoginResult.SessionExpired = IsSessionExpiredText(item2);
				neteaseLoginResult.FailureStatus = item2 ?? "";
				neteaseLoginResult.FailureStage = "login-otp";
			}
			return neteaseLoginResult;
		}
		catch (Exception ex)
		{
			return new NeteaseLoginResult
			{
				Success = false,
				Message = "手机号登录异常：" + ex.Message
			};
		}
	}

	/// <summary>
	/// 短信上行验证（code=1373, need_code=false）通过后的免验证码直登：
	/// get_sms 返回 ticket → finish 换用户 → 生成 Cookie → 建立游戏会话。
	/// </summary>
	public async Task<NeteaseLoginResult> LoginWithSmsTicketAsync(string phone, string ticket, bool createSession = true)
	{
		phone = (phone ?? "").Trim();
		ticket = (ticket ?? "").Trim();
		try
		{
			EnsureDevice();
			await EnsureVersionAsync();
			LogHelper.Log("[smsup] 上行验证直登: finish 请求（ticket 长度=" + ticket.Length + "）");
			MpayUser user = await FinishSmsCodeAsync(phone, ticket);
			if (user == null)
			{
				return new NeteaseLoginResult
				{
					Success = false,
					Message = "短信上行验证登录失败（finish 未通过），请重试"
				};
			}
			string cookie = GenerateCookie(user, _deviceId);
			if (!createSession)
			{
				return new NeteaseLoginResult
				{
					Success = true,
					Nickname = user.Nickname,
					Channel = "netease-mobile",
					CookieJson = cookie,
					Message = "短信上行验证通过（未建立游戏会话）"
				};
			}
			(AuthOtp, string) tuple = await LoginSessionAsync(cookie);
			AuthOtp item = tuple.Item1;
			string item2 = tuple.Item2;
			NeteaseLoginResult neteaseLoginResult = new NeteaseLoginResult
			{
				Success = true,
				Nickname = user.Nickname,
				Channel = "netease-mobile",
				CookieJson = cookie
			};
			if (item != null)
			{
				neteaseLoginResult.EntityId = item.EntityId;
				neteaseLoginResult.Token = item.Token;
				neteaseLoginResult.Message = "短信上行验证登录成功";
			}
			else
			{
				neteaseLoginResult.Message = "账号校验通过，但游戏会话获取失败：" + item2;
				neteaseLoginResult.RiskControl = IsRiskControlText(item2);
				neteaseLoginResult.SessionExpired = IsSessionExpiredText(item2);
				neteaseLoginResult.FailureStatus = item2 ?? "";
				neteaseLoginResult.FailureStage = "login-otp";
			}
			return neteaseLoginResult;
		}
		catch (Exception ex)
		{
			return new NeteaseLoginResult
			{
				Success = false,
				Message = "短信上行验证登录异常：" + ex.Message
			};
		}
	}

	/// <summary>
	/// 上行短信验证确认（WPFLauncher_Hook 协议还原）：verify_sms 免验证码调用，
	/// 关键是 up_content 必须传 reply_sms.content（如"手机登录"）——网易按此匹配用户发出的上行短信。
	/// 通过则返回 ticket。失败返回 null（响应原文入日志）。
	/// </summary>
	public async Task<(string? Ticket, string Raw)> TrySmsUpConfirmAsync(string phone, string upContent)
	{
		try
		{
			EnsureDevice();
			Dictionary<string, string> dictionary = BuildBaseParams();
			dictionary["device_id"] = _deviceId;
			dictionary["mobile"] = phone.Trim();
			dictionary["smscode"] = "";
			dictionary["up_content"] = upContent ?? "";
			using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, "https://service.mkey.163.com/mpay/api/users/login/mobile/verify_sms");
			request.Content = new StringContent(NetShared.FormUrlEncode(dictionary), Encoding.UTF8, "application/x-www-form-urlencoded");
			using HttpResponseMessage response = await _http.SendAsync(request);
			string body = await response.Content.ReadAsStringAsync();
			LogHelper.Log("[smsup] verify_sms 上行确认: HTTP " + (int)response.StatusCode + " up_content=" + (upContent ?? "") + " 响应原文: " + body);
			if (!response.IsSuccessStatusCode)
			{
				return (Ticket: null, Raw: body);
			}
			try
			{
				using JsonDocument doc = JsonDocument.Parse(body);
				if (doc.RootElement.TryGetProperty("ticket", out JsonElement tk) && tk.ValueKind == JsonValueKind.String)
				{
					string? ticket = tk.GetString();
					if (!string.IsNullOrWhiteSpace(ticket))
					{
						LogHelper.Log("[smsup] verify_sms 确认返回 ticket（上行验证通过，免验证码直登）");
						return (Ticket: ticket, Raw: body);
					}
				}
			}
			catch
			{
			}
			return (Ticket: null, Raw: body);
		}
		catch (Exception ex)
		{
			LogHelper.Log("[smsup] verify_sms 确认异常: " + ex.Message);
			return (Ticket: null, Raw: "");
		}
	}

	/// <summary>短信上行验证信息（mkey code=1373）：网易要求用本机号向指定号码发送特定内容的短信来完成验证。</summary>
	public sealed class SmsUpVerifyInfo
	{
		public int Code;

		/// <summary>网易返回的完整 reason（目标号码通常写在这里，如"请向 10690xxx 发送短信 'xxx' 进行验证"）。</summary>
		public string Reason = "";

		public string Content = "";

		public string Tips = "";

		public string? VerifyUrl;

		/// <summary>reply_sms 对象里的全部字段（不猜字段名，完整展示，保证目标号码/内容不遗漏）。</summary>
		public Dictionary<string, string> ReplyFields = new Dictionary<string, string>();

		/// <summary>给用户看的完整指引文本（全文含号码与内容，供复制）。</summary>
		public string Guide
		{
			get
			{
				StringBuilder sb = new StringBuilder();
				sb.Append("网易要求短信上行验证。");
				if (!string.IsNullOrWhiteSpace(Reason))
				{
					sb.Append("\n网易说明：").Append(Reason);
				}
				foreach (KeyValuePair<string, string> kv in ReplyFields)
				{
					sb.Append("\n[").Append(kv.Key).Append("] ").Append(kv.Value);
				}
				sb.Append("\n\n操作：用本机手机号按上面给的号码/内容发送一条短信（普通短信，发给指定号码），发完回到程序点「我已发送，继续登录」。");
				return sb.ToString();
			}
		}
	}

	public async Task<(bool Ok, string Message, string? VerifyUrl, SmsUpVerifyInfo? SmsUp, string? DirectTicket)> SendSmsCodeAsync(string phone)
	{
		if (string.IsNullOrWhiteSpace(phone))
		{
			return (Ok: false, Message: "手机号不能为空", VerifyUrl: null, SmsUp: null, DirectTicket: null);
		}
		phone = phone.Trim();
		try
		{
			EnsureDevice();
			await EnsureVersionAsync();
			Dictionary<string, string> dictionary = BuildBaseParams();
			dictionary["device_id"] = _deviceId;
			dictionary["mobile"] = phone;
			LogHelper.Log("[smsup] get_sms 请求: phone=" + phone.Substring(0, 3) + "****" + phone.Substring(Math.Min(7, phone.Length)) + ", device_id=" + _deviceId);
			using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, "https://service.mkey.163.com/mpay/api/users/login/mobile/get_sms");
			request.Content = new StringContent(NetShared.FormUrlEncode(dictionary), Encoding.UTF8, "application/x-www-form-urlencoded");
			using HttpResponseMessage response = await _http.SendAsync(request);
			string body = await response.Content.ReadAsStringAsync();
			// 完整响应原文入日志（调试模式）：分析上行验证要求/字段全靠它
			LogHelper.Log("[smsup] get_sms HTTP " + (int)response.StatusCode + " 响应原文: " + body);
			if (response.IsSuccessStatusCode)
			{
				// 上行短信验证（code=1373, need_code=false）通过后：get_sms 直接返回 ticket（免验证码）。
				// 解析 200 响应体，带 ticket 就交给调用方自动 finish 登录 —— 这是"发了短信没反应"的关键缺失环节。
				string? directTicket = null;
				try
				{
					using JsonDocument doc = JsonDocument.Parse(body);
					if (doc.RootElement.TryGetProperty("ticket", out JsonElement tk) && tk.ValueKind == JsonValueKind.String)
					{
						directTicket = tk.GetString();
					}
				}
				catch
				{
				}
				if (!string.IsNullOrWhiteSpace(directTicket))
				{
					LogHelper.Log("[smsup] get_sms 返回 ticket（上行验证已通过，免验证码直登）: ticket 长度=" + directTicket.Length);
					return (Ok: true, Message: "短信上行验证已通过，正在自动完成登录…", VerifyUrl: null, SmsUp: null, DirectTicket: directTicket);
				}
				return (Ok: true, Message: "验证码已发送，请查收短信", VerifyUrl: null, SmsUp: null, DirectTicket: null);
			}
			// 解析失败响应：code / reason / verify_url / reply_sms（短信上行验证，code=1373）
			string? verifyUrl = null;
			string reason = "";
			int code = -1;
			SmsUpVerifyInfo? smsUp = null;
			try
			{
				using JsonDocument doc = JsonDocument.Parse(body);
				JsonElement root = doc.RootElement;
				if (root.TryGetProperty("verify_url", out JsonElement vu) && vu.ValueKind == JsonValueKind.String)
				{
					verifyUrl = vu.GetString();
				}
				if (root.TryGetProperty("code", out JsonElement cd))
				{
					code = (cd.ValueKind == JsonValueKind.Number) ? cd.GetInt32() : ((cd.ValueKind == JsonValueKind.String && int.TryParse(cd.GetString(), out int c)) ? c : -1);
				}
				if (root.TryGetProperty("reason", out JsonElement rs) && rs.ValueKind == JsonValueKind.String)
				{
					reason = rs.GetString() ?? "";
				}
				if (root.TryGetProperty("reply_sms", out JsonElement reply) && reply.ValueKind == JsonValueKind.Object)
				{
					smsUp = new SmsUpVerifyInfo
					{
						Code = code,
						Reason = reason,
						Content = ((reply.TryGetProperty("content", out JsonElement ct) && ct.ValueKind == JsonValueKind.String) ? ct.GetString() ?? "" : ""),
						Tips = ((reply.TryGetProperty("tips", out JsonElement tp) && tp.ValueKind == JsonValueKind.String) ? tp.GetString() ?? "" : ""),
						VerifyUrl = verifyUrl
					};
					if (reply.TryGetProperty("verify_url", out JsonElement ruv) && ruv.ValueKind == JsonValueKind.String)
					{
						smsUp.VerifyUrl = ruv.GetString();
					}
					// reply_sms 全部字段都收进来（号码/内容/开关等，不漏）
					foreach (JsonProperty prop in reply.EnumerateObject())
					{
						string val = prop.Value.ValueKind switch
						{
							JsonValueKind.String => prop.Value.GetString() ?? "",
							JsonValueKind.Number => prop.Value.GetRawText(),
							JsonValueKind.True => "true",
							JsonValueKind.False => "false",
							_ => ""
						};
						if (!string.IsNullOrWhiteSpace(val))
						{
							smsUp.ReplyFields[prop.Name] = val;
						}
					}
					// reason 里通常写了目标号码与要发的原文，原样保留
					if (!string.IsNullOrWhiteSpace(reason))
					{
						smsUp.ReplyFields["reason"] = reason;
					}
				}
				LogHelper.Log("[smsup] 解析结果: code=" + code + ", reason=" + reason + ", verifyUrl=" + (verifyUrl ?? "(无)") + ", reply_sms=" + ((smsUp == null) ? "(无)" : string.Join(";", smsUp.ReplyFields.Select((KeyValuePair<string, string> kv) => kv.Key + "=" + kv.Value))));
			}
			catch (Exception parseEx)
			{
				LogHelper.Log("[smsup] 响应 JSON 解析失败: " + parseEx.Message);
			}
			string message;
			if (smsUp != null)
			{
				message = "需要短信上行验证：" + (string.IsNullOrWhiteSpace(reason) ? "请按指引用本机号向指定号码发送短信" : reason);
			}
			else if (!string.IsNullOrWhiteSpace(reason))
			{
				message = "验证码发送失败：" + reason + ((code > 0) ? ("（code=" + code + "）") : "");
			}
			else
			{
				message = "验证码发送失败：" + FriendlyError(body);
			}
			return (Ok: false, Message: message, VerifyUrl: verifyUrl, SmsUp: smsUp, DirectTicket: null);
		}
		catch (Exception ex)
		{
			return (Ok: false, Message: "发送验证码异常：" + ex.Message, VerifyUrl: null, SmsUp: null, DirectTicket: null);
		}
	}

	private async Task<EntitySmsTicket?> VerifySmsCodeAsync(string phone, string smsCode)
	{
		Dictionary<string, string> dictionary = BuildBaseParams();
		dictionary["device_id"] = _deviceId;
		dictionary["mobile"] = phone;
		dictionary["smscode"] = smsCode;
		dictionary["up_content"] = "";
		using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, "https://service.mkey.163.com/mpay/api/users/login/mobile/verify_sms");
		request.Content = new StringContent(NetShared.FormUrlEncode(dictionary), Encoding.UTF8, "application/x-www-form-urlencoded");
		using HttpResponseMessage response = await _http.SendAsync(request);
		string json = await response.Content.ReadAsStringAsync();
		if (!response.IsSuccessStatusCode)
		{
			return null;
		}
		return JsonSerializer.Deserialize<EntitySmsTicket>(json);
	}

	private async Task<MpayUser?> FinishSmsCodeAsync(string phone, string ticket)
	{
		string text = Convert.ToBase64String(Encoding.UTF8.GetBytes(phone));
		Dictionary<string, string> dictionary = BuildBaseParams();
		dictionary["device_id"] = _deviceId;
		dictionary["opt_fields"] = "nickname,avatar,realname_status,mobile_bind_status,mask_related_mobile,related_login_status";
		dictionary["ticket"] = ticket;
		using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, "https://service.mkey.163.com/mpay/api/users/login/mobile/finish?un=" + text);
		request.Content = new StringContent(NetShared.FormUrlEncode(dictionary), Encoding.UTF8, "application/x-www-form-urlencoded");
		using HttpResponseMessage response = await _http.SendAsync(request);
		string json = await response.Content.ReadAsStringAsync();
		if (!response.IsSuccessStatusCode)
		{
			return null;
		}
		return JsonSerializer.Deserialize<MpayUserResponse>(json)?.User;
	}

	private static readonly object _deviceLock = new object();

	private void EnsureDevice()
	{
		if (_unique != null)
		{
			return;
		}
		lock (_deviceLock)
		{
			if (_unique != null)
			{
				return;
			}
			string? guid = SecureStore.Load("x19_guid");
			string? deviceJson = SecureStore.Load("x19_device");
			// 2026-11-07 修复：设备标识必须跨版本稳定。
			// v3.8.0 把内置共享 GUID 持久化到 %LOCALAPPDATA%\MhyUnBox\secure\x19_guid；
			// 8.0.0 曾主动检测并替换该值，导致老用户升级后在网易侧变成「全新设备」，
			// 叠加高频登录一起触发异常登录环境风控。现在只要本地已有值就原样复用。
			if (!string.IsNullOrWhiteSpace(guid) && string.Equals(guid!.Trim(), BuiltinGuid, StringComparison.OrdinalIgnoreCase))
			{
				LogHelper.Log("[网易登录] 复用 v3.8.0 持久化设备号（跨版本保持稳定，不生成新设备指纹）");
			}
			// 仅全新安装（无任何记录）才生成按安装唯一的设备号，避免所有新用户共用同一标识。
			if (string.IsNullOrWhiteSpace(guid))
			{
				guid = Guid.NewGuid().ToString("N");
				SecureStore.Save("x19_guid", guid);
				LogHelper.Log("[网易登录] 首次运行，已生成本机唯一设备号，长度=" + guid.Length);
			}
			if (string.IsNullOrWhiteSpace(deviceJson))
			{
				deviceJson = BuiltinDeviceJson;
				SecureStore.Save("x19_device", deviceJson);
				LogHelper.Log("[网易登录] 未找到设备密钥，使用内置兼容设备（该标识无法按安装隔离，仅用于密码加密）");
			}
			_unique = guid!.Trim();
			using JsonDocument jsonDocument = JsonDocument.Parse(deviceJson);
			JsonElement property = jsonDocument.RootElement.GetProperty("device");
			_deviceId = property.GetProperty("id").GetString();
			string text3 = property.GetProperty("key").GetString();
			_deviceKey = NeteaseCipher.HexToBytes(text3 ?? "") ?? throw new InvalidOperationException("device.key 解析失败");
			EnsureFingerprint();
		}
	}

	/// <summary>
	/// authentication-otp 里的 udid / mac_addr / disk 必须是稳定值。
	/// 旧实现每次登录都随机生成，连续保活时同一账号的设备指纹几分钟变一次，是触发 login abnormally 的高危因素。
	/// </summary>
	private void EnsureFingerprint()
	{
		if (!string.IsNullOrWhiteSpace(_udid) && !string.IsNullOrWhiteSpace(_macAddr) && !string.IsNullOrWhiteSpace(_diskId))
		{
			return;
		}
		lock (_deviceLock)
		{
			if (!string.IsNullOrWhiteSpace(_udid) && !string.IsNullOrWhiteSpace(_macAddr) && !string.IsNullOrWhiteSpace(_diskId))
			{
				return;
			}
			Fingerprint? fingerprint = null;
			string? text = SecureStore.Load("x19_fp");
			if (!string.IsNullOrWhiteSpace(text))
			{
				try
				{
					fingerprint = JsonSerializer.Deserialize<Fingerprint>(text);
				}
				catch
				{
				}
			}
			if (fingerprint == null || string.IsNullOrWhiteSpace(fingerprint.Udid) || string.IsNullOrWhiteSpace(fingerprint.Mac) || string.IsNullOrWhiteSpace(fingerprint.Disk))
			{
				fingerprint = new Fingerprint
				{
					Udid = "0000000000000000" + NeteaseCipher.RandomHex(8),
					Mac = RandomMac(),
					Disk = NeteaseCipher.RandomHex(8)
				};
				SecureStore.Save("x19_fp", JsonSerializer.Serialize(fingerprint, Relaxed));
				LogHelper.Log("[网易登录] 已生成本机稳定设备指纹（udid/mac/disk），后续登录不再每次变化");
			}
			_udid = fingerprint.Udid;
			_macAddr = fingerprint.Mac;
			_diskId = fingerprint.Disk;
		}
	}

	private sealed class Fingerprint
	{
		[JsonPropertyName("udid")]
		public string Udid { get; set; } = "";

		[JsonPropertyName("mac")]
		public string Mac { get; set; } = "";

		[JsonPropertyName("disk")]
		public string Disk { get; set; } = "";
	}

	private async Task EnsureVersionAsync()
	{
		if (_gameVersion != null)
		{
			return;
		}
		lock (_versionLock)
		{
			_gameVersion = _cachedVersion;
		}
		if (_gameVersion == null)
		{
			// 旧版 7.5.0 原样：只从 patchlist 取最新版本，失败回落 2.4.1。
			string text = await FetchLatestVersionAsync();
			lock (_versionLock)
			{
				_cachedVersion = text;
				_gameVersion = text;
			}
		}
	}

	private async Task<string> FetchLatestVersionAsync()
	{
		try
		{
			string text = await _http.GetStringAsync("https://x19.update.netease.com/pl/x19_java_patchlist");
			int num = text.LastIndexOf(',');
			if (num <= 0)
			{
				return "2.4.1";
			}
			using JsonDocument jsonDocument = JsonDocument.Parse("{" + text.Substring(0, num) + "}");
			return (jsonDocument.RootElement.EnumerateObject().LastOrDefault().Value.ValueKind == JsonValueKind.Undefined) ? "2.4.1" : jsonDocument.RootElement.EnumerateObject().Last().Name;
		}
		catch
		{
			return "2.4.1";
		}
	}

	private async Task<(MpayUser? User, string? VerifyUrl, string? Error)> LoginEmailAsync(string email, string password)
	{
		string value = Convert.ToHexString(NeteaseCipher.MpayEncrypt(JsonSerializer.Serialize(new EntityUsersParameters
		{
			Password = NeteaseCipher.Md5HexLower(password),
			Unique = _unique,
			Username = email
		}, Relaxed), _deviceKey)).ToLowerInvariant();
		Dictionary<string, string> dictionary = BuildBaseParams();
		dictionary["opt_fields"] = "nickname,avatar,realname_status,mobile_bind_status,mask_related_mobile,related_login_status";
		dictionary["params"] = value;
		dictionary["un"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(email));
		using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, $"{"https://service.mkey.163.com"}/mpay/games/{"aecfrxodyqaaaajp-g-x19"}/devices/{_deviceId}/users");
		request.Content = new StringContent(NetShared.FormUrlEncode(dictionary), Encoding.UTF8, "application/x-www-form-urlencoded");
		using HttpResponseMessage response = await _http.SendAsync(request);
		string text = await response.Content.ReadAsStringAsync();
		if (!response.IsSuccessStatusCode)
		{
			try
			{
				VerifyInfo verifyInfo = JsonSerializer.Deserialize<VerifyInfo>(text);
				if (verifyInfo != null && verifyInfo.Code == 1351)
				{
					return (User: null, VerifyUrl: verifyInfo.VerifyUrl, Error: verifyInfo.Reason);
				}
				if (verifyInfo != null && !string.IsNullOrWhiteSpace(verifyInfo.Message))
				{
					return (User: null, VerifyUrl: null, Error: verifyInfo.Message);
				}
			}
			catch
			{
			}
			return (User: null, VerifyUrl: null, Error: text);
		}
		return (User: JsonSerializer.Deserialize<MpayUserResponse>(text)?.User, VerifyUrl: null, Error: null);
	}

	private string GenerateCookie(MpayUser user, string deviceId)
	{
		EnsureFingerprint();
		return JsonSerializer.Serialize(new EntityX19Cookie
		{
			SdkUid = user.Id,
			SessionId = user.Token,
			Udid = _udid ?? "",
			DeviceId = deviceId
		}, Relaxed);
	}

	private async Task<(AuthOtp? Otp, string? Error)> LoginSessionAsync(string cookieJson)
	{
		bool entered = false;
		try
		{
			entered = await SessionGate.WaitAsync(TimeSpan.FromSeconds(60.0)).ConfigureAwait(continueOnCapturedContext: false);
			if (!entered)
			{
				return (Otp: null, Error: "login-otp 排队超时（本机登录请求过于频繁）");
			}
			double elapsedMs = (DateTime.UtcNow - _lastSessionRequestUtc).TotalMilliseconds;
			if (elapsedMs < (double)MinSessionIntervalMs)
			{
				int waitMs = Math.Max(0, MinSessionIntervalMs - (int)elapsedMs);
				if (waitMs > 0)
				{
					await Task.Delay(waitMs).ConfigureAwait(continueOnCapturedContext: false);
				}
			}
			return await LoginSessionCoreAsync(cookieJson).ConfigureAwait(continueOnCapturedContext: false);
		}
		catch (Exception ex)
		{
			LogHelper.Log("[网易登录] login-otp 流程异常: " + ex.Message);
			return (Otp: null, Error: "login-otp 流程异常：" + ex.Message);
		}
		finally
		{
			if (entered)
			{
				_lastSessionRequestUtc = DateTime.UtcNow;
				SessionGate.Release();
			}
		}
	}

	private async Task<(AuthOtp? Otp, string? Error)> LoginSessionCoreAsync(string cookieJson)
	{
		LogCookieShape(cookieJson);
		string content = JsonSerializer.Serialize(new
		{
			sauth_json = cookieJson
		}, Relaxed);
		// login-otp 接入点尝试：域名优先，最多再试 1 个解析 IP；命中网关按环境拒绝后立即停止（见下方修复注释）
		EntityWrap<JsonElement?>? entityWrap = null;
		string status = "";
		int code = -1;
		string text = "";
		string? coreEndpoint = null;
		int triedEndpoints = 0;
		// 2026-11-07 修复：限制单次会话的接入点数，且命中网关环境拒绝（code=32 / login abnormally）
		// 时立即停止，不再逐 IP 换点重试。实证日志：0.14 秒内两次 login-otp 打到域名 + 124.160.141.131，
		// 是网易判定「异常登录环境」的直接诱因；拒绝后继续换点只会自我强化风控。
		int maxEndpoints = Math.Min(GetCoreEndpoints().Count, MaxCoreEndpoints);
		bool gatewayRejected = false;
		foreach (string endpoint in GetCoreEndpoints())
		{
			if (triedEndpoints >= maxEndpoints)
			{
				break;
			}
			triedEndpoints++;
			try
			{
				using HttpRequestMessage req1 = new HttpRequestMessage(HttpMethod.Post, endpoint + "/login-otp");
				req1.Headers.TryAddWithoutValidation("User-Agent", LauncherUserAgent);
				req1.Content = new StringContent(content, Encoding.UTF8, "application/json");
				using HttpResponseMessage resp1 = await _http.SendAsync(req1);
				text = await resp1.Content.ReadAsStringAsync();
				try
				{
					entityWrap = JsonSerializer.Deserialize<EntityWrap<JsonElement?>>(text);
				}
				catch (Exception ex2)
				{
					LogHelper.Log($"[网易登录] login-otp 响应解析失败: HTTP {(int)resp1.StatusCode}, {text.Length}B, {ex2.Message}");
				}
				status = ExtractEntityStatus(entityWrap);
				code = entityWrap?.Code ?? -1;
				LogHelper.Log($"[网易登录] login-otp[{triedEndpoints}/{maxEndpoints}] {endpoint}: HTTP {(int)resp1.StatusCode}, 响应 {text.Length}B, code={code}, status={Safe(status)}, message={Safe(entityWrap?.Message)}");
				LogHelper.RiskAudit($"login-otp endpoint={endpoint} http={(int)resp1.StatusCode} code={code} status={Safe(status)} message={Safe(entityWrap?.Message)} bytes={text.Length}");
				if (entityWrap != null && entityWrap.Code == 0 && entityWrap.Data.HasValue && entityWrap.Data.Value.ValueKind == JsonValueKind.Object)
				{
					coreEndpoint = endpoint;
					break;
				}
				// 网关拒绝：仅记录并停止换点，不再登记冷静期/暂停自动链路（2026-11-11）。
				if (IsGatewayReject(code, status, entityWrap?.Message))
				{
					gatewayRejected = true;
					LogHelper.Force($"[网易登录] login-otp 命中网关拒绝 code={code} status={Safe(status)}，仅记录并停止换点重试");
					break;
				}
				// 其它业务错误（如 Cookie 无效）也不换点：单端点失败即返回，由上层按类型处理。
				break;
			}
			catch (Exception sendEx)
			{
				LogHelper.Log($"[网易登录] login-otp[{triedEndpoints}] {endpoint} 网络失败: {sendEx.GetType().Name}: {sendEx.Message}");
				LogHelper.RiskAudit($"login-otp endpoint={endpoint} network-error={sendEx.GetType().Name}");
				break;
			}
		}
		if (coreEndpoint == null)
		{
			string err = gatewayRejected
				? "login-otp 登录环境异常（网易按环境拒绝，code=" + code + "）：已进入冷静期，请稍后再试或更换网络环境"
				: BuildSessionError("login-otp", status, entityWrap?.Message, code);
			return (Otp: null, Error: err);
		}
		LoginOtp? loginOtp = null;
		try
		{
			loginOtp = JsonSerializer.Deserialize<LoginOtp>(entityWrap.Data.Value.GetRawText());
		}
		catch
		{
		}
		if (loginOtp == null || string.IsNullOrWhiteSpace(loginOtp.OtpToken))
		{
			return (Otp: null, Error: BuildSessionError("login-otp", status, "otp_token 为空", code));
		}
		LogHelper.Log($"[网易登录] login-otp 成功: aid={loginOtp.Aid}, otp_token长度={loginOtp.OtpToken.Length}");
		EnsureFingerprint();
		EntityAuthenticationDetail value = new EntityAuthenticationDetail
		{
			Udid = _udid ?? "",
			MacAddr = _macAddr ?? RandomMac(),
			AppVersion = _gameVersion,
			PayChannel = "netease",
			Disk = _diskId ?? ""
		};
		EntityAuthenticationData value2 = new EntityAuthenticationData
		{
			SaData = JsonSerializer.Serialize(value, Relaxed),
			AuthJson = cookieJson,
			Version = new EntityAuthenticationVersion
			{
				Version = _gameVersion
			},
			Aid = loginOtp.Aid.ToString(),
			OtpToken = loginOtp.OtpToken,
			LockTime = 0
		};
		byte[] content2 = NeteaseCipher.HttpEncrypt(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value2, Relaxed)));
		// authentication-otp 用与 login-otp 成功的同一接入点（避免跨节点会话状态不一致）
		using HttpRequestMessage req2 = new HttpRequestMessage(HttpMethod.Post, coreEndpoint + "/authentication-otp");
		req2.Content = new ByteArrayContent(content2);
		using HttpResponseMessage resp2 = await _http.SendAsync(req2);
		byte[] raw2 = await resp2.Content.ReadAsByteArrayAsync();
		byte[]? array = NeteaseCipher.HttpDecrypt(raw2);
		if (array == null)
		{
			LogHelper.Log($"[网易登录] authentication-otp: HTTP {(int)resp2.StatusCode}, 响应 {raw2.Length}B, 解密失败");
			return (Otp: null, Error: "authentication-otp 响应无法解密（HTTP " + (int)resp2.StatusCode + "）");
		}
		EntityWrap<AuthOtp>? entityWrap2 = null;
		try
		{
			entityWrap2 = JsonSerializer.Deserialize<EntityWrap<AuthOtp>>(Encoding.UTF8.GetString(array));
		}
		catch
		{
		}
		int code2 = entityWrap2?.Code ?? -1;
		LogHelper.Log($"[网易登录] authentication-otp: HTTP {(int)resp2.StatusCode}, 解密后 {array.Length}B, code={code2}, message={Safe(entityWrap2?.Message)}, 有会话字段={entityWrap2?.Data != null}");
		if (entityWrap2 == null || entityWrap2.Code != 0 || entityWrap2.Data == null)
		{
			return (Otp: null, Error: BuildSessionError("authentication-otp", "", entityWrap2?.Message, code2));
		}
		if (string.IsNullOrWhiteSpace(entityWrap2.Data.EntityId) || string.IsNullOrWhiteSpace(entityWrap2.Data.Token))
		{
			return (Otp: null, Error: "authentication-otp 返回空会话字段");
		}
		// 会话建立成功即说明网易已放行，解除风控冷静期；审计日志只记非敏感字段。
		RiskNotice.Clear();
		LogHelper.RiskAudit($"authentication-otp ok endpoint={coreEndpoint} code={code2}");
		return (Otp: entityWrap2.Data, Error: null);
	}

	private static string ExtractEntityStatus(EntityWrap<JsonElement?>? wrap)
	{
		if (wrap != null && wrap.Data.HasValue && wrap.Data.Value.ValueKind == JsonValueKind.Object)
		{
			try
			{
				if (wrap.Data.Value.TryGetProperty("status", out var value) && value.ValueKind == JsonValueKind.String)
				{
					string text = value.GetString() ?? "";
					if (!string.IsNullOrWhiteSpace(text) && !string.Equals(text, "success", StringComparison.OrdinalIgnoreCase))
					{
						return text;
					}
				}
			}
			catch
			{
			}
		}
		if (!string.IsNullOrWhiteSpace(wrap?.Message))
		{
			return wrap.Message;
		}
		if (wrap != null && wrap.Code != 0)
		{
			return "code=" + wrap.Code;
		}
		return "空响应";
	}

	private static string BuildSessionError(string stage, string? status, string? message, int code)
	{
		string detail = (!string.IsNullOrWhiteSpace(status) ? status : message);
		if (string.IsNullOrWhiteSpace(detail))
		{
			detail = ((code != 0) ? ("code=" + code) : "空响应");
		}
		// code=32 是网关按环境拒绝的伪装回执（"服务器维护中 / token expired"），
		// 必须归类为风控而非会话失效，否则会被当成「会话已失效」触发账密重登，形成登录风暴。
		if (code == 32 || IsRiskControlText(detail))
		{
			return stage + " 登录环境异常（" + detail + ((code != 0) ? (", code=" + code) : "") + "）";
		}
		if (IsSessionExpiredText(detail))
		{
			return stage + " 会话失效（" + detail + "）";
		}
		return stage + " 失败（" + detail + ((code != 0) ? (", code=" + code) : "") + "）";
	}

	private static string Safe(string? text)
	{
		if (string.IsNullOrWhiteSpace(text))
		{
			return "<空>";
		}
		string text2 = text.Replace('\r', ' ').Replace('\n', ' ');
		return (text2.Length > 160) ? (text2.Substring(0, 160) + "...") : text2;
	}

	private static void LogCookieShape(string cookieJson)
	{
		try
		{
			using JsonDocument jsonDocument = JsonDocument.Parse(cookieJson);
			JsonElement root = jsonDocument.RootElement;
			string Get(string name)
			{
				if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String)
				{
					return value.GetString() ?? "";
				}
				return "";
			}
			LogHelper.Log("[网易登录] 会话材料: gameid=" + Safe(Get("gameid")) + " login_channel=" + Safe(Get("login_channel")) + " sdk_ver=" + Safe(Get("sdk_version")) + " sdkuid=" + SecretRedaction.Fingerprint(Get("sdkuid")) + " sessionid=" + SecretRedaction.Fingerprint(Get("sessionid")) + " udid=" + SecretRedaction.Fingerprint(Get("udid")) + " deviceid=" + SecretRedaction.Fingerprint(Get("deviceid")));
		}
		catch (Exception ex)
		{
			LogHelper.Log("[网易登录] 会话材料解析失败: " + ex.Message);
		}
	}

	/// <summary>网易风控/登录环境异常（login abnormally 等）：这种失败重试越快越糟，应进入冷静期。</summary>
	public static bool IsRiskControlText(string? text)
	{
		if (string.IsNullOrWhiteSpace(text))
		{
			return false;
		}
		string text2 = text.ToLowerInvariant();
		return text2.Contains("login abnormally")
			|| text2.Contains("loginabnormally")
			|| text2.Contains("login abnormal")
			|| text2.Contains("abnormal login")
			|| text2.Contains("risk control")
			|| text.Contains("登录环境异常")
			|| text.Contains("环境异常")
			|| text.Contains("登录行为异常")
			|| text.Contains("账号异常")
			|| text.Contains("风控")
			|| text.Contains("操作频繁")
			|| text.Contains("登录频繁")
			|| text.Contains("too frequent");
	}

	/// <summary>确定性会话失效（auth fail / token expired 等）：可以立即换一张新会话。</summary>
	public static bool IsSessionExpiredText(string? text)
	{
		if (string.IsNullOrWhiteSpace(text))
		{
			return false;
		}
		string text2 = text.ToLowerInvariant();
		return text2.Contains("auth fail")
			|| text2.Contains("token expired")
			|| text.Contains("token 过期")
			|| text.Contains("会话已失效")
			|| text.Contains("会话为空")
			|| text.Contains("会话校验失败")
			|| text.Contains("会话超时")
			|| text.Contains("未登录")
			|| text.Contains("登录已失效");
	}

	private static string FriendlyError(string? error)
	{
		if (string.IsNullOrWhiteSpace(error))
		{
			return "登录失败";
		}
		string text = error.ToLowerInvariant();
		if (text.Contains("password") || text.Contains("密码") || text.Contains("账号或密码") || text.Contains("邮箱或密码"))
		{
			return "邮箱或密码错误";
		}
		if (error.Length > 300)
		{
			return error.Substring(0, 300) + "…";
		}
		return error;
	}

	private Dictionary<string, string> BuildBaseParams()
	{
		return new Dictionary<string, string>
		{
			["app_channel"] = "netease",
			["app_mode"] = "2",
			["app_type"] = "games",
			["arch"] = "win_x64",
			["cv"] = "c4.2.0",
			["mcount_app_key"] = "EEkEEXLymcNjM42yLY3Bn6AO15aGy4yq",
			["mcount_transaction_id"] = "0",
			["process_id"] = Environment.ProcessId.ToString(),
			["sv"] = "10.0.22621",
			["updater_cv"] = "c1.0.0",
			["game_id"] = "aecfrxodyqaaaajp-g-x19",
			["gv"] = _gameVersion ?? "2.4.1"
		};
	}

	private static string RandomMac()
	{
		byte[] array = new byte[6];
		Random.Shared.NextBytes(array);
		array[0] = (byte)((array[0] & 0xFE) | 2);
		StringBuilder stringBuilder = new StringBuilder();
		byte[] array2 = array;
		byte[] array3 = array2;
		foreach (byte b in array3)
		{
			stringBuilder.Append(b.ToString("X2"));
		}
		return stringBuilder.ToString();
	}
}
