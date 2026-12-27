# A07-04 小艇与旧档保护候选

2026-12-26。独立实验目录 skiff-save。仅交付 manifest.csv 中 18 项 Save 与对应测试。另需配套 skiff-lab 已冻结的 10 份 Navigation 及测试，匹配记录在 evidence/nav-manifest.csv。基线取合入 Tales 的根工程已有 305 项 EditMode，未带入性能试验的代码。未改根工程、原测试、真实玩家目录和其他代理的副本，不启动 Unity，不接外部服务。

工程依据为 A07-04 的划艇登岸、回船和复开后不重复生成要求，兼顾 A07-03、06、07、10、11 的值更、补给、事件、工资、存档约束，以及 DESIGN_BOUNDARIES 内玩家活动与系统裁决分工。该状态是本机 SQLite 内部存档，未改跨端契约。

## 文件与验收

- manifest.csv 提供相对路径、长度、SHA256 及旧文件 BeforeSHA256。旧值为空的 4 项是新增 SkiffStore.cs、SkiffSaveTests.cs 和各自 .meta。以 18 项清单为导入边界，代码使用 game 下路径。已有源码以主线原件为基线保留行尾。可核对清单文件 SHA256 为 0B3B0C1C16B07FE3087AA272812340EE6F0AD0315235CAFF50593EDCF9791F35。
- 独立 .NET 9 Release 结合项目真实 sqlite3.dll，合计 334/334 通过，0 跳过。305 项基线、Navigation 10 项、Save 19 项。evidence/suite.csv 逐名记录，evidence/names.txt 是 Save.Tests.SkiffSaveTests 的 19 个无参数用例。按已有 Unity 6000.0.80f1 与 Unity 自带 NUnit 引用静态编译 Systems 80、Agent 6、EditMode 28 个 C# 文件，警告视作错误，结果在 evidence/static.txt。
- 每项在独立测试夹具新建 GUID 临时文件夹。进入测试先验证未存在的目标、仅绑定该测试库，禁用旧目录查找。路径守卫和 MigrationTests 一致。外部 .NET harness 将系统临时变量指向每次运行的新目录，任何回落至 Application.persistentDataPath 的访问直接抛错。结束时只清理该次测试的临时库与备份。
- 开发中一项负例使用了已靠泊的母船，伪造异岛时在构造阶段即被拒。正式负例改为离泊母船，构造能通过，独立 Geometry 复核仍必须拒绝。未放宽生产检查。
- 验证范围是系统及本地文件读写。玩家输入、实际落脚面与动态障碍、运行时存读、错误提示和场景切换仍需主工程 Unity 回归。无海床数据时不推测真实水深。未访问用户档，未做断电测试。

## 冻结接口与接线顺序

将母船与唯一世界 WeatherClock 按已保存航行状态还原，保留原气候模型及当步状态。未绑定现场前不提交已放艇快照。调用 OpenSkiff 时传入 watch 实际持有的同一艘母船、同一时钟引用，顺序与 watch 可互换。挂接不写数据库。不得再单独 new 或 Restore 第二份会话。

```csharp
SkiffSession craft = SaveSystem.OpenSkiff(mother, clock, sea, canCross, depthAt);
SkiffSnapshot saved = GameState.Voyage?.Skiff;
```

- 准确签名为 `public static SkiffSession OpenSkiff(FishingBoat mother, WeatherClock clock, SeaSampler sea, Func<SkiffGate, bool> canCross, Func<double, double, double?> depthAt = null)`。首次世界无艇时创建收纳状态，已放艇时走真实 SkiffSession.Restore。场景负责 canCross 的实际净空与踏脚核对。规划同时检查两处交接点，不能要求角色同时站在两处。存档预览仅用独立副本检查静态几何、同船与时钟。现场复原失败时禁止覆盖，避免把人物移到初始港或甲板。
- 每个物理步继续推进原母船与世界时钟一次。离艇时每步调用 craft.Step，船长已上岸也要推进系缆状态，再执行值更、到期补给、事件、营火。HoldsMother 时由玩家控制器屏蔽母船舵权、起锚、转交、跳板和远程装卸命令。小艇不持有独立货仓、钱或可重复记账的时钟。
- `public SkiffSnapshot Skiff { get; }` 位于 VoyageSnapshot。原 8 参数构造保留，另加第 9 参数 `SkiffSnapshot skiff`。Boat 始终是同一步母船的 VesselSnapshot。划艇 Mode 为 skiff，船长在唯一座位，四个位置参数全为 0。岸上 Mode 为 shore，四个参数与同一个 SkiffFoot 世界脚底完全一致，yaw 在 [0,360)。登岸和再次上艇都必须通过原会话的 Land、Board 现场检查，禁止按目的地或最近岛搬运角色。

