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

界面按 **Windows 11「设置」** 的规范来做：左侧导航 + 8px 圆角卡片 + 14/12 两级文字 + 系统强调色指示条。

![主窗口](Assets/preview-main.png)

<p align="center">
  <img src="Assets/preview-weather.png" width="49%" alt="天气页">
  <img src="Assets/preview-settings.png" width="49%" alt="显示与外观">
</p>

<p align="center">
  <img src="Assets/preview-widget.png" width="330" alt="桌面卡片">
  &nbsp;&nbsp;
  <img src="Assets/preview-band.png" width="330" alt="任务栏小条">
</p>

> A lightweight note widget for Windows 11, built with WinUI 3. Three surfaces — a normal window,
> a strip embedded in the taskbar, and a frosted card on the desktop — share one daily note that
> saves itself as you type. Weather and air quality come from Open-Meteo in real time.

## 三种入口

| 入口 | 形态 | 适合 |
| --- | --- | --- |
| 主窗口 | 常规标题栏窗口，可最小化 / 最大化 / 关闭 | 大块写笔记、改全部设置 |
| 任务栏小条 | 内嵌在任务栏里的一枚小条，左侧优先 | 一眼看时间、温度与笔记首行，点一下展开或收起卡片 |
| 桌面卡片 | 无边框圆角玻璃卡片，默认停在右下角 | 常驻桌面随手记，可长按拖动 |

## 功能

| 功能 | 说明 |
| --- | --- |
| Windows 设置式界面 | 左侧导航（便签 / 天气 / 显示与外观 / 启动与位置 / 关于），内容区是分组卡片，行内左侧标题副标题、右侧开关或下拉框 |
| 每日一页 | 笔记按天存为 `notes\yyyy-MM-dd.md`，输入后约 0.6 秒自动保存，三个入口共享同一份内容 |
| 联网天气 | 实时温度、体感、湿度、风力风向、当日高低温、天气现象图标 |
| 联网空气 | 欧洲 AQI + PM2.5，折算成「优 / 良 / 中等 / 较差 / 很差 / 极差」 |
| 定位方式 | 默认按公网 IP 自动定位城市，也可手动输入中文城市名 |
| 刷新节奏 | 每 10 分钟自动刷新；断网回退到上次缓存并标注「离线缓存 · 时间」 |
| 逐项开关 | 天气、湿度、星座运势、黄历可分别关闭；全关时信息区自动收起 |
| 长按拖动 | 卡片任意非文字区域按住约 0.4 秒后拖动，位置自动记住 |
| 托盘常驻 | 关主窗口＝收进托盘，程序继续在后台刷新天气与保存笔记；左键切换卡片，右键弹速记小窗 |
| 快捷键 | `Ctrl+Alt+N` 速记小窗、`Ctrl+Alt+W` 显示/隐藏卡片、`Ctrl+Alt+M` 打开主窗口 |
| 主题 | 跟随系统 / 浅色 / 深色，配色取 Fluent 官方 ARGB 值，强调色读系统 `UISettings` |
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

## 获取与安装

**安装包（推荐）**：下载 [EasyNotebook-1.2.0-x64.msi](https://github.com/8888888b/easy-notebook/releases/download/v1.2.0/EasyNotebook-1.2.0-x64.msi) 双击安装。默认装到 `C:\Program Files\方寸便签\`，创建开始菜单与桌面快捷方式，可从「设置 → 应用 → 已安装的应用」卸载。

**便携版**：下载 [EasyNotebook-v1.2-win-x64.zip](https://github.com/8888888b/easy-notebook/releases/download/v1.2.0/EasyNotebook-v1.2-win-x64.zip) 解压，双击 `EasyNotebook.exe`，不写注册表、不留安装目录。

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
wix build installer/EasyNotebook.wxs -arch x64 -o dist/EasyNotebook-1.2.0-x64.msi
```

`RuntimeIdentifier` 与 `WindowsAppSDKSelfContained` 已在 csproj 里配好。发布目标里有两个自定义 Target：
`CopyXamlResources` 补齐 `.xbf` / `.pri`（`dotnet publish` 默认不带，缺了会在启动时 `XamlParseException`），
`TrimUnusedRuntime` 删除用不到的 AI / ML 运行时（约 40 MB）。

环境要求：Windows 10 19041 及以上、.NET 9 SDK。亚克力、圆角与任务栏内嵌在 Windows 11 上效果最佳。

## 数据位置

```
%APPDATA%\EasyNotebook\
├─ settings.json          配置（显示项、星座、主题、位置、城市与坐标、各入口开关）
├─ weather-cache.json     最近一次成功取得的天气，断网时回退显示
├─ notes\2026-12-05.md    每天的笔记，纯文本，可自行备份或编辑
└─ debug.log / error.log  仅在出现异常时写入
```

## 目录结构

```
EasyNotebook.csproj             项目（win-x64，自包含 Windows App SDK）
Program.cs                      入口：单实例互斥、启动应用
App.xaml(.cs)                   装配：天气服务、托盘、热键、三种窗口调度
Styles/Theme.xaml               Fluent 配色（浅/深两套）与字体
Styles/Controls.xaml            设置页组件：卡片、设置行、导航项、开关
Views/MainWindow.xaml           主窗口（导航 + 便签 / 天气 / 设置 / 关于）
Views/WidgetWindow.xaml         桌面玻璃卡片（展开态、气泡态、卡内设置）
Views/TaskbarBandWindow.xaml    任务栏内嵌小条（时钟 / 天气 / 笔记首行）
Views/QuickNoteWindow.xaml      托盘右键速记小窗
Services/WeatherService.cs      联网天气、空气、地理编码、IP 定位、本地缓存
Services/DailyInfoService.cs    每日信息聚合（有联网数据用实时，否则本地推算）
Services/                       其余：设置、笔记、农历、开机启动、日志
Native/                         Win32 互操作：托盘、DWM 圆角、窗口子类化、热键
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

## 已知限制

- 任务栏小条依赖 Explorer 的 `Shell_TrayWnd`，Explorer 重启后会延迟约 2 秒重新挂载；Windows 10 上位置可能不如 11 精准。
- 星座运势与黄历是按日期本地生成的趣味内容，不是黄历通书，也没有天文计算。
- 天气依赖第三方免费接口，接口宕机时会回退到本地缓存。

## 许可

[MIT](LICENSE)
