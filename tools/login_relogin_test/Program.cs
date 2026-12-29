using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MhyunBox.Services;

namespace LoginReloginTest
{

internal static class Program
{
    private static int _failures;

    private static async Task<int> Main()
    {
        await RunAsync("失效 Cookie 的 4399 账号应使用账密重登", async () =>
        {
            Reset("4399-invalid-cookie", "4399", true, true);
            NeteaseLogin.CookieValid = false;
            bool ok = await AccountAutoLoginService.EnsureLoginForAsync("4399", AccountStore.All[0].Account);
            Check(ok, "EnsureLoginForAsync 应返回 true");
            Check(Login4399Service.CallCount == 1, "4399 明文登录应调用 1 次");
            Check(AccountStore.All[0].Token == "fresh-token", "新 Token 应写回账号库");
        });

        await RunAsync("有效 Cookie 不应触发 4399 明文登录", async () =>
        {
            Reset("4399-valid-cookie", "4399", true, true);
            NeteaseLogin.CookieValid = true;
            bool ok = await AccountAutoLoginService.EnsureLoginForAsync("4399", AccountStore.All[0].Account);
            Check(ok, "有效 Cookie 应返回 true");
            Check(Login4399Service.CallCount == 0, "有效 Cookie 不应调用明文登录");
        });

        await RunAsync("无 Cookie 的 4399 账号应使用账密重登", async () =>
        {
            Reset("4399-no-cookie", "4399", true, false);
            bool ok = await AccountAutoLoginService.EnsureLoginForAsync("4399", AccountStore.All[0].Account);
            Check(ok, "无 Cookie 但保存账密时应返回 true");
            Check(Login4399Service.CallCount == 1, "无 Cookie 时应调用明文登录 1 次");
        });

        await RunAsync("网易账号失效后应使用网易账密重登", async () =>
        {
            Reset("netease-invalid-cookie", "netease", true, true);
            NeteaseLogin.CookieValid = false;
            bool ok = await AccountAutoLoginService.EnsureLoginForAsync("netease", AccountStore.All[0].Account);
            Check(ok, "网易账号失效后应返回 true");
            Check(NeteaseLogin.PasswordLoginCount == 1, "网易明文登录应调用 1 次");
            Check(Login4399Service.CallCount == 0, "网易账号不应调用 4399 登录");
            Check(AccountStore.All[0].Token == "fresh-token", "网易新 Token 应写回账号库");
        });

        await RunAsync("网易账号首次进服失效应立即触发账密重登", async () =>
        {
            Reset("netease-first-invalidation", "netease", true, true);
            NeteaseLogin.CookieValid = false;
            AccountInvalidationDetector.ReportInGameSessionFailure("netease", AccountStore.All[0].Account, "测试账号", "invalid session");
            await WaitUntilAsync(() => NeteaseLogin.PasswordLoginCount > 0, TimeSpan.FromSeconds(2));
            Check(NeteaseLogin.PasswordLoginCount == 1, "网易首次失效应触发 1 次账密重登");
            await WaitUntilAsync(() => AccountStore.All[0].Token == "fresh-token", TimeSpan.FromSeconds(2));
        });

        await RunAsync("4399 首次进服失效应立即触发账密重登", async () =>
        {
            Reset("4399-first-invalidation", "4399", true, true);
            NeteaseLogin.CookieValid = false;
            AccountInvalidationDetector.ReportInGameSessionFailure("4399", AccountStore.All[0].Account, "测试账号", "invalid session");
            await WaitUntilAsync(() => Login4399Service.CallCount > 0, TimeSpan.FromSeconds(2));
            Check(Login4399Service.CallCount == 1, "首次失效应触发 1 次账密重登");
            await WaitUntilAsync(() => AccountStore.All[0].Token == "fresh-token", TimeSpan.FromSeconds(2));
        });

        await RunAsync("手动网易重登不受自动重登冷却或次数限制", async () =>
        {
            Reset("netease-manual-relogin", "netease", true, true);
            NeteaseLogin.PasswordLoginSucceeds = false;
            bool first = await AccountAutoLoginService.ManualReloginAsync(AccountStore.All[0]);
            bool second = await AccountAutoLoginService.ManualReloginAsync(AccountStore.All[0]);
            Check(!first && !second, "模拟登录失败时两次手动重登均应返回 false");
            Check(NeteaseLogin.PasswordLoginCount == 2, "手动重登应实际发起 2 次，不受自动冷却限制");
        });

        await RunAsync("兼容模式下 code=10 显式恢复可绕过兼容闸门", async () =>
        {
            Reset("netease-compat-code10", "netease", true, true);
            MhyunBox.Settings.SettingsManager.Instance.CompatNeteaseLauncher = true;
            try
            {
                NeteaseLogin.CookieValid = false;
                bool blocked = await AccountAutoLoginService.EnsureLoginForAsync("netease", AccountStore.All[0].Account);
                Check(!blocked, "默认兼容闸门应拦截自动重登");
                Check(NeteaseLogin.PasswordLoginCount == 0, "被拦截时不应发起登录");
                bool ok = await AccountAutoLoginService.EnsureLoginForAsync("netease", AccountStore.All[0].Account, default, allowInCompatMode: true);
                Check(ok, "显式 code=10 恢复应允许绕过兼容闸门");
                Check(NeteaseLogin.PasswordLoginCount == 1, "应发起 1 次网易账密重登");
                bool again = await AccountAutoLoginService.EnsureLoginForAsync("netease", AccountStore.All[0].Account, default, allowInCompatMode: true);
                Check(again, "兼容模式 code=10 重试不应被一次性标志限制");
                Check(NeteaseLogin.PasswordLoginCount == 2, "第二次显式恢复应再次发起登陆");
            }
            finally
            {
                MhyunBox.Settings.SettingsManager.Instance.CompatNeteaseLauncher = false;
            }
        });

        await RunAsync("手动登录结束应解除挂起窗口且不残留失效标记", async () =>
        {
            Reset("netease-manual-window", "netease", true, true);
            NeteaseLogin.CookieValid = false;
            AccountAutoLoginService.BeginManualLogin("netease", AccountStore.All[0].Account);
            bool during = await AccountAutoLoginService.EnsureLoginForAsync("netease", AccountStore.All[0].Account);
            Check(!during, "手动登录进行中应跳过自动重登");
            Check(NeteaseLogin.PasswordLoginCount == 0, "挂起窗口内不应发起登录");
            AccountAutoLoginService.EndManualLogin("netease", AccountStore.All[0].Account);
            bool after = await AccountAutoLoginService.EnsureLoginForAsync("netease", AccountStore.All[0].Account);
            Check(after, "手动登录结束后自动重登应恢复");
            Check(NeteaseLogin.PasswordLoginCount == 1, "恢复后应发起 1 次账密重登");
        });

        await RunAsync("登录环境异常明文兜底不限制每次启动仅一次", async () =>
        {
            Reset("4399-env-block-repeat", "4399pc", true, true);
            string blockMsg = "login-otp 登录环境异常（服务器维护中，code=32）";
            bool first = await AccountAutoLoginService.TryPlaintextLoginOnEnvironmentBlockAsync("4399pc", AccountStore.All[0].Account, blockMsg, default, allowSessionCreation: true);
            Check(first, "首次环境异常兜底应成功");
            bool second = await AccountAutoLoginService.TryPlaintextLoginOnEnvironmentBlockAsync("4399pc", AccountStore.All[0].Account, blockMsg, default, allowSessionCreation: true);
            Check(second, "再次环境异常仍应允许账密兜底（不得被“本次启动已触发过兜底”拦截）");
            Check(Login4399Service.CallCount == 2, "两次环境异常兜底应各发起 1 次 4399 明文登录");
        });

        Console.WriteLine(_failures == 0 ? "ALL TESTS PASSED" : $"FAILED: {_failures} assertion(s)");
        return _failures == 0 ? 0 : 1;
    }

