using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using MhyunBox.Services;
using MhyunBox.Settings;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.UI;

namespace MhyunBox.Pages;

public sealed partial class SessionLogPage : Page
{
	private sealed class SessionItem : INotifyPropertyChanged
	{
		private string _idLabel = "";

		private string _status = "";

		private string _summary = "";

		public long Id;

		public string IdLabel
		{
			get
			{
				return _idLabel;
			}
			set
			{
				if (_idLabel != value)
				{
					_idLabel = value;
					PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("IdLabel"));
				}
			}
		}

		public string Status
		{
			get
			{
				return _status;
			}
			set
			{
				if (_status != value)
				{
					_status = value;
					PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Status"));
				}
			}
		}

		public string Summary
		{
			get
			{
				return _summary;
			}
			set
			{
				if (_summary != value)
				{
					_summary = value;
					PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Summary"));
				}
			}
		}

		public event PropertyChangedEventHandler? PropertyChanged;
	}

	private readonly DispatcherQueue _queue;

	private readonly List<SessionItem> _items = new List<SessionItem>();

	private bool _loading = true;

	private TextBlock _changelogBox;

	private TextBlock _logTailBox;

	private ScrollViewer _logTailScroller;

	private ListView _sessionList;

	private ToggleSwitch _debugModeSwitch;

	private FrameworkElement _logPanel;

	private FrameworkElement _sessionPanel;

	private static SessionLogPage? _instance;

	private static readonly string ChangelogText = LoadChangelogText();

	private const string FallbackChangelogText = "【10.7.4 本次更新】\n· 版本号统一为 v10.7.4：显示版本、程序集版本、安装器版本、DLL 清单与版本提示文本全部同步。\n· 黑屏(Esc)：黑幕覆盖虚拟桌面并外扩 2px，显式置顶压过任务栏；亮度控制改为逐屏 gamma + DDC/CI 物理亮度双路，退出时按原值平滑恢复。\n· 账号会话：代理启动页、快速启动前刷新、客户端更新诊断、账号绑定页自动刷新改为只检测不建会话；真正进服阶段才允许建立新会话，避免不同电脑登录层互顶。\n· 会话多开机器人：机器人卡片在游戏实例内创建后，进服认证失败会按实际进服阶段重建会话并写回本机，修复代理已连上但进不了服务器的问题。\n· 修复登录环境：兼容旧 DPAPI/半损坏设备指纹文件；单文件备份失败只跳过该项并保留原文件；清理会话前挂起自动重登并改用快照，避免偶发“读取设备状态失败/修复无法执行”。\n· 弹窗门控：修复上一次弹窗异常退出后门控残留导致“修复登录环境”点击无反应的问题。\n· 客户端启动与配置：支持直接选择 PCL 的 versions/version 容器并枚举版本；修复布吉岛客户端启动无反应；启动失败提示保留并增加 Toast。\n· 导航栏：长按拖动重排改为 0.2 秒触发，修复拖动重叠、坠落复位、漂移与文字混在一起的问题。\n· 防护/工具：威胁清理脚本加入白名单、隔离备份与精确回滚，新增“威胁清理还原”入口。\n· 首页恢复盐值获取入口并放到最底部，彩蛋按钮并入盐值面板底部。\n· 代理链路：快速启动补齐认证账号键与启动前检测；两条代理入口内的同角色/同目标收敛到同一监听，减少重复连接。\n\n【10.4.0 本次更新】\n· 版式调整：代理流模式开关移入「客户端启动与配置」卡；客户端运行中状态去掉「可继续多开」；直连地址改为只填端口（自动用预设内网地址补全，占位文本改为「例如 19198」）。\n· 客户端启动适配 PCL：官方 1.20.1 找不到时自动回退 PCL/通用 .minecraft（1.12.2-Forge 等），按标准版本 JSON（含 inheritsFrom/libraries/natives 解包）拼命令行，Java 自动优先 8 系。\n· 新增「简易模式」设置：隐藏 首页/服务器列表/日志/会话多开/网速测试/商城/更新客户端 导航项，并自动关闭调试模式。\n· 导航栏「关于」与「防护/工具」位置互换；版本号统一为 v10.4.0。\n· 服务器封面修复：懒加载改为等卡片入树后再取图（此前恒被「卡片已回收」跳过导致黑块）；空结果不再缓存。\n· 会话被顶（code=22）自动重登并重试：覆盖服务器列表/角色列表/创建/删除/撤回/封面。\n\n【9.1.0 本次更新】\n· 设置页下拉选项列表背景改为实色：直接替换弹层模板的 PopupBorder（不再依赖 Acrylic 资源），高 DPI 下不再发糊。\n· 端口不再写死：机器人/行情监听端口被占用时自动改用空闲端口，并把实际端口写回分组角色、实例多开配置和客户端 Nexus 账号，同时清掉旧端口残留账号。\n· 模组热跟随端口变化：客户端运行中账号端口被重排时自动切到新端口重连，不再死连旧端口。\n· 「已在别处登录 / 连接太快」的重连间隔由 30 秒改为 3~6 秒随机。\n· 快速启动里分组/角色改动保存后，实例多开页自动刷新一次角色卡片。\n· 合并版卡入口：补齐 AdventureWorld 模组（缺失会被服务端判「无效的客户端」踢出），并保留 DragonCore 残留界面空指针修复。\n· 版本号统一为 v9.1.0。\n\n【8.3.0 本次更新】\n· 移除账号绑定页的网易 IP 风控提醒横幅，以及其下的全局冷静期、自动链路禁发闸门、「连续失败 3 次暂停 30 分钟」等全部自设限制；会话失效照常重登，程序不再替网易猜门槛。\n· 更新客户端页精简：主区只留「更新资源包 / 取消」，检测地址、逐服拉取、扫描抓包日志、打开目录、裁剪/合并增量包、本地包管理等收进默认折叠的「高级选项」。\n· 所有恒写日志统一接入设置里的调试模式开关；程序命名统一为 MhyUnBox（BakaBox 标题保留）。\n· 版本号统一为 v8.3.0。\n\n【8.1.0 本次更新】\n· 网易登录风控修复：登录出口恢复「跟随系统代理」（对齐 v3.8.0），code=32 立即进入冷静期并停止换点，设备指纹不再替换老用户共享 GUID，周期保活降为 60 分钟且官方启动器运行时整轮跳过。\n· 新增「代理流模式」开关（正常代理登录 / 防DDOS 模式）：首页、设置、代理启动、快速启动、账号绑定五处可切，选项格式与调试模式一致。\n· 自动登录改为账密定时保活（每 6 小时），移除设置页与账号绑定页的冗余保活开关与说明文案；账号绑定页内容块不再被长文案拉宽。\n· 更新客户端支持 .7z 与自解压 .exe 资源包：下载后自动解压、裁剪，检测到已知 DragonCore 目录时直接合并，无需再手动确认。\n· 修复黑底深色主题下 Toast 被遮挡；修复设置页音乐列表播放顺序与循环语义。\n· 媒体卡应用身份统一为 MhyUnBox（应用图标 + 开始菜单 AUMID），第二行不再显示「· 脱盒」；修复媒体卡排到第二张（非当前会话）时左上角显示「未知应用」：补齐快捷方式 Relaunch 三件套，并按路径通知 shell 刷新开始菜单应用列表。\n· 新增 DLL 构建时间校验与加群通道：对比本地 MhyunBox.dll 与仓库最新提交，落后或与主程序不匹配时提示加群换 DLL；首页可一键加群（群号 1124833900）/ 复制群号 / 打开仓库。\n· 版本号统一为 v8.1.0。\n\n【7.8.0 本次更新】\n· 关键修复：登录/会话/角色/服务器列表全部改为直连网易（绕过系统代理）——挂加速器/VPN 的用户此前登录全被代理劫持导致\"登不上号\"，现已不受影响。\n· 进服代理放开自设限制：健康检查/节点轮换不再强制跳过直连（只记录日志、供 IP 池排序），直连失败自然回落备用线路，避免本地误判把玩家全赶到备用节点。\n· 移除程序侧全部自设门槛：不再有风控冷静期、重试上限、程序级暂停——会话失效就照常重登，进不去也照常请求，程序不再替服务器和网易猜限制（此前反馈的\"进不去\"多为这些本地门槛锁死所致）。\n· 游戏进入（GameStart）阶段返回 login abnormally 时接入自动登录兜底；修复 login-start 返回 HTTP 200 但业务失败被误判为登录成功的问题。\n· 新增代理节点自动轮换：同一节点 10 分钟内 2 次认证失败自动临时停用并切换其它可用节点，认证成功即恢复候选；断开原因附带线路自检（直连/IP 池）。\n· 程序锁：锁定态支持「取消验证」验证账号（「设为验证」仍需解锁）；修复验证账号取消后被自动补回的问题；取消时同步移除该账号的验证包裹，立即生效。\n· 更新客户端：修复资源包地址复用错位——切换预设或地址与当前服务器不匹配时自动清空并重新获取。\n· 界面修复：列表/下拉背景透明穿透全面修复（应用级+逐控件兜底）；顶部 Toast 提示改为独立弹出层（物理最外层，不再被任何内容挡住），浅色主题高对比配色，绑定成功/失败以绿/红底色显示。\n· 移除「教程/解决」页面及其文字文档（教程.md/解决方案.txt 等）；防护/工具页「扫描与应急工具」收缩栏增加展开/收起过渡动画。\n· 版本号统一为 v7.8.0。\n\n【7.7.0 本次更新】\n· 修复 Auth Fail / 会话失效时自动账密重登不生效：重试计数锁死兜底、重登后账号下标错位两处根因，重登成功即用新会话原地重试进服。\n· 游戏内防 DDoS 掉线强化：上游被打挂时立即复测并热切换到 IP 池可用线路，正在游戏的会话不动，玩家重连直接走新线路；主域名恢复后连续 2 轮在线才切回。\n· 修复高 DPI 下窗口发虚：声明 PerMonitorV2，窗口按缩放比换算尺寸，原生分辨率清晰渲染。\n· 修复列表滚轮滚动不准：改为固定像素步长并关闭滚动动画。\n· 新增 GitHub 联动：首页检查更新、提交合并请求（PR）、打开仓库。\n· 编辑分组的服务器预设改为下拉列表（含新添加的额外预设）；移除账号会话「改账密」按钮与首页退出入口。\n· 关于页署名更新为 Powered By OpenCode & TRAE & WorkBuddy。\n· 清理冗余代码与重复实现，警告数量大幅下降。\n\n【7.5.0 本次更新】\n· 更新客户端页一键化：「检查 URL / 开始更新 / 自动获取最新地址」合并为「更新资源包」，输入框留空即自动向网易取最新地址。\n· 内置 7-Zip 独立版 7zr.exe，解压不再依赖本机安装 7-Zip。\n· 移除「强制覆盖」勾选框（更新一律按强制覆盖执行）。\n· 新增「第二合并路径」：失落世界自动拼出 PCL 客户端实例目录并同步合并一份；元素之诗显示 DragonCore 目录；可手动修改。\n· 元素之诗裁剪更新升级：对比升级为大小+MD5 双重校验；自动清理客户端里最新包已不存在的冗余文件（移入备份目录可回滚）；增量资源包自动导出到桌面可直接分享。\n· 托盘图标悬停提示改为 Notel。\n· 版本号更新为 v7.5.0。\n\n【7.1.0 本次更新】\n· 新增「游戏进程内存扫描」：直接扫 javaw.exe 内存找 CrcSalt（byte[16] 形态），不依赖 Alane/404，也不需要开调试模式。\n· 扫描改为在线程池执行，不再把界面卡成未响应；支持主动停止与时长选择。\n· 扫描命中结果可直接「应用」生效，或「排除」进名单；二进制命中（BIN 16B）标为推荐。\n· 新增盐值名单：输入框按回车即可加入，弹窗内只露首尾便于分辨，试过不好使的值下次不再列出。\n· 代理新增上游热切换：切换目标时不动正在转发的会话，解决换线路导致游戏掉线的问题。\n· 代理新增全局连接上限（256），超限时直接拒绝，避免被大量并发连接拖垮。\n· 首页新增会躲鼠标的彩蛋按钮（机制参考 PCL 愚人节）。\n· 版本号更新为 v7.1.0。\n\n【6.8.2 本次更新】\n· 代理启动页移除顶部橙色断连提示横幅与「已激活，剩余…」「已启动自动代理」提示，页面更清爽。\n· 角色端口栏更名「账号列表」：按账号展示其各服务器的全部角色（来自账号数据，不再只显示已运行绑定）。\n· 账号卡片内每个角色按钮改为「启动」，点击即单独启动该角色的代理入口（内网地址 127.0.0.1 + 端口，toast 回显），无需再走弹窗。\n· 已运行的角色显示实际监听端口并置灰（已运行），未占用端口。\n· 版本号更新为 v6.8.2。\n\n【6.5.0 本次更新】\n· 自启动代理改为「记住上一次启动方式」：在快速启动或代理启动实际启动过的角色与端口会被记下。\n· 程序自启动时按这份记忆恢复同样的角色端口，不再只按单一预设或固定起始端口推算。\n· 快速启动页新增「自启动代理」开关与启动记忆提示，与设置页共用同一个开关状态。\n· 「启动分组」对话框内也能直接开关自启动代理，无需再去设置页。\n· 快速启动页新增「清除启动记忆」，可让下次启动不自动恢复代理。\n· 设置页改动会实时同步到快速启动页开关，两处不再显示不一致。\n· 关闭调试模式后不再产出抓包日志（ProxyCaptures 不再新建会话日志文件）。\n· 关闭调试模式会立即关闭进行中会话的日志流并清空抓包日志目录。\n· 会话列表在未记录时显示「未记录（调试模式已关闭）」，不再显示空路径。\n· 修复「代理启动可复用旧 token 登录，但快速启动显示账号失效且锁死」的自相矛盾。\n· 快速启动与代理启动统一判定口径：只要本地还有 Cookie 就能启动，不再要求本次启动已登录。\n· 会话失效改为「游戏内第二次重复进入会话失败」才触发：单次失败仅记录，不再弹窗。\n· 代理启动页刷新角色列表失败不再标记账号失效（刷新失败 ≠ 游戏内会话失败）。\n· 设置页新增「会话失效提醒」开关；关闭后仅静默标记失效标记，不再弹出提示框。\n· 快速启动页失效提示文案区分「未保存登录凭证」与「游戏内连续两次进入会话失败」。\n· 版本号更新为 v6.5.0。\n\n【6.4.0 本次更新】\n· 快速启动页精简为「已保存分组」，去掉代理快速启动卡片与运行日志。\n· 代理启动页预设顺序改为「元素之诗」第一、「失落世界」第二。\n· 代理启动页底部恢复「千！万！不！要！点！」彩蛋按钮。\n· 代理页的会话/日志区块移到本页，并跟随调试模式显示。\n· 关闭调试模式时自动清空冗余日志文件与本页日志内容。\n· 账号页「全部登录」升级为「自动登录」：启动时按 0.1~1 秒间隔逐个拉取会话。\n· 进服发现会话失效时自动重登（失败再重试一次），成功后重置计数。\n· 重登仍失败时保留账号、备注与分组角色，只把该账号标记为「会话失效」，不再自动删除。\n· 账号凭证明文只落 DPAPI 加密存储，保存前自动留一份 local_accounts.bin.bak。\n· 退出程序时自动登出全部账号。\n· 版本号更新为 v6.4.0。\n\n【端口分组】\n· 可将同账户下多个角色端口编成一组，一键启动整组代理。\n· 分组内端口可单独修改，并自动排除已占用端口。\n\n【会话/日志】\n· 本页大标题为「更新日志」，左侧为更新内容，右侧为程序日志，底部会话占满整宽。\n· 右侧程序日志与底部会话仅在调试模式开启时显示。";

	private static readonly DataTemplate SessionTemplate = (DataTemplate)XamlReader.Load("<DataTemplate xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"><StackPanel Orientation=\"Vertical\" Spacing=\"4\"><Grid ColumnSpacing=\"12\" Padding=\"4,2,4,2\"><Grid.ColumnDefinitions><ColumnDefinition Width=\"Auto\"/><ColumnDefinition Width=\"100\"/><ColumnDefinition Width=\"*\"/></Grid.ColumnDefinitions><TextBlock FontWeight=\"Bold\" VerticalAlignment=\"Center\" Text=\"{Binding IdLabel}\"/><TextBlock Opacity=\"0.85\" VerticalAlignment=\"Center\" Grid.Column=\"1\" Text=\"{Binding Status}\"/><TextBlock TextTrimming=\"CharacterEllipsis\" VerticalAlignment=\"Center\" Grid.Column=\"2\" Text=\"{Binding Summary}\"/></Grid></StackPanel></DataTemplate>");

	private static string LoadChangelogText()
	{
		try
		{
			string path = Path.Combine(AppContext.BaseDirectory, "更新说明.txt");
			if (File.Exists(path))
			{
				string text = File.ReadAllText(path);
				if (!string.IsNullOrWhiteSpace(text))
				{
					return text;
				}
			}
		}
		catch (Exception ex)
		{
			LogHelper.DebugError(ex, "[日志页] 读取更新说明失败，使用内置文本");
		}
		return "【10.7.4 本次更新】\n· 版本号统一为 v10.7.4：显示版本、程序集版本、安装器版本、DLL 清单与版本提示文本全部同步。\n· 黑屏(Esc)：黑幕覆盖虚拟桌面并外扩 2px，显式置顶压过任务栏；亮度控制改为逐屏 gamma + DDC/CI 物理亮度双路，退出时按原值平滑恢复。\n· 账号会话：代理启动页、快速启动前刷新、客户端更新诊断、账号绑定页自动刷新改为只检测不建会话；真正进服阶段才允许建立新会话，避免不同电脑登录层互顶。\n· 会话多开机器人：机器人卡片在游戏实例内创建后，进服认证失败会按实际进服阶段重建会话并写回本机，修复代理已连上但进不了服务器的问题。\n· 修复登录环境：兼容旧 DPAPI/半损坏设备指纹文件；单文件备份失败只跳过该项并保留原文件；清理会话前挂起自动重登并改用快照，避免偶发“读取设备状态失败/修复无法执行”。\n· 弹窗门控：修复上一次弹窗异常退出后门控残留导致“修复登录环境”点击无反应的问题。\n· 客户端启动与配置：支持直接选择 PCL 的 versions/version 容器并枚举版本；修复布吉岛客户端启动无反应；启动失败提示保留并增加 Toast。\n· 导航栏：长按拖动重排改为 0.2 秒触发，修复拖动重叠、坠落复位、漂移与文字混在一起的问题。\n· 防护/工具：威胁清理脚本加入白名单、隔离备份与精确回滚，新增“威胁清理还原”入口。\n· 首页恢复盐值获取入口并放到最底部，彩蛋按钮并入盐值面板底部。\n· 代理链路：快速启动补齐认证账号键与启动前检测；两条代理入口内的同角色/同目标收敛到同一监听，减少重复连接。\n\n【10.4.0 本次更新】\n· 版式调整：代理流模式开关移入「客户端启动与配置」卡；客户端运行中状态去掉「可继续多开」；直连地址改为只填端口（自动用预设内网地址补全，占位文本改为「例如 19198」）。\n· 客户端启动适配 PCL：官方 1.20.1 找不到时自动回退 PCL/通用 .minecraft（1.12.2-Forge 等），按标准版本 JSON（含 inheritsFrom/libraries/natives 解包）拼命令行，Java 自动优先 8 系。\n· 新增「简易模式」设置：隐藏 首页/服务器列表/日志/会话多开/网速测试/商城/更新客户端 导航项，并自动关闭调试模式。\n· 导航栏「关于」与「防护/工具」位置互换；版本号统一为 v10.4.0。\n· 服务器封面修复：懒加载改为等卡片入树后再取图（此前恒被「卡片已回收」跳过导致黑块）；空结果不再缓存。\n· 会话被顶（code=22）自动重登并重试：覆盖服务器列表/角色列表/创建/删除/撤回/封面。\n\n【9.1.0 本次更新】\n· 设置页下拉选项列表背景改为实色：直接替换弹层模板的 PopupBorder（不再依赖 Acrylic 资源），高 DPI 下不再发糊。\n· 端口不再写死：机器人/行情监听端口被占用时自动改用空闲端口，并把实际端口写回分组角色、实例多开配置和客户端 Nexus 账号，同时清掉旧端口残留账号。\n· 模组热跟随端口变化：客户端运行中账号端口被重排时自动切到新端口重连，不再死连旧端口。\n· 「已在别处登录 / 连接太快」的重连间隔由 30 秒改为 3~6 秒随机。\n· 快速启动里分组/角色改动保存后，实例多开页自动刷新一次角色卡片。\n· 合并版卡入口：补齐 AdventureWorld 模组（缺失会被服务端判「无效的客户端」踢出），并保留 DragonCore 残留界面空指针修复。\n· 版本号统一为 v9.1.0。\n\n【8.3.0 本次更新】\n· 移除账号绑定页的网易 IP 风控提醒横幅，以及其下的全局冷静期、自动链路禁发闸门、「连续失败 3 次暂停 30 分钟」等全部自设限制；会话失效照常重登，程序不再替网易猜门槛。\n· 更新客户端页精简：主区只留「更新资源包 / 取消」，检测地址、逐服拉取、扫描抓包日志、打开目录、裁剪/合并增量包、本地包管理等收进默认折叠的「高级选项」。\n· 所有恒写日志统一接入设置里的调试模式开关；程序命名统一为 MhyUnBox（BakaBox 标题保留）。\n· 版本号统一为 v8.3.0。\n\n【8.1.0 本次更新】\n· 网易登录风控修复：登录出口恢复「跟随系统代理」（对齐 v3.8.0），code=32 立即进入冷静期并停止换点，设备指纹不再替换老用户共享 GUID，周期保活降为 60 分钟且官方启动器运行时整轮跳过。\n· 新增「代理流模式」开关（正常代理登录 / 防DDOS 模式）：首页、设置、代理启动、快速启动、账号绑定五处可切，选项格式与调试模式一致。\n· 自动登录改为账密定时保活（每 6 小时），移除设置页与账号绑定页的冗余保活开关与说明文案；账号绑定页内容块不再被长文案拉宽。\n· 更新客户端支持 .7z 与自解压 .exe 资源包：下载后自动解压、裁剪，检测到已知 DragonCore 目录时直接合并，无需再手动确认。\n· 修复黑底深色主题下 Toast 被遮挡；修复设置页音乐列表播放顺序与循环语义。\n· 媒体卡应用身份统一为 MhyUnBox（应用图标 + 开始菜单 AUMID），第二行不再显示「· 脱盒」；修复媒体卡排到第二张（非当前会话）时左上角显示「未知应用」：补齐快捷方式 Relaunch 三件套，并按路径通知 shell 刷新开始菜单应用列表。\n· 新增 DLL 构建时间校验与加群通道：对比本地 MhyunBox.dll 与仓库最新提交，落后或与主程序不匹配时提示加群换 DLL；首页可一键加群（群号 1124833900）/ 复制群号 / 打开仓库。\n· 版本号统一为 v8.1.0。\n\n【7.8.0 本次更新】\n· 关键修复：登录/会话/角色/服务器列表全部改为直连网易（绕过系统代理）——挂加速器/VPN 的用户此前登录全被代理劫持导致\"登不上号\"，现已不受影响。\n· 进服代理放开自设限制：健康检查/节点轮换不再强制跳过直连（只记录日志、供 IP 池排序），直连失败自然回落备用线路，避免本地误判把玩家全赶到备用节点。\n· 移除程序侧全部自设门槛：不再有风控冷静期、重试上限、程序级暂停——会话失效就照常重登，进不去也照常请求，程序不再替服务器和网易猜限制（此前反馈的\"进不去\"多为这些本地门槛锁死所致）。\n· 游戏进入（GameStart）阶段返回 login abnormally 时接入自动登录兜底；修复 login-start 返回 HTTP 200 但业务失败被误判为登录成功的问题。\n· 新增代理节点自动轮换：同一节点 10 分钟内 2 次认证失败自动临时停用并切换其它可用节点，认证成功即恢复候选；断开原因附带线路自检（直连/IP 池）。\n· 程序锁：锁定态支持「取消验证」验证账号（「设为验证」仍需解锁）；修复验证账号取消后被自动补回的问题；取消时同步移除该账号的验证包裹，立即生效。\n· 更新客户端：修复资源包地址复用错位——切换预设或地址与当前服务器不匹配时自动清空并重新获取。\n· 界面修复：列表/下拉背景透明穿透全面修复（应用级+逐控件兜底）；顶部 Toast 提示改为独立弹出层（物理最外层，不再被任何内容挡住），浅色主题高对比配色，绑定成功/失败以绿/红底色显示。\n· 移除「教程/解决」页面及其文字文档（教程.md/解决方案.txt 等）；防护/工具页「扫描与应急工具」收缩栏增加展开/收起过渡动画。\n· 版本号统一为 v7.8.0。\n\n【7.7.0 本次更新】\n· 修复 Auth Fail / 会话失效时自动账密重登不生效：重试计数锁死兜底、重登后账号下标错位两处根因，重登成功即用新会话原地重试进服。\n· 游戏内防 DDoS 掉线强化：上游被打挂时立即复测并热切换到 IP 池可用线路，正在游戏的会话不动，玩家重连直接走新线路；主域名恢复后连续 2 轮在线才切回。\n· 修复高 DPI 下窗口发虚：声明 PerMonitorV2，窗口按缩放比换算尺寸，原生分辨率清晰渲染。\n· 修复列表滚轮滚动不准：改为固定像素步长并关闭滚动动画。\n· 新增 GitHub 联动：首页检查更新、提交合并请求（PR）、打开仓库。\n· 编辑分组的服务器预设改为下拉列表（含新添加的额外预设）；移除账号会话「改账密」按钮与首页退出入口。\n· 关于页署名更新为 Powered By OpenCode & TRAE & WorkBuddy。\n· 清理冗余代码与重复实现，警告数量大幅下降。\n\n【7.5.0 本次更新】\n· 更新客户端页一键化：「检查 URL / 开始更新 / 自动获取最新地址」合并为「更新资源包」，输入框留空即自动向网易取最新地址。\n· 内置 7-Zip 独立版 7zr.exe，解压不再依赖本机安装 7-Zip。\n· 移除「强制覆盖」勾选框（更新一律按强制覆盖执行）。\n· 新增「第二合并路径」：失落世界自动拼出 PCL 客户端实例目录并同步合并一份；元素之诗显示 DragonCore 目录；可手动修改。\n· 元素之诗裁剪更新升级：对比升级为大小+MD5 双重校验；自动清理客户端里最新包已不存在的冗余文件（移入备份目录可回滚）；增量资源包自动导出到桌面可直接分享。\n· 托盘图标悬停提示改为 Notel。\n· 版本号更新为 v7.5.0。\n\n【7.1.0 本次更新】\n· 新增「游戏进程内存扫描」：直接扫 javaw.exe 内存找 CrcSalt（byte[16] 形态），不依赖 Alane/404，也不需要开调试模式。\n· 扫描改为在线程池执行，不再把界面卡成未响应；支持主动停止与时长选择。\n· 扫描命中结果可直接「应用」生效，或「排除」进名单；二进制命中（BIN 16B）标为推荐。\n· 新增盐值名单：输入框按回车即可加入，弹窗内只露首尾便于分辨，试过不好使的值下次不再列出。\n· 代理新增上游热切换：切换目标时不动正在转发的会话，解决换线路导致游戏掉线的问题。\n· 代理新增全局连接上限（256），超限时直接拒绝，避免被大量并发连接拖垮。\n· 首页新增会躲鼠标的彩蛋按钮（机制参考 PCL 愚人节）。\n· 版本号更新为 v7.1.0。\n\n【6.8.2 本次更新】\n· 代理启动页移除顶部橙色断连提示横幅与「已激活，剩余…」「已启动自动代理」提示，页面更清爽。\n· 角色端口栏更名「账号列表」：按账号展示其各服务器的全部角色（来自账号数据，不再只显示已运行绑定）。\n· 账号卡片内每个角色按钮改为「启动」，点击即单独启动该角色的代理入口（内网地址 127.0.0.1 + 端口，toast 回显），无需再走弹窗。\n· 已运行的角色显示实际监听端口并置灰（已运行），未占用端口。\n· 版本号更新为 v6.8.2。\n\n【6.5.0 本次更新】\n· 自启动代理改为「记住上一次启动方式」：在快速启动或代理启动实际启动过的角色与端口会被记下。\n· 程序自启动时按这份记忆恢复同样的角色端口，不再只按单一预设或固定起始端口推算。\n· 快速启动页新增「自启动代理」开关与启动记忆提示，与设置页共用同一个开关状态。\n· 「启动分组」对话框内也能直接开关自启动代理，无需再去设置页。\n· 快速启动页新增「清除启动记忆」，可让下次启动不自动恢复代理。\n· 设置页改动会实时同步到快速启动页开关，两处不再显示不一致。\n· 关闭调试模式后不再产出抓包日志（ProxyCaptures 不再新建会话日志文件）。\n· 关闭调试模式会立即关闭进行中会话的日志流并清空抓包日志目录。\n· 会话列表在未记录时显示「未记录（调试模式已关闭）」，不再显示空路径。\n· 修复「代理启动可复用旧 token 登录，但快速启动显示账号失效且锁死」的自相矛盾。\n· 快速启动与代理启动统一判定口径：只要本地还有 Cookie 就能启动，不再要求本次启动已登录。\n· 会话失效改为「游戏内第二次重复进入会话失败」才触发：单次失败仅记录，不再弹窗。\n· 代理启动页刷新角色列表失败不再标记账号失效（刷新失败 ≠ 游戏内会话失败）。\n· 设置页新增「会话失效提醒」开关；关闭后仅静默标记失效标记，不再弹出提示框。\n· 快速启动页失效提示文案区分「未保存登录凭证」与「游戏内连续两次进入会话失败」。\n· 版本号更新为 v6.5.0。\n\n【6.4.0 本次更新】\n· 快速启动页精简为「已保存分组」，去掉代理快速启动卡片与运行日志。\n· 代理启动页预设顺序改为「元素之诗」第一、「失落世界」第二。\n· 代理启动页底部恢复「千！万！不！要！点！」彩蛋按钮。\n· 代理页的会话/日志区块移到本页，并跟随调试模式显示。\n· 关闭调试模式时自动清空冗余日志文件与本页日志内容。\n· 账号页「全部登录」升级为「自动登录」：启动时按 0.1~1 秒间隔逐个拉取会话。\n· 进服发现会话失效时自动重登（失败再重试一次），成功后重置计数。\n· 重登仍失败时保留账号、备注与分组角色，只把该账号标记为「会话失效」，不再自动删除。\n· 账号凭证明文只落 DPAPI 加密存储，保存前自动留一份 local_accounts.bin.bak。\n· 退出程序时自动登出全部账号。\n· 版本号更新为 v6.4.0。\n\n【端口分组】\n· 可将同账户下多个角色端口编成一组，一键启动整组代理。\n· 分组内端口可单独修改，并自动排除已占用端口。\n\n【会话/日志】\n· 本页大标题为「更新日志」，左侧为更新内容，右侧为程序日志，底部会话占满整宽。\n· 右侧程序日志与底部会话仅在调试模式开启时显示。";
	}

	public SessionLogPage()
	{
		_queue = DispatcherQueue;
		Content = BuildUi();
		Unloaded += OnUnloaded;
		Loaded += delegate
		{
			ProxyCaptureService.SessionOpened += OnSessionOpened;
			ProxyCaptureService.SessionClosed += OnSessionClosed;
			SessionLogStore.TailChanged += OnTailChanged;
			_changelogBox.Text = ChangelogText;
			_debugModeSwitch.IsOn = SettingsManager.Instance.DebugMode;
			_loading = false;
			ApplyDebugVisibility();
		};
		_instance = this;
	}

	public static void SyncDebugMode()
	{
		SessionLogPage instance = _instance;
		if (instance == null)
		{
			return;
		}
		try
		{
			instance._loading = true;
			instance._debugModeSwitch.IsOn = SettingsManager.Instance.DebugMode;
			instance._loading = false;
			instance.ApplyDebugVisibility();
		}
		catch (Exception ex)
		{
			LogHelper.DebugError(ex, "[日志页] 同步调试模式失败");
		}
	}

	private void ApplyDebugVisibility()
	{
		bool debugMode = SettingsManager.Instance.DebugMode;
		if (_logPanel != null)
		{
			_logPanel.Visibility = ((!debugMode) ? Visibility.Collapsed : Visibility.Visible);
		}
		if (_sessionPanel != null)
		{
			_sessionPanel.Visibility = ((!debugMode) ? Visibility.Collapsed : Visibility.Visible);
		}
		if (debugMode)
		{
			RefreshSessionList();
			RefreshLog();
		}
		else if (_logTailBox != null)
		{
			_logTailBox.Text = "";
		}
	}

	private FrameworkElement BuildUi()
	{
		Grid grid = new Grid
		{
			Padding = new Thickness(40.0, 28.0, 40.0, 28.0),
			ColumnSpacing = 16.0,
			RowSpacing = 12.0,
			MaxWidth = 1180.0,
			HorizontalAlignment = HorizontalAlignment.Stretch,
			RowDefinitions = 
			{
				new RowDefinition
				{
					Height = new GridLength(0.0, GridUnitType.Auto)
				},
				new RowDefinition
				{
					Height = new GridLength(1.0, GridUnitType.Star)
				},
				new RowDefinition
				{
					Height = new GridLength(0.0, GridUnitType.Auto)
				}
			},
			ColumnDefinitions = 
			{
				new ColumnDefinition
				{
					Width = new GridLength(1.0, GridUnitType.Star)
				},
				new ColumnDefinition
				{
					Width = new GridLength(1.0, GridUnitType.Star)
				}
			}
		};
		TextBlock textBlock = new TextBlock
		{
			Text = "更新日志",
			FontSize = 28.0,
			FontWeight = FontWeights.Bold,
			Margin = new Thickness(0.0, 0.0, 0.0, 4.0)
		};
		Grid.SetRow(textBlock, 0);
		Grid.SetColumnSpan(textBlock, 2);
		grid.Children.Add(textBlock);
		Grid grid2 = new Grid
		{
			RowSpacing = 4.0
		};
		grid2.RowDefinitions.Add(new RowDefinition
		{
			Height = new GridLength(0.0, GridUnitType.Auto)
		});
		grid2.RowDefinitions.Add(new RowDefinition
		{
			Height = new GridLength(1.0, GridUnitType.Star)
		});
		grid2.Children.Add(new TextBlock
		{
			Text = "更新内容",
			FontWeight = FontWeights.SemiBold,
			VerticalAlignment = VerticalAlignment.Center
		});
		_changelogBox = new TextBlock
		{
			TextWrapping = TextWrapping.Wrap,
			FontSize = 13.0,
			Opacity = 0.9,
			IsTextSelectionEnabled = true,
			LineHeight = 22.0
		};
		ScrollViewer child = new ScrollViewer
		{
			VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
			Content = _changelogBox
		};
		Border border = new Border
		{
			Background = new SolidColorBrush(Color.FromArgb(16, 128, 128, 128)),
			BorderBrush = new SolidColorBrush(Color.FromArgb(45, 128, 128, 128)),
			BorderThickness = new Thickness(1.0),
			CornerRadius = new CornerRadius(12.0),
			Padding = new Thickness(12.0)
		};
		border.Child = child;
		Grid.SetRow(border, 1);
		grid2.Children.Add(border);
		Grid.SetRow(grid2, 1);
		Grid.SetColumn(grid2, 0);
		grid.Children.Add(grid2);
		Grid grid3 = new Grid
		{
			RowSpacing = 4.0
		};
		grid3.RowDefinitions.Add(new RowDefinition
		{
			Height = new GridLength(0.0, GridUnitType.Auto)
		});
		grid3.RowDefinitions.Add(new RowDefinition
		{
			Height = new GridLength(1.0, GridUnitType.Star)
		});
		StackPanel stackPanel = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Spacing = 12.0
		};
		stackPanel.Children.Add(new TextBlock
		{
			Text = "日志",
			FontWeight = FontWeights.SemiBold,
			VerticalAlignment = VerticalAlignment.Center
		});
		Button button = new Button
		{
			Content = "复制日志",
			VerticalAlignment = VerticalAlignment.Center,
			MinHeight = 28.0,
			Padding = new Thickness(10.0, 2.0, 10.0, 2.0),
			FontSize = 12.0
		};
		button.Click += CopyLog_Click;
		stackPanel.Children.Add(button);
		Button button2 = new Button
		{
			Content = "清空日志",
			VerticalAlignment = VerticalAlignment.Center,
			MinHeight = 28.0,
			Padding = new Thickness(10.0, 2.0, 10.0, 2.0),
			FontSize = 12.0
		};
		button2.Click += ClearLog_Click;
		stackPanel.Children.Add(button2);
		_debugModeSwitch = new ToggleSwitch
		{
			Header = "调试模式",
			OnContent = "开",
			OffContent = "关",
			VerticalAlignment = VerticalAlignment.Center,
			MinWidth = 140.0,
			Margin = new Thickness(12.0, 0.0, 0.0, 0.0)
		};
		_debugModeSwitch.Toggled += DebugModeSwitch_Toggled;
		stackPanel.Children.Add(_debugModeSwitch);
		grid3.Children.Add(stackPanel);
		_logTailBox = new TextBlock
		{
			TextWrapping = TextWrapping.Wrap,
			IsTextSelectionEnabled = true,
			FontSize = 12.0,
			Opacity = 0.9
		};
		_logTailScroller = new ScrollViewer
		{
			HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
			VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
			Content = _logTailBox
		};
		Border border2 = new Border
		{
			Background = new SolidColorBrush(Color.FromArgb(16, 128, 128, 128)),
			BorderBrush = new SolidColorBrush(Color.FromArgb(45, 128, 128, 128)),
			BorderThickness = new Thickness(1.0),
			CornerRadius = new CornerRadius(12.0),
			Padding = new Thickness(8.0)
		};
		border2.Child = _logTailScroller;
		Grid.SetRow(border2, 1);
		grid3.Children.Add(border2);
		Grid.SetRow(grid3, 1);
		Grid.SetColumn(grid3, 1);
		grid.Children.Add(grid3);
		_logPanel = grid3;
		Grid grid4 = new Grid
		{
			RowSpacing = 4.0
		};
		grid4.RowDefinitions.Add(new RowDefinition
		{
			Height = new GridLength(0.0, GridUnitType.Auto)
		});
		grid4.RowDefinitions.Add(new RowDefinition
		{
			Height = new GridLength(0.0, GridUnitType.Auto)
		});
		StackPanel stackPanel2 = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Spacing = 12.0
		};
		stackPanel2.Children.Add(new TextBlock
		{
			Text = "会话",
			FontWeight = FontWeights.SemiBold,
			VerticalAlignment = VerticalAlignment.Center
		});
		Button button3 = new Button
		{
			Content = "打开抓取目录",
			VerticalAlignment = VerticalAlignment.Center,
			MinHeight = 28.0,
			Padding = new Thickness(10.0, 2.0, 10.0, 2.0),
			FontSize = 12.0
		};
		button3.Click += OpenCaptureDir_Click;
		stackPanel2.Children.Add(button3);
		grid4.Children.Add(stackPanel2);
		_sessionList = new ListView
		{
			Height = 220.0,
			Background = ThemeHelper.ListSurface(),
			IsItemClickEnabled = false,
			SelectionMode = ListViewSelectionMode.None,
			ItemTemplate = SessionTemplate
		};
		Border border3 = new Border
		{
			Background = new SolidColorBrush(Color.FromArgb(16, 128, 128, 128)),
			BorderBrush = new SolidColorBrush(Color.FromArgb(45, 128, 128, 128)),
			BorderThickness = new Thickness(1.0),
			CornerRadius = new CornerRadius(12.0),
			Padding = new Thickness(8.0)
		};
		border3.Child = _sessionList;
		Grid.SetRow(border3, 1);
		grid4.Children.Add(border3);
		Grid.SetRow(grid4, 2);
		Grid.SetColumnSpan(grid4, 2);
		grid.Children.Add(grid4);
		_sessionPanel = grid4;
		return grid;
	}

	private void OnUnloaded(object sender, RoutedEventArgs e)
	{
		ProxyCaptureService.SessionOpened -= OnSessionOpened;
		ProxyCaptureService.SessionClosed -= OnSessionClosed;
		SessionLogStore.TailChanged -= OnTailChanged;
	}

	private void OnTailChanged()
	{
		_queue.TryEnqueue(RefreshLog);
	}

	private void OnSessionOpened(ProxyCaptureService.SessionInfo info)
	{
		_queue.TryEnqueue(() =>
		{
			_items.Add(new SessionItem
			{
				IdLabel = $"S{info.Id:000}",
				Status = info.Status,
				Summary = $"{info.Client} -> {info.Target}  起于 {info.Started:HH:mm:ss}",
				Id = info.Id
			});
			_sessionList.ItemsSource = _items.ToArray();
		});
	}

	private void OnSessionClosed(ProxyCaptureService.SessionInfo info)
	{
		_queue.TryEnqueue(() =>
		{
			SessionItem sessionItem = _items.FirstOrDefault((SessionItem i) => i.Id == info.Id);
			if (sessionItem != null)
			{
				sessionItem.Status = info.Status;
				sessionItem.Summary = $"{info.Client} -> {info.Target}  ↑{info.UpBytes}B ↓{info.DownBytes}B  {info.Started:HH:mm:ss}~{info.Ended:HH:mm:ss} 日志: {ProxyCaptureService.SessionLogLabel(info.LogPath)}";
			}
			_sessionList.ItemsSource = _items.ToArray();
		});
	}

	private void RefreshSessionList()
	{
		_items.Clear();
		foreach (ProxyCaptureService.SessionInfo item in ProxyCaptureService.SessionsSnapshot())
		{
			_items.Add(new SessionItem
			{
				IdLabel = $"S{item.Id:000}",
				Status = item.Status,
				Summary = $"{item.Client} -> {item.Target}  ↑{item.UpBytes}B ↓{item.DownBytes}B  {item.Started:HH:mm:ss} 日志: {ProxyCaptureService.SessionLogLabel(item.LogPath)}",
				Id = item.Id
			});
		}
		_sessionList.ItemsSource = _items.ToArray();
	}

	private void RefreshLog()
	{
		_logTailBox.Text = SessionLogStore.Snapshot();
		_queue.TryEnqueue(() =>
		{
			try
			{
				double scrollableHeight = _logTailScroller.ScrollableHeight;
				_logTailScroller.ChangeView(null, scrollableHeight, null, disableAnimation: true);
			}
			catch
			{
			}
		});
	}

	private void CopyLog_Click(object sender, RoutedEventArgs e)
	{
		try
		{
			string text = SessionLogStore.Snapshot();
			DataPackage dataPackage = new DataPackage();
			dataPackage.SetText(text);
			Clipboard.SetContent(dataPackage);
			MainWindow.Instance?.ShowToast((text.Length == 0) ? "暂无日志内容" : "日志已复制到剪贴板", text.Length > 0);
		}
		catch (Exception ex)
		{
			LogHelper.LogError(ex, "复制日志失败");
		}
	}

	private void ClearLog_Click(object sender, RoutedEventArgs e)
	{
		SessionLogStore.Clear();
	}

	private void DebugModeSwitch_Toggled(object sender, RoutedEventArgs e)
	{
		if (!_loading)
		{
			AppSettings instance = SettingsManager.Instance;
			instance.DebugMode = _debugModeSwitch.IsOn;
			SettingsManager.Save(instance);
			ProxyCaptureService.SetCaptureLogEnabled(instance.DebugMode);
			NexusEndpointService.SyncModDebugFlag(instance.DebugMode);
			if (instance.DebugMode)
			{
				MainWindow.Instance?.ShowToast("已开启调试模式（详细日志 + 抓包日志）");
			}
			else
			{
				LogHelper.ClearLogs();
				SessionLogStore.Clear();
				MainWindow.Instance?.ShowToast("已关闭调试模式，冗余日志已停止产出并清空（仅保留错误日志）");
			}
			ApplyDebugVisibility();
		}
	}

	private void OpenCaptureDir_Click(object sender, RoutedEventArgs e)
	{
		try
		{
			Directory.CreateDirectory(ProxyCaptureService.CaptureDir);
			Process.Start(new ProcessStartInfo("explorer.exe", ProxyCaptureService.CaptureDir)
			{
				UseShellExecute = true
			});
		}
		catch (Exception ex)
		{
			LogHelper.LogError(ex, "打开抓取目录失败");
		}
	}
}
