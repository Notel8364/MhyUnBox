using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MhyunBox.Settings;
using Microsoft.Win32;

namespace MhyunBox.Services;

internal static class PclLocator
{
	public static string ResolvePclExePath()
	{
		string text = SettingsManager.Instance.PclPath?.Trim() ?? "";
		if (!string.IsNullOrWhiteSpace(text) && File.Exists(text))
		{
			return text;
		}
		if (File.Exists("G:\\PCL\\PCL2.exe"))
		{
			return "G:\\PCL\\PCL2.exe";
		}
		List<string> list = FindPclCandidatesFast();
		if (list.Count > 0)
		{
			return list[0];
		}
		return "";
	}

	public static List<string> GetMinecraftRoots()
	{
		List<string> list = new List<string>();
		string[] array = new string[3] { "E:", "G:", "D:" };
		string[] array2 = array;
		foreach (string text in array2)
		{
			AddRoot(text + "\\PCL\\.minecraft");
		}
		string text2 = ResolvePclExePath();
		if (!string.IsNullOrEmpty(text2))
		{
			try
			{
				string dirName = Path.GetDirectoryName(Path.GetFullPath(text2));
				if (!string.IsNullOrEmpty(dirName))
				{
					AddRoot(Path.Combine(dirName, ".minecraft"));
					AddRoot(dirName);
				}
			}
			catch
			{
			}
		}
		return list;
		void AddRoot(string? dir)
		{
			try
			{
				if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
				{
					string fullPath = Path.GetFullPath(dir);
					if (!list.Contains(fullPath, StringComparer.OrdinalIgnoreCase))
					{
						list.Add(fullPath);
					}
				}
			}
			catch
			{
			}
		}
	}

	public static List<string> FindPclCandidatesFast()
	{
		List<string> list = new List<string>();
		string[] uninstallKeys = new string[2] { "Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall", "Software\\WOW6432Node\\Microsoft\\Windows\\CurrentVersion\\Uninstall" };
		RegistryKey[] roots = new RegistryKey[2]
		{
			Registry.CurrentUser,
			Registry.LocalMachine
		};
		RegistryKey[] array = roots;
		foreach (RegistryKey root in array)
		{
			string[] array2 = uninstallKeys;
			string[] array3 = array2;
			foreach (string keyName in array3)
			{
				try
				{
					using RegistryKey uninstallKey = root.OpenSubKey(keyName);
					if (uninstallKey == null)
					{
						continue;
					}
					string[] subKeyNames = uninstallKey.GetSubKeyNames();
					string[] array4 = subKeyNames;
					foreach (string subName in array4)
					{
						try
						{
							using RegistryKey entryKey = uninstallKey.OpenSubKey(subName);
							if (entryKey == null)
							{
								continue;
							}
							string raw = (entryKey.GetValue("InstallLocation") as string) + ";" + (entryKey.GetValue("DisplayIcon") as string) + ";" + (entryKey.GetValue("UninstallString") as string);
							if (!raw.Contains("PCL", StringComparison.OrdinalIgnoreCase))
							{
								continue;
							}
							string[] array5 = raw.Split(';');
							string[] array6 = array5;
							for (int l = 0; l < array6.Length; l++)
							{
								string text2 = array6[l]?.Trim().Trim('"');
								int num = text2?.IndexOf(',') ?? (-1);
								if (num > 0)
								{
									text2 = text2.Substring(0, num);
								}
								if (!string.IsNullOrWhiteSpace(text2))
								{
									if (File.Exists(text2) && Path.GetFileName(text2).StartsWith("PCL", StringComparison.OrdinalIgnoreCase))
									{
										list.Add(text2);
									}
									else
									{
										TryAddPclFromDir(Directory.Exists(text2) ? text2 : Path.GetDirectoryName(text2), list);
									}
								}
							}
						}
						catch
						{
						}
					}
				}
				catch
				{
				}
			}
		}
		try
		{
			DriveInfo[] drives = DriveInfo.GetDrives();
			DriveInfo[] array7 = drives;
			foreach (DriveInfo driveInfo in array7)
			{
				if (driveInfo.IsReady && driveInfo.DriveType == DriveType.Fixed)
				{
					ScanShallowForPcl(new DirectoryInfo(driveInfo.RootDirectory.FullName), 0, list);
				}
			}
		}
		catch
		{
		}
		ScanKnownLocations(list);
		return list.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
	}

