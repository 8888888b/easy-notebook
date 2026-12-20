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
**当日待办清单**（可标重要 / 紧急）、**按天回看的历史页**、**AI 助手**（综合建议 + 对话 + 多条免费线路自动切换），
以及一页**工具**（专注计时、写字目标、模板、剪贴板、导出、备份）；配色有四套可选，其中「毛玻璃」会叠一层实时模糊的半透明背景。

2.2.0 把更新检查收得更克制、把便签做得更顺手：**全站搜索**（`Ctrl+F` 或侧栏搜索框，一次搜便签、今日待办、习惯与功能页，回车直达）、
**每日自动备份**（每天首次打开自动打包保存，保留最近 7 份）、**自定义便签模板**（把今天的便签存成模板随时插入，最多 12 个）、
**习惯补卡**（最近 7 天圆点可直接点着补卡 / 取消）、**专注自定义时长**（5–180 分钟）；天气多了日出日落、降水概率与紫外线。
自动更新同一时刻只发一个请求并复用结果，带 ETag 缓存（未变化返回 304 不耗配额），失败按 2 → 4 → 8 → 16 → 24 小时退避，
遇到 GitHub 限流会记下解除时间，期间不再发请求、按钮显示「限流中」，「关于」页写清上次检查与下次自动检查时间。
安装程序新增「高级选项」：开机自动启动、清理旧版本缓存与临时文件，打包时注入载荷 SHA-256 并在安装时校验，完成页可查看安装日志；
还补齐了静默参数 `--autostart` / `--no-autostart` / `--no-clean-cache`。安装包 36.8 → 35.7 MB。

2.1.0 换了**工作台**首页，并补上五个新页面：**日历**按月铺开写作热力，点哪天就能读或补记哪天；
**习惯打卡**支持每天 / 每周目标、连续天数、近七日圆点与一键打卡；**统计**把所有数字汇成一页（累计字数、
写作天数、当前 / 最长连续、待办完成率、专注时长 + 过去一年写作热力图 + 星期与月份分布），还能导出数据小结；
**待办 2.0** 加了按状态筛选、`#标签`、`@明天 15:00` 精确截止时间、子步骤清单、行内编辑对话框与逾期高亮；
**同步与迁移**能选一个同步盘文件夹做自动 / 手动三方合并（冲突保留副本），也能从 Markdown 文件夹导入、整包导出。
首页把问候、四枚数字卡（字数 / 待办 / 习惯 / 专注）、便签与今日待办、习惯横排、专注入口与四个快捷按钮收在一屏。
同时做了一轮体积瘦身：安装包 69.0 → 36.8 MB，安装后约 170 → 134 MB，便携包 68.8 → 50.5 MB，
全新界面加了顶部 toast 提示与 AI 命令面板的新指令（打卡 / 同步）。

2.0.5 把「省心」补上了：主窗口启动 5 秒后自动向 GitHub Releases 查新版本，**检查 → 下载 → SHA-256 校验 → 一键安装**全在应用里完成（安装版静默升级、便携版解压替换并自动重启，也可以在「关于」里手动检查或跳过某个版本）；安装程序也重写了逻辑 —— 卸载只删自己装过的文件（带文件清单，保留你放进目录的其它东西）、拒绝装到盘根或系统目录、检测写权限与剩余空间、升级时沿用现有目录与快捷方式偏好、换目录升级会清掉旧安装目录。同时修掉了一批跨午夜写错日期、待办不清空、AI 预设模型与自定义模型互相覆盖、备份恢复路径穿越、连续写作天数只算 7 天等毛病。

2.0.0 把 AI 铺到了日常动作上：便签**归置**成要点与待办、今日**自动排时间块**、
一周**复盘**带七日柱状图、历史页**语义检索**、待办**拆成小步**，再配一个 `Ctrl + J` 的
**AI 命令面板**——用一句话记事、开专注、换页面或直接问。这一版还把主窗口改为关闭即释放界面资源
（托盘常驻，再开时重建），闲时内存从 230 MB 级压回 30 MB 级，并换上了自研的图形化安装程序。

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
  <img src="Assets/preview-calendar.png" width="49%" alt="日历">
  <img src="Assets/preview-habits.png" width="49%" alt="习惯打卡">
