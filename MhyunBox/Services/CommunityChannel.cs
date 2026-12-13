using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace MhyunBox.Services;

public static class CommunityChannel
{
	public const string QqGroupNumber = "1124833900";

	public const string QqGroupWebUrl = "https://qun.qq.com/";

	public const string JoinHint = "群号 1124833900（更新 DLL / 反馈问题 / 崩溃日志）";

	public static void OpenQqGroup()
	{
		bool copied = TryCopyGroupNumber();
		bool opened = ActivateOrStartQq();
		string tip;
		if (copied)
		{
			tip = (opened ? "已复制群号 1124833900，在 QQ 顶部搜索框粘贴后回车即可加群" : "已复制群号 1124833900，请打开 QQ 搜索该群");
		}
		else
		{
			tip = "请手动记下群号 1124833900，在 QQ 中搜索加群";
		}
		LogHelper.Log("[加群] " + tip);
		MainWindow.Instance?.ShowToast(tip, copied & opened);
	}

	private static bool ActivateOrStartQq()
	{
		try
		{
			Process[] processesByName = Process.GetProcessesByName("QQ");
			foreach (Process process in processesByName)
			{
				if (process.MainWindowHandle != IntPtr.Zero)
				{
					ShowWindow(process.MainWindowHandle, 9);
					SetForegroundWindow(process.MainWindowHandle);
					return true;
				}
			}
			string exe = FindQqExecutable();
			if (!string.IsNullOrWhiteSpace(exe) && File.Exists(exe))
			{
				Process.Start(new ProcessStartInfo(exe)
				{
					UseShellExecute = true
				});
				return true;
			}
		}
		catch (Exception ex)
		{
			LogHelper.LogError(ex, "[加群] 唤起 QQ 失败");
		}
		return false;
	}

	private static string? FindQqExecutable()
	{
		Process[] processesByName = Process.GetProcessesByName("QQ");
		foreach (Process process in processesByName)
		{
			try
			{
				string path = process.MainModule?.FileName;
				if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
				{
					return path;
				}
			}
			catch
			{
			}
		}
		string[] candidates = new string[4]
		{
			Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Tencent", "QQNT", "QQ.exe"),
			Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Tencent", "QQNT", "QQ.exe"),
			Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Tencent", "QQ", "Bin", "QQ.exe"),
			Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tencent", "QQ", "QQ.exe")
		};
		string[] array = candidates;
		foreach (string candidate in array)
		{
			if (File.Exists(candidate))
			{
				return candidate;
			}
		}
		return null;
	}

	[DllImport("user32.dll")]
	private static extern bool SetForegroundWindow(nint hWnd);

	[DllImport("user32.dll")]
	private static extern bool ShowWindow(nint hWnd, int nCmdShow);

	public static bool TryCopyGroupNumber()
	{
		try
		{
			DataPackage package = new DataPackage();
			package.SetText("1124833900");
			Clipboard.SetContent(package);
			Clipboard.Flush();
			return true;
		}
		catch (Exception ex)
		{
			LogHelper.LogError(ex, "[加群] 复制群号失败");
			return false;
		}
	}

	public static void CopyGroupNumberWithToast()
	{
		bool ok = TryCopyGroupNumber();
		MainWindow.Instance?.ShowToast(ok ? "已复制 QQ 群号 1124833900" : "复制失败，请手动记下群号 1124833900", ok);
	}

	public static async Task ShowJoinPromptAsync(string title, string message, string primaryText = "一键加群")
	{
		try
		{
			MainWindow window = MainWindow.Instance;
			if (window == null || window.Content == null || window.Content.XamlRoot == null)
			{
				window?.ShowToast(message + " 群号 1124833900（更新 DLL / 反馈问题 / 崩溃日志）");
				return;
			}
			ContentDialog dialog = new ContentDialog
			{
				Title = title,
				Content = message,
				PrimaryButtonText = primaryText,
				CloseButtonText = "稍后",
				DefaultButton = ContentDialogButton.Primary,
				XamlRoot = window.Content.XamlRoot
			};
			if (await DialogGate.ShowAsync(dialog) == ContentDialogResult.Primary)
			{
				OpenQqGroup();
			}
		}
		catch (Exception ex)
		{
			Exception ex2 = ex;
			LogHelper.LogError(ex2, "[加群] 弹窗打开失败");
		}
	}
}
