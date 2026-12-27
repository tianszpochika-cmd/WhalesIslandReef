# 船员数据所有权与程序集迁移

**A03-03 · 2026-12-26 · Q09 审查稿**。本页定义写入权限和迁移顺序，未移动类型。进度以 [A00](../../plan/a/A00-总览与执行顺序.md) 为准。依据为 [开发规范 §2、4](../../DEVELOPMENT_STANDARDS.md)、[裁决权表 §6](DESIGN_BOUNDARIES.md)、[M0 数据模型 §3、7](DATA_MODELS.md) 和 [A03](../../plan/a/A03-契约与船员智能.md)。所有快照都是本地 SQLite 数据。涉及联网传输时须另走 contracts 和三端同步，不能把整份本地记忆当作 persona_snapshot 上传。

## 两张依赖图

箭头表示编译引用。以下是接手时 `ff065e72` 工作副本及 A03-02、05 完成后的共同结构。

```text
Assembly-CSharp（Core、Gameplay） ──→ Whalebone.Systems ──→ Whalebone.Agent.Runtime
Save.Tests ────────────────────────→ 上述两个命名程序集
独立 .NET AgentCore ───────────────→ 同源 C#，另含 CLI
```

[Systems 的 asmdef](../../../game/Assets/Scripts/Systems/Whalebone.Systems.asmdef) 引用 [Agent.Runtime](../../../game/Assets/Scripts/Agent/Whalebone.Agent.Runtime.asmdef)，后者无程序集引用。这里的反向依赖有多条路径。

- [GameState](../../../game/Assets/Scripts/Systems/Save/GameState.cs) 持有可变 CrewAgent 列表，readonly 仅固定容器引用。领取、加载、保存和清空分别经过 [SaveSystem](../../../game/Assets/Scripts/Systems/Save/SaveSystem.cs)。
- [CrewAgentCodec](../../../game/Assets/Scripts/Systems/Save/CrewAgentCodec.cs) 重建人格、数值、存储与 Agent 对象，旧版 RestoreStats 直接写公开字段。即使只替换记忆编解码，仍不能移除程序集引用。
- [PlayerState](../../../game/Assets/Scripts/Systems/Save/Models/PlayerState.cs) 和 SaveSystem 的玩家技能也复用 [SkillType](../../../game/AgentCore/AgentModels.cs)。旧枚举存在于 Agent.Runtime。迁移船员时不可遗漏这条路径。

建议目标保留现有程序集数。先清除上行引用，随后才增加下行引用。图中两端的共享类型在 Unity 内仅编译一次。

```text
Assembly-CSharp（Core 装配 / Gameplay 交互） ──→ Agent.Runtime ──→ Systems
                └─────────────────────────────────────────────→ Systems
独立 .NET AgentCore ──→ 项目文件显式编入纯 C# 船员规则与本地快照源
```

拟将纯 C# 船员规则与只含数据的本地快照置于 Systems/Crew。独立 AgentCore 只引用同一批纯源码，不引用整个 Unity 程序集、存档库或引擎。不能同时在 Agent 镜像和 Systems 保留同名类型。Agent 的上下文构造、网络适配、会话与情绪表现留在 Agent 层。Core 负责装配和生命周期，UI 只消费公开只读结果。

## 字段与写入入口

下表的目标入口是职责约定。除注明现有方法外，尚未开放新 API。存档写者只负责将经过验证的快照落库及读取，不参加运行时结算。恢复由各所有者在候选新世界内完成，整个候选通过后一次发布。启动默认值只在新建路径分配。