</p>

<p align="center">
  <img src="Assets/preview-stats.png" width="49%" alt="统计">
  <img src="Assets/preview-sync.png" width="49%" alt="同步与迁移">
</p>

<p align="center">
  <img src="Assets/preview-tools.png" width="49%" alt="工具">
  <img src="Assets/preview-about.png" width="49%" alt="关于与更新">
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
| Windows 设置式界面 | 左侧分「常用 / 记录 / 设置」三组共 15 项，顶部带搜索框，底部是速记 / 卡片 / 小条 / AI 四个快捷按钮；有通知时顶部弹出 toast，3.6 秒后自动隐去 |
| **工作台首页** | 一屏看完：按时段问候与农历日期、天气卡、字数 / 待办 / 习惯 / 专注四枚数字卡、便签编辑器（含字数目标条）与今日待办、习惯横排（点一下直接打卡）、专注计时、日历 / 统计 / 同步 / 命令四个快捷按钮 |
| 每日一页 | 笔记按天存为 `notes\yyyy-MM-dd.md`，输入后约 0.6 秒自动保存，三个入口共享同一份内容 |
| 今日一览 | 日期与农历、实时天气、今日待办摘要、星座运势、黄历宜忌，一屏看完 |
| **全站搜索** | 侧栏搜索框或 `Ctrl+F`：边输入边搜便签全文、今日待办（文字与标签）、习惯与功能页（含英文别名），结果带片段与状态，`Enter` 打开第一条、`Esc` 清空关闭；搜「打开待办」「备份」「统计」这类词可以直接跳页 |
| 待办清单 | 按天一份 `todos\yyyy-MM-dd.json`，勾选即淡化、可逐条删除或一键清除已完成；未完成数量显示在侧栏徽标上 |
| 待办优先级 | 开头写 `!` 标为重要、`!!` 标为紧急；也可点行尾小旗在三档之间切换，紧急项自动排到最前 |
| **待办 2.0** | 顶部四枚筛选芯片带计数（全部 / 未完成 / 已完成 / 已逾期）；支持 `#标签`、`@明天`、`@15:00`、`@明天 10:00` 解析截止时间并识别逾期；一件待办可带子步骤（行内显示 `步骤 1/2`，全部勾完才算能勾主项）；行尾 ✎ 打开编辑对话框改名称、截止日期与时刻、全天、标签与步骤 |
| 历史回顾 | 按天倒序列出已写过的笔记，显示日期、字数与首行摘要，右侧预览全文，可搜索过滤、一键打开文件夹 |
| **日历** | 按月铺开写作热力：每天一格，写得越多颜色越深，点任意一天即可在右侧读或补记那天的便签；可翻月 / 回到今天，右上角直接打开当日便签 |
| **习惯打卡** | 每天 / 每周目标都行；一键打卡，行内七日圆点（**点最近 7 天的圆点可补卡或取消补卡**，只允许创建之后的日子）、连续天数、最佳连续、近 30 天完成率；支持新建、编辑、归档与删除，首页与 AI 命令面板也能打卡 |
| **统计看板** | 8 枚数字卡（累计字数、写作天数、当前 / 最长连续、待办完成率、今天 / 本月、习惯打卡、专注时长）+ 过去一年写作热力图 + 星期几与近 6 个月分布；可一键导出 Markdown 数据小结 |
| **同步与迁移** | 选一个同步盘（OneDrive / 坚果云 / iCloud / 百度网盘等）普通文件夹，便签、待办、习惯自动（约 2 秒防抖）或手动三方合并，两边都改时以本机为准、远处版本另存到「冲突副本」，哪边的内容都不会丢；另支持从 Markdown 文件夹导入到对应日期，把便签 / 待办 / 习惯 / 专注记录整包导出到新文件夹 |
| AI 建议 | 把天气、星座、运势、待办与当天笔记一起交给模型，生成一条可执行的提醒；也能在页面里直接对话 |
| **AI 便签归置** | 便签页点「✦ 归置」，把随手写的一整段拆成**摘要 / 心情 / 要点 / 待办 / 灵感**；待办可一键加进今日清单，也能把整理结果追加或替换回便签 |
| **AI 今日计划** | 今日页按当天待办与笔记排出时间块（`18:00-19:00 专注 · 写周会材料`），每块可勾选完成，勾选状态跨重启保留 |
| **AI 本周复盘** | AI 页汇总最近 7 天的字数与待办完成率，画出七日柱状图，再写一段「本周 / 卡住的是 / 下周」的复盘，可一键写进便签 |
| **AI 语义检索** | 历史页问「上周记了些什么」「关于工作」，字面没命中时把最近几天交给模型判断，回答里带日期来源，可点日期跳转 |
| **AI 任务拆解** | 待办行尾「✦」，把一件大事拆成三到五步可执行的小步，一键全部加进清单 |
| **AI 命令面板** | `Ctrl + J` 唤起（侧栏底部也有「✦ AI」按钮）：说人话就能「开始 25 分钟专注」「打开待办」「记进便签」「上周记了什么」，其余交给 AI 直接答；面板里有示例芯片，执行完自动收起 |
| AI 多线路 | 内置两条免密钥通道，另可接 7 家免费额度服务商或自己的接口；一条不通自动换下一条，成功的线路下次优先 |
| AI 快捷动作 | 四枚常用提问芯片、建议一键「写进便签」、一键清空当天对话 |
| AI 提醒框 | 桌面卡片中部自动显示今日建议，天气刷新或笔记改动后自动更新；点一下跳到主窗口的 AI 页 |
| 专注计时 | 25 / 45 / 60 三档预设，另有**自定义时长**（5–180 分钟，数字框改完点「设为专注时长」即生效并记住）；开始、暂停、重置，进度条实时走；到点响一声 |
| 写字目标 | 设一个每日字数目标，便签页与工具页各有一条进度条，达标后文案变成「目标达成」 |
| 便签模板 | 晨间三问 / 晚间复盘 / 本周计划，一段空结构直接接到当天便签末尾 |
| **自定义模板** | 把今天的便签一键存成模板（最多 12 个，名字自动截到 16 字），便签页「模板」菜单里直接插到末尾；可在工具页选择并删除，存于 `templates.json` |
| 剪贴板 | 一键把剪贴板里的文字接进今天的便签，不用来回切窗口 |
| 导出 Markdown | 导出今天的笔记或全部历史（合并成一个 `.md`），写进 `export\`，原文一个字节都不动 |
| 备份与恢复 | 笔记、待办、习惯、专注、模板、设置与 AI 缓存打包成 zip 放进 `backup\`，手动备份保留最近 10 份；可在工具页选一份恢复（只解回白名单内的文件并防路径穿越） |
| **每日自动备份** | 每天第一次打开应用约 8 秒后自动打一份 `backup\auto-*.zip`，保留最近 7 份（不挤占手动备份）；工具页可关闭并显示上次备份时间 |
| 主题 | 跟随系统 / 浅色 / 深色 / **毛玻璃** 四选一，切换后自动重启并整体换色 |
| 毛玻璃背景 | 底层用 `DesktopAcrylicBackdrop` 实时模糊，另给一条「背景不透明度」滑块（55%–100%），越往上背景越透 |
| 联网天气 | 实时温度、体感、湿度、风力风向、当日高低温、天气现象图标；今日页另有**日出 / 日落、降水概率、紫外线指数与等级** |
| 联网空气 | 欧洲 AQI + PM2.5，折算成「优 / 良 / 中等 / 较差 / 很差 / 极差」 |
| 定位方式 | 默认按公网 IP 自动定位城市，也可手动输入中文城市名 |
| 刷新节奏 | 每 10 分钟自动刷新；断网回退到上次缓存并标注「离线缓存 · 时间」 |
| 逐项开关 | 天气、湿度、星座运势、黄历可分别关闭；全关时信息区自动收起 |
| 长按拖动 | 卡片任意非文字区域按住约 0.4 秒后拖动，位置自动记住 |
| 打开主窗口 | 卡片右下角有一枚 ↗ 按钮，一键唤出主窗口 |
| 托盘常驻 | 关主窗口＝收进托盘，程序继续在后台刷新天气与保存笔记；左键切换卡片，右键弹速记小窗 |
| 快捷键 | `Ctrl+Alt+N` 速记小窗、`Ctrl+Alt+W` 显示/隐藏卡片、`Ctrl+Alt+M` 打开主窗口、`Ctrl+J` AI 命令面板、`Ctrl+F` 全站搜索 |
| 开机启动 | 写入当前用户 Run 键，可在设置里开关；应用升级换了目录会自动同步路径 |
| **自动更新** | 启动后自动向 GitHub Releases 查新版本，有更新静默下载并校验 SHA-256；主窗口顶部横幅与「关于」页可一键升级、查看更新说明、查看发布页、跳过此版本。**检查很克制**：同一时刻只发一个请求（并发复用结果）、带 ETag 缓存（发布未变返回 304 不消耗配额）、成功后 24 小时内不再自动检查、失败按 2 → 4 → 8 → 16 → 24 小时退避；遇到 429 / 403 限流按 `Retry-After` / `X-RateLimit-Reset` 记录解除时间（5 分钟起、最长 24 小时），期间不再发请求、按钮显示「限流中」；手动点检查有 8 秒防抖，关于页显示上次检查、下次自动检查或限流解除时间，可在「关于」里关掉自动检查 |
| **单文件安装 / 卸载** | 自绘安装向导：升级 / 安装自动识别、实时校验安装目录、显示所需空间、**高级选项**（开机自动启动、清理旧版本更新缓存与临时文件）、嵌入载荷 SHA-256 校验、完成页查看安装日志；按文件清单卸载（只删自己装过的文件，保留用户数据） |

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

默认走**内置免费线路**，装好就能用，不用注册：

| 线路 | 端点 | 说明 |
| --- | --- | --- |
| 内置 · OpenAI 兼容 | `text.pollinations.ai/openai` | 标准 `choices[0].message.content`，约每 45 秒一次 |
| 内置 · 纯文本通道 | `text.pollinations.ai/` | 同样的 JSON 请求，返回纯文本，用来绕开某一条的故障 |

请求按顺序尝试，**一条不通自动换下一条**；成功的那条会被记住，下次优先走它。两条都不通才退回本地提醒。

想要更稳或更聪明，可以在「AI 建议 → AI 设置」里二选一：

- **免费额度服务商**：填上 key 就能用，界面里直接给出申请地址。内置 7 家预设：Groq、Google Gemini、Cerebras、OpenRouter（`:free` 模型）、Mistral、硅基流动、GitHub Models。你的线路排在匿名线路前面，额度用完或报错会自动回落。
- **自定义接口**：填 base url（如 `https://api.deepseek.com/v1`）、API Key 与模型名，任何 OpenAI 兼容服务都能接。

