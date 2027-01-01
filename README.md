# 神力科莎多人 AI 联机（AC Multiplayer AI）

[![Latest Release](https://img.shields.io/github/v/release/MaxQ-42/AC-Multiplayer-AI?label=最新版本&color=c82838)](https://github.com/MaxQ-42/AC-Multiplayer-AI/releases/latest)
[![Platform](https://img.shields.io/badge/平台-Windows%2064--bit%20%7C%20.NET%204.8-2b303b)](https://dotnet.microsoft.com/zh-cn/download/dotnet-framework/net48)

一款面向 **Assetto Corsa（神力科莎）** 的 Windows 轻量级多人 + AI 联机启动器。
房主与车手共用同一份双端程序，内置组网开房、AI 车阵深度编排、**全本机官方与 Mod 车辆/赛道自动兼容**、**自定义比赛组别**以及**零成本 GitHub Releases 在线热更新**。

---

## 6.6.4 暖胎圈修复与分段发车

- 修复多人到齐切正赛时发车表尚未生成，导致整场失去暖胎控制和 HUD 的问题。重赛时重新等待发车顺序稳定。
- 在「比赛流程 → 暖胎圈 · 房主」开启滚动发车，点「分段设置」。可选自动、IMSA、WEC 或旧版节奏，分别设置驶出、巡航、收队、冲线速度和绿旗距线距离。保留房主 Ctrl + Shift + F8 手动放行。
- 戴通纳 2026 默认采用 IMSA 节奏，内场 140、高速巡航 185、收队 110、加速过线目标 190 km/h，推荐距线 180 米放行。实际速度受弯道、车距和车辆性能限制。WEC 节奏维持编队速度至信号发出，两个模式均提示过线后再超车。
- 「AI 对手 → 直线速度」新增实车参考，针对匹配的戴通纳 2026 路线和四款 Oreca 07 校准服务器高速路段预判。保留原有车辆功率、空气动力学和避障，其他路线回退到原计划。该组合旧版满强度或跑满极速预设会自动选用新策略，可切回原选项。

更新前先结束比赛并关房。双方在联机程序顶部点「更新」，确认版本 6.6.4 后由房主重新开房。只重赛不会更换旧服务器组件。允许 CSP 服务器脚本即可收到 HUD，无需单独安装单机插件。

发车顺序参考 [IMSA 44.6.1](https://www.imsa.com/wp-content/uploads/sites/32/2026/01/21/2026-IMSA-SPORTING-REGULATIONS-and-SSR-IWSC-Blackline-012126.pdf#page=107) 和 [WEC 2026 发车规则](https://fiawec.alkamelsystems.com/Results_NoticeBoard/14_2026/committee/00_Regulations/2026%20WEC%20Sporting%20Regulations%20%E2%80%93%20Marked-up.pdf#page=39)。本程序保留一圈暖胎，速度和距离是模拟参数。公开文件仅用于升级已有安装。

## 6.6.3 滚动发车界面

- 五盏发车灯独立放在虚拟后视镜下方，跟车条放在右边。布局参考本地 Rolling Start 1.2.0 的灯组和三栏提示。窄屏会自动调整排版。
- 车手分别用鼠标左键拖动灯组或跟车条，双击该组件复位。位置保存在本机。发车格可以直接调灯位，暖胎巡航时右键点跟车条可预览或收起灯组。
- 跟车条显示编队顺位、该跟的车、沿赛道估算的前距、建议间距、当前与目标车速、领车距起点线的距离。过近、落后、超前或超速时会给出对应提示。
- 服务器放行时五灯一起亮绿，跟车条在 4 秒后收起，灯组在 5 秒后收起。房主仍可按 Ctrl + Shift + F8 提前放行。

### 更新和开房

关房并退出比赛后，双方在联机程序顶部点「更新」，重启后检查版本为 6.6.3。房主在「比赛流程 → 暖胎圈 · 房主」选择「开启 1 圈 · 滚动发车」，重新开房。旧房内直接重赛不会刷新 HUD。

启用 CSP 服务器脚本的车手重新加入时会自动收到界面，无需另装单机 Rolling Start。仅在允许 CSP 保存数据时跨连接记住位置。首次安装仍需私发的完整双端安装包。GitHub 上的轻量更新文件仅用于升级。

## 6.6.2 双端更新

- 房主在「比赛流程 → 暖胎圈」选择静止或滚动发车。默认关闭。开启后额外编队一圈，过线统一亮五盏绿灯。真人按提示跟车，房主可用 Ctrl + Shift + F8 提前放行。
- 距离和速度提示由房主服务器向各车手的 CSP 下发。无需另装本地 Rolling Start。客户端需支持并允许服务器脚本，关闭脚本时请留意游戏内聊天。
- 「AI 对手」新增超车策略、四款 Oreca 07 的过弯抓地和制动减速度设置。Daytona IMSA 2026 的自动值是 2.55 g 和 19.4 m/s²。攻击时保留原有线路检查，允许争位中的 AI 短暂收油。原车文件、功率和空气动力学参数保持不变。
- 天气按赛道当地时间和比赛日期同步。支持夏令时和手动时区，保留本机 Pure 和后期滤镜。新增 CM 内容监测和发车位检查，缺少必要资源时给出具体提示。
- 两端主动尝试直连，保留低延迟优先路由和中转回退。联机时可临时开启 CSP 精确远车显示和新版烟雾计算，退出后恢复。可在「连接与启动」关闭。

双方关房退出游戏后，在联机程序顶部点「更新」。首次安装仍需房主私发完整双端安装包。这里的文件只用于升级已有安装，不含配对信息、车辆或赛道。

## v6.6.1 开房和联机修复

- 6.5 和 6.6 在顶部点 **更新 → 一键更新并重启**。6.4 在 **设置与分享 → 在线更新** 中点 **立即检查更新**，再点 **下载并更新重启**。
- 重启后若 EasyTier 缺少 `Packet.dll`，程序会从 EasyTier 2.7.2 的固定版本获取并校验组件，在本程序目录中安装，再测试两项联机工具能否启动。下载失败时可在 **联机检查 → 联机网络 → 修复联机组件** 重试。不会修改系统目录或安装驱动。
- 房主端兼容已验证的 Daytona IMSA 2026 发车位和四款 YZD Oreca 07。AI 物理数据在本机生成，保留原赛道和车辆文件。双方仍需安装同版本的赛道和车包。
- 首次安装请使用房主私发的完整安装包。GitHub 上的更新程序用于升级已有安装。

## 核心特性（v6.7）

### 新增：完整「FIA F3 · 2026」官方低组别方程式车包与 17 站官方赛历视图
- **基于 Formula RSS 3 2026 V6（ss_formula_rss_3_v6_2026）**：内置 2 真人 + 18 AI 共 20 车正赛发车阵、PREMA / ART / Campos / Rodin 等 15 套车队涂装组合、真实 FIA F3 规则（无 ABS / 无 TC / 无暖胎毯 / 静止发车 / 增强争位）与未打包 data/ 直读校验。
- **「FIA F3 赛历」专属赛道筛选**：按 2026 官方赛历顺序列出 R01 墨尔本 → R02 摩纳哥 → R03 巴塞罗那 → R04 红牛环 → R05 银石 → R06 斯帕 → R07 亨格罗宁 → R08 蒙扎 → R09 马德里（Madring），外加巴林测试及伊莫拉、澳门东望洋、赞德沃特、霍根海姆、纽博格林 GP、布兰兹哈奇、穆杰罗共 17 条实测通过的 F3 赛道，附站次徽章与推荐冲刺/主赛圈数。


### 1. 极速启动与赛中极低资源占用（Eco Mode）
- **近 20 倍极速启动**：内置本机车库与赛道二进制元数据缓存（`cars-v66.bin` / `tracks-v66.bin`，按 AC 目录指纹自动增量失效）+ 多核并行冷扫，630 辆车 + 345 赛道布局加载从 ~3.1 秒降至日常 **~64 ms**（整体初始化 **~167 ms**）；优化涂装快速解析与车库/赛道搜索防抖。
- **赛中极低 CPU/内存占用**：进入游戏（`acs.exe` 运行）或窗口最小化至后台时，自动释放所有预览图、品牌徽标与国旗 GDI+ 缓存、主动收缩 OS 工作集内存，并将启动器 UI 进程降为 `BelowNormal` 优先级（同时保持 `AssettoServer` 与组网进程 `Normal` 优先级，确保联机帧同步与 AI 物理丝滑不卡顿）；子进程管道改用零字符串分配异步吞吐并降低赛中后台轮询频次，切回前台瞬时唤醒。
- **全新 CM 兄弟风扁平竞速连接图标**：无外框透明底设计，红白 45° 竞速互锁链环充满画布，在任务栏、桌面与标题栏更大、更醒目、更锐利。

### 2. 图形化 CM 风格三栏选车与选赛道（含 38+ 赛车国家矢量国旗）
- **直观一键选车**：在「车辆与发车位」或「逐车设置」中，直接点击车辆大图（右下角悬浮 **「更换车辆」** 徽章）或旁边的 **「选车 / 车库选车」** 按钮，即可直达 CM 风格三栏车库。
- **CM 风格三栏选车（`CarPickerDialog`）**：
  - 左侧分类导航支持 **品牌（真实 `ui/badge.png` 徽标）/ 地区（内置矢量国旗旗帜）/ 标签 Tag** 三视图切换与计数；
  - 顶部支持 **空格多词联合搜索**（如 `f1 2026`、`wec porsche`、`indycar`）、系列/年份/排序/「仅 Mod」切换与一键重置刷新；
  - 右侧以 **4 枚图形指标卡片（马力 / 车重 / 极速 / 涂装）** + 品牌徽标 + 国旗 + 可点击 Tag 胶囊展示，视觉清爽不杂乱。
- **CM 风格三栏选赛道（`CourseDialog`）**：
  - 左侧分类导航支持 **地区（内置矢量国旗）/ 标签 Tag / 年份** 三视图切换，列表行与详情卡同步展示国旗与 **单圈长度 / 发车位 / AI 上限** 3 枚指标卡片，保留暗色滚动条与实时赛道轮廓预览。

### 3. 全组别本地持久保存、可编辑可更新 & 记住上次退出状态
- **本地持久防丢失（`ProfileSync`）**：所有内置组别（如 `LMP2`、`TCR`、`GT` 等）与自建组别（如 `F1 2026`、`WEC`、`IndyCar`）的赛道、车型、圈数、AI 阵容改动均在 0.65 秒内自动保存，并双向镜像至本机 `%LocalAppData%\ACRace\UserProfiles\`，重启与跨版本升级均不丢失。
- **支持编辑与覆盖更新**：
  - 「另存为新组别」支持 **存为新组别** 与 **更新已有组别** 双模式切换；
  - 「赛事组别 → 管理」同时列出全部自建组别与内置组别，支持编辑自建车池/赛道、直接修改内置组别默认赛道，或一键「复制为自建」。
- **记忆上次退出前的显示状态**：关闭前自动保存最后选定的比赛组别、当前页面与窗口尺寸/最大化状态，下次打开直接原样恢复。

### 4. 更顺手的交互与常驻在线热更新
- **快捷弹窗二次点击自动收起**：再次点击已展开的快捷按钮（时间、天气、AI 强度、练习与排位、比赛预设）立即关闭，无需再点页面空白处。
- **顶部常驻「更新」入口**：标题栏始终显示「更新」按钮（发现新版自动高亮为 `↑ vX.Y`），点开即自动检查 GitHub Releases 最新版本；默认隐藏复杂源地址（点 `⚙ 更新源` 按需展开）。
- **全本机官方 & Mod 自动兼容、单页逐车滚轮与零成本在线热更新**：自动扫描本机 AC 全部官方与 Mod 车辆/赛道，纯 C# 解析 `data.acd` 按需烘焙并经 `NJ7` + `META7?` 校验；单页滚轮浏览全部最多 20 辆 AI；在线更新仅下载约 **0.7 MB** 轻量壳，经 HTTPS 重定向复验 + `PE\0\0` + SHA-256 校验后原子替换重启。

---

## 快速使用指南

### 前置环境
1. 64 位 Windows 10 / 11，已安装 [.NET Framework 4.8](https://dotnet.microsoft.com/zh-cn/download/dotnet-framework/net48)
2. 正版 **Assetto Corsa**（先从 Steam 启动过一次）
3. [Content Manager (CM)](https://acstuff.club/app/) 与 [Custom Shaders Patch (CSP)](https://acstuff.club/patch/)，并在 CM 中关联 `acmanager://` 协议

### 首次安装（私发双端完整安装包）
1. 将房主导出的私人双端安装包（`神力科莎多人AI联机-双端一键安装-6.6.exe`）私发给参赛朋友。
2. 退出旧版窗口后双击运行，程序会自动安装到 `%LocalAppData%\ACRace\` 并创建桌面快捷方式，随后弹出「联机检查」窗口。
3. 本机已就绪后，一人配置赛道、组别与车阵并点击 **「开房并进入」**，另一人点击右上角 **「加入朋友」** 即可自动拉起 CM 进入比赛。

### 添加新 Mod 车或赛道
1. 照常通过 Content Manager 拖入安装任意 Mod 车辆或赛道（双方需保持相同版本）。
2. 在本启动器点击 **「设置与分享 → 刷新车图」** 或车库/赛道窗口的刷新图标，即可立即在「自由混选」或自定义组别中选用。

### 在线更新（后续版本升级）
1. 打开程序，直接点击顶部标题栏的 **「更新」** 按钮（或进入 **「设置与分享 → 检查更新」**）。
2. 打开后会自动从本仓库检查最新版本：
   ```text
   https://github.com/MaxQ-42/AC-Multiplayer-AI/releases/latest/download/manifest.json
   ```
3. 若发现新版，点击 **「一键更新并重启」** 几秒内即可原地热更新；如需自定义镜像源，点击 `⚙ 更新源` 展开编辑即可。

---

## 仓库结构

```text
.
├── src/                      # C# WinForms 客户端与协议源码（.NET Framework 4.8）
│   ├── Program.cs            # 程序入口、版本定义、--updated-from 清理
│   ├── Dashboard.cs          # 主界面、导航、顶部栏与快捷操作
│   ├── ModCatalog.cs         # 本机 AC 车辆/赛道扫描、data.acd 解析与按需烘焙
│   ├── CustomGroups.cs       # 自由组、自定义比赛组别、CM 三栏选车、SaveGroupDialog 与组别管理
│   ├── Flags.cs              # 38+ 赛车国家离线矢量国旗渲染与缓存
│   ├── RaceSettings.cs       # 比赛参数模型与 ProfileSync 本地持久双向镜像
│   ├── Quick.cs              # 顶部/底部快捷弹窗（支持二次点击自动收起）
│   ├── RosterEditor.cs       # 逐车设置单页滚轮列表（OpponentList）
│   ├── RacePhysicsCompatibility.cs  # 发车位和 LMP2 数据兼容
│   ├── NetworkRuntime.cs     # 联机组件校验、修复和启动检查
│   ├── Updater.cs            # 多源在线更新引擎与 UpdateDialog
│   ├── Setup.cs              # 双端一键安装、升级迁移与兼容轻量更新壳
│   ├── DarkScroll.cs         # 全站深色滚动条与下拉菜单皮肤
│   ├── CourseRail.cs         # 赛道列表自定义暗色滚动条
│   ├── Circuit.cs            # 赛道预览与筛选弹窗（全部/内置精选/本机 Mod）
│   ├── Race.cs / Picker.cs / SeatLobby.cs  # 房间托管与 NJ3/NJ5/NJ6/NJ7/META7 联机协议
│   ├── HealthDialog.cs / LocalContent.cs   # 环境检查、网络设置与内置清单校验
│   ├── Theme.cs / Responsive.cs / WheelRouter.cs  # 暗色视觉、响应式缩放与滚轮路由
│   └── app.ico / app.png / colors.txt / build-icon.ps1
├── scripts/
│   └── release-update.ps1    # 一键编译轻量更新壳（~0.9 MB）并生成 manifest.json
├── COLLABORATION.md          # 模块边界与多 Agent 协作规范
└── README.md
```

---

## 从源码构建轻量更新程序

在 64 位 Windows 上使用 PowerShell 7 和 .NET Framework 4.8 编译器。将 $Engine 设为已安装的 0.1.32 兼容服务器目录，仅用作编译引用。先编译插件，随后在仓库根目录生成更新。

```powershell
& .\src\plugin\build.ps1 -Engine $Engine
& .\scripts\release-update.ps1 `
  -Version "6.6.4" -OutDir ".\release-v6.6.4" `
  -Notes "更新本地赛道时间、滚动发车与 AI 争位策略"
```

`release-v6.6.4/` 中的 `ACMultiplayerAI-6.6.4.exe` 和 `manifest.json` 是在线更新所需的两个文件。清单包含版本、文件大小、SHA-256 和下载地址。

---

## 隐私与安全说明

- **本公开仓库与 GitHub Releases 绝不包含任何私人敏感数据**（无 `pair.txt`、无私人中转节点配置、无完整 `bundle.zip`、无个人游戏或 Steam 数据）。
- Releases 发布的轻量 `.exe` 仅用于已安装双端包的玩家进行程序本体热更新；首次组队开黑仍请通过朋友私发的双端安装包完成本地配对初始化。

---

## 第三方组件与致谢

- 联机服务核心基于 [AssettoServer](https://github.com/compujuckel/AssettoServer)
- 端到端组网通道基于 [EasyTier](https://github.com/EasyTier/EasyTier)
- 客户端快速进房协议兼容 [Content Manager](https://acstuff.club/app/) 与 [Custom Shaders Patch](https://acstuff.club/patch/)

- 离线时区索引来自 @photostructure/tz-lookup 11.8.0，适用 [CC0 1.0](src/TZ-LOOKUP-LICENSE.txt)。服务器使用 NodaTime 处理当地时间。