| 状态及本地映射 | 唯一运行时写者与入口 | 现有缺口及约束 |
|---|---|---|
| crew_agents.id、name；CrewStats.Id | 船员创建或经验证的恢复工厂 | CrewAgent.Id 只读；Stats.Id 应由同一标识派生。姓名以船员资料为准，Persona.Name 为投影。拒绝重复、空 ID 和跨角色记忆 |
| role、culture | 船员分岗请求与创建资料 | RoleId 和 CultureId 是持久标识。旧版写死 deckhand、eng，不得从本地化职称反推。未知标识须显式处理，禁止默默重置 |
| traits_json、trait_defs | 船员系统分配 TraitId，定义表由种子与版本迁移维护 | 移除 GameState.CrewAgentTraitIds 过渡映射前先完成读回比对。展示名和 personaNote 只读。特质效果仅在规则结算时应用，禁止每次加载叠加 |
| stats_json.morale、fatigue | CrewStats 日结或经过验证的事件结算 | 当前 TickDaily 更新并限制到 0–100。天气、值班、饮食只发布事实，不越权赋值 |
| stats_json.loyalty、health | CrewStats 忠诚、伤病结算 | 当前 TickDaily 仅钳制，不能视作工资、医疗系统已完成。范围 0–100 |
| stats_json.affinity | CrewStats 接受已验证提议，经规则结算后给出实际差值 | 当前 ApplyAffinityChange 只限制总量。A03-02 在接收边界拒绝单次超出 ±10 的提议。A03-04 还需所有者入口复验并限制总值 ±100，UI 展示实际差值 |
| stats_json.skills、SkillType | 船员技能结算，玩家技能由玩家系统独立维护 | 两者共用枚举，不共用可写字典。八项技能按已有枚举名往返，禁止将未知数字强转枚举 |
| relations_json | 船员关系系统根据已裁决事件更新 | M0 保留关系目标与数值。对玩家的关系若与 affinity 语义重复，不得两次累加，扩展前明确映射。其他船员私有关系不得进入对话 |
| persona_json.name、role、traits、constraints、backstory、speech_style | 人格构造器从船员资料和角色模板构建只读投影 | 角色约束和时代知识来自作者数据。传输和台词不能更改角色身份、技能和分支锁 |
| memory_json.version、CrewId、TurnCount、Recent、Pending、Summary、Events | [AgentMemory](../../../game/AgentCore/AgentMemory.cs) 的 RecordDialogue、RecordEvent、Restore | 每个角色独立绑定存储。Recent 最近八轮，Pending 保留十轮摘要所需的未完成批次，事件含 UTC 时间、种类、文本、重要性。保存全量，检索前三，同分保持录入顺序。旧空档可初始化，未知版本不能按空档回写 |
| 会话序号、取消令牌、在途状态、原始候选 | [DialogueSession](../../../game/AgentCore/DialogueSession.cs) | 临时状态不入库。更换船员、场景、玩家、档位时取消并释放旧会话。提交前确认归属。网关计量幂等另归服务端 |
| 叛变风险、预警、分支锁 | CrewStats 与 MutinyMonitor 纯查询，事件系统裁决是否发生 | 无独立可写的风险副本。好感、疲劳和忠诚只向人格提供定性表现 |
| ships.crew_json、CrewCapacity、岗位操作权 | 船只系统维护搭载名单与容量，船员系统维护岗位，命令目标系统判操作权 | 核对船上 ID 是否存在、唯一且在容量内。岗位任命不能自行移动船只或变更锚状态 |
| 活动世界引用、存档修订号、SQLite 行 | Core 装配世界，SaveSystem 在单连接事务内持久化和发布已通过的候选 | 回滚时保留旧世界和上一成功快照。杜绝保存器从不同时间点取得一半新数值、一半旧记忆 |

## 迁移顺序与复核

1. **保留可编译基线。** 先通过 A02-03、A03-02、05 的镜像、回复与记忆测试。A03-06 可在当前引用方向接入存档。保留旧空快照、双船员、上一次成功保存与失败注入样本。禁止接触真实旧档。
2. **冻结只读快照边界。** 审查本表后先定义数据形态与往返测试。船员状态、岗位文化、特质、关系和记忆全量导出；仅包含数值、标识、文本、集合和时间。禁带会话、模型对象、HTTP 类型、Unity 对象、可变实体引用和密钥。Save 只收取冻结的复制品，拒绝跨版本、错 ID 和不一致数据。
3. **先解耦存档。** 以纯数据替代 GameState 对 CrewAgent 的直接持有，Core 按角色 ID 装配会话和恢复记忆。玩家技能与船员技能一起核查。中间提交不得添加 Agent.Runtime 到 Systems 的反向新边；若必须同时移动共享枚举与消费者，按文件白名单串行准备、同批编译验收。
4. **原子切换引用。** 从 Systems 移除 Agent.Runtime 引用后，再令 Agent.Runtime 引用 Systems。共享规则、SkillType 与快照只保留单一源码。将 .NET 项目显式编译列表、Unity 元数据、镜像、测试引用和命名空间同批核查。不得通过同时保留两条边或复制两份业务实现过渡。
5. **封闭写入口。** A03-04 收口裸字段和可变集合，按上表对外提供查询、命令和恢复入口。A03-08、09 复用确定性的角色与权限结果。验证越界、疲劳拒令、无权命令、低好感锁分支、载入两次不重复增益，检查 UI 与台词不具备直接赋值路径。
6. **验收或回退。** 在隔离副本运行 AgentCore 独立构建与自测、Unity EditMode 和 Play Mode、断网与中途换档、双角色跨进程恢复。静态检查 Systems 无 Agent、网络或提示词依赖。若失败，将程序集、类型、相关消费者与测试一起回到迁移前保护副本，旧数据库保持只读。

