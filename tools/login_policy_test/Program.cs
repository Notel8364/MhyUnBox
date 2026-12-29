using System.Text.RegularExpressions;

string root = args.Length > 0 ? Path.GetFullPath(args[0]) : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../"));
int failures = 0;

CheckSource("AccountAutoLoginService.cs", source =>
{
    string ensure = MethodBody(source, "EnsureLoginForAsyncCore");
    return ensure.Contains("ReloginVia4399Async", StringComparison.Ordinal)
        && ensure.Contains("ReloginViaNeteasePasswordAsync", StringComparison.Ordinal);
}, "EnsureLoginForAsyncCore 应同时支持 4399 与网易账密重登");

CheckSource("AccountInvalidationDetector.cs", source =>
    !source.Contains("storedAccount.Is4399", StringComparison.Ordinal),
    "首次失效立即重登不应仅限 4399");

CheckSource("ProxyCaptureService.cs", source =>
{
    string[] forbidden = { "TargetAuthFailAt", "TargetConnectTimes", "ConnectThrottleSync", "MaxActivePerTarget", "ConnectRateWindowSeconds", "MaxConnectsPerWindow", "GlobalConnections", "PerIpConnections" };
    return forbidden.All(value => !source.Contains(value, StringComparison.Ordinal));
}, "角色登录代理链不应保留连接/认证限流闸门");

CheckSource("NeteaseLogin.cs", source =>
{
    string[] forbidden = { "SessionGate", "_lastSessionRequestUtc", "MinSessionIntervalMs", "login-otp 排队超时" };
    return forbidden.All(value => !source.Contains(value, StringComparison.Ordinal));
}, "网易登录请求不应保留 1.2 秒节流或排队超时");

CheckSource("NeteaseAuthBridge.cs", source =>
    !source.Contains("_compatCode10RelogDone", StringComparison.Ordinal),
    "兼容模式自动重登不应被进程级一次性标志限制");

CheckSource("ClientUpdater.cs", source =>
    source.Contains("CleanupHelper.RecycleAfterInstall", StringComparison.Ordinal),
    "资源包安装完成后应调用独立的自动删除策略");

CheckSource("ClientUpdatePage.cs", source =>
    source.Contains("_autoDeletePkgCheck", StringComparison.Ordinal)
    && source.Contains("AutoDeleteResPkgAfterInstall", StringComparison.Ordinal),
    "客户端更新页应提供并持久化安装后自动删除资源包勾选");

CheckSource("CleanupHelper.cs", source =>
    source.Contains("RecycleAfterInstall", StringComparison.Ordinal),
    "清理助手应实现安装后自动删除策略");

CheckSource("SettingsManager.cs", source =>
    !source.Contains("appSettings.AutoCleanupEnabled = true", StringComparison.Ordinal),
    "设置加载时不应强制覆盖用户关闭的自动清理选项");

CheckSource("NeteaseLogin.cs", source =>
{
    string endpoints = MethodBody(source, "GetCoreEndpoints");
    return source.Contains("NormalizeNode", StringComparison.Ordinal)
        && endpoints.Contains("LoginCoreNode", StringComparison.Ordinal)
        && !source.Contains("req1.Headers.Host = \"x19obtcore.nie.netease.com\"", StringComparison.Ordinal)
        && !source.Contains("req2.Headers.Host = \"x19obtcore.nie.netease.com\"", StringComparison.Ordinal);
}, "登录节点自选必须真正作用于 login-otp 接入点与 Host 头");

CheckSource("NeteaseAuthBridge.cs", source =>
    source.Contains("if (IsCompatCode10Message(gsMsg))", StringComparison.Ordinal)
    && !source.Contains("CompatNeteaseLauncher && IsCompatCode10Message(gsMsg)", StringComparison.Ordinal)
    && source.Contains("allowInCompatMode: compatMode", StringComparison.Ordinal)
    && source.Contains("bool envRecovered = await AccountAutoLoginService.TryPlaintextLoginOnEnvironmentBlockAsync", StringComparison.Ordinal)
    && source.Contains("if (!envRecovered || envFresh == null", StringComparison.Ordinal)
    && source.Contains("不再用旧会话继续，避免 login-start 误报 code=10", StringComparison.Ordinal),
    "code=10 必须接入自动重登链（兼容/脱盒均重试），且会话建立兜底失败不得拿旧 token 继续进服");

