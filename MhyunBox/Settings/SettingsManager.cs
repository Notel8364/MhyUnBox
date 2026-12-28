using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using MhyunBox.Services;

namespace MhyunBox.Settings;

public static class SettingsManager
{
	private static readonly string FilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MhyunBox", "settings.json");

	private static AppSettings? _instance;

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
					if (appSettings.RedundantBackupKeepDays == 7)
					{
						appSettings.RedundantBackupKeepDays = 3;
					}
					// v11.1.3 默认值一次性迁移：旧版 settings.json 会把旧默认值（并排显示/显示代理设置/首页与快速启动显示客户端配置卡）固化下来，
					// 这里统一落到新默认值，之后再改由用户自己控制。
					if (!appSettings.DefaultsV1113Applied)
					{
						appSettings.QuickCardsLayout = "Groups";
						appSettings.ShowProxySettingsCard = false;
						appSettings.ClientLauncherHiddenPages ??= new List<string>();
						foreach (string pageKey in new string[2] { "HomePage", "GroupsQuickPage" })
						{
							if (!appSettings.ClientLauncherHiddenPages.Any((string x) => string.Equals(x, pageKey, StringComparison.OrdinalIgnoreCase)))
							{
								appSettings.ClientLauncherHiddenPages.Add(pageKey);
							}
						}
						appSettings.DefaultsV1113Applied = true;
					}
					// 「安装完成后自动删除下载的资源包」默认关闭：旧设置里若勾选过，升级后先统一落回未勾选一次，之后由用户自行勾选并持久化。
					if (!appSettings.AutoDeleteResPkgDefaultOffApplied)
					{
						appSettings.AutoDeleteResPkgAfterInstall = false;
						appSettings.AutoDeleteResPkgDefaultOffApplied = true;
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
}
