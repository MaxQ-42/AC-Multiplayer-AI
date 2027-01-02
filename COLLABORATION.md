# 多 Agent 协作与架构同步规范（COLLABORATION.md）

本文档用于规范本仓库（`MaxQ-42/AC-Multiplayer-AI`）在多 AI 助手（**GPT / Codex** 与 **Antigravity**）并行/接力开发时的模块边界、版本主干与验收基线，防止出现版本分叉与互相覆盖。

## 1. 当前版本基线

- **统一主干版本**：`v6.7.7.1`
- **演进历程**：
  - Codex `6.7.7.1` 新增独立组别 `geely_dihao_l`。真人可选已安装的帝豪 L Hi·P 和 GeelyRacing。自动车阵只用 GeelyRacing，默认 15 辆、纽北 20.832 公里。保留现有组别，兼容 NJ7 邀请和跨版本迁移。
  - Codex `6.7.7` 调整通用制动预判、油门恢复与刹车灯判定。暖胎按实际车距、队伍跨度和弯道收队。标准 GT3 双车阵容升级为 18 辆 AI。保留玩家选车池、房主强度与原车动力。
  - Codex `6.7.6.6` 复用各车当前赛道布局内的静态预判数据，减少后台刷新，保留车辆外观。换赛道、换布局和新比赛不得复用失效的缓存。
  - Codex `6.7.6.5` 调整单双人房同步，平滑 AI 位置包时间戳，扩充 RSS GT-M 识别及选车。
  - Codex `6.7.6.4` 按相对速度跟车，调整抽头回线和实际升挡断扭。
  - Antigravity `6.7.6.3`（沿 `6.7.6.2` 主干演进）：修复头车与中后排配速差（`GridRelease.OpenRoad` 方向性同车道检查 + 全赛道 `GridRelease.DraftFollow` 消除直道 31 m 空气墙与远端链式误刹波）、全物理模式启用对齐 AC 单机 1.0x 的 `TyreResponse` 空气尾流并通过 CSP `EXTRA_RULES` 补齐 `SLIPSTREAM_MULT = 1`、放开 `NJAttack` 直道/全油倾斜弯近距抽头超车、`DrivingGuide` 读取 `drivetrain.ini [GEARBOX] CHANGE_UP_TIME` 还原升挡断油；不改马力/下压力/抓地力/独跑极速，不加橡皮筋。
  - Antigravity `6.7.6.2`（沿 Codex `6.7.6.1` 主干演进）：新增 `KunosStreetPacks.cs`（8 套性能分阶 Kunos 原版街车包，覆盖 78 款纯官方街车 + 「Kunos 原厂巡礼」33 条官方原版环赛布局），保持 `RaceSettings.ids` 0–5、`free` 索引 6 与 `f3_2026` 位于 `GroupStore.Classics` 末尾，接入 `ProfileSync`、`Setup.Migrate`、`NJ7 + META7?` 与均衡车阵轮换，完整保留 `6.7.6.1` 的 `NJFormation.dll` 与赛后回场。
  - 6.7.6.1 新增单车完赛判定与维修位检查，仅读取本地 CSP 回场限速和时限。修改服务端版本时须复核固定步回调、车辆控制交接、发车和中途重赛，验证无进站路线、错位、空位被占用和结算超时。位置平滑只作用于 AI 发送副本。
  - 6.7.6 在 NJFormation 中对发送副本做时间校正。需对照旧版车身轨迹、同帧重复包和两种格式。保留私人房间回环检测、CSP 旧选项恢复、时间门缓存失效和分段按钮缩放检查。
  - 6.7.5 新增 DrivingGuide.cs。模型提示和赛道提示仅供房主的 NJFormation 规划使用，不读回放。保留旧预设迁移、无提示回退及原服务端选项。回归要覆盖混组、不同首弯、暖胎放行、无 AI 和小窗口的四个下拉框。
  - 6.7.4 校验发车格与路线横向符号，校正时同步重建路面，保留车辆碰撞数据。RacePackage 仅借用本地 CM，禁止分发车辆文件和 CM 组件，禁止覆盖已有数据。回归需实际验证游戏通过校验、进入正赛和临时包清理，以及 TCR 前两弯接触和越界。
  - 6.7.3 短暖胎与整圈共用 RollPlan 推荐值。验证 IMSA 绿旗前提速、WEC 稳速、手动参数、车队尾部间距。Fidelity=3 在 High 上叠加 AI 刚体轮胎响应，复测须同时检查服务端 Drive 日志、车速和地面接触。保留 ACMAI_Formation_671。F1Calendar.cs 与 f1_2027.json 迁移属于同一版本，包含 24 站与 10 场冲刺的本地配置。
  - 6.7.2 戴通纳 2026 只在核对了路线哈希后更新服务器副本，重新提取路面和护墙。滚动脚本与协议沿用 ACMAI_Formation_671。自然加速按半径、坡度调整制动预判，取消个人跟车速度表与 312 限制。不得公开赛道模型、回放、缓存或私人组网文件。
  - 6.7.1 保留 FIA F3 和 17 站赛历。Rolling 为 0 静止、1 整圈、2 最后赛段、3 第 2 赛段、4 第 3 赛段。ACMAI_Formation_671 同步车道、计时门与同列前车。短暖胎不增加圈数，需在新房间验证 CSP 就位、回退、重赛与在线更新。
  - 6.6.4 改为发车表稳定后启动编队。服务端与 HUD 同用 ACMAI_Formation_664，RollPlan 管理分段和过线参数。回归时注入延迟发车表并测试重赛、静止发车和手动放行。
  - 6.6.3 将联机 HUD 拆为可拖动的五灯和跟车提示。服务器事件 ACMAI_Formation_663 增加场次、剩余距离和编队进度，保留原有房主控制文件。测试需覆盖自动与手动绿旗、重赛复位、拖动记忆及窄屏避让。
  - 6.6.2 增加赛道时区、内容监测、暖胎圈控制、CSP 绿旗与跟车提示、AI 争位、联机平滑与烟雾优化。每次构建前需将 src/plugin 两个 C# 文件一起编成单个服务插件。
  - Codex `6.2`：双端合一安装包（`Setup.cs`）、`HealthDialog` + `NetworkDialog`、全站深色滚动条（`DarkScroll.cs` / `CourseRail.cs`）、`VideoSettings.cs`、原生下拉框美化。
  - Antigravity + Codex `6.3`：融合单页滚轮逐车设置（`OpponentList`）、Mod 自动扫描与按需烘焙（`ModCatalog.cs`）、`NJ7` + `META7?` 校验与零成本在线热更新（`Updater.cs`），并经 Codex `gpt-6.3-astra` 联合复核闭环修复。
  - Antigravity `6.4`：深度参考 Content Manager 重构三栏选车（真实品牌徽标/国家/Tag/系列/年份/参数矩阵）与三栏选赛道（国家/Tag/年份/类别），新增自由混组一键「另存为新组别」与 CM 级自定义赛季组别管理器。
  - Antigravity `6.5`：离线矢量国旗（`Flags.cs`）+ 指标卡片（`MetricCard`）与图形化精简、点击车辆大图直达 CM 车库、标题栏常驻「更新」入口与极简 `UpdateDialog`、弹窗二次点击自动收起、`ProfileSync` 全组别本地持久双向镜像与自动保存、记忆上次退出前的组别/页签/窗口状态。
  - Antigravity `6.6`：本机车库/赛道二进制目录指纹缓存与多核并行冷扫（启动提速 18.7×）、赛中/后台低占用 Eco Mode（释放 GDI+ 缓存 + 工作集收缩 + 仅 UI `BelowNormal` + 零字符串分配管道吞吐）及全新 CM 兄弟风透明底红白竞速互锁图标。
  - Codex `6.6.1` 修复 EasyTier 2.7.2 的 Packet.dll 缺失、Daytona IMSA 发车位和 YZD LMP2 物理数据生成。发布前验证旧版在线更新、缺失组件恢复、首次生成和缓存复用。

