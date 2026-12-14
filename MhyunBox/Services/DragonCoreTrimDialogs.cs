using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MhyunBox.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WinRT.Interop;
using Windows.Storage.Pickers;
using Windows.System;

namespace MhyunBox.Services;

public static class DragonCoreTrimDialogs
{
	public static bool Busy { get; private set; }

	public static async Task<string?> PickFolderAsync()
	{
		FolderPicker folderPicker = new FolderPicker
		{
			FileTypeFilter = { "*" }
		};
		InitializeWithWindow.Initialize(folderPicker, WindowNative.GetWindowHandle(MainWindow.Instance));
		return (await folderPicker.PickSingleFolderAsync())?.Path;
	}

	public static async Task<string?> PickArchiveAsync(bool zipOnly = false)
	{
		FileOpenPicker fileOpenPicker = new FileOpenPicker
		{
			ViewMode = PickerViewMode.List
		};
		fileOpenPicker.FileTypeFilter.Add(".zip");
		if (!zipOnly)
		{
			fileOpenPicker.FileTypeFilter.Add(".7z");
			fileOpenPicker.FileTypeFilter.Add(".exe");
		}
		InitializeWithWindow.Initialize(fileOpenPicker, WindowNative.GetWindowHandle(MainWindow.Instance));
		return (await fileOpenPicker.PickSingleFileAsync())?.Path;
	}

	public static async Task ShowTrimFlowAsync(XamlRoot xamlRoot)
	{
		string baseline = await PickPackSourceAsync(xamlRoot, "基准包（旧的大体积完整包）");
		if (baseline == null)
		{
			return;
		}
		string baselineDir = await DragonCoreTrimService.ResolvePackDirAsync(baseline);
		if (baselineDir == null)
		{
			await DialogGate.ShowAsync(new ContentDialog
			{
				Title = "无法识别资源包",
				Content = "在所选位置没有找到 DragonCore 资源包（需要含 gui/models/sound 子目录或 .data 文件，或版本客户端目录）。\n所选：\n" + baseline + "\n\n提示：若选的是 .7z / 自解压 exe，需要完整版 7-Zip（装 7-Zip 或把 7z.exe 放到程序目录）；只带内置 7zr 时请改选 .zip 或文件夹。",
				CloseButtonText = "知道了",
				XamlRoot = xamlRoot
			});
			return;
		}
		string current = DragonCoreTrimService.DefaultCandidateDirs().FirstOrDefault();
		string currentRaw = null;
		if (current != null)
		{
			switch (await DialogGate.ShowAsync(new ContentDialog
			{
				Title = "当前包目录",
				Content = "检测到本地 DragonCore 资源包目录：\n" + current + "\n\n使用该目录作为「当前包（最新）」？",
				PrimaryButtonText = "使用该目录",
				SecondaryButtonText = "手动选择…",
				CloseButtonText = "取消",
				DefaultButton = ContentDialogButton.Primary,
				XamlRoot = xamlRoot
			}))
			{
			case ContentDialogResult.None:
				return;
			case ContentDialogResult.Secondary:
				current = await PickPackSourceAsync(xamlRoot, "当前包（元素之诗服务器最新大包，文件夹或压缩包）");
				currentRaw = current;
				if (current == null)
				{
					return;
				}
				break;
			}
		}
		else
		{
			current = await PickPackSourceAsync(xamlRoot, "当前包（元素之诗服务器最新大包，文件夹或压缩包）");
			currentRaw = current;
			if (current == null)
			{
				return;
			}
		}
		string currentDir = await DragonCoreTrimService.ResolvePackDirAsync(current);
		if (currentDir == null)
		{
			await DialogGate.ShowAsync(new ContentDialog
			{
				Title = "无法识别资源包",
				Content = "在所选位置没有找到 DragonCore 资源包（需要含 gui/models/sound 子目录或 .data 文件，或版本客户端目录）。\n所选：\n" + current + "\n\n提示：若选的是 .7z / 自解压 exe，需要完整版 7-Zip（装 7-Zip 或把 7z.exe 放到程序目录）；只带内置 7zr 时请改选 .zip 或文件夹。",
				CloseButtonText = "知道了",
				XamlRoot = xamlRoot
			});
		}
		else
		{
			await RunTrimAsync(xamlRoot, baselineDir, currentDir, currentRaw);
		}
	}