    private static void Reset(string account, string channel, bool hasCredentials, bool hasCookie)
    {
        AccountStore.Items = new List<AccountStore.LocalAccount>
        {
            new()
            {
                Channel = channel,
                Account = account,
                EntityId = "old-entity",
                Token = "old-token",
                CookieJson = hasCookie ? "old-cookie" : "",
                LoginUser = hasCredentials ? "user" : "",
                LoginPass = hasCredentials ? "pass" : ""
            }
        };
        Login4399Service.CallCount = 0;
        NeteaseLogin.PasswordLoginCount = 0;
        NeteaseLogin.PasswordLoginSucceeds = true;
        NeteaseLogin.CookieValid = false;
    }

    private static async Task RunAsync(string name, Func<Task> test)
    {
        try
        {
            await test();
            Console.WriteLine("PASS " + name);
        }
        catch (Exception ex)
        {
            _failures++;
            Console.WriteLine("FAIL " + name + ": " + ex.Message);
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        DateTime deadline = DateTime.UtcNow + timeout;
        while (!condition() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10);
        }
    }
}
}

namespace MhyunBox.Settings
{
    public sealed class SettingsManager
    {
        public static SettingsManager Instance { get; } = new();
        public int CredentialRefreshMinutes { get; set; } = 60;
        public bool CompatNeteaseLauncher { get; set; }
    }
}