两个按钮的区别：**测速全部**只逐条测延迟与可达性，不动保存的设置；**保存并测试**先存盘再逐条测，结果会写成 `✓ 线路 · 128 ms` 或 `✕ 线路 · 原因`。

- **综合建议**：把城市天气、星座运势、黄历、今日待办和当天笔记拼成一段上下文，让模型写 2–3 句可执行的提醒；卡片里的提醒框和主窗口「AI 助手」页共用同一份结果，天气刷新或笔记改动后自动更新。
- **对话**：同一份上下文会作为系统提示，可以直接问「今天适合出门吗」「下午先做哪件事」；上方四枚芯片是常用问法的一键入口。
- **本地兜底**：所有线路都不可用或超时会退回按天气、待办、笔记拼出来的本地提醒，标记为「本地」，提醒框不会空着。
- **开关**：主窗口与卡片设置里都能一键关掉，关闭后不再发任何请求。

### 五个贴着日常动作的 AI 功能

| 在哪儿 | 做什么 | 结果存到哪 |
| --- | --- | --- |
| 便签页 · `✦ 归置` | 把一整段随手写的内容拆成摘要 / 心情 / 要点 / 待办 / 灵感；待办可一键进清单，整理结果能追加或替换便签 | `ai-organize.json`（当天） |
| 今日页 · AI 今日计划 | 结合当天待办与笔记排出 3–5 个时间块（专注 / 休息 / 处理），每块可勾选 | `ai-plan.json` + 勾选状态 |
| AI 页 · 本周复盘 | 近七日字数、写作天数、连续天数、待办完成率 + 七日柱状图 + 一段复盘，可一键写进便签 | `ai-week.json` |
| 历史页 · AI 检索 | 「上次提到的书单」「关于工作」这类问法，先按字面比对，没命中就把最近几天交给模型做语义判断 | 不落盘，只在页面显示 |
| 待办行 · `✦` | 把一件事拆成 3–5 步可立即动手的小动作，可全部加进清单 | 不落盘，只在页面显示 |