CheckSource("LoginPage.cs", source =>
    source.Contains("EndManualLogin(manualChannel, account)", StringComparison.Ordinal),
    "账号绑定页手动登录结束必须解除挂起窗口");

CheckSource("ClientUpdater.cs", source =>
    source.Contains("RecycleAfterInstall(pkg, log)", StringComparison.Ordinal)
    && source.Contains("已清理已安装标记", StringComparison.Ordinal),
    "资源包移入回收站后应清理孤立的 .installed 标记");

CheckSource("AccountAutoLoginService.cs", source =>
{
    string endManual = MethodBody(source, "EndManualLogin");
    return endManual.Contains("CookieExpired.Remove(key)", StringComparison.Ordinal)
        && source.Contains("bool allowInCompatMode = false", StringComparison.Ordinal)
        && !source.Contains("EnvironmentBlockPlaintextFired", StringComparison.Ordinal)
        && !source.Contains("TryConsumeEnvironmentBlockTicket", StringComparison.Ordinal)
        && source.Contains("TryPlaintextLoginOnEnvironmentBlockAsync", StringComparison.Ordinal);
}, "手动登录结束应清除失效标记，且登录环境异常明文兜底不得限制每次启动仅一次");

CheckSource("AppSettings.cs", source =>
    source.Contains("public string QuickCardsLayout { get; set; } = \"Groups\";", StringComparison.Ordinal)
    && !source.Contains("ShowProxySettingsCard { get; set; } = true;", StringComparison.Ordinal)
    && source.Contains("new List<string> { \"HomePage\", \"GroupsQuickPage\" }", StringComparison.Ordinal)
    && source.Contains("DefaultsV1113Applied", StringComparison.Ordinal)
    && !source.Contains("AutoDeleteResPkgAfterInstall { get; set; } = true;", StringComparison.Ordinal),
    "v11.1.3 默认值：快速启动角色组、不显示代理设置卡、客户端配置卡不在首页/快速启动显示、安装后自动删除资源包默认关闭");

CheckSource("SettingsManager.cs", source =>
    source.Contains("DefaultsV1113Applied", StringComparison.Ordinal)
    && source.Contains("appSettings.QuickCardsLayout = \"Groups\";", StringComparison.Ordinal)
    && source.Contains("appSettings.ShowProxySettingsCard = false;", StringComparison.Ordinal)
    && source.Contains("appSettings.AutoDeleteResPkgAfterInstall = false;", StringComparison.Ordinal)
    && source.Contains("AutoDeleteResPkgDefaultOffApplied", StringComparison.Ordinal),
    "旧 settings.json 应一次性迁移到 v11.1.3 新默认值（含安装后自动删除资源包默认关闭）");

CheckSource("GroupsQuickPage.cs", source =>
    source.Contains("QuickCardsLayout ?? \"Groups\"", StringComparison.Ordinal)
    && !source.Contains("QuickCardsLayout ?? \"Both\"", StringComparison.Ordinal),
    "快速启动页布局默认应回落到角色组");

CheckSource("MainWindow.cs", source =>
{
    string reload = MethodBody(source, "ReloadCachedPages");
    return reload.Contains("_pageCache[currentType] = current", StringComparison.Ordinal)
        && !reload.Contains("RefreshPagesForTheme", StringComparison.Ordinal);
}, "勾选显示位置时不得重建当前页（否则页面会跳回顶部）");

CheckSource("Pages/SaltSourcePanel.cs", source =>
    source.Contains("内存扫盐值（推荐", StringComparison.Ordinal)
    && source.Contains("推荐优先用内存扫描", StringComparison.Ordinal),
    "首页内存扫盐值应带推荐/建议字样");