namespace MhyunBox.Services
{
    public static class LogHelper
    {
        public static void Log(string message) { }
        public static void Force(string message) { }
        public static void LogError(Exception error, string message) { }
    }

    public static class GameProcessDetector
    {
        public static bool IsOfficialLauncherRunning() => false;
    }

    public static class ProxyCaptureService
    {
        public static bool IsAccountInGame(string channel, string account) => false;
    }

    public static class RiskNotice
    {
        public static void Clear() { }
    }

    public static class ElsewhereLoginNotice
    {
        public static void Clear(string channel, string account) { }
    }

    public sealed class NeteaseLoginResult
    {
        public bool Success { get; set; }
        public string Message { get; set; } = "";
        public string Channel { get; set; } = "";
        public string CookieJson { get; set; } = "";
        public string EntityId { get; set; } = "";
        public string Token { get; set; } = "";
        public string Nickname { get; set; } = "";
        public bool RiskControl { get; set; }
    }

    public sealed class NeteaseLogin : IDisposable
    {
        public static bool CookieValid { get; set; }

        public static int PasswordLoginCount;

        public static bool PasswordLoginSucceeds { get; set; } = true;

        public Task<NeteaseLoginResult> LoginWithCookieAsync(string cookieJson, string channel, bool createSession = true)
        {
            bool valid = CookieValid || cookieJson == "fresh-cookie";
            return Task.FromResult(new NeteaseLoginResult
            {
                Success = valid,
                Message = valid ? "" : "会话校验失败",
                Channel = channel,
                CookieJson = cookieJson,
                EntityId = valid ? "fresh-entity" : "",
                Token = valid ? "fresh-token" : ""
            });
        }

        public Task<NeteaseLoginResult> LoginAsync(string username, string password)
        {
            Interlocked.Increment(ref PasswordLoginCount);
            return Task.FromResult(new NeteaseLoginResult
            {
                Success = PasswordLoginSucceeds,
                Message = PasswordLoginSucceeds ? "" : "模拟登录失败",
                Channel = "netease",
                EntityId = PasswordLoginSucceeds ? "fresh-entity" : "",
                Token = PasswordLoginSucceeds ? "fresh-token" : ""
            });
        }

        public static bool IsRiskControlText(string message) => message.Contains("code=32", StringComparison.OrdinalIgnoreCase);

        public void Dispose() { }
    }

    public sealed class Login4399Result
    {
        public bool Success { get; set; }
        public string Message { get; set; } = "";
        public string CookieJson { get; set; } = "";
    }

    public sealed class Login4399Service : IDisposable
    {
        public static int CallCount;

        public Task<Login4399Result> LoginAsync(string username, string password)
        {
            Interlocked.Increment(ref CallCount);
            return Task.FromResult(new Login4399Result { Success = true, CookieJson = "fresh-cookie" });
        }

        public void Dispose() { }
    }

    public static class AccountStore
    {
        public sealed class LocalAccount
        {
            public string Channel { get; set; } = "";
            public string Account { get; set; } = "";
            public string Nickname { get; set; } = "";
            public string EntityId { get; set; } = "";
            public string Token { get; set; } = "";
            public string CookieJson { get; set; } = "";
            public string LoginUser { get; set; } = "";
            public string LoginPass { get; set; } = "";
            public string LoginUserPlain => LoginUser;
            public string LoginPassPlain => LoginPass;
            public bool HasCredentials => !string.IsNullOrWhiteSpace(LoginUserPlain) && !string.IsNullOrWhiteSpace(LoginPassPlain);
            public bool Is4399 => Channel.StartsWith("4399", StringComparison.Ordinal);
            public bool AutoLogin { get; set; }
        }

        public static List<LocalAccount> Items { get; set; } = new();
        public static IReadOnlyList<LocalAccount> All => Items.AsReadOnly();

        public static (bool Ok, string Message) BindVerified(string channel, string account, NeteaseLoginResult result)
        {
            LocalAccount acc = Items.First(a => a.Channel == channel && a.Account == account);
            acc.EntityId = result.EntityId;
            acc.Token = result.Token;
            acc.CookieJson = result.CookieJson;
            return (true, "");
        }

        public static void SetLoginState(string channel, string account, bool loggedIn) { }

        public static string Mask(string value) => value;
    }
}
