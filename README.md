# 神力科莎多人 AI 联机（AC Multiplayer AI）

[![Latest Release](https://img.shields.io/github/v/release/MaxQ-42/AC-Multiplayer-AI?label=最新版本&color=c82838)](https://github.com/MaxQ-42/AC-Multiplayer-AI/releases/latest)
[![Platform](https://img.shields.io/badge/平台-Windows%2064--bit%20%7C%20.NET%204.8-2b303b)](https://dotnet.microsoft.com/zh-cn/download/dotnet-framework/net48)

一款面向 **Assetto Corsa（神力科莎）** 的 Windows 轻量级多人 + AI 联机启动器。
房主与车手共用同一份双端程序，内置组网开房、AI 车阵深度编排、**全本机官方与 Mod 车辆/赛道自动兼容**、**自定义比赛组别**以及**零成本 GitHub Releases 在线热更新**。

---

## 核心特性（v6.3）

### 1. 全本机官方 & Mod 车辆/赛道自动兼容
- **自动扫描本机 AC 安装目录**：无需等待软件发版，自动发现已安装的全部官方车与 Mod 车（`content/cars`）以及全部赛道布局（`content/tracks`），自动过滤非可驾驶展示模型。
- **纯 C# `data.acd` 物理特征提取**：内置 `data.acd` 解密与 `data/` 目录读取器，自动为任意 Mod 车辆生成 AssettoServer 所需的 `VehicleProfiles`（最高时速、刹车/转弯性能、驱动方式等）。
- **按需物理烘焙与缓存**：使用未预烘焙的 Mod 车或赛道开房时，自动调用 `AssettoServer --prepare-race-physics` 按需生成赛道物理碰撞数据，并按内容 SHA-256 缓存在本地 `联机数据/engine/physics-cache/`，相同组合二次秒开。
- **动态 Mod 房联机校验（`NJ7` + `META7?`）**：房主与车手联机时自动核对赛道布局、车型及 `data.acd` 哈希一致性，避免因 Mod 版本不一致导致进房闪退。

### 2. 自由混选 & 自定义比赛组别
- 内置 6 组精选赛事（GT-R 街车、GT 混合组、GT 经典组、SF26 方程式、TCR Virtual、LMP2 · ORECA）以及 **「自由混选 · 全部车辆」**。
- 赛事组别卡片右上角提供 **「管理」** 入口，可自由新建、编辑、删除自定义比赛组别（持久化在 `profiles/custom-groups.json`），支持按名称、品牌、组别、目录 ID 搜索勾选任意官方/Mod 车型。
- 选车栏与 AI 逐车设置均集成 **车型搜索弹窗**，赛道选择窗口支持 **全部 / 内置精选 / 本机 Mod / 刷新** 快捷切换。

### 3. 简洁暗色界面与单页滚轮 AI 编排
- **逐车设置单页滚轮浏览**：取消旧版分页按钮，全部最多 20 辆 AI 直接通过滚轮、键盘或暗色滚动条在一页内顺滑浏览与单独调校车型、涂装、强度与进攻性。
- **全站统一深色滚动条**：所有下拉菜单、赛道列表、窄屏工作区、联机检查与弹窗均使用一致的暗色滚动条视觉。
- **清爽标题栏与高分辨 Logo**：重新渲染抗锯齿应用图标，右上角精简为最小化、最大化、关闭三枚纯图标按钮。

### 4. 双端合一 & 零成本在线热更新
- **双端一键安装**：房主与车手使用同一份安装程序，支持首次向导、自动联机健康检查（`HealthDialog`）、直连/中转线路切换（`NetworkDialog`）与「启动后直接加入朋友」。
- **~0.6 MB 轻量在线更新壳**：日常升级无需再互传 200+ MB 完整安装包，只需点击 **「设置与分享 → 在线更新」**（或标题栏新版本提示徽章）即可直接从本仓库 GitHub Releases 拉取最新主程序壳。
- **安全校验与原子回滚**：强制 HTTPS + 文件大小 + PE 头（`MZ`）+ SHA-256 哈希校验（可选 RSA-SHA256 签名），采用 `.old` 原子替换重启，更新过程中自动保留全部联机数据、比赛预设、自定义组别与私人配对配置。

---

## 快速使用指南

### 前置环境
1. 64 位 Windows 10 / 11，已安装 [.NET Framework 4.8](https://dotnet.microsoft.com/zh-cn/download/dotnet-framework/net48)
2. 正版 **Assetto Corsa**（先从 Steam 启动过一次）
3. [Content Manager (CM)](https://acstuff.club/app/) 与 [Custom Shaders Patch (CSP)](https://acstuff.club/patch/)，并在 CM 中关联 `acmanager://` 协议

### 首次安装（私发双端完整安装包）
1. 将房主导出的私人双端安装包（`神力科莎多人AI联机-双端一键安装-6.3.exe`）私发给参赛朋友。
2. 退出旧版窗口后双击运行，程序会自动安装到 `%LocalAppData%\ACRace\` 并创建桌面快捷方式，随后弹出「联机检查」窗口。
3. 本机已就绪后，一人配置赛道、组别与车阵并点击 **「开房并进入」**，另一人点击右上角 **「加入朋友」** 即可自动拉起 CM 进入比赛。

### 添加新 Mod 车或赛道
1. 照常通过 Content Manager 拖入安装任意 Mod 车辆或赛道（双方需保持相同版本）。
2. 在本启动器点击 **「设置与分享 → 刷新车图」** 或赛道窗口的 **「刷新」**，即可立即在「自由混选」或自定义组别中选用。

### 在线更新（后续版本升级）
1. 打开程序，进入 **「设置与分享 → 在线更新」**（或在标题栏看到新版本提示时直接点击）。
2. 默认更新源已内置本仓库地址：
   ```text
   https://github.com/MaxQ-42/AC-Multiplayer-AI/releases/latest/download/manifest.json
   ```
3. 点击 **「立即检查更新」** → **「下载并更新重启」**，几秒内即可完成原地热更新；也支持在配置框追加 Cloudflare Pages / 国内镜像的 `manifest.json` 实现多源自动回退。

---

## 仓库结构

```text
.
├── src/                      # C# WinForms 客户端与协议源码（.NET Framework 4.8）
│   ├── Program.cs            # 程序入口、版本定义、--updated-from 清理
│   ├── Dashboard.cs          # 主界面、导航、顶部栏与快捷操作
│   ├── ModCatalog.cs         # 本机 AC 车辆/赛道扫描、data.acd 解析与按需烘焙
│   ├── CustomGroups.cs       # 自由组、自定义比赛组别、搜索与管理弹窗
│   ├── RosterEditor.cs       # 逐车设置单页滚轮列表（OpponentList）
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
│   └── release-update.ps1    # 一键编译轻量更新壳（~0.6 MB）并生成 manifest.json
├── COLLABORATION.md          # 模块边界与多 Agent 协作规范
└── README.md
```

---

## 从源码构建轻量更新壳

在 64 位 Windows 上使用内置 .NET Framework 4.8 编译器即可直接构建，无需安装 Visual Studio：

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\release-update.ps1 `
  -Version "6.3" `
  -BaseUrl "https://github.com/MaxQ-42/AC-Multiplayer-AI/releases/download/v6.3" `
  -Notes "v6.3 升级说明"
```

构建产物位于 `release-v6.3/`：
- `ACMultiplayerAI-6.3.exe`（轻量通用更新壳，约 560 KB，不含任何私人配对文件）
- `manifest.json`（含版本号、SHA-256 校验值、文件大小与多源下载列表）

使用 `gh` CLI 一键发布到 GitHub Releases：

```powershell
gh release create v6.3 .\release-v6.3\ACMultiplayerAI-6.3.exe .\release-v6.3\manifest.json `
  --title "v6.3 双端合一 · 自由Mod车库与在线热更新" `
  --notes-file .\RELEASE_NOTES.md
```

---

## 隐私与安全说明

- **本公开仓库与 GitHub Releases 绝不包含任何私人敏感数据**（无 `pair.txt`、无私人中转节点配置、无完整 `bundle.zip`、无个人游戏或 Steam 数据）。
- Releases 发布的轻量 `.exe` 仅用于已安装双端包的玩家进行程序本体热更新；首次组队开黑仍请通过朋友私发的双端安装包完成本地配对初始化。

---

## 第三方组件与致谢

- 联机服务核心基于 [AssettoServer](https://github.com/compujuckel/AssettoServer)
- 端到端组网通道基于 [EasyTier](https://github.com/EasyTier/EasyTier)
- 客户端快速进房协议兼容 [Content Manager](https://acstuff.club/app/) 与 [Custom Shaders Patch](https://acstuff.club/patch/)