CheckSource("ToolsPage.cs", source =>
    source.Contains("威胁清理（扫描+清理）—— 确认中毒后推荐", StringComparison.Ordinal)
    && source.Contains("不确定情况 / 刚发现可疑情况时推荐", StringComparison.Ordinal)
    && source.Contains("点击后没有反应", StringComparison.Ordinal),
    "防护/工具页应有推荐标注与“按下无效则是工具被杀掉”提示");

CheckSource("AppVersion.cs", source =>
    source.Contains("Display = \"v11.1.3\"", StringComparison.Ordinal),
    "程序显示版本应为 v11.1.3");

CheckSource("AccountStore.cs", source =>
    source.Contains("private static string ChannelFamily", StringComparison.Ordinal)
    && source.Contains("ChannelFamily(a.Channel), family, StringComparison.Ordinal", StringComparison.Ordinal)
    && source.Contains("合并回同一账号原行", StringComparison.Ordinal),
    "重新登录（4399/4399pc 渠道别名）必须合并回原账号行，保留角色与索引");

CheckSource("ProxyCaptureService.cs", source =>
    source.Contains("AccountStore.Changed += OnAccountStoreChanged", StringComparison.Ordinal)
    && source.Contains("FindBestAccountCandidate", StringComparison.Ordinal)
    && source.Contains("AdoptBinding(binding, all, best)", StringComparison.Ordinal)
    && source.Contains("并刷新账号绑定到最新会话", StringComparison.Ordinal)
    && source.Contains("AuthAccountKey = (e.Binding.AuthAccountKey", StringComparison.Ordinal),
    "代理侧必须按账号名/可用会话重新对准绑定，并在复用监听与账号库变化时刷新账号绑定");

CheckSource("GroupsQuickPage.cs", source =>
    source.Contains("sameRoleAtPort", StringComparison.Ordinal)
    && source.Contains("正在刷新账号会话绑定", StringComparison.Ordinal)
    && source.Contains("b.AuthAccountKey.Split('|', 2)", StringComparison.Ordinal),
    "快速启动重登后启动同一角色必须刷新已有监听的账号绑定而不是被判占用");

CheckSource("ProxyGroupStarter.cs", source =>
    source.Contains("sameRoleAtPort", StringComparison.Ordinal)
    && source.Contains("正在刷新账号会话绑定", StringComparison.Ordinal),
    "分组启动在账号重新登录后必须能复用监听并刷新账号绑定");

CheckSource("ProxyCapturePage.cs", source =>
    source.Contains("AuthAccountKey = ProxyStarter.AuthKeyAt(roleStartTag.AccountIndex)", StringComparison.Ordinal),
    "角色启动建立的代理绑定必须写入账号键");

Console.WriteLine(failures == 0 ? "ALL POLICY TESTS PASSED" : $"FAILED: {failures} policy check(s)");
return failures == 0 ? 0 : 1;

void CheckSource(string relativePath, Func<string, bool> predicate, string description)
{
    string directory = relativePath.Contains('/') ? ""
        : relativePath.EndsWith("Page.cs", StringComparison.Ordinal) ? "Pages"
        : relativePath is "SettingsManager.cs" or "AppSettings.cs" ? "Settings"
        : relativePath == "MainWindow.cs" ? ""
        : "Services";
    string path = Path.Combine(root, "MhyunBox", directory, relativePath);
    if (!File.Exists(path))
    {
        failures++;
        Console.WriteLine("FAIL " + description + "（缺少文件 " + path + "）");
        return;
    }
    string source = File.ReadAllText(path);
    if (!predicate(source))
    {
        failures++;
        Console.WriteLine("FAIL " + description);
        return;
    }
    Console.WriteLine("PASS " + description);
}

static string MethodBody(string source, string methodName)
{
    Match match = Regex.Match(source, methodName + @"\s*\([^)]*\)\s*\{");
    if (!match.Success)
    {
        return "";
    }
    int start = match.Index + match.Length;
    int depth = 1;
    for (int i = start; i < source.Length; i++)
    {
        if (source[i] == '{') depth++;
        if (source[i] == '}') depth--;
        if (depth == 0) return source.Substring(start, i - start);
    }
    return "";
}
