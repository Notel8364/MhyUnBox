using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace MhyunBox.Services;

public static class AccountInvalidationDetector
{
	public sealed class Info
	{
		public string Channel = "";

		public string Account = "";

		public string Nickname = "";

		public string Reason = "";
	}

	private static readonly object Sync = new object();

	private const int Threshold = 3;

	private static readonly TimeSpan Window = TimeSpan.FromMinutes(2.0);

	private static readonly TimeSpan Cooldown = TimeSpan.FromMinutes(10.0);

	private static readonly Dictionary<string, (int Count, DateTime First)> Failures = new Dictionary<string, (int, DateTime)>(StringComparer.OrdinalIgnoreCase);

	private static readonly Dictionary<string, DateTime> LastAttempt = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

	public static void ReportInGameSessionFailure(string channel, string account, string nickname, string reason = "")
	{
		string ch = channel ?? "";
		string acc = account ?? "";
		string nick = nickname ?? "";
		if (string.IsNullOrWhiteSpace(acc))
		{
			return;
		}
		if (GameProcessDetector.IsOfficialLauncherRunning())
		{
			LogHelper.Log("[账号检测] 检测到官方启动器正在运行，跳过自动兜底重登以避免顶号：" + nick + "/" + acc);
			return;
		}
		if (!string.IsNullOrWhiteSpace(reason) && NeteaseLogin.IsRiskControlText(reason))
		{
			AccountAutoLoginService.ReportRiskControl(ch, acc, reason);
			return;
		}
		string key = ch.ToLowerInvariant() + "\u0001" + acc.Trim().ToLowerInvariant();
		AccountStore.LocalAccount? storedAccount = AccountStore.All.FirstOrDefault((AccountStore.LocalAccount a) => string.Equals(a.Channel, ch, StringComparison.Ordinal) && string.Equals(a.Account, acc, StringComparison.OrdinalIgnoreCase));
		bool reloginImmediately = storedAccount != null && storedAccount.HasCredentials;
		DateTime utcNow = DateTime.UtcNow;
		lock (Sync)
		{
			if (LastAttempt.TryGetValue(key, out var last) && utcNow - last < Cooldown)
			{
				return;
			}
			if (!Failures.TryGetValue(key, out (int, DateTime) f) || utcNow - f.Item2 > Window)
			{
				Failures[key] = (1, utcNow);
				if (!reloginImmediately)
				{
					return;
				}
			}
			else if (f.Item1 + 1 < Threshold && !reloginImmediately)
			{
				Failures[key] = (f.Item1 + 1, f.Item2);
				return;
			}
			Failures.Remove(key);
			LastAttempt[key] = utcNow;
		}
		string trigger = reloginImmediately ? "账号会话失效" : ("2 分钟内累计 " + Threshold + " 次进服会话失败");
		LogHelper.Log($"[账号检测] 账号「{nick}」{trigger}，安排一次低频自动兜底重登（{Cooldown.TotalMinutes:F0} 分钟内不重复）{(string.IsNullOrWhiteSpace(reason) ? "" : ("（" + reason + "）"))}");
		TryAutoReloginAsync(new Info
		{
			Channel = ch,
			Account = acc,
			Nickname = (string.IsNullOrWhiteSpace(nick) ? acc : nick),
			Reason = (reason ?? "")
		});
	}

	private static async Task TryAutoReloginAsync(Info info)
	{
		try
		{
			LogHelper.Log((await AccountAutoLoginService.EnsureLoginForAsync(info.Channel, info.Account).ConfigureAwait(continueOnCapturedContext: false)) ? ("[账号检测] 账号「" + info.Nickname + "」自动兜底重登成功（不重启代理，下次进入会话使用新 token）") : ("[账号检测] 账号「" + info.Nickname + "」自动兜底重登未成功（本地记录保留，进服时会按需重新拉取）"));
		}
		catch (Exception ex)
		{
			Exception ex2 = ex;
			LogHelper.LogError(ex2, "[账号检测] 自动兜底重登异常");
		}
	}
}