	private static async Task<string?> PickPackSourceAsync(XamlRoot xamlRoot, string title)
	{
		return await DialogGate.ShowAsync(new ContentDialog
		{
			Title = title,
			Content = "选择来源类型：\n・文件夹：DragonCore 资源包目录、版本客户端目录（自动定位其中的 DragonCore）\n・压缩文件：官方新包 zip / 7z / 自解压 exe（自动解压后对比）",
			PrimaryButtonText = "选文件夹",
			SecondaryButtonText = "选压缩文件",
			CloseButtonText = "取消",
			DefaultButton = ContentDialogButton.Primary,
			XamlRoot = xamlRoot
		}) switch
		{
			ContentDialogResult.Primary => await PickFolderAsync(), 
			ContentDialogResult.Secondary => await PickArchiveAsync(), 
			_ => null, 
		};
	}

	private static async Task<string?> PickMergeTargetManuallyAsync(XamlRoot xamlRoot)
	{
		string picked = await PickFolderAsync();
		if (picked == null)
		{
			return null;
		}
		string resolved = await DragonCoreTrimService.ResolvePackDirAsync(picked);
		if (resolved == null)
		{
			await DialogGate.ShowAsync(new ContentDialog
			{
				Title = "无法识别资源包",
				Content = "在所选位置没有找到 DragonCore 资源包。\n所选：\n" + picked,
				CloseButtonText = "知道了",
				XamlRoot = xamlRoot
			});
			return null;
		}
		return resolved;
	}

	private static void SaveMergeTarget(string targetDir)
	{
		try
		{
			AppSettings instance = SettingsManager.Instance;
			if (instance.DragonCoreTargetDir != targetDir)
			{
				instance.DragonCoreTargetDir = targetDir;
				SettingsManager.Save(instance);
			}
		}
		catch (Exception ex)
		{
			LogHelper.LogError(ex, "保存元素客户端 DragonCore 路径失败");
		}
	}