```csharp
var atOars = new VoyageSnapshot(clock.Seed, clock.Tick, mother.ExportSnapshot(),
    "skiff", 0, 0, 0, 0, craft.Capture());
var ashore = new VoyageSnapshot(clock.Seed, clock.Tick, mother.ExportSnapshot(),
    "shore", foot.X, foot.Y, foot.Z, foot.Yaw, craft.Capture(foot));
```

上面两行分别用于两种互斥状态。划艇时 PlayerState.Location 的海上坐标取小艇 XZ，岸上从世界脚底推导 ShoreId。BerthId 只承认母船真实泊位，若在离泊区则继续为空。只有静态几何、同一岸点及所有权完整匹配的艇上岸存档能绕过旧版分离保护。

- 返船前缓存 `var feet = craft.Route.Mother.Foot`。仅在 `craft.Recover(captainId) == SkiffResult.Recovered` 时切回甲板。立即以同一 tick 的 deck 快照调用 `SaveSystem.SaveVoyage(voyage)`，无艇参数，使用刚缓存的母船局部脚底 (0,.51,±.60)，位置容差 0.0001 米。失败抛错，需冻结物理并保留该姿态，重试同一 tick 或放弃未落库进度并恢复原存档。成功返回 void 后才继续。未保存跳转前后同样核查实际舷侧。
- 初次保存离艇状态前使用既有恢复副本机制，不改 SQLite v3 表结构。补给、值更、事件或航次在同一事务首次启用时合用一次备份。之后写入 skiff1_ 活动标记，收艇回到原航行 v1/v2 并记录 stowed1_，同一存档后续再放艇可避免重复做首次备份。活动航行子记录为 v3，旧程序无法识别时使用原备份，勿以旧程序写回新版活动记录。校验字段 skiffCheck 用序数键与统一浮点位表示检测局部变动。位置授权仍取自现场和导航规则。
- 旧 SQL v1/v2 仍需菜单确认、备份、升级至 SQLite v3，旧天气模型不会被改成当前天气。读回同时验证玩家、母船、航海时刻、锚泊及无舵权、选定系泊端面、完整艇快照、实际所属岛、角色位置和位置引用。公共存档入口与备份/事务均保留。怪异字段、删除活动记录、仅构造有效格式的异主、天气或岛屿、旧进程修订、不同步时钟和假收艇必须拒绝。

## 独立反例和边界

- 海湾村母船偏移 (+2,+8) 米，实际划桨、泊岸后保存，BerthId 为空且 ShoreId 对应本岛。完全重置世界恢复后板端上艇，按原路线划回，母船未移动。另验证航行中速度、艇高、俯仰、横摇及同一座位，拦截重复实例和独立复刻时钟。
- 在真实贸易镇泊位，船长离艇或已系岸时都不能交易、招募、创建工资依据。另以母船真实划桨离开泊区并返回，在离艇时拒绝返港记账，收艇后才可登记。再次离艇后即便持有有效旧报价也不得发薪，原舷侧收回后才可正常结算。
- 礁心岛实际系缆，人物移至同岛补给点，现场回调即便始终返回可达，也不能取水、采果、砍柴、做饭、营火恢复或隔海钓鱼。继续 30000 步后母船、小艇、值更和补给同刻，按原规则扣水，事件日志随档恢复。额外提交假甲板和假岸上快照均被拒。
- 备份路径被占用、SQL 触发器导致收艇事务失败、旧提交被替换、错误舷侧和错时钟时，当前已提交修订保留。验证解锁同一物理步重试。仅手工标记收纳、强行跳回甲板、不同岛脚底或同岛坐标不一致均不能冒充交接。

## 本机复测

在实验根目录运行以下命令。每次 Tag 换新值，避免覆盖已有记录。静态编译借用本机已有 Unity 及测试引用，不打开编辑器。官方 Unity 运行测试由集成人负责。

```powershell
$tag = 'check' + (Get-Date -Format 'yyyyMMddHHmmss')
pwsh -NoProfile -File ./test.ps1 -Tag $tag
python -B ./qa/audit.py $tag
python -B ./qa/compile.py
```

已保留 .NET 缓存和编译资产。仅检查既有结果可运行 `python -B ./qa/audit.py all1`。原始临时库和本机路径日志不纳入交付。