## 2. 关键不变量（修改代码时务必保持）

1. **滚动条与下拉框规范**
   - 新增下拉框统一使用 `Theme.Drop(...)`，自动接入 `DarkScroll.Drop`。
   - 新增可滚动面板调用 `DarkScroll.Panel(panel)`；新增 `ListBox` / `TextBox` 调用 `DarkScroll.Attach(ctrl)`。
2. **逐车设置体验**
   - 保持 `OpponentList` 单页滚轮浏览（全部最多 20 辆 AI），不再引入分页按钮。
3. **内置校验与 Mod 扫描解耦**
   - `LocalContent.cs` 负责内置精选 6 组与官方内容清单校验（仅针对 `builtIn` / 非 `LocalMod`）。
   - `ModCatalog.cs` 负责全本机 AC 车辆与赛道扫描、`data.acd` 特征提取以及 `AssettoServer --prepare-race-physics` 按需烘焙（输出目录固定在 `联机数据/engine/physics-cache/`）。
4. **安装包与在线热更新双兼容**
   - `Setup.cs` 必须同时支持完整嵌入包（`HasPayload == true`）与 GitHub Releases 发布的轻量在线更新壳（`HasPayload == false`）。
   - 升级迁移需保留 `profiles/custom-groups.json`、`profiles/last-group.txt`、`profiles/last-page.txt` 与 `tools/update-sources.json`；`ProfileSync` 负责跨版本镜像，且在 `AppFiles.PreviewMode` 下严禁写入用户持久目录。
5. **公开仓库安全边界**
   - 严禁提交 `pair.txt`、`nodes.txt`、`bundle.zip`、`联机数据/` 及 200+ MB 私人完整安装包。
   - Releases 仅发布轻量壳 `ACMultiplayerAI-<ver>.exe` 与 `manifest.json`。

## 3. 提交前必跑验收

1. 编译 QA 预览包并运行 `--preview`：确认 `roster.txt`（1512 组车阵）、`wheel.txt`（1014 项滚轮）、`CourseRail.TestInput()` 与全部截图通过。
2. 编译正式包后运行 `VerifyDark` 深色滚动条验收（下拉列表、短列表、画质弹窗、联机检查、窄屏滚动）。
3. 使用 `scripts/release-update.ps1` 构建轻量更新壳与 `manifest.json`，核对无私人配对文件后同步 GitHub 与本地桌面快捷方式。