	private static void ScanKnownLocations(List<string> result)
	{
		try
		{
			string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
			string[] dirs = new string[3]
			{
				Path.Combine(profile, "Desktop"),
				Path.Combine(profile, "Downloads"),
				Path.Combine(profile, "Documents")
			};
			string[] array = dirs;
			string[] array2 = array;
			foreach (string text in array2)
			{
				if (Directory.Exists(text))
				{
					ScanShallowForPcl(new DirectoryInfo(text), 0, result, 3);
				}
			}
			string tencentFiles = Path.Combine(profile, "Documents", "Tencent Files");
			if (!Directory.Exists(tencentFiles))
			{
				return;
			}
			foreach (DirectoryInfo qqDir in new DirectoryInfo(tencentFiles).EnumerateDirectories())
			{
				try
				{
					string fileRecv = Path.Combine(qqDir.FullName, "FileRecv");
					if (!Directory.Exists(fileRecv))
					{
						continue;
					}
					TryAddPclFromDir(fileRecv, result);
					foreach (DirectoryInfo sub in new DirectoryInfo(fileRecv).EnumerateDirectories())
					{
						TryAddPclFromDir(sub.FullName, result);
						try
						{
							foreach (DirectoryInfo sub2 in sub.EnumerateDirectories())
							{
								TryAddPclFromDir(sub2.FullName, result);
							}
						}
						catch
						{
						}
					}
				}
				catch
				{
				}
			}
		}
		catch
		{
		}
	}

	public static void TryAddPclFromDir(string? dir, List<string> result)
	{
		try
		{
			if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
			{
				return;
			}
			string[] array = new string[4] { "PCL2.exe", "PCL.exe", "PCLCE.exe", "Plain Craft Launcher.exe" };
			string[] array2 = array;
			foreach (string text in array2)
			{
				string path = Path.Combine(dir, text);
				if (File.Exists(path))
				{
					result.Add(path);
					break;
				}
			}
		}
		catch
		{
		}
	}

	public static void ScanShallowForPcl(DirectoryInfo dir, int depth, List<string> result, int maxDepth = 2)
	{
		if (depth > maxDepth)
		{
			return;
		}
		try
		{
			foreach (FileInfo item2 in dir.EnumerateFiles("PCL*.exe"))
			{
				if (!item2.Name.Contains("unins", StringComparison.OrdinalIgnoreCase))
				{
					result.Add(item2.FullName);
				}
			}
			foreach (FileInfo item3 in dir.EnumerateFiles("Plain*.exe"))
			{
				if (item3.Name.StartsWith("Plain Craft Launcher", StringComparison.OrdinalIgnoreCase))
				{
					result.Add(item3.FullName);
				}
			}
			if (depth >= maxDepth)
			{
				return;
			}
			foreach (DirectoryInfo item4 in dir.EnumerateDirectories())
			{
				string name = item4.Name;
				if (!name.StartsWith("$", StringComparison.Ordinal) && !name.Equals("Windows", StringComparison.OrdinalIgnoreCase) && !name.StartsWith("Program Files", StringComparison.OrdinalIgnoreCase) && !name.Equals("System Volume Information", StringComparison.OrdinalIgnoreCase) && !name.Equals("AppData", StringComparison.OrdinalIgnoreCase))
				{
					ScanShallowForPcl(item4, depth + 1, result, maxDepth);
				}
			}
		}
		catch
		{
		}
	}
}
