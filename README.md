# 方寸便签 · EasyNotebook

<p>
  <img src="https://img.shields.io/github/v/release/8888888b/easy-notebook?label=release" alt="release">
  <img src="https://img.shields.io/badge/platform-Windows%2011%20%C2%B7%2010%2019041%2B-0078D4" alt="platform">
  <img src="https://img.shields.io/badge/WinUI%203-%E8%87%AA%E5%8C%85%E5%90%AB-5C2D91" alt="WinUI 3">
  <img src="https://img.shields.io/badge/license-MIT-2ea44f" alt="MIT">
</p>

一个 WinUI 3 桌面便签：**主窗口 + 任务栏内嵌小条 + 桌面玻璃卡片**三个入口共用同一份「今日笔记」，
输入即自动保存；天气、湿度、空气质量**联网实时更新**（Open-Meteo，免密钥），
星座运势与黄历按日期生成，可在设置里逐项开关；平时收进托盘，右键即刻速记。

主窗口除了写笔记，还带**今日一览**（日期 / 天气 / 待办摘要 / 星座 / 黄历）、
**当日待办清单**、**按天回看的历史页**和**AI 建议**（综合建议 + 对话）；配色有四套可选，其中「毛玻璃」会叠一层实时模糊的半透明背景。

界面按 **Windows 11「设置」** 的规范来做：左侧分组导航 + 圆角卡片 + 14/12 两级文字 + 强调色指示条。

![主窗口](Assets/preview-main.png)

<p align="center">
  <img src="Assets/preview-today.png" width="32%" alt="今日">
  <img src="Assets/preview-todo.png" width="32%" alt="待办">
  <img src="Assets/preview-history.png" width="32%" alt="历史">
</p>

<p align="center">
  <img src="Assets/preview-theme.png" width="49%" alt="主题与背景">
  <img src="Assets/preview-liquid.png" width="49%" alt="毛玻璃主题">
</p>

<p align="center">
  <img src="Assets/preview-weather.png" width="32%" alt="天气页">
  <img src="Assets/preview-settings.png" width="32%" alt="显示与外观">
  <img src="Assets/preview-widget.png" width="30%" alt="桌面卡片">
</p>

> A lightweight note widget for Windows 11, built with WinUI 3. Three surfaces — a normal window,
> a strip embedded in the taskbar, and a frosted card on the desktop — share one daily note that
> saves itself as you type. The main window also has a today overview, a daily to-do list, a note
> history browser, an AI advisor, and four colour themes including a translucent "frosted glass" one.

<p align="center">
  <img src="Assets/preview-band.png" width="330" alt="任务栏小条">
</p>

## 三种入口

| 入口 | 形态 | 适合 |
| --- | --- | --- |
| 主窗口 | 常规标题栏窗口，可最小化 / 最大化 / 关闭 | 大块写笔记、改全部设置 |
| 任务栏小条 | 内嵌在任务栏里的一枚小条，左侧优先 | 一眼看时间、温度与笔记首行，点一下展开或收起卡片 |
| 桌面卡片 | 无边框圆角玻璃卡片，默认停在右下角 | 常驻桌面随手记，可长按拖动 |

## 功能

