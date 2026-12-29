using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using MhyunBox.Settings;

namespace MhyunBox.Services;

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

		public string LoginUserPlain => CredentialProtector.Decrypt(LoginUser);

		public string LoginPassPlain => CredentialProtector.Decrypt(LoginPass);

		public bool HasCredentials => !string.IsNullOrWhiteSpace(LoginUserPlain) && !string.IsNullOrWhiteSpace(LoginPassPlain);

		public bool Is4399 => Channel != null && Channel.StartsWith("4399", StringComparison.Ordinal);

		public List<string> RoleNames { get; set; } = new List<string>();

		public Dictionary<string, List<string>> ServerRoles { get; set; } = new Dictionary<string, List<string>>();

		public DateTime SavedAtUtc { get; set; }

		public string Remark { get; set; } = "";

		public bool? LoggedIn { get; set; } = true;

		public bool AutoLogin { get; set; }

		public bool IsLoggedIn => LoggedIn ?? true;

		public bool HasCookie => !string.IsNullOrWhiteSpace(CookieJson);

		public bool IsProxyUsable => HasCookie;

		public void SetCredentials(string user, string pass)
		{
			LoginUser = CredentialProtector.Encrypt(user ?? "");
			LoginPass = CredentialProtector.Encrypt(pass ?? "");
		}
	}

	private const string OldStoreKey = "local_account";

	private static List<LocalAccount>? _list;

	private static readonly object IoLock = new object();

	public static IReadOnlyList<LocalAccount> All => (_list ?? (_list = LoadList())).AsReadOnly();

	public static LocalAccount? Current
	{
		get
		{
			List<LocalAccount> list = _list ?? (_list = LoadList());
			if (list.Count <= 0)
			{
				return null;
			}
			return list[list.Count - 1];
		}
	}

	public static bool AnyAutoLogin => All.Any((LocalAccount a) => a.AutoLogin);

	public static event Action? Changed;

	public static void ReloadFromStore()
	{
		_list = null;
		Changed?.Invoke();
	}

	private static void EncryptSensitive(LocalAccount a)
	{
		a.CookieJson = AppLock.VaultEncrypt(a.CookieJson);
		a.Token = AppLock.VaultEncrypt(a.Token);
		a.EntityId = AppLock.VaultEncrypt(a.EntityId);
	}

	private static void DecryptSensitive(LocalAccount a)
	{
		a.CookieJson = AppLock.VaultDecrypt(a.CookieJson);
		a.Token = AppLock.VaultDecrypt(a.Token);
		a.EntityId = AppLock.VaultDecrypt(a.EntityId);
	}

	private static string SerializeList(List<LocalAccount> list)
	{
		int n = list.Count;
		string[] backup = new string[n * 3];
		try
		{
			for (int i = 0; i < n; i++)
			{
				LocalAccount a = list[i];
				int b = i * 3;
				backup[b] = a.CookieJson;
				backup[b + 1] = a.Token;
				backup[b + 2] = a.EntityId;
				EncryptSensitive(a);
			}
			return JsonSerializer.Serialize(list);
		}
		finally
		{
			for (int j = 0; j < n; j++)
			{
				LocalAccount a2 = list[j];
				int b2 = j * 3;
				a2.CookieJson = backup[b2];
				a2.Token = backup[b2 + 1];
				a2.EntityId = backup[b2 + 2];
			}
		}
	}

	private static void SaveList(List<LocalAccount> list)
	{
		lock (IoLock)
		{
			SecureStore.Save("local_accounts", SerializeList(list));
		}
	}

	private static List<LocalAccount> LoadList()
	{
		lock (IoLock)
		{
			string text = SecureStore.Load("local_accounts");
			if (!string.IsNullOrWhiteSpace(text))
			{
				try
				{
					List<LocalAccount> loaded = JsonSerializer.Deserialize<List<LocalAccount>>(text) ?? new List<LocalAccount>();
					foreach (LocalAccount acc in loaded)
					{
						DecryptSensitive(acc);
					}
					MigratePlaintextCredentials(loaded);
					return loaded;
				}
				catch (Exception ex)
				{
					LogHelper.LogError(ex, "[账号存储] local_accounts 解析失败，已备份原始数据避免被覆盖丢失");
					SecureStore.Save("local_accounts_broken_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"), text);
				}
			}
			string text2 = SecureStore.Load("local_account");
			List<LocalAccount> list = new List<LocalAccount>();
			if (!string.IsNullOrWhiteSpace(text2))
			{
				try
				{
					LocalAccount localAccount = JsonSerializer.Deserialize<LocalAccount>(text2);
					if (localAccount != null && !string.IsNullOrWhiteSpace(localAccount.Account))
					{
						DecryptSensitive(localAccount);
						list.Add(localAccount);
						MigratePlaintextCredentials(list);
						SaveList(list);
						SecureStore.Delete("local_account");
					}
				}
				catch (Exception ex2)
				{
					LogHelper.LogError(ex2, "[账号存储] 旧版 local_account 解析失败");
				}
			}
			return list;
		}
	}

	private static void MigratePlaintextCredentials(List<LocalAccount> list)
	{
		bool migrated = false;
		foreach (LocalAccount acc in list)
		{
			if (!string.IsNullOrWhiteSpace(acc.LoginUser) && !acc.LoginUser.StartsWith("ENC1:", StringComparison.Ordinal))
			{
				acc.SetCredentials(acc.LoginUser, acc.LoginPass);
				migrated = true;
			}
		}
		if (migrated)
		{
			SaveList(list);
			LogHelper.Log("[账号存储] 已将历史明文账密迁移为本地加密存储");
		}
	}

	/// <summary>渠道家族：4399 系列（4399 / 4399pc / 4399-mobile）视为同一账号渠道，避免同一 4399 账号在重新登录后分裂成两行；其它渠道保持原样精确区分。</summary>
	private static string ChannelFamily(string? channel)
	{
		string c = (channel ?? "").Trim();
		return c.StartsWith("4399", StringComparison.OrdinalIgnoreCase) ? "4399" : c.ToLowerInvariant();
	}

	public static void Save(LocalAccount account)
	{
		List<LocalAccount> list = _list ?? (_list = LoadList());
		account.SavedAtUtc = DateTime.UtcNow;
		int num = list.FindIndex((LocalAccount a) => string.Equals(a.Channel, account.Channel, StringComparison.Ordinal) && string.Equals(a.Account, account.Account, StringComparison.OrdinalIgnoreCase));
		if (num < 0 && !string.IsNullOrWhiteSpace(account.EntityId))
		{
			num = list.FindIndex((LocalAccount a) => string.Equals(a.Channel, account.Channel, StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(a.EntityId) && string.Equals(a.EntityId, account.EntityId, StringComparison.Ordinal));
		}
		if (num < 0)
		{
			// 旧渠道别名（如 4399pc 重新登录后按 4399 保存）：合并回同一账号原行，保留角色/备注/账密与列表索引，
			// 让快速启动角色绑定与已运行代理的 AuthAccountKey 在重新登录后仍能对准到新会话。
			string family = ChannelFamily(account.Channel);
			num = list.FindIndex((LocalAccount a) => string.Equals(ChannelFamily(a.Channel), family, StringComparison.Ordinal) && string.Equals(a.Account, account.Account, StringComparison.OrdinalIgnoreCase));
		}
		if (num >= 0)
		{
			if (account.RoleNames.Count == 0)
			{
				List<string> roleNames = list[num].RoleNames;
				if (roleNames != null && roleNames.Count > 0)
				{
					account.RoleNames = list[num].RoleNames;
				}
			}
			if ((account.ServerRoles == null || account.ServerRoles.Count == 0) && list[num].ServerRoles != null && list[num].ServerRoles.Count > 0)
			{
				account.ServerRoles = list[num].ServerRoles;
			}
			if (string.IsNullOrEmpty(account.Remark))
			{
				account.Remark = list[num].Remark;
			}
			account.AutoLogin = account.AutoLogin || list[num].AutoLogin;
			if (string.IsNullOrEmpty(account.LoginUser) && !string.IsNullOrEmpty(list[num].LoginUser))
			{
				account.LoginUser = list[num].LoginUser;
				account.LoginPass = list[num].LoginPass;
			}
			list[num] = account;
		}
		else
		{
			list.Add(account);
		}
		SaveList(list);
		Changed?.Invoke();
	}

	public static void Remove(string channel, string account)
	{
		List<LocalAccount> list = _list ?? (_list = LoadList());
		int num = list.RemoveAll((LocalAccount a) => string.Equals(a.Channel, channel, StringComparison.Ordinal) && string.Equals(a.Account, account, StringComparison.OrdinalIgnoreCase));
		if (num > 0)
		{
			SaveList(list);
		}
		if (num > 0)
		{
			Changed?.Invoke();
		}
	}

	public static void Clear()
	{
		_list = new List<LocalAccount>();
		SecureStore.Delete("local_accounts");
		SecureStore.Delete("local_account");
		try
		{
			AppSettings instance = SettingsManager.Instance;
			if (instance != null)
			{
				instance.ProxyGroups?.Clear();
				instance.RemovedAccountPortMemory?.Clear();
				instance.LastProxyBindings?.Clear();
				instance.LastProxyPresetName = "";
				instance.GroupRoleChecked?.Clear();
				instance.LastAutoStartGroupNames?.Clear();
				SettingsManager.Save(instance);
			}
		}
		catch (Exception ex)
		{
			LogHelper.LogError(ex, "清空账号时清理关联数据失败");
		}
		Changed?.Invoke();
	}

	public static string Mask(string value)
	{
		if (string.IsNullOrWhiteSpace(value))
		{
			return "";
		}
		if (value.Length <= 4)
		{
			return new string('*', value.Length);
		}
		return value.Substring(0, 2) + "****" + value.Substring(value.Length - 2);
	}

	public static (bool Ok, string Message) BindVerified(string channel, string account, NeteaseLoginResult result)
	{
		if (string.IsNullOrWhiteSpace(account))
		{
			return (Ok: false, Message: "账号不能为空");
		}
		string effectiveChannel = (string.IsNullOrWhiteSpace(channel) ? result.Channel : channel);
		LocalAccount localAccount = null;
		if (!string.IsNullOrWhiteSpace(result.EntityId))
		{
			localAccount = (_list ?? (_list = LoadList())).FirstOrDefault((LocalAccount a) => string.Equals(a.Channel, effectiveChannel, StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(a.EntityId) && string.Equals(a.EntityId, result.EntityId, StringComparison.Ordinal) && !string.Equals(a.Account, account, StringComparison.OrdinalIgnoreCase));
		}
		Save(new LocalAccount
		{
			Channel = effectiveChannel,
			Account = account,
			Nickname = result.Nickname,
			EntityId = result.EntityId,
			Token = result.Token,
			CookieJson = result.CookieJson
		});
		string text = (string.IsNullOrWhiteSpace(result.Nickname) ? Mask(account) : result.Nickname);
		if (localAccount != null)
		{
			string text2 = (string.IsNullOrWhiteSpace(localAccount.Nickname) ? Mask(localAccount.Account) : localAccount.Nickname);
			return (Ok: true, Message: "检测到「" + text2 + "」与本次账号是同一网易账号（EntityId=" + Mask(result.EntityId) + "），已合并为一条，避免重复绑定");
		}
		return (Ok: true, Message: "已在 " + effectiveChannel + " 接口验证并保存：" + text);
	}

	public static bool RefreshRolesVerified(string channel, string account, NeteaseLoginResult result, IReadOnlyDictionary<string, List<string>> serverRoles)
	{
		if (string.IsNullOrWhiteSpace(account))
		{
			return false;
		}
		string effectiveChannel = (string.IsNullOrWhiteSpace(channel) ? result.Channel : channel);
		List<LocalAccount> list = _list ?? (_list = LoadList());
		int num = list.FindIndex((LocalAccount a) => string.Equals(a.Channel, effectiveChannel, StringComparison.Ordinal) && string.Equals(a.Account, account, StringComparison.OrdinalIgnoreCase));
		if (num < 0 && !string.IsNullOrWhiteSpace(result.EntityId))
		{
			num = list.FindIndex((LocalAccount a) => string.Equals(a.Channel, effectiveChannel, StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(a.EntityId) && string.Equals(a.EntityId, result.EntityId, StringComparison.Ordinal));
		}
		if (num < 0)
		{
			return false;
		}
		LocalAccount localAccount = list[num];
		localAccount.EntityId = result.EntityId;
		localAccount.Token = result.Token;
		localAccount.CookieJson = result.CookieJson;
		if (!string.IsNullOrWhiteSpace(result.Nickname))
		{
			localAccount.Nickname = result.Nickname;
		}
		localAccount.LoggedIn = true;
		localAccount.SavedAtUtc = DateTime.UtcNow;
		if (serverRoles != null)
		{
			Dictionary<string, List<string>> dictionary = new Dictionary<string, List<string>>(StringComparer.Ordinal);
			foreach (KeyValuePair<string, List<string>> serverRole in serverRoles)
			{
				string text = (serverRole.Key ?? "").Trim();
				if (text.Length != 0 && serverRole.Value != null && serverRole.Value.Count > 0)
				{
					dictionary[text] = serverRole.Value.Where((string r) => !string.IsNullOrWhiteSpace(r)).Distinct().Take(20)
						.ToList();
				}
			}
			if (localAccount.ServerRoles != null)
			{
				foreach (KeyValuePair<string, List<string>> serverRole2 in localAccount.ServerRoles)
				{
					if (!dictionary.ContainsKey(serverRole2.Key))
					{
						dictionary[serverRole2.Key] = (serverRole2.Value ?? new List<string>()).Distinct().Take(20).ToList();
					}
				}
			}
			localAccount.ServerRoles = dictionary;
			localAccount.RoleNames = new List<string>();
		}
		SaveList(list);
		Changed?.Invoke();
		return true;
	}

	public static void SetLoginState(string channel, string account, bool loggedIn)
	{
		List<LocalAccount> list = _list ?? (_list = LoadList());
		int num = list.FindIndex((LocalAccount a) => string.Equals(a.Channel, channel, StringComparison.Ordinal) && string.Equals(a.Account, account, StringComparison.OrdinalIgnoreCase));
		if (num >= 0)
		{
			list[num].LoggedIn = loggedIn;
			SaveList(list);
			Changed?.Invoke();
		}
	}

	public static void SetAutoLoginAll(bool autoLogin)
	{
		List<LocalAccount> list = _list ?? (_list = LoadList());
		bool flag = false;
		foreach (LocalAccount item in list)
		{
			if (item.AutoLogin != autoLogin)
			{
				item.AutoLogin = autoLogin;
				flag = true;
			}
		}
		if (flag)
		{
			SaveList(list);
			Changed?.Invoke();
		}
	}

	public static void UpdateRoles<T>(string channel, string account, IReadOnlyDictionary<string, T> serverRoles, bool replace = false) where T : IReadOnlyList<string>
	{
		List<LocalAccount> list = _list ?? (_list = LoadList());
		LocalAccount localAccount = list.FirstOrDefault((LocalAccount a) => string.Equals(a.Channel, channel, StringComparison.Ordinal) && string.Equals(a.Account, account, StringComparison.OrdinalIgnoreCase));
		if (localAccount == null && !string.IsNullOrWhiteSpace(account))
		{
			LocalAccount localAccount2 = list.FirstOrDefault((LocalAccount a) => string.Equals(a.Channel, channel, StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(a.EntityId) && string.Equals(a.EntityId, account, StringComparison.Ordinal));
			if (localAccount2 != null)
			{
				localAccount = localAccount2;
			}
		}
		if (localAccount == null)
		{
			return;
		}
		Dictionary<string, List<string>> dictionary = new Dictionary<string, List<string>>(StringComparer.Ordinal);
		foreach (KeyValuePair<string, T> serverRole in serverRoles)
		{
			string text = (serverRole.Key ?? "").Trim();
			if (text.Length != 0)
			{
				List<string> list2 = new List<string>();
				if (!replace && localAccount.ServerRoles != null && localAccount.ServerRoles.TryGetValue(text, out var value) && value != null)
				{
					list2.AddRange(value);
				}
				list2.AddRange(serverRole.Value.Where((string r) => !string.IsNullOrWhiteSpace(r)));
				dictionary[text] = list2.Distinct().Take(20).ToList();
			}
		}
		if (localAccount.ServerRoles != null)
		{
			foreach (KeyValuePair<string, List<string>> serverRole2 in localAccount.ServerRoles)
			{
				if (!dictionary.ContainsKey(serverRole2.Key))
				{
					dictionary[serverRole2.Key] = serverRole2.Value.Distinct().Take(20).ToList();
				}
			}
		}
		HashSet<string> hashSet = new HashSet<string>(dictionary.Values.SelectMany((List<string> v) => v), StringComparer.Ordinal);
		List<string> list3 = new List<string>();
		if (localAccount.RoleNames != null)
		{
			foreach (string roleName in localAccount.RoleNames)
			{
				if (!hashSet.Contains(roleName))
				{
					list3.Add(roleName);
				}
			}
		}
		if (list3.Count > 0)
		{
			dictionary["未分组"] = list3.Distinct().Take(20).ToList();
		}
		localAccount.ServerRoles = dictionary;
		localAccount.RoleNames = new List<string>();
		SaveList(list);
		Changed?.Invoke();
	}
	// ===== 2026-12-13 从 12/8 快照移植：AccountStore.FindByKey/KeyOf =====
	public static LocalAccount? FindByKey(string? key)
	{
		if (string.IsNullOrWhiteSpace(key))
		{
			return null;
		}
		string[] parts = key.Split('|', 2);
		if (parts.Length != 2 || parts[1].Length == 0)
		{
			return null;
		}
		foreach (LocalAccount account in All)
		{
			if (string.Equals(account.Channel ?? "", parts[0], StringComparison.Ordinal)
				&& string.Equals(account.Account ?? "", parts[1], StringComparison.OrdinalIgnoreCase))
			{
				return account;
			}
		}
		return null;
	}

	public static string KeyOf(LocalAccount? account)
	{
		if (account == null)
		{
			return "";
		}
		return (account.Channel ?? "") + "|" + (account.Account ?? "");
	}

}