	private static async Task RunTrimAsync(XamlRoot xamlRoot, string baseline, string current, string? currentRaw)
	{
		DispatcherQueue queue = DispatcherQueue.GetForCurrentThread();
		CancellationTokenSource cts = new CancellationTokenSource();
		TextBlock statusText = new TextBlock
		{
			Text = "准备中…",
			TextWrapping = TextWrapping.Wrap,
			MaxWidth = 420.0,
			VerticalAlignment = VerticalAlignment.Center
		};
		StackPanel stackPanel = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Spacing = 12.0
		};
		stackPanel.Children.Add(new ProgressRing
		{
			IsActive = true,
			Width = 28.0,
			Height = 28.0
		});
		stackPanel.Children.Add(statusText);
		ContentDialog progressDialog = new ContentDialog
		{
			Title = "正在裁剪增量包",
			Content = stackPanel,
			CloseButtonText = "取消",
			XamlRoot = xamlRoot
		};
		progressDialog.Closed += delegate
		{
			try
			{
				cts.Cancel();
			}
			catch
			{
			}
		};
		Busy = true;
		Task<ContentDialogResult> dialogTask = DialogGate.ShowAsync(progressDialog);
		try
		{
			DragonCoreTrimService.TrimResult trimResult = await DragonCoreTrimService.TrimAsync(baseline, current, null, (DragonCoreTrimService.TrimProgress p) =>
			{
				queue.TryEnqueue(() =>
				{
					TextBlock textBlock2 = statusText;
					string obj = ((p.Total > 0) ? $"{p.Phase} {p.Done}/{p.Total}" : p.Phase);
					string text = ((p.CurrentFile.Length > 60) ? ("\n" + p.CurrentFile.Substring(p.CurrentFile.Length - 60)) : ((p.CurrentFile.Length > 0) ? ("\n" + p.CurrentFile) : ""));
					textBlock2.Text = obj + text;
				});
			}, cts.Token);
			progressDialog.Hide();
			await dialogTask;
			if (!trimResult.Success)
			{
				await DialogGate.ShowAsync(new ContentDialog
				{
					Title = "裁剪未完成",
					Content = trimResult.Error,
					CloseButtonText = "知道了",
					XamlRoot = xamlRoot
				});
				return;
			}
			try
			{
				Process.Start("explorer.exe", "/select,\"" + trimResult.OutputZip + "\"");
			}
			catch (Exception ex)
			{
				Exception ex4 = ex;
				LogHelper.LogError(ex4, "自动打开增量包目录失败");
			}
			StackPanel stackPanel2 = new StackPanel
			{
				Spacing = 10.0
			};
			stackPanel2.Children.Add(new TextBlock
			{
				Text = $"基准包 {trimResult.BaselineFiles} 个文件\n当前包 {trimResult.CurrentFiles} 个文件\n新增 {trimResult.Added} 个，变更 {trimResult.Changed} 个\n增量原始体积 {(double)trimResult.AddedBytes / 1048576.0:0.0} MB\n耗时 {trimResult.Elapsed.TotalSeconds:0.0} 秒",
				TextWrapping = TextWrapping.Wrap
			});
			if (trimResult.Samples.Count > 0)
			{
				stackPanel2.Children.Add(new TextBlock
				{
					Text = "示例：\n" + string.Join("\n", trimResult.Samples.Take(8)),
					FontSize = 11.0,
					Opacity = 0.7,
					FontFamily = new FontFamily("Consolas"),
					TextWrapping = TextWrapping.Wrap
				});
			}
			TextBlock textBlock = new TextBlock
			{
				Text = trimResult.OutputZip,
				FontSize = 12.0,
				FontFamily = new FontFamily("Consolas"),
				TextWrapping = TextWrapping.Wrap,
				IsTextSelectionEnabled = true
			};
			stackPanel2.Children.Add(textBlock);
			StackPanel resultButtons = new StackPanel
			{
				Orientation = Orientation.Horizontal,
				Spacing = 8.0
			};
			Button button = new Button
			{
				Content = "移到桌面",
				HorizontalAlignment = HorizontalAlignment.Left
			};
			button.Click += delegate
			{
				try
				{
					string text = MoveZipToDesktop(trimResult.OutputZip);
					textBlock.Text = text;
					button.Content = "已移到桌面";
					button.IsEnabled = false;
				}
				catch (Exception ex5)
				{
					LogHelper.LogError(ex5, "移动增量包到桌面失败");
				}
			};
			resultButtons.Children.Add(button);
			Button button2 = new Button
			{
				Content = "打开所在文件夹",
				HorizontalAlignment = HorizontalAlignment.Left
			};
			button2.Click += delegate
			{
				try
				{
					Process.Start("explorer.exe", "/select,\"" + textBlock.Text + "\"");
				}
				catch (Exception ex5)
				{
					LogHelper.LogError(ex5, "打开增量包目录失败");
				}
			};
			resultButtons.Children.Add(button2);
			stackPanel2.Children.Add(resultButtons);
			await DialogGate.ShowAsync(new ContentDialog
			{
				Title = "增量包已生成",
				Content = stackPanel2,
				CloseButtonText = "完成",
				XamlRoot = xamlRoot
			});
			string target = GetKnownMergeTarget();
			if (target != null)
			{
				LogHelper.Force("[DragonCore裁剪] 裁剪完成，自动合并到已知目录: " + target);
				await RunMergeCoreAsync(xamlRoot, trimResult.OutputZip, target);
				SaveMergeTarget(target);
			}
			else if (await DialogGate.ShowAsync(new ContentDialog
			{
				Title = "自动合并",
				Content = "未检测到本地 DragonCore 资源包目录。选择元素客户端的 DragonCore 目录后，程序会自动解压并合并刚生成的增量包。",
				PrimaryButtonText = "选择目录合并…",
				CloseButtonText = "跳过",
				DefaultButton = ContentDialogButton.Primary,
				XamlRoot = xamlRoot
			}) == ContentDialogResult.Primary)
			{
				target = await PickMergeTargetManuallyAsync(xamlRoot);
				if (target != null)
				{
					await RunMergeCoreAsync(xamlRoot, trimResult.OutputZip, target);
					SaveMergeTarget(target);
				}
			}
			if (currentRaw != null)
			{
				await OfferDeleteNewPackAsync(xamlRoot, currentRaw, current, target);
			}
		}
		finally
		{
			DragonCoreTrimService.CleanupTempDir(baseline);
			DragonCoreTrimService.CleanupTempDir(current);
			Busy = false;
		}
	}

	private static string? GetKnownMergeTarget()
	{
		string remembered = SettingsManager.Instance.DragonCoreTargetDir;
		if (!string.IsNullOrEmpty(remembered) && DragonCoreTrimService.LooksLikeDragonCoreDir(remembered))
		{
			return remembered;
		}
		return DragonCoreTrimService.DefaultCandidateDirs().FirstOrDefault();
	}

	private static async Task OfferDeleteNewPackAsync(XamlRoot xamlRoot, string currentRaw, string currentDir, string? target)
	{
		try
		{
			LogHelper.Force($"[DragonCore裁剪] 删除询问：raw={currentRaw} dir={currentDir} target={target}");
			await Task.Delay(300);
			bool isArchive = File.Exists(currentRaw) && DragonCoreTrimService.IsArchivePath(currentRaw);
			if (!isArchive && !Directory.Exists(currentRaw))
			{
				LogHelper.Force("[DragonCore裁剪] 删除询问跳过：来源不存在");
				return;
			}
			if (currentRaw.Contains("MhyDragonTrim_"))
			{
				LogHelper.Force("[DragonCore裁剪] 删除询问跳过：临时目录");
				return;
			}
			if (DragonCoreTrimService.DefaultCandidateDirs().Any((string d) => string.Equals(d.TrimEnd('\\'), currentDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)))
			{
				LogHelper.Force("[DragonCore裁剪] 删除询问跳过：当前包是自动候选目录");
				return;
			}
			if (target != null && string.Equals(target.TrimEnd('\\'), currentDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
			{
				LogHelper.Force("[DragonCore裁剪] 删除询问跳过：新包与合并目标相同");
				return;
			}
			ContentDialog contentDialog = new ContentDialog();
			contentDialog.Title = "释放空间";
			contentDialog.Content = "是否删除新包" + (isArchive ? "压缩包" : "大文件夹") + "？\n" + currentRaw + "\n\n删除后不可恢复（增量包已生成，合并不受影响；正式服务器资源请自行确认不再需要）。";
			contentDialog.PrimaryButtonText = "删除";
			contentDialog.CloseButtonText = "保留";
			contentDialog.DefaultButton = ContentDialogButton.Close;
			contentDialog.XamlRoot = xamlRoot;
			if (await DialogGate.ShowAsync(contentDialog) != ContentDialogResult.Primary)
			{
				return;
			}
			try
			{
				if (isArchive)
				{
					File.Delete(currentRaw);
				}
				else
				{
					Directory.Delete(currentRaw, recursive: true);
				}
			}
			catch (Exception ex)
			{
				LogHelper.LogError(ex, "删除新包失败");
				await DialogGate.ShowAsync(new ContentDialog
				{
					Title = "删除失败",
					Content = ex.Message + "\n\n" + currentRaw,
					CloseButtonText = "知道了",
					XamlRoot = xamlRoot
				});
			}
		}
		catch (Exception ex2)
		{
			Exception ex6 = ex2;
			LogHelper.LogError(ex6, "删除新包流程异常");
		}
	}

	public static async Task ShowMergeFlowAsync(XamlRoot xamlRoot)
	{
		string text = await PickArchiveAsync(zipOnly: true);
		if (text == null)
		{
			return;
		}
		string text2 = GetKnownMergeTarget();
		if (text2 == null)
		{
			text2 = await PickMergeTargetManuallyAsync(xamlRoot);
			if (text2 == null)
			{
				return;
			}
		}
		await RunMergeCoreAsync(xamlRoot, text, text2);
		SaveMergeTarget(text2);
	}

	private static async Task RunMergeCoreAsync(XamlRoot xamlRoot, string zipPath, string targetDir)
	{
		CancellationTokenSource cts = new CancellationTokenSource();
		TextBlock statusText = new TextBlock
		{
			Text = "正在解压合并…",
			TextWrapping = TextWrapping.Wrap,
			VerticalAlignment = VerticalAlignment.Center
		};
		StackPanel stackPanel = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Spacing = 12.0
		};
		stackPanel.Children.Add(new ProgressRing
		{
			IsActive = true,
			Width = 28.0,
			Height = 28.0
		});
		stackPanel.Children.Add(statusText);
		ContentDialog progressDialog = new ContentDialog
		{
			Title = "正在合并增量包",
			Content = stackPanel,
			CloseButtonText = "取消",
			XamlRoot = xamlRoot
		};
		progressDialog.Closed += delegate
		{
			try
			{
				cts.Cancel();
			}
			catch
			{
			}
		};
		bool wasBusy = Busy;
		Busy = true;
		Task<ContentDialogResult> dialogTask = DialogGate.ShowAsync(progressDialog);
		try
		{
			DragonCoreTrimService.MergeResult mergeResult = await DragonCoreTrimService.MergeAsync(zipPath, targetDir, cts.Token);
			progressDialog.Hide();
			await dialogTask;
			await DialogGate.ShowAsync(new ContentDialog
			{
				Title = (mergeResult.Success ? "合并完成" : "合并失败"),
				Content = (mergeResult.Success ? $"已解压覆盖 {mergeResult.Extracted} 个文件到：\n{mergeResult.TargetDir}\n\n进元素之诗服务器后按 O+P 重新加载模型即可生效（无需重启游戏）。" : mergeResult.Error),
				CloseButtonText = "知道了",
				XamlRoot = xamlRoot
			});
		}
		finally
		{
			Busy = wasBusy;
		}
	}

	public static string MoveZipToDesktop(string zipPath)
	{
		string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
		string dest = Path.Combine(desktop, Path.GetFileName(zipPath));
		if (string.Equals(Path.GetFullPath(zipPath), Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase))
		{
			return dest;
		}
		if (File.Exists(dest))
		{
			File.Delete(dest);
		}
		File.Move(zipPath, dest);
		return dest;
	}
}
