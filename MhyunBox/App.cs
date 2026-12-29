using System;
using System.CodeDom.Compiler;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using MhyunBox.MhyunBox_XamlTypeInfo;
using MhyunBox.Pages;
using MhyunBox.Services;
using MhyunBox.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Markup;
using Microsoft.Win32;
using WinRT;
using WinRT.MhyunBoxVtableClasses;

namespace MhyunBox;

[WinRTRuntimeClassName("Microsoft.UI.Xaml.IApplicationOverrides")]
public partial class App : Application, IXamlMetadataProvider
{
	internal static class AppIdentity
	{
		private struct PROPERTYKEY
		{
			public Guid fmtid;

			public int pid;
		}

		[StructLayout(LayoutKind.Explicit, Size = 24)]
		private struct PROPVARIANT
		{
			[FieldOffset(0)]
			public ushort vt;

			[FieldOffset(8)]
			public nint pwszVal;
		}

		[ComImport]
		[Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
		[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
		private interface IPropertyStore
		{
			void GetCount(out uint count);

			void GetAt(uint index, out PROPERTYKEY key);

			void GetValue(ref PROPERTYKEY key, out PROPVARIANT value);

			void SetValue(ref PROPERTYKEY key, ref PROPVARIANT value);

			void Commit();
		}

		public const string Aumid = "MhyUnBox";

		public const string DisplayName = "MhyUnBox";

		private static readonly Guid AppUserModelFmtid = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");

		private static readonly object Sync = new object();

		private static bool _applied;

		private static bool _aumidSet;

		private static int _aumidHr = int.MinValue;

		private static string? _aumidEarlyError;

		private const int IdentityRev = 5;

		private const string IdentityStoreKey = "Software\\MhyUnBox";

		private static int _identityRevAtStartup;

		private const uint SHCNE_CREATE = 2u;

		private const uint SHCNE_UPDATEDIR = 4096u;

		private const uint SHCNE_UPDATEITEM = 8192u;

		private const uint SHCNF_PATHW = 5u;

		public static string ResolvedAumid { get; private set; } = "MhyUnBox";

		[DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
		private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);

		[DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
		private static extern int GetCurrentProcessExplicitAppUserModelID(out nint appId);

		[DllImport("ole32.dll")]
		private static extern void CoTaskMemFree(nint ptr);

		internal static void SetAumidEarly()
		{
			lock (Sync)
			{
				if (_aumidSet)
				{
					return;
				}
				_aumidSet = true;
				ResolvedAumid = "MhyUnBox";
				try
				{
					_aumidHr = SetCurrentProcessExplicitAppUserModelID(ResolvedAumid);
				}
				catch (Exception ex)
				{
					_aumidHr = int.MinValue;
					_aumidEarlyError = ex.GetType().Name + ": " + ex.Message;
				}
			}
		}

		internal static void Apply()
		{
			lock (Sync)
			{
				if (_applied)
				{
					return;
				}
				_applied = true;
				SetAumidEarly();
				try
				{
					string actual = TryReadCurrentAumid();
					LogHelper.Log($"[AUMID] 目标=[{ResolvedAumid}] hr=0x{_aumidHr:X8} 回读=[{actual ?? "读取失败"}] earlyError=[{_aumidEarlyError ?? ""}]");
					if (!string.Equals(actual, ResolvedAumid, StringComparison.Ordinal))
					{
						int retry = SetCurrentProcessExplicitAppUserModelID(ResolvedAumid);
						string actual2 = TryReadCurrentAumid();
						LogHelper.Log($"[AUMID] 补救设置 hr=0x{retry:X8} 回读=[{actual2 ?? "读取失败"}]");
					}
				}
				catch (Exception ex)
				{
					LogHelper.LogError(ex, "[AUMID] 回读校验失败");
				}
				try
				{
					LoadIdentityRev();
					EnsureStartMenuShortcut();
				}
				catch (Exception ex2)
				{
					LogHelper.LogError(ex2, "[AUMID] 开始菜单登记失败");
				}
				try
				{
					RegisterRegistryIdentity("MhyUnBox");
				}
				catch (Exception ex3)
				{
					LogHelper.LogError(ex3, "[AUMID] 注册表登记失败");
				}
			}
		}

		private static string? TryReadCurrentAumid()
		{
			nint ptr = IntPtr.Zero;
			try
			{
				return (GetCurrentProcessExplicitAppUserModelID(out ptr) == 0 && ptr != IntPtr.Zero) ? Marshal.PtrToStringUni(ptr) : null;
			}
			catch
			{
				return null;
			}
			finally
			{
				if (ptr != IntPtr.Zero)
				{
					CoTaskMemFree(ptr);
				}
			}
		}

		private static void LoadIdentityRev()
		{
			try
			{
				using RegistryKey state = Registry.CurrentUser.CreateSubKey("Software\\MhyUnBox");
				_identityRevAtStartup = ((state.GetValue("IdentityRev") is int i) ? i : 0);
			}
			catch
			{
				_identityRevAtStartup = 0;
			}
		}

		private static void RegisterRegistryIdentity(string aumid)
		{
			try
			{
				string exe = Environment.ProcessPath ?? "";
				string icon = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
				try
				{
					Registry.CurrentUser.DeleteSubKeyTree("Software\\Classes\\AppUserModelId\\MhyunBox.MhyunBox", throwOnMissingSubKey: false);
				}
				catch
				{
				}
				using RegistryKey key = Registry.CurrentUser.CreateSubKey("Software\\Classes\\AppUserModelId\\" + aumid);
				key.SetValue("DisplayName", "MhyUnBox", RegistryValueKind.String);
				if (!string.IsNullOrWhiteSpace(exe) && File.Exists(exe))
				{
					key.SetValue("IconUri", exe, RegistryValueKind.String);
					key.SetValue("AppPath", exe, RegistryValueKind.String);
				}
				if (File.Exists(icon))
				{
					key.SetValue("DisplayIcon", icon, RegistryValueKind.String);
				}
				LogHelper.Log("[AUMID] 注册表身份已登记: " + aumid + " / MhyUnBox / IconUri=" + exe);
				try
				{
					SHChangeNotify(134217728u, 0u, IntPtr.Zero, IntPtr.Zero);
				}
				catch
				{
				}
			}
			catch (Exception ex)
			{
				LogHelper.LogError(ex, "[AUMID] 注册身份失败");
			}
		}

		[DllImport("shell32.dll")]
		private static extern void SHChangeNotify(uint wEventId, uint uFlags, nint dwItem1, nint dwItem2);

		private static void EnsureStartMenuShortcut()
		{
			try
			{
				string exe = Environment.ProcessPath ?? "";
				if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
				{
					return;
				}
				string programs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "Windows", "Start Menu", "Programs");
				string lnk = Path.Combine(programs, "MhyUnBox.lnk");
				if (_identityRevAtStartup < 5 && File.Exists(lnk))
				{
					try
					{
						File.Delete(lnk);
						LogHelper.Log("[AUMID] 身份属性升级，重建开始菜单快捷方式");
					}
					catch
					{
					}
				}
				bool exists = File.Exists(lnk);
				string target = (exists ? ReadShortcutTarget(lnk) : null);
				bool rebuilt = false;
				if (!exists || !string.Equals(target, exe, StringComparison.OrdinalIgnoreCase))
				{
					Directory.CreateDirectory(programs);
					Type shellType = Type.GetTypeFromProgID("WScript.Shell");
					object shell = ((shellType == null) ? null : System.Activator.CreateInstance(shellType));
					if (shellType == null || shell == null)
					{
						return;
					}
					object sc = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[1] { lnk });
					Type t = sc.GetType();
					t.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[1] { exe });
					t.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[1] { Path.GetDirectoryName(exe) ?? "" });
					t.InvokeMember("IconLocation", BindingFlags.SetProperty, null, sc, new object[1] { exe + ",0" });
					t.InvokeMember("Description", BindingFlags.SetProperty, null, sc, new object[1] { "MhyUnBox" });
					t.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
					rebuilt = true;
					LogHelper.Log("[AUMID] 开始菜单快捷方式已创建: " + lnk);
				}
				if (rebuilt || _identityRevAtStartup < 5)
				{
					NotifyShellShortcutUpdated(lnk);
					MarkIdentityRev();
				}
			}
			catch (Exception ex)
			{
				LogHelper.Log("[AUMID] 开始菜单快捷方式降级: " + ex.Message);
			}
		}