| 功能 | 说明 |
| --- | --- |
| Windows 设置式界面 | 左侧分「常用 / 设置」两组共 10 项，顶部带搜索框，底部是速记 / 卡片 / 小条三个快捷按钮 |
| 每日一页 | 笔记按天存为 `notes\yyyy-MM-dd.md`，输入后约 0.6 秒自动保存，三个入口共享同一份内容 |
| 今日一览 | 日期与农历、实时天气、今日待办摘要、星座运势、黄历宜忌，一屏看完 |
| 待办清单 | 按天一份 `todos\yyyy-MM-dd.json`，勾选即淡化、可逐条删除或一键清除已完成；未完成数量显示在侧栏徽标上 |
| 历史回顾 | 按天倒序列出已写过的笔记，显示日期、字数与首行摘要，右侧预览全文，可搜索过滤、一键打开文件夹 |
| AI 建议 | 把天气、星座、运势、待办与当天笔记一起交给模型，生成一条可执行的提醒；也能在页面里直接对话 |
| AI 提醒框 | 桌面卡片中部自动显示今日建议，天气刷新或笔记改动后自动更新；点一下跳到主窗口的 AI 页 |
| 主题 | 跟随系统 / 浅色 / 深色 / **毛玻璃** 四选一，切换后自动重启并整体换色 |
| 毛玻璃背景 | 底层用 `DesktopAcrylicBackdrop` 实时模糊，另给一条「背景不透明度」滑块（55%–100%），越往上背景越透 |
| 联网天气 | 实时温度、体感、湿度、风力风向、当日高低温、天气现象图标 |
| 联网空气 | 欧洲 AQI + PM2.5，折算成「优 / 良 / 中等 / 较差 / 很差 / 极差」 |
| 定位方式 | 默认按公网 IP 自动定位城市，也可手动输入中文城市名 |
| 刷新节奏 | 每 10 分钟自动刷新；断网回退到上次缓存并标注「离线缓存 · 时间」 |
| 逐项开关 | 天气、湿度、星座运势、黄历可分别关闭；全关时信息区自动收起 |
| 长按拖动 | 卡片任意非文字区域按住约 0.4 秒后拖动，位置自动记住 |
| 打开主窗口 | 卡片右下角有一枚 ↗ 按钮，一键唤出主窗口 |
| 托盘常驻 | 关主窗口＝收进托盘，程序继续在后台刷新天气与保存笔记；左键切换卡片，右键弹速记小窗 |
| 快捷键 | `Ctrl+Alt+N` 速记小窗、`Ctrl+Alt+W` 显示/隐藏卡片、`Ctrl+Alt+M` 打开主窗口 |
| 开机启动 | 写入当前用户 Run 键，可在设置里开关 |

## 天气数据来源

