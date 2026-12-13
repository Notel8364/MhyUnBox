using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace MhyunBox.Services;

public static class LoginEnvironmentRepair
{
	public sealed class RepairResult
	{
		public bool Ok { get; set; }

		public string Message { get; set; } = "";

		public string BackupDir { get; set; } = "";

		public int ClearedAccounts { get; set; }

		public List<string> Steps { get; } = new List<string>();
	}

	private const string BackupPrefix = "env_backup_";

	private static readonly string SecureRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MhyunBox", "secure");

	private static readonly string[] DeviceKeys = new string[3] { "x19_guid", "x19_device", "x19_fp" };

	public static RepairResult Run(Action<string>? log = null, bool clearSessions = true)
	{
		RepairResult result = new RepairResult();
		try
		{
			string backupDir = Path.Combine(SecureRoot, "env_backup_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
			Directory.CreateDirectory(backupDir);
			result.BackupDir = backupDir;
			int backedUp = 0;
			List<string> skipped = new List<string>();
			string[] deviceKeys = DeviceKeys;
			foreach (string key in deviceKeys)
			{
				string path = Path.Combine(SecureRoot, key + ".bin");
				if (File.Exists(path))
				{
					if (!TryBackupFile(path, Path.Combine(backupDir, key + ".bin"), key, Step))
					{
						skipped.Add(key);
					}
					else
					{
						backedUp++;
					}
				}
			}
			string accountsPath = Path.Combine(SecureRoot, "local_accounts.bin");
			bool accountsBackupOk = true;
			if (File.Exists(accountsPath))
			{
				accountsBackupOk = TryBackupFile(accountsPath, Path.Combine(backupDir, "local_accounts.bin"), "local_accounts", Step);
				if (accountsBackupOk)
				{
					backedUp++;
				}
				else
				{
					skipped.Add("local_accounts");
				}
			}
			Step("[修复] 已备份设备状态 " + backedUp + " 项 → " + backupDir);
			int resetKeys = 0;
			string[] deviceKeys2 = DeviceKeys;
			foreach (string key2 in deviceKeys2)
			{
				if (!skipped.Contains(key2, StringComparer.OrdinalIgnoreCase))
				{
					SecureStore.Delete(key2);
					resetKeys++;
				}
			}
			Step("[修复] 已重置 " + resetKeys + " 项设备指纹（设备号 / udid / mac / disk），下次登录重新上报干净指纹");
			bool canClearSessions = clearSessions & accountsBackupOk;
			if (canClearSessions)
			{
				foreach (AccountStore.LocalAccount acc in AccountStore.All.ToList())
				{
					if (!string.IsNullOrWhiteSpace(acc.CookieJson) || !string.IsNullOrWhiteSpace(acc.Token))
					{
						acc.CookieJson = "";
						acc.Token = "";
						AccountStore.Save(acc);
						result.ClearedAccounts++;
					}
				}
				Step("[修复] 已清理 " + result.ClearedAccounts + " 个账号的旧会话（账密 / 角色 / 备注保留）");
			}
			else if (clearSessions && !accountsBackupOk)
			{
				Step("[修复] 账号库备份失败，已跳过清理会话，避免旧会话不可回滚丢失");
			}
			result.Ok = skipped.Count == 0;
			result.Message = (result.Ok ? "登录环境已重置" : "登录环境已部分重置") + "：设备指纹已重新生成，旧会话" + (canClearSessions ? ("已清理 " + result.ClearedAccounts + " 个账号") : "未清理（账号库备份失败）") + "。请重新登录账号；若仍提示「登录环境异常 / code=32」，说明是网络出口被风控，请关闭加速器/VPN 或更换网络后重试。";
			if (skipped.Count > 0)
			{
				RepairResult repairResult = result;
				repairResult.Message = repairResult.Message + "。以下项目因备份失败已跳过：" + string.Join("、", skipped);
			}
			Step("[修复] 完成，可重新登录");
			LogHelper.Force("[修复登录环境] 完成: 备份=" + backupDir + "，清理账号=" + result.ClearedAccounts + "，跳过=" + skipped.Count);
		}
		catch (Exception ex)
		{
			result.Ok = false;
			result.Message = "修复失败：" + ex.Message;
			LogHelper.LogError(ex, "[修复登录环境] 执行失败");
		}
		return result;
		void Step(string line)
		{
			result.Steps.Add(line);
			try
			{
				log?.Invoke(line);
			}
			catch
			{
			}
		}
	}

	private static bool TryBackupFile(string source, string target, string label, Action<string> step)
	{
		for (int attempt = 1; attempt <= 3; attempt++)
		{
			try
			{
				File.Copy(source, target, overwrite: true);
				return true;
			}
			catch (Exception ex)
			{
				if (attempt == 3)
				{
					step("[修复] 备份 " + label + " 失败（" + ex.GetType().Name + "：" + ex.Message + "），该项已跳过");
					LogHelper.LogError(ex, "[修复登录环境] 备份 " + label + " 失败");
					return false;
				}
				Thread.Sleep(150 * attempt);
			}
		}
		return false;
	}

	public static string DescribeCurrentState()
	{
		string guid = DescribeOne("x19_guid", "设备号");
		string device = DescribeOne("x19_device", "设备密钥");
		string fp = DescribeOneFingerprint();
		if (guid.Contains("缺失", StringComparison.Ordinal) && device.Contains("缺失", StringComparison.Ordinal) && fp.Contains("缺失", StringComparison.Ordinal))
		{
			return "本机尚无设备指纹记录（下次登录会自动生成）";
		}
		return guid + " · " + device + " · " + fp;
	}

	private static string DescribeOne(string key, string label)
	{
		string path = Path.Combine(SecureRoot, key + ".bin");
		if (!File.Exists(path))
		{
			return label + "缺失";
		}
		try
		{
			string value = SecureStore.Load(key);
			return string.IsNullOrWhiteSpace(value) ? (label + "无法读取") : (label + "已记录");
		}
		catch (Exception ex)
		{
			return label + "读取失败(" + ex.GetType().Name + ")";
		}
	}

	private static string DescribeOneFingerprint()
	{
		string path = Path.Combine(SecureRoot, "x19_fp.bin");
		if (!File.Exists(path))
		{
			return "指纹缺失";
		}
		try
		{
			string value = SecureStore.Load("x19_fp");
			if (string.IsNullOrWhiteSpace(value))
			{
				return "指纹无法读取";
			}
			return value.Contains("\"udid\"", StringComparison.Ordinal) ? "指纹已记录" : "指纹格式异常";
		}
		catch (Exception ex)
		{
			return "指纹读取失败(" + ex.GetType().Name + ")";
		}
	}

	public static string LastBackupDir()
	{
		try
		{
			if (!Directory.Exists(SecureRoot))
			{
				return "";
			}
			string latest = null;
			string[] directories = Directory.GetDirectories(SecureRoot, "env_backup_*");
			foreach (string dir in directories)
			{
				if (latest == null || string.CompareOrdinal(dir, latest) > 0)
				{
					latest = dir;
				}
			}
			return latest ?? "";
		}
		catch
		{
			return "";
		}
	}

	private static string Mask(string? value)
	{
		if (string.IsNullOrWhiteSpace(value))
		{
			return "空";
		}
		string text = value.Trim();
		if (text.Length <= 8)
		{
			return text;
		}
		return text.Substring(0, 4) + "…" + text.Substring(text.Length - 4);
	}
	// ===== 2026-12-13 从 12/8 快照移植：保活卡片的独立修复入口 =====
	public static RepairResult ResetFingerprintOnly(Action<string>? log = null)
	{
		return RunCore(log, resetFingerprint: true, clearSessions: true);
	}

	public static RepairResult ClearSessionsOnly(Action<string>? log = null)
	{
		return RunCore(log, resetFingerprint: false, clearSessions: true);
	}

	// ===== 2026-12-13 从 12/8 快照移植：修复执行核心 =====
	private static RepairResult RunCore(Action<string>? log, bool resetFingerprint, bool clearSessions)
	{
		RepairResult result = new RepairResult();
		void Step(string line)
		{
			result.Steps.Add(line);
			try
			{
				log?.Invoke(line);
			}
			catch
			{
			}
		}
		try
		{
			// 1) 备份：设备身份三件套 + 账号库（回滚依据）。
			// 单文件被占用/损坏时不能再像以前那样整段抛异常——那会让「修复无法执行」。
			// 备份失败的文件保留原样，其它文件照常修复，并在结果里说明跳过了什么。
			string backupDir = Path.Combine(SecureRoot, BackupPrefix + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
			Directory.CreateDirectory(backupDir);
			result.BackupDir = backupDir;
			int backedUp = 0;
			var skipped = new List<string>();

			foreach (string key in DeviceKeys)
			{
				string path = Path.Combine(SecureRoot, key + ".bin");
				if (!File.Exists(path))
				{
					continue;
				}
				if (!TryBackupFile(path, Path.Combine(backupDir, key + ".bin"), key, Step))
				{
					skipped.Add(key);
					continue;
				}
				backedUp++;
			}

			string accountsPath = Path.Combine(SecureRoot, "local_accounts.bin");
			bool accountsBackupOk = true;
			if (File.Exists(accountsPath))
			{
				accountsBackupOk = TryBackupFile(accountsPath, Path.Combine(backupDir, "local_accounts.bin"), "local_accounts", Step);
				if (accountsBackupOk)
				{
					backedUp++;
				}
				else
				{
					skipped.Add("local_accounts");
				}
			}
			Step("[修复] 已备份设备状态 " + backedUp + " 项 → " + backupDir);

			// 2) 重置指纹：备份成功的文件才删；备份失败的文件保留，避免不可回滚
			// 「只清会话」方式跳过此步，保留设备身份，仅重建会话缓存。
			int resetKeys = 0;
			if (resetFingerprint)
			{
				foreach (string key in DeviceKeys)
				{
					if (skipped.Contains(key, StringComparer.OrdinalIgnoreCase))
					{
						continue;
					}
					SecureStore.Delete(key);
					resetKeys++;
				}
				Step("[修复] 已重置 " + resetKeys + " 项设备指纹（设备号 / udid / mac / disk），下次登录重新上报干净指纹");
			}
			else
			{
				Step("[保活] 保留设备指纹不变，仅重建会话缓存（对齐沙盒的会话隔离）");
			}

			// 3) 清理旧会话材料：账号库没备份成功时不写账号库，避免旧会话不可回滚地丢失
			bool canClearSessions = clearSessions && accountsBackupOk;
			if (canClearSessions)
			{
				// 快照：自动登录可能在后台改 AccountStore 的共享列表，foreach 直接枚举共享列表会偶发失效。
				foreach (AccountStore.LocalAccount acc in AccountStore.All.ToList())
				{
					if (string.IsNullOrWhiteSpace(acc.CookieJson) && string.IsNullOrWhiteSpace(acc.Token))
					{
						continue;
					}
					acc.CookieJson = "";
					acc.Token = "";
					AccountStore.Save(acc);
					result.ClearedAccounts++;
				}
				Step("[修复] 已清理 " + result.ClearedAccounts + " 个账号的旧会话（账密 / 角色 / 备注保留）");
			}
			else if (clearSessions && !accountsBackupOk)
			{
				Step("[修复] 账号库备份失败，已跳过清理会话，避免旧会话不可回滚丢失");
			}

			result.Ok = skipped.Count == 0;
			result.Message = (result.Ok ? "登录环境已重置" : "登录环境已部分重置")
				+ (resetFingerprint ? "：设备指纹已重新生成" : "：设备指纹保持不变")
				+ "，旧会话"
				+ (canClearSessions ? ("已清理 " + result.ClearedAccounts + " 个账号") : "未清理（账号库备份失败）")
				+ "。请重新登录账号；若仍提示「登录环境异常 / code=32」，说明是当前登录节点或网络出口被风控，可在账号绑定页切换「登录节点」后再试。";
			if (skipped.Count > 0)
			{
				result.Message += "。以下项目因备份失败已跳过：" + string.Join("、", skipped);
			}
			Step("[修复] 完成，可重新登录");
			LogHelper.Force("[修复登录环境] 完成: 备份=" + backupDir + "，清理账号=" + result.ClearedAccounts + "，跳过=" + skipped.Count);
		}
		catch (Exception ex)
		{
			result.Ok = false;
			result.Message = "修复失败：" + ex.Message;
			LogHelper.LogError(ex, "[修复登录环境] 执行失败");
		}
		return result;
	}

}