		private static void MarkIdentityRev()
		{
			try
			{
				using RegistryKey key = Registry.CurrentUser.CreateSubKey("Software\\MhyUnBox");
				key.SetValue("IdentityRev", 5, RegistryValueKind.DWord);
			}
			catch
			{
			}
		}

		[DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHChangeNotify")]
		private static extern void SHChangeNotifyPath(uint wEventId, uint uFlags, string dwItem1, string? dwItem2);

		internal static void NotifyShellShortcutUpdated(string lnk)
		{
			try
			{
				SHChangeNotifyPath(2u, 5u, lnk, null);
				SHChangeNotifyPath(8192u, 5u, lnk, null);
				string dir = Path.GetDirectoryName(lnk);
				if (!string.IsNullOrWhiteSpace(dir))
				{
					SHChangeNotifyPath(4096u, 5u, dir, null);
				}
				LogHelper.Log("[AUMID] 已通知 shell 刷新开始菜单应用项: " + Path.GetFileName(lnk));
			}
			catch (Exception ex)
			{
				LogHelper.DebugError(ex, "[AUMID] 通知 shell 刷新失败");
			}
		}

		private static string? ReadShortcutTarget(string lnk)
		{
			try
			{
				Type shellType = Type.GetTypeFromProgID("WScript.Shell");
				object shell = ((shellType == null) ? null : System.Activator.CreateInstance(shellType));
				if (shellType == null || shell == null)
				{
					return null;
				}
				object sc = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[1] { lnk });
				return sc.GetType().InvokeMember("TargetPath", BindingFlags.GetProperty, null, sc, null) as string;
			}
			catch
			{
				return null;
			}
		}

