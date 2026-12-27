# A07-17 · 配给页历史摘要

2026-12-27 只读接口候选。依赖前一批独立候选的 Survival/RationRound.cs 及其 meta，源码 SHA-256 为 d74d33ea661b19d504d3163107f0e3e570dcedfdca807797f180219adb6da30f。无需引入任何个人状态或情境模拟。新 [清单](manifest.csv) 仅有 RationSummary、SavedRationSummary、RationSummaryTests 三份代码及对应 meta，没有覆盖既有 SavedSupplyHost、存档结构或 UI。

## 接口

由已持有 SaveSystem.SavedSupplyHost 的补给页在主线程按需调用一次。

    RationSummary summary = SaveSystem.ReadRations(host);

结果类型位于 Whalebone.Systems.Survival。建议使用下列显示规则。

| 结果 | 建议含义 |
| --- | --- |
| null | 无法核实当前记录。不要用零代替 |
| RationHistoryStatus.NoHistory | 没有已保存的配给流水，无法推断过去的饮食 |
| RationHistoryStatus.AwaitingMeal | 已有配给记录，尚未完成第一轮定时发餐 |
| RationHistoryStatus.Ready | 展示最近 Rounds.Count 餐的整船鲜食 FreshServed / PortionsDue 份 |
| Pending 为真 | 下一轮已到期但尚未提交。此前的已完成轮次仍可展示，应注明截止时间 |

- Rounds 是最多三餐的只读列表，时间从早到晚。TotalRounds 是从这份配给账起点到当前已完成的总轮次。配给周期为 60000 物理步，首日午夜与首次配给时刻不同。
- PortionsDue 是展示窗口内应配给份数总和，每轮按当时人数计算，含船长。FullFreshRounds 为鲜食份额覆盖整船的餐数。FreshServed 仅来自经原规则重放的鲜食实际发放数，不能视为现有水果库存或推断某个成员吃了什么。
- LateFresh 单列餐后补足旧欠额的鲜食份数，计入其后首次完成的轮次，不与正餐重复计算。Spoiled 是窗口内易腐品合计报损份数，无法仅凭该数字区分水果和鲜鱼。RationRound.FoodDebt 和 WaterDebt 是该轮当时的未满足份数，当前欠额仍取 SupplyView。
- 只核实当前世界、玩家、船、已提交的补给记录、修订和气象来源。旧宿主、换档、跨线程、无效现场、路径冲突、外部更新、账实不符或坏档均返回 null。没有写入、旧档迁移、补发、药材、个人属性或诊疗推断。
- 推荐首次打开 B 页后缓存，按 GameState.Revision 更改或手动刷新时失效。若现场到期但尚未提交，可同时根据实时 SupplyView.NextFoodTick 与当前物理步提示待结算。不要每次 Paint 或每帧查询。

## 验证

独立 .NET 9.0.304、Release、C# 9、NUnit 3.14，使用项目自带 sqlite3.dll、原始 Systems 源件和自有临时测试库。没有打开真实玩家档或启动 Unity。[编译](build.txt) 零警告零错误，[最终回归](suite.csv) 105/105 通过，包含 96 项既有测试和 9 项新增专项测试。[历轮记录](runs.csv) 各自独立。

覆盖刚开局、首餐前、待结算、真实采集和发餐、读档重开、只保留最近三轮、错开补欠、过期鲜鱼、v2 不迁移、外部修订和篡改拒绝、切档与异线程。专测中反复比较原库字节、世界修订号、库存、活动船体和时钟，对照均未变化。

[附加开销试验](read-cost.csv) 使用含五轮配给的 94208 字节临时库，七次预热后测 25 次完整查询。中位数 1.9335 毫秒，P95 为 2.4334 毫秒，单次托管分配中位数 134488 字节。该结果覆盖原始读档校验和最近三轮重放，不含 UI 绘制。长历史、慢磁盘和 Unity 运行时应另测。

[来源清单](baseline.csv) 和 [完整编译输入](inputs.csv) 用于复验。[项目模板](View.csproj.txt) 引用 tools/tale-check 现有 Shim.cs，仅测试时设置独立临时路径并使用离线缓存。附加试验在同模板中另加入 [ReadBench](ReadBench.cs.txt)，不并入游戏包。
