# A07-03.2 · 值更纯规则候选

2026-12-26，Windows x64，.NET 9.0.304。仅在独立目录编写与复测，未启动 Unity，未访问真实玩家文件。[合流白名单](whitelist.csv) 限现有 CrewMember、CrewStats，新增 CrewWatch、WatchSnapshot、CrewWatchTests 和对应 meta。未改导航、经济、存档、UI、AgentCore 独立工程与跨端协议。

## 权限与读数

- `IWatchReadings` 仅暴露 Tick、Recommend 和 Plan。单岗查询可指定候选。双岗界面使用 Plan，不能把两次单岗查询当成互斥排班。现阶段小渔船没有炮位，只支持 Helm 和 Lookout。
- WatchReading 公开 Need、CurrentId、ContinuousTicks、Incumbent、Choice、SuggestedId、Rejection。当前为船长持舵、空岗、在岗、应换班、在岗人员已不适任五种情况。若指定角色不合格，给出已有接令门槛的拒绝原因，不自动改派其他人。单人缺乏替补时仍保留真实在岗人。
- 值更本身没有授权、改角色、移动船、创造角色、取走控制权或执行交班的逻辑。先由现有 CrewOrders、CrewMember 等完成转岗或交舵，宿主核对真实岗位和本船名单后才能 Observe。未授权、错时刻、无效岗位与伪造的双岗都会失败。未接班时仍按上一位实际执勤者计时。过劳只产生不适任信息和既有拒令，不会强迫船长接管。
- 单岗资格只接受普通水手或同职责且空闲的船员，沿用健康 <30、疲劳 ≥80、忠诚 <20 或士气 <15 的拒绝阈值。医疗、木工、炮手、厨师不会自动改作舵手。排序用对应有效技能 × 6 减疲劳。并列时先选休息久者，再按稳定 ID。瞭望使用 Navigation，掌舵使用 Sailing。先尊重玩家明确点名。两岗争一人时，未点名的优先级依次为不适任、空缺、待交班、正常在岗和船长持舵，同级优先舵位。两岗明确点名同一人时，第二岗收到 Reserved。建议没有持久权限，时刻或人员变化后重新查询。
- 岗位事实由船只与岗位所有者传入。纯 C# 值更类不引用 Navigation 或 Survival，无法独立鉴别外部伪造的授权或世界身份。写入口只在同一 Systems 程序集的指定宿主使用，切档须重建。参见[单船接入示例](single-boat.md)。

## 数值试验

这些数值为本次试玩候选参数。一个游戏日 60000 步，游戏小时 2500 步。连续 10000 步在岗或疲劳达到 60 提醒换班。与当前气象时钟相同，tick 0 对应 08 时，小时边界仍落在 2500 的倍数。

| 案例 | 每个完整游戏小时 |
|---|---|
| 平稳工作 | 疲劳增加 4 |
| 风速 ≥12 m/s、雨量 ≥0.5 或能见度 <500 m | 工作额外增加 1，条件重叠只算一次 |
| 缺粮或缺水 | 每项使工作额外增加 1，休息恢复少 1 |
| 休息 | 恢复 3，同时短缺仍恢复 1 |

- 只在跨过整点后使用刚结束小时的最后一帧环境。一个小时内每次交接都按实际物理步长度累计在岗和在册时长。整点时按工作与休息的比例结算净变化并限制到 0–100。原 fatigue_max 特质只影响正向工作量，恢复不受影响。这个近似不计算小时内部的逐秒天气平均，也不会将上一小时多余的休息结转给下一小时。当前仅记录两个值更岗位，其余时间按休息处理，其他专业工作尚未接入。
- 首次启用、人员中途上船都从当时开始累计。首次整点前不记账。离队须先解除实际岗位且完成当前小时，避免缺少离队存档时丢失未结工时。已经保留的成员必须使用同一实体。不能从另一个世界传入同 ID 的新对象冒认。换档则反过来，必须绑定重新加载的独立船员。
- 同一 tick、暂停、重复确认不重复记工。没有实际时间流逝的来回换班不重置连续服务。跳时依次核算跨过的整点，单次跨度不超过 WeatherClock.Advance 支持的 int 步数。环境缺失、时间不符或嵌套提交会停止，已完成的小时保留，重试从上个完成点继续。只改变 CrewStats 的疲劳，不评估工资、分红、经济流水或日结士气。宿主不能在相同时段再额外应用旧 TickDaily 默认的 +8 疲劳。

## 独立验证

[222 个 NUnit 实例](nunit.csv) 全部通过，含原有 205 项、[15 项值更测试](names.txt) 和 2 项外部试验。[AgentCore](agentcore.txt) 独立 Release 构建无错误警告，17 项 --mock 通过，好感 0 到 1。[Unity 参考程序集检查](compile.txt) 使用现有 Unity 6000.0.80f1 与官方 NUnit 定制 DLL，按 C# 9 和警告转错误编译通过。上述不代表 Unity 运行或正式存档集成。

1. [单水手 36 小时](single-sailor.csv) 使用真实 CrewOrders 交接、实际抛锚小渔船、种子 68 的 Coastal 时钟与初始食水为 0 的双人补给试验。每 4 小时在船长和带强壮特质的水手间交班。第一次 10000 步疲劳为 15.3，船员已到轮换点但无替补，未经确认不自动接班。缺水和缺粮分别在跨过实际配给时点后影响下一次小时结算。36 小时末疲劳 68.8。逐步推进、每小时分两段推进、每小时在第 1001 步和整点重新构造角色及值更实例三条路径记录逐行相同。恢复走实际 CrewAgentCodec 字段往返、原 VesselSnapshot 与值更对象快照，不向正式数据库增加字段。
2. [四人六轮](rotation.csv) 使用固定合法船员和晴朗充足条件，每四小时由真实命令接口确认后交接，两个建议岗位从未给到同一人。首班 A、B 分别掌舵、瞭望，第二班 C、D 接替。一天后 A、B 为 12 点疲劳，C、D 为 24 点。稳定排序不依赖名单顺序。其他用例覆盖无人胜任、玩家点名、重复认领、同帧交接、扩员、失效角色、错误输入、部分时长、补算重试与反复读档。

## 本地复测

在独立 watch-lab 目录执行下述命令。run.ps1 每次创建全新测试目录，临时库和运行时环境仅使用本地测试数据。AgentCore 工程使用 agent 子目录的同源副本，已与合流清单逐个核对。

~~~powershell
$env:NUGET_PACKAGES = Join-Path $env:USERPROFILE '.nuget/packages'
$env:DOTNET_CLI_HOME = Join-Path (Get-Location) 'dotnet-home'
dotnet restore qa/Watch.csproj --source $env:NUGET_PACKAGES
pwsh -NoProfile -File run.ps1 -Label integrated
dotnet build agent/game/AgentCore/AgentCore.csproj -c Release --source $env:NUGET_PACKAGES
@("stats","出港前先检查船帆","stats","exit") | dotnet run --no-build -c Release --project agent/game/AgentCore/AgentCore.csproj -- --mock
python -B qa/compile.py
~~~

正式接入还需明确值更记录的存档版本、与船员及航程同事务提交、跨版本缺项回退规则、补给历史采样和表现层输入回放。未进行工资结算、离队中途结算或模型自动排班。

