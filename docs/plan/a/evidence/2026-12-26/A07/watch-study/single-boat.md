# 单船单水手接入示例

本页是未来 Systems 宿主装配示例。值更控制器只在本程序集内可创建，不应直接放入 Unity 的 Update 回调或让 UI 填报舵权。先使用真实船员名单和已确认的舵权，再创建只读视图供 UI 展示。

## 装配

下例中的 ship、sailor、boat、clock、confirmedHelmsman 分别由当前活动船、船员、操船和时钟所有者提供。船长持舵时确认人为空。无舵权时同样为空。若船只表示船员持舵，宿主必须从实际授权控制器取得已确认身份，不能从 UI 当前选中成员推断。

~~~csharp
WatchDuty ReadActual()
{
    if (boat.Helm == HelmSource.Crew &&
        (!ReferenceEquals(sailor, confirmedHelmsman) || sailor.Role != "helmsman"))
        throw new InvalidOperationException("当前授权身份未确认");
    return new WatchDuty(boat.Helm == HelmSource.Player,
        boat.Helm == HelmSource.Crew ? sailor.Id : null);
}

var members = new[] { sailor };
var current = ReadActual();
var watch = firstEnable
    ? CrewWatch.Open(ship.Id, clock.Tick, ship.CrewCapacity, ship.CrewIds, members, current)
    : CrewWatch.Restore(savedWatch, ship.Id, clock.Tick, ship.CrewCapacity, ship.CrewIds, members, current);
IWatchReadings view = watch;
~~~

firstEnable 必须由有版本信息的存档所有者判定。已启用的世界缺少记录时不可假定首次启用。新场景不得重复为同一活动船员创建计时器。正常保存不替换活角色；载入新存档后旧角色应按已有流程 Retire，并用新对象绑定。

## 读取和交班

~~~csharp
WatchReading helm = view.Recommend(WatchPost.Helm, sailor.Id);
WatchPlan both = view.Plan();
~~~

船长在舵时，单岗询问会说明 CaptainSteering 并报告能否接替。若只剩一个空闲水手，双岗默认会建议他瞭望，舵位仍由船长控制。没有持续时间变化、未调用 TryVolunteer、未发船舶命令。目标人选不合格会明确返回 Rejected 和原因。

- 玩家明确选择交出或收回舵权时，继续使用已有 CrewOrders.HandOver 及其原请求序号，不另建第二条指挥通道。先把旧的实际值班状态结算到当前 tick，再处理交接。只有真实返回 Applied 且实际舵位控制器已经更新确认身份，才调用 `watch.Observe(clock.Tick, ReadActual(), authorized: true)`。拒绝或重复时不得把候选人代入 ReadActual。若真实舵权和登记不一致，应停止推进并重新核对，不能继续按错误岗位计费。
- 船长下舵、重新上舵或岗位系统确认瞭望员时，也要按同样顺序同步。瞭望员先通过既有岗位规则，随后把实际、明确在岗的 lookout ID 填入 WatchDuty 的第三项。相同角色不能在两处同时值班。时钟冻结时不调用物理步，也不补经过的墙钟时间。
- 实际名册扩充已由船只所有者批准后，调用 `watch.Rebind(clock.Tick, ship.CrewCapacity, ship.CrewIds, activeMembers)`。保留原对象及其未结工时，新成员只从此时开始计时。当前候选尚不支持带未结工时强制离队，故宿主在批准离队前须先核对当前交班和结算条件。

## 物理步和补给

在物理步已通过全部校验、时钟由 T 推进至 T+1 后调用 `watch.Advance(clock.Tick, ConditionsAt)`。区间采用左闭右开语义，T+1 为整点时，ConditionsAt 应能返回 T 时刻的事实。非整点不请求天气与补给。以下示例使用旧时刻的已确认数据。

~~~csharp
WatchConditions ConditionsAt(long t)
{
    var weather = new WeatherClock(clock.Seed, t, clock.Model).Current;
    var food = confirmedSupplyAt(t);
    if (food == null || food.Tick != t)
        throw new InvalidOperationException("缺少该小时的食水依据");
    return new WatchConditions(t, weather.WindSpeed, weather.Rain, weather.Visibility,
        food.Hungry, food.Thirsty);
}
~~~

confirmedSupplyAt 代表未来宿主保留的事实，不是现行生产 API。逐步模式可以在跨整点前只读一次 SupplyView 留存，物理步失败则不消耗。跳时必须从历史重演相应时刻的补给状态，不能把跳完之后的当前饥渴套用到所有旧小时。若存在中间换岗或人员变更，须按时间点分段推进，完成后再提交实际变更。

## 存读边界

只在同一时间和同一船只取 `watch.Capture()`、所有成员原有角色快照及航行快照。值更快照包含版本、船只、时钟、已确认双岗、每位成员的稳定 ID、当前小时在册与执勤步数、最近真实活动起点以及上一个已执行步的执勤状态。该状态用于识别同一物理步内反复交接，防止零时长休息误清除轮换提示。它不另存疲劳、技能、钱款、船员对象或网络会话。

未来存档适配应原子验证所有字段。恢复前以刚加载的船舶、角色和舵权重新交叉核对；不匹配时不得发布半成品。重复载入同一 tick 后调用 Advance 不会再次加疲劳。外部独立试验仅做纯对象快照和既有编解码器往返，没有增加实际档案格式或游戏入口。