五个功能都按「**先解析结构化标签，解析不了再退回本地生成**」写，所以接口不通时不会白屏：
便签归置用 `摘要：/心情：/要点：/待办：/灵感：` 逐行标签，今日计划用 `HH:mm-HH:mm | 类型 | 内容`，
周复盘用 `标题：/本周：/卡点：/下周：`。模型乱答时解析不出内容，就退回按笔记本身拼的本地版本，并标上「本地」。

### AI 命令面板（`Ctrl + J`）

一个输入框顶掉一堆按钮：

| 你说 | 它做什么 |
| --- | --- |
| 「开始 45 分钟专注」 | 起专注计时，并跳到工具页 |
| 「打开待办 / 切到历史 / 打开日历」 | 直接换页；日历、习惯、统计、同步等新页面也都能直达 |
| 「把『准备周会』加到待办」 | 写进当天待办 |
| 「记一下今天面试的感受」 | 追加到今天的便签 |
| 「打卡 喝够 8 杯水」 | 在习惯里按名字找到匹配项（找不到就取第一个）切换今天打卡，toast 显示连续天数 |
| 「同步」/「立即同步」 | 后台立刻与同步文件夹做一次合并，完成后 toast 报告结果，冲突时提示去看冲突副本 |
| 「上周记了些什么」 | 走 AI 语义检索，回答带日期 |
| 其它任何话 | 直接交给 AI 回答 |