## 证据与适用边界

本轮依据上述源码、[测试程序集](../../../game/Assets/Tests/EditMode/Save.Tests.asmdef) 和 [当前测试记录](../../plan/a/evidence/2026-12-26/A03/after-core.txt) 完成字段审计。可在仓库根执行以下只读定位，再核查命中行是定义、赋值、恢复还是查询。

```powershell
Get-ChildItem game/Assets/Scripts -Recurse -Filter *.asmdef | ForEach-Object { Get-Content -LiteralPath $_.FullName -Encoding UTF8 }
rg -n 'using Whalebone.Agent|CrewAgent|SkillType' game/Assets/Scripts/Systems -g '*.cs'
rg -n 'ApplyAffinityChange|TickDaily|RestoreStats|RecordDialogue|RecordEvent|AttachSession' game/AgentCore game/Assets/Scripts/Systems/Save -g '*.cs'
```

以上只是设计与静态复核。实际程序集迁移和写权限封闭需另验，不因本页存在而将 Q09 或 A03-04 标记为已解决。

## 2026-12-26 · Q09 已按审查稿切换，A03-04 与 A03-08 实现记录

上文保留迁移前的静态审计。**当前编译方向为 Gameplay → Agent.Runtime → Systems**。Gameplay 可直接调用 Systems 公开接口。[Systems 程序集](../../../game/Assets/Scripts/Systems/Whalebone.Systems.asmdef) 的 references 为空，[Agent.Runtime](../../../game/Assets/Scripts/Agent/Whalebone.Agent.Runtime.asmdef) 只显式引用 Systems。[独立工程](../../../game/AgentCore/AgentCore.csproj) 额外编入 [Systems/Crew](../../../game/Assets/Scripts/Systems/Crew) 的同源纯 C#，没有引用 SQLite 或 Unity 程序集。原两处各八个文件的镜像仅含代理接入、回复校验、表达与诊断。结构切换不改变 contracts 或 SQLite 版本。

| 写者 | 已落地入口与限制 |
|---|---|
| [CrewMember](../../../game/Assets/Scripts/Systems/Crew/CrewMember.cs) | 创建和恢复统一核验身份、文化、岗位、特质及关系。Id、DisplayName、Role、Culture、TraitIds、Relations、Stats 和 Memory 仅供读取或调用所属规则。GameState.CrewAgents 改为只读集合。换档时停用旧实例并取消会话，旧句柄不能取消新会话 |
| [CrewStats](../../../game/Assets/Scripts/Systems/Crew/CrewStats.cs) | 好感由当前会话的 CommitDialogue 提交，所有者复验单次整数 ±10、总量 ±100。达到边界时返回实际变化。日结接收士气和疲劳变化，非法输入整组拒绝。忠诚和健康按 0–100 恢复，细化工资、治疗和技能成长仍归 A07。基础技能存档，EffectiveSkill 叠加当前特质的小数修正，不回写基础值 |
| [TraitSeed](../../../game/Assets/Scripts/Systems/Crew/TraitSeed.cs) 与 [TraitDef](../../../game/Assets/Scripts/Systems/Crew/TraitDef.cs) | 20 条种子从 Save 移入 Crew。保留原 TraitDef.meta 的 GUID，定义表、数值修正、事件修正均是只读视图。船员叛变预警按需求 §6 对贪婪、忠诚分别加减 0.05，种子表的事件概率修正不重复计入预警。其余效果仍待消费系统接入 |
| [CrewMemory](../../../game/Assets/Scripts/Systems/Crew/CrewMemory.cs) | 每名角色拥有独立记忆，原有 RecordEvent、RecordDialogue、ExportSnapshot 保留。存档使用全量深拷贝，恢复只在系统内部调用。BuildMemorySection 供本地完整性核对，严禁当作上行内容 |
| [CrewSnapshot](../../../game/Assets/Scripts/Systems/Crew/CrewSnapshot.cs) 与 [CrewAgentCodec](../../../game/Assets/Scripts/Systems/Save/CrewAgentCodec.cs) | 数值、角色资料、关系、技能、记忆在同一角色锁内导出后落库。GameState 不再持有两张额外映射表。CrewDetails 仅做旧 persona_json 投影，显示名不授予权限。旧档的约束、背景和口吻文本保留供兼容，不作为可信指令转发 |
| [DialogueSession](../../../game/AgentCore/DialogueSession.cs) | 代理持有可释放的短期会话。ICancellableLLMClient 接收关联令牌。回复完成时先检查调用方 canCommit 和当前船员归属，再交船员逻辑结算。主动取消或资格丢失抛 OperationCanceledException。本地失败模板不写轮次、事件或好感。收到合法网关对象仍按完成一轮处理，现有协议未标识网关内部的模板来源 |