		[DllImport("ole32.dll")]
		private static extern int PropVariantClear(ref PROPVARIANT pv);
	}

	internal static class AppIdentityBootstrap
	{
		[ModuleInitializer]
		internal static void Initialize()
		{
			try
			{
				string host = Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? "");
				if (string.Equals(host, "MhyunBox", StringComparison.OrdinalIgnoreCase) || string.Equals(host, "MhyUnBox", StringComparison.OrdinalIgnoreCase))
				{
					AppIdentity.SetAumidEarly();
				}
			}
			catch (Exception ex)
			{
				LogHelper.LogError(ex, "[AUMID] 模块初始化身份登记失败");
			}
		}
	}

	public const string AppUserModelId = "MhyUnBox";

	private const uint SemFailCriticalErrors = 1u;

	private const uint SemNoGpFaultErrorBox = 2u;

	private const uint SemNoOpenFileErrorBox = 32768u;

	private static Mutex? _singleInstanceMutex;

	private static bool _roleDedupeLoopStarted;

	private bool _contentLoaded;

	private XamlMetaDataProvider __appProvider;

	public static Window? MainWindow { get; private set; }

	private XamlMetaDataProvider _AppProvider
	{
		get
		{
			if (__appProvider == null)
			{
				__appProvider = new XamlMetaDataProvider();
			}
			return __appProvider;
		}
	}

	public App()
	{
		SetErrorMode(32771u);
		try
		{
			LogHelper.DebugEnabled = SettingsManager.Instance.DebugMode;
		}
		catch
		{
		}
		if (!SingleInstance.TryClaim())
		{
			Environment.Exit(0);
			return;
		}
		RegisterAppUserModelIdIcon();
		InitializeComponent();
		UnhandledException += App_UnhandledException;
		AppDomain.CurrentDomain.UnhandledException += (object sender, System.UnhandledExceptionEventArgs args) =>
		{
			try
			{
				LogHelper.CriticalError((args.ExceptionObject as Exception) ?? new Exception("非托管异常"), "未处理异常(进程级)");
			}
			catch
			{
			}
		};
		TaskScheduler.UnobservedTaskException += (object sender, UnobservedTaskExceptionEventArgs args) =>
		{
			args.SetObserved();
			try
			{
				LogHelper.CriticalError(args.Exception, "未处理异常(后台任务)");
			}
			catch
			{
			}
		};
		WarmFileCache();
	}

	[DllImport("kernel32.dll")]
	private static extern uint SetErrorMode(uint uMode);

	private static void WarmFileCache()
	{
		try
		{
			Task.Run(() =>
			{
				try
				{
					string baseDirectory = AppContext.BaseDirectory;
					List<string> list = new List<string>();
					string[] array = new string[4] { "*.dll", "*.exe", "*.xbf", "*.pri" };
					string[] array2 = array;
					string[] array3 = array2;
					foreach (string searchPattern in array3)
					{
						try
						{
							list.AddRange(Directory.GetFiles(baseDirectory, searchPattern, SearchOption.TopDirectoryOnly));
						}
						catch
						{
						}
					}
					byte[] array4 = new byte[65536];
					foreach (string current in list)
					{
						try
						{
							using FileStream fileStream = new FileStream(current, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
							while (fileStream.Read(array4, 0, array4.Length) > 0)
							{
							}
						}
						catch
						{
						}
					}
					LogHelper.Log("[自愈] 文件缓存预热完成: " + list.Count + " 个文件");
				}
				catch (Exception ex)
				{
					LogHelper.LogError(ex, "[自愈] 文件缓存预热失败");
				}
			});
		}
		catch
		{
		}
	}

	internal static void RegisterAppUserModelIdIcon()
	{
		AppIdentity.Apply();
	}

	protected override void OnLaunched(LaunchActivatedEventArgs args)
	{
		ThemeHelper.ApplySolidComboPopup();
		if (!CliArgs.Process(Environment.GetCommandLineArgs()) && AcquireSingleInstance())
		{
			MainWindow = new MainWindow();
			MainWindow.Activate();
			ApplyDebugModeOnStartup();
			HandleBootState();
			TryAutoStartCapture();
			TryAutoStartProxy();
			TryAutoStartClientCards();
			TryAutoLaunchOfficialClient();
			TryAutoStartTools();
			MarketTokenService.StartBackgroundSync();
			MhyCptdBridge.Start();
			MemoryDiagnosticsService.Start();
			MhyunBox.MainWindow.Instance?.ScheduleGameProcessDetection();
			if (Environment.GetCommandLineArgs().Any((string a) => string.Equals(a, "--hidden", StringComparison.OrdinalIgnoreCase)))
			{
				MhyunBox.MainWindow.Instance?.HideToTrayOnStartup();
			}
		}
	}

	private static bool AcquireSingleInstance()
	{
		try
		{
			_singleInstanceMutex = new Mutex(initiallyOwned: true, "MhyUnBox.SingleInstance", out var createdNew);
			if (createdNew)
			{
				return true;
			}
			try
			{
				Process[] processesByName = Process.GetProcessesByName("MhyUnBox");
				foreach (Process p in processesByName)
				{
					if (p.Id != Environment.ProcessId && p.MainWindowHandle != IntPtr.Zero)
					{
						SetForegroundWindow(p.MainWindowHandle);
						break;
					}
				}
			}
			catch
			{
			}
			LogHelper.Log("[程序] 已有一个脱盒进程在运行，本次启动自动退出");
			Environment.Exit(0);
			return false;
		}
		catch
		{
			return true;
		}
	}

	[DllImport("user32.dll")]
	private static extern bool SetForegroundWindow(nint hWnd);

	private static void ApplyDebugModeOnStartup()
	{
		try
		{
			ProxyCaptureService.SetCaptureLogEnabled(SettingsManager.Instance.DebugMode);
			NexusEndpointService.SyncModDebugFlag(SettingsManager.Instance.DebugMode);
			LogHelper.Log("[调试模式] 启动时状态=" + (SettingsManager.Instance.DebugMode ? "开（产出程序日志与抓包日志）" : "关（不产出冗余日志，仅保留错误日志）"));
		}
		catch (Exception ex)
		{
			LogHelper.LogError(ex, "[调试模式] 启动初始化失败");
		}
	}

	private static void HandleBootState()
	{
		try
		{
			AppSettings instance = SettingsManager.Instance;
			long tickCount = Environment.TickCount64;
			if (instance.AutoStartBootTick64 == 0L || instance.AutoStartBootTick64 != tickCount)
			{
				instance.AutoStartBootTick64 = tickCount;
				instance.AutoStartFired = false;
				instance.GameDetectedThisBoot = false;
				SettingsManager.Save(instance);
				LogHelper.Log("[开机状态] 检测到新的开机会话：自启动工具与游戏进程检测已重置（每次开机仅触发一次）");
			}
		}
		catch (Exception ex)
		{
			LogHelper.LogError(ex, "[开机状态] 处理失败");
		}
	}

	private static void TryAutoStartTools()
	{
		AppSettings settings = SettingsManager.Instance;
		if (settings.AutoStartFired)
		{
			LogHelper.Log("[自启] 自启动工具已触发过，本次跳过");
			return;
		}
		settings.AutoStartFired = true;
		SettingsManager.Save(settings);
		Task.Run(async () =>
		{
			try
			{
				await Task.Delay(800);
				List<string> list = new List<string>();
				string text = settings.AutoStartFolder?.Trim() ?? "";
				if (!string.IsNullOrWhiteSpace(text) && Directory.Exists(text))
				{
					list.AddRange(Directory.GetFiles(text, "*.bat"));
					list.AddRange(Directory.GetFiles(text, "*.exe"));
				}
				if (settings.AutoStartNapCatFiles != null)
				{
					foreach (string autoStartNapCatFile in settings.AutoStartNapCatFiles)
					{
						if (!string.IsNullOrWhiteSpace(autoStartNapCatFile) && File.Exists(autoStartNapCatFile))
						{
							list.Add(autoStartNapCatFile);
						}
					}
				}
				int num = 0;
				bool autoStartHidden = settings.AutoStartHidden;
				foreach (string item in list.Distinct())
				{
					try
					{
						string fileName = item;
						string arguments = "";
						bool flag = item.EndsWith(".bat", StringComparison.OrdinalIgnoreCase) || item.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase);
						if (autoStartHidden & flag)
						{
							fileName = "cmd.exe";
							arguments = "/c \"" + item + "\"";
						}
						ProcessStartInfo processStartInfo = new ProcessStartInfo(fileName, arguments)
						{
							WorkingDirectory = Path.GetDirectoryName(item),
							UseShellExecute = true
						};
						if (autoStartHidden)
						{
							processStartInfo.WindowStyle = ProcessWindowStyle.Hidden;
							processStartInfo.CreateNoWindow = true;
						}
						Process.Start(processStartInfo);
						num++;
						LogHelper.Log("[自启] 自启动工具已启动: " + item + (autoStartHidden ? "（隐藏窗口）" : ""));
					}
					catch (Exception ex)
					{
						LogHelper.LogError(ex, "[自启] 自启动工具启动失败: " + item);
					}
				}
				LogHelper.Log($"[自启] 自启动工具执行完成，本次启动 {num} 个（后续启动不再触发）");
			}
			catch (Exception ex2)
			{
				Exception ex3 = ex2;
				Exception ex4 = ex3;
				LogHelper.LogError(ex4, "[自启] 自启动工具执行失败");
			}
		});
	}

	private static void TryAutoStartCapture()
	{
		string capturePresetName = CliArgs.CapturePresetName;
		if (string.IsNullOrWhiteSpace(capturePresetName))
		{
			return;
		}
		if (!ActivationService.IsActivated)
		{
			LogHelper.Log("[CLI] --capture " + capturePresetName + " 未生效：未激活");
			return;
		}
		ServerPreset serverPreset = ServerPresets.Find(capturePresetName);
		if (serverPreset == null || serverPreset.IsPending)
		{
			LogHelper.Log("[CLI] --capture " + capturePresetName + " 未生效：预设不存在");
			return;
		}
		int proxyListenPort = SettingsManager.Instance.ProxyListenPort;
		ProxyCaptureService.TargetFromHandshake = true;
		ProxyCaptureService.StartBatch(new List<ProxyCaptureService.ProxyBinding>
		{
			new ProxyCaptureService.ProxyBinding
			{
				ListenPort = proxyListenPort,
				LoginName = CliArgs.LoginNameOverride,
				AuthAccountIndex = CliArgs.AuthAccountIndex,
				AuthAccountKey = ProxyStarter.AuthKeyAt(CliArgs.AuthAccountIndex)
			}
		}, serverPreset.Host, serverPreset.Port);
		string value = ((CliArgs.AuthAccountIndex >= 0) ? $" (账号 {CliArgs.AuthAccountIndex} 认证@{CliArgs.LoginNameOverride ?? "不变名"})" : " (无认证)");
		LogHelper.Log($"[CLI] 代理已自动启动: 127.0.0.1:{proxyListenPort} -> {serverPreset.Host}:{serverPreset.Port} (预设 {serverPreset.Name}){value}");
	}

	private static void TryAutoStartProxy()
	{
		AppSettings instance = SettingsManager.Instance;
		if (!ActivationService.IsActivated)
		{
			LogHelper.Log("[自启] 程序自启代理未生效：未激活");
			return;
		}
		bool botsStarted = NexusEndpointService.TryAutoStartBotsOnLaunch();
		bool serverStarted = false;
		if (!instance.AutoStartProxyOnStartup)
		{
			LogHelper.Log("[自启] 服务器代理自启开关 = 关，不自动恢复服务器代理");
		}
		else if (ProxyCaptureService.HasServerProxies())
		{
			LogHelper.Log("[自启] 服务器代理已在运行，跳过恢复");
			serverStarted = true;
		}
		else
		{
			serverStarted = TryRestoreServerProxy(instance);
		}
		if ((botsStarted | serverStarted) && instance.AutoStartPcl)
		{
			TryAutoLaunchPcl(instance);
		}
		if (_roleDedupeLoopStarted)
		{
			return;
		}
		_roleDedupeLoopStarted = true;
		Task.Run(async () =>
		{
			while (true)
			{
				try
				{
					await Task.Delay(TimeSpan.FromSeconds(30.0)).ConfigureAwait(continueOnCapturedContext: false);
					int removed = NexusEndpointService.DedupeRoleProxiesAndRetarget(NexusEndpointService.ResolveGameDir());
					if (removed > 0)
					{
						LogHelper.Log("[代理抓取] 巡检去重：已停掉 " + removed + " 条重复的角色代理");
					}
				}
				catch
				{
				}
			}
		});
	}

	private static void TryAutoStartClientCards()
	{
		try
		{
			if (!ActivationService.IsActivated)
			{
				LogHelper.Log("[自启动] 客户端卡自启未生效：未激活");
				return;
			}
			List<ClientLaunchCard> cards = SettingsManager.Instance.ClientLaunchCards ?? new List<ClientLaunchCard>();
			int started = 0;
			foreach (ClientLaunchCard card in cards)
			{
				if (card != null && card.AutoStart)
				{
					OfficialClientLaunchResult r = RoleLauncherPanel.LaunchCardSilent(card);
					LogHelper.Log("[自启动] 客户端卡「" + card.Name + "」→ " + r.Message);
					if (r.Ok)
					{
						started++;
					}
				}
			}
			List<string> presetNames = SettingsManager.Instance.AutoStartClientPresets ?? new List<string>();
			foreach (string presetName in presetNames)
			{
				ServerPreset preset = ServerPresets.Find(presetName);
				if (preset != null)
				{
					OfficialClientLaunchResult r2 = RoleLauncherPanel.LaunchPresetSilent(preset);
					LogHelper.Log("[自启动] 预设「" + presetName + "」→ " + r2.Message);
					if (r2.Ok)
					{
						started++;
					}
				}
			}
			if (started > 0)
			{
				MhyunBox.MainWindow.Instance?.ShowToast("已按「自启动客户端」拉起 " + started + " 个客户端");
			}
		}
		catch (Exception ex)
		{
			LogHelper.LogError(ex, "[自启动] 客户端卡启动失败");
		}
	}

	private static bool TryRestoreServerProxy(AppSettings instance)
	{
		ProxyCaptureService.TargetFromHandshake = true;
		List<ProxyCaptureService.ProxyBinding> list = ProxyStarter.BuildLastLaunchBindings(out var source, out var summary, out var skippedReasons);
		if (list.Count > 0)
		{
			ServerPreset serverPreset = ServerPresets.Find(list[0].TargetHost);
			ProxyCaptureService.StartBatch(list, list[0].TargetHost ?? "", list[0].TargetPort);
			string text = string.Join("、", list.Select((ProxyCaptureService.ProxyBinding b) => b.ListenPort.ToString()));
			ProxyCaptureService.AutoStartPresetName = serverPreset?.Name ?? "";
			ProxyCaptureService.AutoStartPorts = text;
			LogHelper.Log($"[自启] 按上次启动方式恢复服务器代理（{source} {summary}）：共 {list.Count} 个角色端口，端口: {text}");
			foreach (string item in skippedReasons)
			{
				LogHelper.Log("[自启] 跳过：" + item);
			}
			return true;
		}
		string text2 = instance.ProxyPresetName?.Trim() ?? "";
		ServerPreset serverPreset2 = (string.IsNullOrWhiteSpace(text2) ? null : ServerPresets.Find(text2));
		if (serverPreset2 == null || serverPreset2.IsPending)
		{
			LogHelper.Log("[自启] 程序自启代理未生效：无上次启动记录，且预设不存在 (" + text2 + ")");
			MhyunBox.MainWindow.Instance?.ShowToast("[自启] 没有上次启动记录可恢复，请先在快速启动或代理启动页手动启动一次代理。");
			return false;
		}
		int basePort = ((instance.ProxyListenPort > 0) ? instance.ProxyListenPort : 25565);
		List<ProxyCaptureService.ProxyBinding> list2 = ProxyStarter.BuildSavedBindings(instance, serverPreset2, basePort, out var usedSaved);
		string value;
		if (usedSaved)
		{
			value = "按上次记录启动：共 " + list2.Count + " 个账号/角色入口";
		}
		else
		{
			list2 = ProxyStarter.BuildRoleBindings(serverPreset2, basePort);
			value = "角色流：共 " + list2.Count + " 个账号/角色入口";
		}
		if (list2.Count == 0)
		{
			LogHelper.Log("[自启] 没有可用角色，服务器代理未启动（不回退直连）");
			MhyunBox.MainWindow.Instance?.ShowToast("[自启] 没有可用角色，代理未启动（不回退直连）。请先在「账号绑定」页刷新角色。");
			return false;
		}
		ProxyCaptureService.StartBatch(list2, serverPreset2.Host, serverPreset2.Port);
		string text3 = string.Join("、", list2.Select((ProxyCaptureService.ProxyBinding b) => b.ListenPort.ToString()));
		ProxyCaptureService.AutoStartPresetName = serverPreset2.Name;
		ProxyCaptureService.AutoStartPorts = text3;
		if (!ProxyCaptureService.HasEarliestRecord())
		{
			ProxyStarter.RememberStarted(serverPreset2, list2);
		}
		else
		{
			LogHelper.Log("[自启] 已有最早自启记录（" + instance.LastProxyPresetName + "），本次不覆盖其配置与端口");
		}
		LogHelper.Log($"[自启] 服务器代理已自动启动: 预设 {serverPreset2.Name} ({serverPreset2.Host}:{serverPreset2.Port}) {value}，端口: {text3}");
		return true;
	}

	private static void TryAutoLaunchOfficialClient()
	{
		AppSettings settings = SettingsManager.Instance;
		int port = CliArgs.LaunchOfficialPort;
		if (port <= 0)
		{
			port = CliArgs.FakeLauncherProxyPort;
		}
		if (port <= 0 && settings.AutoStartOfficialClient)
		{
			int[] activePorts = ProxyCaptureService.ActivePorts;
			if (activePorts.Length != 0)
			{
				port = activePorts[0];
			}
		}
		if (port <= 0)
		{
			return;
		}
		string role = ((!string.IsNullOrWhiteSpace(CliArgs.LoginNameOverride)) ? CliArgs.LoginNameOverride : settings.OfficialClientRole);
		int accountIndex = CliArgs.AuthAccountIndex;
		string rootOverride = CliArgs.OfficialClientRootOverride;
		Task.Run(async () =>
		{
			try
			{
				await Task.Delay(1500);
				int fakeProxyPort = CliArgs.FakeLauncherProxyPort;
				if (fakeProxyPort <= 0 && settings.AutoStartOfficialClient)
				{
					fakeProxyPort = port;
				}
				int gameType = 1;
				int launcherPort = 0;
				if (fakeProxyPort > 0)
				{
					FakeLauncherService fake = FakeLauncherService.Start(9876, "127.0.0.1", fakeProxyPort, "MhyunBox");
					gameType = 2;
					launcherPort = fake.Port;
					LogHelper.Log("[假启动器] 已启动，端口 " + fake.Port + "，房间指向 127.0.0.1:" + fakeProxyPort + "，GameType=2");
				}
				string memoryArg = "-Xmx" + RoleLauncherPanel.ResolveMemoryMb() + "M";
				string extraJvm = RoleLauncherPanel.ResolveJvmArgs();
				LogHelper.Log("[官方客户端] 启动内存参数：" + memoryArg + ((extraJvm.Length == 0) ? "" : ("，附加参数 " + extraJvm)));
				OfficialClientLaunchResult r = OfficialClientLauncher.Launch(port, role, accountIndex, rootOverride, consoleJava: false, null, gameType, launcherPort, CliArgs.Uid, null, null, null, memoryArg, extraJvm);
				if (!r.Ok)
				{
					LogHelper.Log("[官方客户端] 脱盒启动失败：" + r.Message);
					MhyunBox.MainWindow.Instance?.ShowToast("[官方客户端] " + r.Message);
				}
			}
			catch (Exception ex)
			{
				Exception ex2 = ex;
				LogHelper.LogError(ex2, "[官方客户端] 脱盒启动异常");
			}
		});
	}

	private static void TryAutoLaunchPcl(AppSettings settings)
	{
		Task.Run(async () =>
		{
			try
			{
				await Task.Delay(1500);
				string text = (settings.PclPath ?? "").Trim();
				if (string.IsNullOrWhiteSpace(text) || !File.Exists(text))
				{
					LogHelper.Log("[PCL] 自启PCL未生效：未找到启动器 " + text);
				}
				else
				{
					int num = settings.PclJoinPort;
					if (num < 1 || num > 65535)
					{
						int[] activePorts = ProxyCaptureService.ActivePorts;
						num = ((activePorts.Length != 0) ? activePorts[0] : ((settings.ProxyListenPort > 0) ? settings.ProxyListenPort : 25565));
					}
					string text2 = "127.0.0.1:" + num;
					string text3 = PclLauncherService.WriteServerAddress(text, text2, out var written);
					LogHelper.Log("[PCL] 自启直连地址写入: " + text3);
					string jvmMsg = PclLauncherService.WriteJvmArgs(text, out var _);
					LogHelper.Log("[PCL] " + jvmMsg);
					string item = ModInjectService.Inject(text).Message;
					LogHelper.Log("[模组注入] " + item);
					if (written && PclLauncherService.Launch(text))
					{
						LogHelper.Log("[PCL] 自启PCL已启动: " + text + " 直连 " + text2);
					}
				}
			}
			catch (Exception ex)
			{
				Exception ex2 = ex;
				Exception ex3 = ex2;
				LogHelper.LogError(ex3, "[PCL] 自启PCL失败");
			}
		});
	}

	private void App_UnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
	{
		LogHelper.CriticalError(e.Exception, "未处理异常(UI线程)");
		e.Handled = true;
		try
		{
			MhyunBox.MainWindow.Instance?.ShowToast("程序发生异常，即将退出，请查看日志");
		}
		catch
		{
		}
		Environment.Exit(1);
	}

	[GeneratedCode("Microsoft.UI.Xaml.Markup.Compiler", " 3.0.0.2509")]
	[DebuggerNonUserCode]
	public void InitializeComponent()
	{
		if (!_contentLoaded)
		{
			_contentLoaded = true;
			Uri resourceLocator = new Uri("ms-appx:///App.xaml");
			Application.LoadComponent(this, resourceLocator, ComponentResourceLocation.Application);
		}
	}

	[DebuggerNonUserCode]
	public IXamlType GetXamlType(Type type)
	{
		return _AppProvider.GetXamlType(type);
	}

	[DebuggerNonUserCode]
	public IXamlType GetXamlType(string fullName)
	{
		return _AppProvider.GetXamlType(fullName);
	}

	public XmlnsDefinition[] GetXmlnsDefinitions()
	{
		return _AppProvider.GetXmlnsDefinitions();
	}
}