全部来自 [Open-Meteo](https://open-meteo.com/)，不需要 API Key：

| 用途 | 接口 |
| --- | --- |
| 实时天气 | `api.open-meteo.com/v1/forecast` |
| 空气质量 | `air-quality-api.open-meteo.com/v1/air-quality` |
| 城市名 → 坐标 | `geocoding-api.open-meteo.com/v1/search` |
| IP → 城市 | 依次尝试 `api.vore.top/api/IPdata` → `ipwho.is` → `api.ip.sb/geoip` |

只发送城市坐标或一次 IP 查询，不上传任何笔记内容。

## AI 建议

默认走**内置免费接口**（`text.pollinations.ai/openai`，OpenAI 兼容，匿名可用、不需要密钥），装好就能用，不用注册。

- **综合建议**：把城市天气、星座运势、黄历、今日待办和当天笔记拼成一段上下文，让模型写 2–3 句可执行的提醒；卡片里的提醒框和主窗口「AI 建议」页共用同一份结果，天气刷新或笔记改动后自动更新。
- **对话**：同一份上下文会作为系统提示，可以直接问「今天适合出门吗」「下午先做哪件事」。
- **自定义接口**：在「AI 建议 → AI 设置」里选「自定义接口」，填 base url（如 `https://api.deepseek.com/v1`）、API Key 与模型名即可，任何 OpenAI 兼容服务都能接。密钥只写在本机 `settings.json`。
- **本地兜底**：接口不可用或超时会退回按天气、待办、笔记拼出来的本地提醒，标记为「本地」，提醒框不会空着。
- **开关**：主窗口与卡片设置里都能一键关掉，关闭后不再发任何请求。

只把当天的天气摘要、星座、待办和笔记节选发给模型（最多约 1200 字）；不想让笔记出本机时，关掉 AI 建议即可。

## 获取与安装

**安装包（推荐）**：下载 [EasyNotebook-1.4.0-x64.msi](https://github.com/8888888b/easy-notebook/releases/download/v1.4.0/EasyNotebook-1.4.0-x64.msi) 双击安装。默认装到 `C:\Program Files\方寸便签\`，创建开始菜单与桌面快捷方式，可从「设置 → 应用 → 已安装的应用」卸载。

**便携版**：下载 [EasyNotebook-v1.4-win-x64.zip](https://github.com/8888888b/easy-notebook/releases/download/v1.4.0/EasyNotebook-v1.4-win-x64.zip) 解压，双击 `EasyNotebook.exe`，不写注册表、不留安装目录。

**从源码**：

```bash
git clone https://github.com/8888888b/easy-notebook.git
```

两个包都是自包含的，不要求另装 .NET 或 Windows App SDK。安装包和 exe 都没有代码签名，首次运行 SmartScreen 会提示「更多信息 → 仍要运行」。

## 运行

先构建发布版（产物在 `publish\`，自包含，无需另装 .NET 或 Windows App SDK），再双击 `EasyNotebook.exe`。

从源码构建：

```powershell
dotnet build -c Debug                                  # 调试构建
dotnet publish -c Release -r win-x64 -o publish        # 生成可直接分发的目录
```

打包安装器需要 [WiX 5](https://wixtoolset.org/)（`dotnet tool install --global wix --version 5.0.2`）：

```powershell
wix build installer/EasyNotebook.wxs -arch x64 -o dist/EasyNotebook-1.4.0-x64.msi
```

`RuntimeIdentifier` 与 `WindowsAppSDKSelfContained` 已在 csproj 里配好。发布目标里有两个自定义 Target：
`CopyXamlResources` 补齐 `.xbf` / `.pri`（`dotnet publish` 默认不带，缺了会在启动时 `XamlParseException`），
`TrimUnusedRuntime` 删除用不到的 AI / ML 运行时（约 40 MB）。

环境要求：Windows 10 19041 及以上、.NET 9 SDK。亚克力、圆角与任务栏内嵌在 Windows 11 上效果最佳。

## 数据位置

```
%APPDATA%\EasyNotebook\
├─ settings.json          配置（显示项、星座、主题、背景不透明度、AI 接口、位置、城市与坐标、各入口开关）
├─ weather-cache.json     最近一次成功取得的天气，断网时回退显示
├─ ai-brief.json          当天生成的 AI 综合建议与上下文指纹，避免重复请求
├─ ai-chat.json           当天的 AI 对话记录，换天自动清空
├─ notes\2026-12-05.md    每天的笔记，纯文本，可自行备份或编辑
├─ todos\2026-12-05.json  每天的待办清单，纯文本 JSON
└─ debug.log / error.log  仅在出现异常时写入
```

## 目录结构

```
EasyNotebook.csproj             项目（win-x64，自包含 Windows App SDK）
Program.cs                      入口：单实例互斥、启动应用
App.xaml(.cs)                   装配：天气服务、托盘、热键、三种窗口调度、主题字典替换
Styles/Theme.xaml               Fluent 配色（浅/深两套）与字体
Styles/ThemeLiquid.xaml         毛玻璃配色（与 Theme.xaml 键名一致，启动时整表替换）
Styles/Controls.xaml            设置页组件：卡片、设置行、导航项、徽标、主题预览块、开关
Views/MainWindow.xaml           主窗口（分组导航 + 便签 / 今日 / 待办 / 历史 / AI 建议 / 各项设置）
Views/ChatBubble.cs             AI 对话气泡的显示模型
Views/DoneToOpacityConverter.cs 待办完成态淡化用的值转换器
Views/WidgetWindow.xaml         桌面玻璃卡片（展开态、气泡态、AI 提醒框、卡内设置）
Views/TaskbarBandWindow.xaml    任务栏内嵌小条（时钟 / 天气 / 笔记首行）
Views/QuickNoteWindow.xaml      托盘右键速记小窗
Services/AiService.cs           AI 建议与对话：内置免费接口、自定义接口、上下文拼装、本地兜底与缓存
Services/WeatherService.cs      联网天气、空气、地理编码、IP 定位、本地缓存
Services/DailyInfoService.cs    每日信息聚合（有联网数据用实时，否则本地推算）
Services/TodoStore.cs           按天保存的待办清单（原子写、变更通知）
Services/                       其余：设置、笔记、农历、开机启动、日志
Native/                         Win32 互操作：托盘、DWM 圆角、Acrylic、窗口子类化、热键
Assets/                         图标与文档配图
installer/EasyNotebook.wxs      WiX 安装包定义（MSI，含开始菜单与桌面快捷方式）
tools/                          开发期截图与图标脚本，运行时不需要
```

## 实现备忘

几个踩过的坑，供同样写 WinUI 3 的人参考：

- **任务栏内嵌**：`FindWindow("Shell_TrayWnd")` 拿到任务栏窗口后 `SetParent` 成 `WS_CHILD`。子窗口里的
  WinUI 内容实际由 `Microsoft.UI.Content.DesktopChildSiteBridge` 承载，`WindowFromPoint` 命中的就是它，
  XAML 的 `PointerPressed` 收不到消息，必须用 `SetWindowSubclass` 在窗口过程里拦
  `WM_LBUTTONUP` / `WM_RBUTTONUP`。另外内嵌时 `SetWindowPos` 不能带 `SWP_NOZORDER`，否则会被任务栏子窗口盖住。
- **后台线程碰 UI**：`WeatherService` 在后台线程写设置会触发 `SettingsService.Changed`，
  处理器里如果直接操作控件会抛 `RPC_E_WRONG_THREAD (0x8001010E)`，统一走 `DispatcherQueue.TryEnqueue`。
- **NaN 与设置持久化**：未定位时经纬度是 `double.NaN`，`System.Text.Json` 默认会抛异常，
  导致 `settings.json` 静默保存失败；加上 `JsonNumberHandling.AllowNamedFloatingPointLiterals` 即可。
- **TextBlock 字体层级**：`Segoe UI Variable Display` 用于 28px 页面标题，`Segoe UI Variable Text` 用于正文，
  和系统设置保持一致；行高与间距用 8 / 12 / 16 的倍数。
- **去掉输入框的聚焦下划线**：只把 `TextControlElevationBorderBrush` 设成透明没用。聚焦态是模板
  Storyboard 直接改 `BorderElement.BorderThickness` 与 `BorderBrush`，取的是
  `TextControlBorderThemeThicknessFocused`（`1,1,1,2`）和 `TextControlBorderBrushFocused`；
  而后者在主题字典里已经被 `StaticResource` 解析成蓝渐变了，所以必须覆盖
  `TextControlBorderBrushFocused` 本身，并把 thickness 资源换成一圈 0。
- **`TextBox.Text` 的换行是 `\r`**：WinUI 的文本框内部用回车符分行，直接落盘的 `.md` 会变成纯 CR 文件，
  再用 `Split('\n')` 取首行就取不到 —— 整篇笔记会被当成一行显示在历史列表里。统一在存取时归一到
  `\r\n` / `\r`，切分行时同时认 `\r\n`、`\r`、`\n`。
- **合并字典换主题**：`Application.Current.Resources` 在 `App` 构造函数里访问会抛 `COMException
  0x8000FFFF`（被 catch 就成了"主题静默不生效"），要挪到 `OnLaunched`；另外同名键在多个
  MergedDictionaries 里**不能指望后加的覆盖**，得把 `Theme.xaml` 那一格整条替换成 `ThemeLiquid.xaml`。
- **重启换主题要放锁**：`Program.Main` 用命名互斥做单实例。如果先 `Process.Start` 再退出旧进程，
  新进程会撞上还握着的互斥锁、认为自己只是"第二个实例"而立刻退出，旧进程也跟着退出 —— 应用凭空消失。
  正确顺序是先把互斥锁释放掉，再拉起新进程。

## 已知限制

- 任务栏小条依赖 Explorer 的 `Shell_TrayWnd`，Explorer 重启后会延迟约 2 秒重新挂载；Windows 10 上位置可能不如 11 精准。
- 星座运势与黄历是按日期本地生成的趣味内容，不是黄历通书，也没有天文计算。
- 天气依赖第三方免费接口，接口宕机时会回退到本地缓存。
- 内置 AI 接口是社区免费提供的匿名通道，高峰时可能排队、限流或不可用；这时会自动退回本地提醒，也可以换成自己的接口。

## 许可

[MIT](LICENSE)