### 首航命令与临时参数

角色只能接受有权指挥者的请求。掌舵要求 helmsman，锚与帆允许 deckhand 或 helmsman，报告另允许 lookout。主动任职通过 TryVolunteer，收回舵权用 RelieveHelm，后者不更改其他岗位。过劳仍可交班。CheckCommand 仅决定人员可否接令。参数、可达性、授权、连续序号、船舶状态和最终动作由各调用者和 [CrewOrders](../../../game/Assets/Scripts/Systems/Navigation/CrewOrders.cs) 复核。

- M0 暂以健康 <30 判不适任，疲劳 ≥80 判过劳，忠诚 <20 或士气 <15 判拒绝。按上述顺序返回首个原因。此处没有引入随机失误。界面用 CrewDecision 区分身份、岗位、身体及意愿问题。
- 预警保留原风险阈值 0.18 和 0.35。好感 <−50 锁求情，忠诚 >70 锁威胁。预警不产生事件，未实现完整的工资、叛变、疾病或关系演化。
- 当前角色背景只使用登记的时代、文化、岗位及特质名。老水手用“数十年”避免旧种子与台词的年数分歧。文化口吻、更多角色和真实响应一致性需后续回放，不据此认定内容质量合格。

### 记忆可见性

[上下文创建器](../../../game/AgentCore/CrewAgent.cs) 将状态转成定性感受。[公开摘录](../../../game/AgentCore/AgentMemory.cs) 只取当前角色自己的 captain_pledge、promise、public、report。先取最新的船长约定，再按重要性取其他公开事件，总计至多三条，同分取最近。每条最多 240 个 UTF-16 单元，另取 760 个摘要单元及最近八轮各 210 个单元。对话与事件作为带界限的数据，控制字符和包围符被替换。未知种类默认私有。完整数值、关系目标、会话令牌和内部规则不进入 persona_snapshot。船员 ID 由游戏按 OpenAPI 单独发送给网关，摘录里不含 ID。玩家主动输入的文本仍会发送，不能把摘录过滤当作对用户输入的语义脱敏。

本轮独立程序集、CLI、样本、跨进程与失败复测见[隔离验证记录](../../plan/a/evidence/2026-12-26/A03/crew-ci.txt)。回退须使用切换前的成组备份，同时还原两个程序集、TraitDef 原路径与 GUID、AgentCore 双目录、存档适配、工具和测试，禁止撤销无关编辑或改动玩家档案。

## A07-03.1 · 入队候选和开局特质

依据 [需求 §6](../REQUIREMENTS.md) 和 [数据模型 §3](DATA_MODELS.md)，新船长和船员各取 3–4 条特质，其中身体 1–2，性格与经历合计 1–2。初始老水手固定一条老水手经历，另一条非身体名额如存在则取性格。强壮与瘦弱互斥。旧库中 8/8/4 的分类与需求 §3.2 有差别，新角色抽取时按需求将前海军、落难贵族和医学徒列入经历，旧库定义不改。没有额外排除性格与经历组合。角色生成由船员规则负责，存档只编排初始对象和恢复已登记的特质。兼容旧档时不重抽，不以新版生成规则丢弃旧组合。