面板下方有三枚示例芯片（开始 25 分钟专注 / 打开待办 / 上周记了什么），点一下等于把这句话敲进去执行；
执行完会停留一会儿显示结果再自动收起，`Esc` 或点遮罩随时关闭。

只把当天的天气摘要、星座、待办和笔记节选发给模型（最多约 1200 字）；不想让笔记出本机时，关掉 AI 建议即可。密钥只写在本机 `settings.json`。

## 获取与安装

**安装包（推荐）**：下载 [EasyNotebook-Setup-2.2.0-x64.exe](https://github.com/8888888b/easy-notebook/releases/download/v2.2.0/EasyNotebook-Setup-2.2.0-x64.exe) 双击运行。自绘的安装向导可以改安装位置、勾选桌面 / 开始菜单快捷方式、是否安装后立即启动、查看实时进度；展开「高级选项」可设置**开机自动启动**（登录后驻留托盘）与**清理旧版本更新缓存和临时文件**（默认勾选）。默认装到 `%LOCALAPPDATA%\Programs\EasyNotebook`（当前用户目录，不需要管理员权限），并写入「设置 → 应用」卸载项；完成页可点「查看安装日志」打开 `%TEMP%\EasyNotebookSetup.log`。之后可从开始菜单里的「卸载方寸便签」或目录里的 `unins.exe` 卸载，卸载时可选是否一并删除便签数据。静默安装：`EasyNotebook-Setup-2.2.0-x64.exe /S --dir=<目录> [--no-launch] [--no-desktop] [--no-startmenu] [--autostart | --no-autostart] [--no-clean-cache]`；静默卸载：`unins.exe /S [--remove-data]`。

安装程序会先校验目标目录：拒绝盘根、Windows / Program Files / ProgramData 之下、用户目录本身、便签数据目录以及非空的陌生目录；检查磁盘就绪、写入权限与剩余空间（载荷 ×1.1 + 16 MB）；如果本机已安装过，会提示「升级 / 修复」并自动沿用原有安装目录与快捷方式偏好。安装包构建时把 `payload.tar.xz` 的 SHA-256 注入程序集元数据，安装时一边写出临时载荷一边校验摘要，不一致立即中止并提示重新下载。开机自启会写入当前用户 Run 键，并把 `settings.json` 里的 `LaunchAtStartup` 同步改好（只替换那一个字段，其它设置原样保留）；升级时「沿用现状」，换目录升级会把指向旧路径的启动项改到新目录。覆盖升级时先等旧进程退出、解压后按上一版 unins 里的文件清单清理残留文件（不碰你自己放进去的文件）；升级到不同目录会删掉旧安装目录。卸载时按同一份清单只删程序文件，并移除指向该目录的开机启动项、自动更新下载缓存与快捷方式；只有勾选「一并删除便签数据」才会删除 `%APPDATA%\EasyNotebook`。

**便携版**：下载 [EasyNotebook-v2.2.0-win-x64.zip](https://github.com/8888888b/easy-notebook/releases/download/v2.2.0/EasyNotebook-v2.2.0-win-x64.zip) 解压，双击 `EasyNotebook.exe`，不写注册表（自动更新按便携方式替换文件）、不留安装目录。

**应用内自动更新**：两种包都支持。启动后约 5 秒自动检查 GitHub Releases 最新版本，但不会频繁打接口：

- 同一时刻只允许一个检查请求在跑，并发调用等待并复用结果；手动连点「检查更新」有 8 秒防抖。
- 请求带 `If-None-Match` / 上次的 `ETag`，发布页没变时 GitHub 返回 304，直接复用 `%LOCALAPPDATA%\EasyNotebook\UpdateCache\latest.json`，不消耗接口配额。
- 成功后写入 `LastUpdateCheck`，24 小时内不再自动检查；失败记录 `LastUpdateAttempt` 与连续失败次数 `UpdateFailCount`，按 2h → 4h → 8h → 16h → 24h 退避，成功或限流解除后再清零。
- 遇到 HTTP 429，或 403 且 `X-RateLimit-Remaining: 0` / 带 `Retry-After`，按响应头算出解除时间写入 `UpdateBlockedUntil`（5 分钟起、最长 24 小时），期间自动检查不到点、手动检查直接提示「GitHub 接口限流中，HH:mm 之后才能再次检查」，按钮变「限流中」并禁用。
- 时间戳超前当前时间 5 分钟以上（时钟被往回调过）会被忽略，不会把自己锁死；「关于」页一行 `ScheduleText` 写清上次检查、下次自动检查或限流解除时间。

发现新版后静默下载、用资产自带的 `sha256` 摘要校验完整性并核对文件大小，然后在主窗口顶部横幅与「关于 → 更新」里出现「立即更新 / 稍后」。安装版调用安装程序走 `/S --update --dir=<安装目录> --wait-pid=<pid>` 原地静默升级；便携版解压到临时目录后由一段短脚本等进程退出再替换文件并重启。检查失败不打扰，只在「关于」页显示原因；`AutoCheckUpdate` 开关控制自动检查，可在「关于」页切换。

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

安装程序是 `installer/setup/` 里的 WPF（.NET Framework 4.7.2）项目，由 `installer/build_setup.py` 一键打包：
先编译出轻量的卸载器 `unins.exe`，把 `publish\` 压成 `payload.tar.xz` 并计算 SHA-256 一并嵌进安装程序，产出
`dist\EasyNotebook-Setup-2.2.0-x64.exe`（约 36 MB，单文件、离线安装）：

```
python installer/build_setup.py
```

`RuntimeIdentifier` 与 `WindowsAppSDKSelfContained` 已在 csproj 里配好。发布目标里有两个自定义 Target：
`CopyXamlResources` 补齐 `.xbf` / `.pri`（`dotnet publish` 默认不带，缺了会在启动时 `XamlParseException`），
`TrimUnusedRuntime` 删除用不到的 AI / ML 运行时（约 40 MB）。

环境要求：Windows 10 19041 及以上、.NET 9 SDK。亚克力、圆角与任务栏内嵌在 Windows 11 上效果最佳。

## 数据位置

```
%APPDATA%\EasyNotebook\
├─ settings.json          配置（显示项、星座、主题、背景不透明度、AI 线路、目标与专注时长、位置与城市、各入口开关）
├─ weather-cache.json     最近一次成功取得的天气，断网时回退显示
├─ ai-brief.json          当天生成的 AI 综合建议与上下文指纹，避免重复请求
├─ ai-organize.json       便签归置结果（摘要 / 心情 / 要点 / 待办 / 灵感）与原文指纹
├─ ai-plan.json           今日时间块计划与每块的勾选状态
├─ ai-week.json           本周复盘的统计、柱状图与正文
├─ ai-chat.json           当天的 AI 对话记录，换天自动清空
├─ habits.json            习惯与每日打卡记录（名称、emoji、每周目标、打卡日期）
├─ focus.json             专注计时记录（每次完成的分钟数与结束时间）
├─ templates.json         自定义便签模板（最多 12 个：名称与正文）
├─ sync-state.json        同步基准：上次同步时各文件的哈希，只存本机、不回写同步盘
├─ notes\2026-12-05.md    每天的笔记，纯文本，可自行备份或编辑
├─ todos\2026-12-05.json  每天的待办清单，纯文本 JSON（带优先级、截止时间、标签、子步骤字段）
├─ conflicts\             同步时两边都改过：远处版本另存的冲突副本
├─ export\                导出到这里的 Markdown，工具页可以打开
├─ backup\easy-notebook-*.zip  手动备份，保留最近 10 份
├─ backup\auto-*.zip      每日自动备份，保留最近 7 份
└─ debug.log / error.log  仅在出现异常时写入
```

同步文件夹里只放 `EasyNotebookSync\notes\*.md`、`todos\*.json` 与 `habits.json`；设置（含 AI 密钥）和专注记录不会离开本机。

更新检查缓存、安装包与日志在 `%LOCALAPPDATA%\EasyNotebook\` 下：
`UpdateCache\latest.json` 与 `latest.etag`（上次发布信息与 ETag，304 时复用）；`Updates\` 存放下载好的安装包 / 便携包与待替换的暂存目录；升级完成后会清理旧文件，安装程序的「清理旧版本更新缓存」也会把它们一起清掉。
`settings.json` 里与更新相关的字段：`LastUpdateCheck`（上次成功检查）、`LastUpdateAttempt`（上次尝试，失败也记）、`UpdateFailCount`（连续失败次数）、`UpdateBlockedUntil`（限流 / 退避截止）、`SkippedUpdateVersion`、`AutoCheckUpdate`。

## 目录结构

```
EasyNotebook.csproj             项目（win-x64，自包含 Windows App SDK）
Program.cs                      入口：单实例互斥、启动应用
App.xaml(.cs)                   装配：天气服务、托盘、热键、三种窗口调度、主题字典替换
Styles/Theme.xaml               Fluent 配色（浅/深两套）与字体
Styles/ThemeLiquid.xaml         毛玻璃配色（与 Theme.xaml 键名一致，启动时整表替换）
Styles/Controls.xaml            设置页组件：卡片、设置行、导航项、徽标、主题预览块、开关
Views/MainWindow.xaml           主窗口（三组导航 + 工作台首页 / 便签 / 今日 / 待办 2.0 / 历史 / AI 助手 / 工具 / 各项设置 + 顶部 toast + 命令面板）
Views/CalendarPage.xaml         日历：月历写作热力 + 当日便签预览 / 补记入口
Views/HabitsPage.xaml           习惯打卡：总览数字、每个习惯的七日圆点（点圆点可补卡）与打卡 / 编辑 / 归档
Views/StatsPage.xaml            统计看板：8 枚数字卡、年度热力图、星期与月份分布、导出数据小结
Views/SyncPage.xaml             同步与迁移：同步文件夹、自动 / 立即同步、规则说明、导入 Markdown 与整包导出
Views/ChatBubble.cs             AI 对话气泡的显示模型
Views/DoneToOpacityConverter.cs 待办完成态淡化用的值转换器
Views/TruthyToVisibilityConverter.cs  「有优先级才显示」之类的小转换器
Views/WidgetWindow.xaml         桌面玻璃卡片（展开态、气泡态、AI 提醒框、卡内设置）
Views/TaskbarBandWindow.xaml    任务栏内嵌小条（时钟 / 天气 / 笔记首行）
Views/QuickNoteWindow.xaml      托盘右键速记小窗
Services/AiService.cs           AI 建议与对话：多线路自动切换、免费服务商预设、上下文拼装、本地兜底与缓存
Services/AiInsightService.cs    五个 AI 能力的提示词、逐行标签解析、指纹缓存与本地兜底（归置 / 计划 / 复盘 / 检索 / 拆解）
Services/BackupService.cs       数据备份与恢复（手动保留 10 份、每日自动保留 7 份，含习惯 / 专注 / 模板）
Services/ExportService.cs       笔记导出 Markdown（当天 / 全部）
Services/WeatherService.cs      联网天气、空气、地理编码、IP 定位、本地缓存
Services/DailyInfoService.cs    每日信息聚合（有联网数据用实时，否则本地推算）
Services/TodoStore.cs           按天保存的待办清单（优先级、截止时间、标签、子步骤、筛选、原子写、变更通知）
Services/HabitStore.cs          习惯与打卡记录：每天 / 每周目标、连续与最佳天数、归档、示例习惯
Services/TemplateStore.cs       自定义便签模板：templates.json，最多 12 个，增删与变更通知
Services/FocusStore.cs          专注记录：每次完成的分钟数、按天 / 周汇总
Services/StatsService.cs        统计聚合：字数、写作天数、连续记录、待办完成率、习惯与专注、热力图与分布
Services/SyncService.cs         同步文件夹三方合并：哈希基准、自动防抖同步、冲突副本、Markdown 导入与整包导出
Services/                       其余：设置、笔记、农历、开机启动、日志、备份、导出
Native/                         Win32 互操作：托盘、DWM 圆角、Acrylic、窗口子类化、热键
Assets/                         图标与文档配图
installer/setup/                自研安装程序（WPF / .NET Framework 4.7.2：安装向导、高级选项、载荷 SHA-256 校验、卸载器、目录校验、文件清单清理、静默升级）
installer/build_setup.py        打包安装程序：读主项目版本号、生成 files.txt、计算载荷 SHA-256、嵌入载荷与卸载器，输出 dist\EasyNotebook-Setup-2.2.0-x64.exe
installer/EasyNotebook.wxs      旧版 WiX MSI 定义（1.9.9 及以前使用，2.0.0 起由自研安装程序替代）
tools/                          开发期截图与图标脚本，运行时不需要
```

自动更新相关：`Services/AppInfo.cs`（版本与仓库信息、标签解析）、`Services/UpdateService.cs`（查 Releases、下载校验、安装版 / 便携版应用更新）。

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
- 内置 AI 线路是社区免费提供的匿名通道，约每 45 秒一次，高峰时会排队；两条线路共用同一个上游，所以主要用来应对端点故障而不是绕开限流。想稳定建议接自己的免费 key。

## 许可

[MIT](LICENSE)
