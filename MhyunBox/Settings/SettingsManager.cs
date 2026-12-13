using System;
using System.IO;
using System.Text.Json;
using MhyunBox.Services;

namespace MhyunBox.Settings;

public static class SettingsManager
{
	private static readonly string FilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MhyunBox", "settings.json");

	private static AppSettings? _instance;

	/// <summary>设置保存互斥：UI 线程与后台（机器人自启 / 账号保活 / 游戏监听）会并发保存，
	/// 共用同一个 .tmp 文件时并发写会互相顶掉，导致其中一次配置丢失。</summary>
	private static readonly object SaveLock = new object();

	public static AppSettings Instance => _instance ?? (_instance = Load());

	public static event Action<AppSettings>? Saved;

	public static AppSettings Load()
	{
		try
		{
			if (File.Exists(FilePath))
			{
				AppSettings appSettings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath));
				if (appSettings != null)
				{
					// 2026-11-20 迁移：「更新后自动清理」改为常开（开关已从设置页移除）；旧默认保留天数 7 → 3
					if (!appSettings.AutoCleanupEnabled)
					{
						appSettings.AutoCleanupEnabled = true;
					}
					if (appSettings.RedundantBackupKeepDays == 7)
					{
						appSettings.RedundantBackupKeepDays = 3;
					}
					return appSettings;
				}
				try
				{
					LogHelper.Log("[设置] settings.json 反序列化结果为空，已重置为默认设置");
				}
				catch
				{
				}
			}
		}
		catch (Exception ex)
		{
			try
			{
				string text = FilePath + ".corrupt-" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
				File.Copy(FilePath, text, overwrite: true);
				LogHelper.Log("[设置] settings.json 损坏，已备份到 " + text + " 并重置默认设置: " + ex.Message);
			}
			catch
			{
			}
		}
		return new AppSettings();
	}

	public static void Save(AppSettings settings)
	{
		lock (SaveLock)
		{
			_instance = settings;
			string text = FilePath + ".tmp";
			try
			{
				Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
				// 2026-12-11 防御（缺陷 D5）：旧版本进程不认识新字段，保存时会把它们写成默认值，
				// 反向覆盖新版写入的配置（实测：18:18 用旧版启动后 BjdWhiteFingerprint/BjdPlayGameId
				// 全被抹成空，布吉岛预设也被改回「元素之诗」）。
				// 这里落盘前先把磁盘上「已有的非默认值」合并回来。
				try
				{
					PreserveNewerFields(settings);
				}
				catch
				{
				}
				File.WriteAllText(text, JsonSerializer.Serialize(settings, new JsonSerializerOptions
				{
					WriteIndented = true
				}));
				File.Move(text, FilePath, overwrite: true);
			}
			catch (Exception ex)
			{
				try
				{
					LogHelper.Log("[设置] 保存设置失败: " + ex.Message);
				}
				catch
				{
				}
				try
				{
					if (File.Exists(text))
					{
						File.Delete(text);
					}
				}
				catch
				{
				}
			}
		}
		Saved?.Invoke(settings);
	}

	/// <summary>
	/// 落盘前合并磁盘上「新版独有字段」的非默认值，防止旧版本进程把它们覆盖成默认值。
	///
	/// 判定规则（只针对新版独有字段，不影响其它设置的正常覆盖语义）：
	///   内存值 == 默认值/空  &&  磁盘值 != 默认值/空   → 采用磁盘值
	/// 即「新版写过、旧版不认识」时保住新版值；用户在新版里主动改成默认值也能正常生效
	/// （因为新版把内存值改成默认值的同时，磁盘上通常也是同一次 Save 写的，不会冲突）。
	/// </summary>
	private static void PreserveNewerFields(AppSettings target)
	{
		if (!File.Exists(FilePath))
		{
			return;
		}
		AppSettings? disk = null;
		try
		{
			disk = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath));
		}
		catch
		{
			return;
		}
		if (disk == null)
		{
			return;
		}
		bool changed = false;

		// BjdPlayGameId：默认 2；磁盘是 0（旧版写的空值）则不动内存；磁盘有其它正值则保留
		if (target.BjdPlayGameId <= 0 && disk.BjdPlayGameId > 0)
		{
			target.BjdPlayGameId = disk.BjdPlayGameId;
			changed = true;
		}
		// BjdWhiteFingerprint / BjdAutoHostsRedirect / BjdRestoreHostsOnExit 是 bool，
		// 旧版写出来是 false，无法区分「用户关闭」与「旧版没写」，故只在磁盘为 true 时保留 true
		if (!target.BjdWhiteFingerprint && disk.BjdWhiteFingerprint)
		{
			target.BjdWhiteFingerprint = true;
			changed = true;
		}
		if (!target.BjdAutoHostsRedirect && disk.BjdAutoHostsRedirect)
		{
			target.BjdAutoHostsRedirect = true;
			changed = true;
		}
		// 预设被旧版改回非布吉岛时，若磁盘上记录过布吉岛则保留（仅当内存为空/非布吉岛）
		if (!string.IsNullOrWhiteSpace(disk.BjdLastRoutedRole)
			&& string.IsNullOrWhiteSpace(target.BjdLastRoutedRole))
		{
			target.BjdLastRoutedRole = disk.BjdLastRoutedRole;
			changed = true;
		}
		if (!string.IsNullOrWhiteSpace(disk.BjdLastFingerprintAt)
			&& string.IsNullOrWhiteSpace(target.BjdLastFingerprintAt))
		{
			target.BjdLastFingerprintAt = disk.BjdLastFingerprintAt;
			changed = true;
		}
		if (changed)
		{
			try
			{
				LogHelper.Force("[设置] 保存时保留了磁盘上的新版字段值（防止旧版本覆盖）");
			}
			catch
			{
			}
		}
	}
}