沿用 M0 的七个岗位和八个技能。新招募候选的主岗基础技能暂定 2 级，其他 1 级，开局老水手仍是既有 1 级加经历特质。主岗仅对新招募候选赋值一次，临时换岗不会重分技能。贸易和格斗是跨岗位技能，不虚构新的岗位 ID。事件系统可读取特质表的各类概率修正，但事件发生、金额和船舶状态各由其所有者判定。按需求 §6 计算的叛变预警不重复叠加事件修正。

依据种子表描述，强壮减少疲劳、瘦弱增加疲劳。保留已有 fatigue_max 键并将其用于正向劳累增量比例，休息恢复不受惩罚。morale_boost 只影响正向士气变化。疲劳和士气存储范围仍为 0–100，其余未明确的上限修正不改变持久化边界。入队资格、工资、分红、排班时钟、非交易资产授权另行联调。

## A07-03 · 招募、值更与薪酬

招募在贸易镇岸上办理，三人各用固定候选编号和种子。确认时重新创建角色并校验存档版本、身份、泊位、人数、是否已有同人和上一航次。未签约的候选只是副本。签约成功后才发布新名册与真实在场人物，保留原成员对象、记忆和当前工时。小渔船四个船员铺位，船长另计，新增成员只参与之后的食水配给。首航签约同时登记本港。

CrewWatch 绑定单一船只时钟。每 2500 步一小时，按当小时实际工作和休息步数及上一刻食水、天气计算。4 小时提示换班，健康、疲劳、忠诚和士气阻止接令时撤岗。船长必须实际接管，推荐不任命，未交岗者默认为休息。岗位和已授权舵手须由同一步操船结果证明。F5、市场、补给、招募和薪酬都保存当时的真实值更。

人员反应只在付款事务成功后发布。工资、分红、犒赏、拒付四种情况的基础士气变化为 +2、+5、+8、−12，忠诚为 +1、+3、+5、−10。按本人实收奖金区别有无分红，正士气仍受特质影响。每笔以 payroll 加确认号写入本人的私有事件。换岗或切换对话不转移记忆。金额见 [航次经济](VOYAGE_ECONOMY.md)，事务与兼容见 [存档](SAVE_SYSTEM.md)。

## A07-07、08 · 见闻与休息

事件按现场从在册成员中选择实际当事人。健康、士气、忠诚与疲劳仍然只能由 CrewStats 接收固定事件类型后裁决。值更在操船及天气时间推进后结算，触发事件后重新检查瞭望员和舵手资格。撤下瞭望员只撤当前岗位，舵手不适任由控制器交回船长。不能把手册翻页或对话当作用工指令。

同一座礁岛泉眼旁，真实离岗、已有疲劳、有水和食物的船员可参与休息。半个游戏小时为 1250 个成功的物理步。完整会话每人额外减少至多 2 点疲劳，低于 2 时只恢复剩余量。正常离岗恢复照常单独计入。营火熄灭、降雨、船长离开、物资耗尽或岗位变化会中断。当前由船长在现场发起，不具备所有船员独立下船、落座和寻路动画。

## A03-07 / A07-09 · 港口讲述与雇员

港口情报由 SavedTradeHost 提供已核实事实。PortTaleSession 仅在选中在册本人、预览并明确确认后向本机网关发出单条话题。默认本港天气。可改为船长转述过往成交或见闻，不发送船长资料、私人记忆、数量、价格、余额和其他角色资料。切换话题、船员、语言、窗口、港口或日期后不得复用旧确认，旧响应丢弃。网关来源必须为模型，AgentReply 合规后还要核对原话复述事实、第一人称感受、空动作与零好感。只用于本次显示。不得改写记忆或触发经济动作。

招聘改用符合本机身份约束的稳定新编号，不重命名存量角色。旧编号不满足本机讲述约束时保留原角色与离线操作。酒馆两位常驻人员仅提供接待表现，玩家签约才新增在册船员。
