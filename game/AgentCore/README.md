# 鲸骨航线 · AgentCore

纯 C#，零 Unity 与第三方库依赖。A03-01、02、04、05、08 的 [复现步骤与证据](../../docs/plan/a/A03-契约与船员智能.md) 包含非法输入、迟到回复、取消、重放与跨角色恢复。跨端字段以 [AgentReply Schema](../../contracts/agent-reply.schema.json) 为准。

## 1. 在仓库根目录复测

```powershell
dotnet build game/AgentCore/AgentCore.csproj --nologo
@("stats","准备好出港了吗","stats","exit") | dotnet run --project game/AgentCore --no-build -- --mock
python -u tools/contract-check/check.py --core --replies-only
pwsh -File tools/rebuild_agentcore_links.ps1
```

Mock 无需联网。省略 `--mock` 会尝试回环 Ollama 开发诊断，旧默认 `qwen2.5:3b` 未在本机安装，模型不可用时走模板。直接云端调用、上游凭据和 CLI 云端选项已移除。Unity 编译不包含 CLI 和 Ollama 传输。

## 2. 从输入到提交

- `AgentModels.cs` 的 AgentReply 只读。FromJson 消费整条输入，拒绝未知或重复字段、错误类型、非法枚举和越界数值。失败总是返回 IsValid 为 false 的空对象。未知动作名还需要动作调度判断。
- [CrewMember](../Assets/Scripts/Systems/Crew/CrewMember.cs) 为每个角色绑定独立存储和唯一活动会话。`CrewAgent.BuildContext` 只输出角色姓名、岗位、文化、特质名、定性感受和白名单记忆。`DialogueSession.cs` 创建时接替前一会话。实例由调用方在关闭对话、换存档或换场景时 Dispose，切换期间也可取消令牌。使用异步 SpeakAsync。重发同一操作须保留原会话内递增正整数 requestId，重复、乱序及并发输入会被拒绝。自动分配序号适合单次输入。
- 原始候选校验失败时仅本地重试一次。接入网关须传 `retryInvalid: false`，使网关独占重试。超时预算默认 25 秒。支持 ICancellableLLMClient 时传递贯穿整轮的令牌。旧 ILLMClient 只会停止等待，无法保证上游已停止推理。请求幂等不会跨重启或替代服务端计费去重。
- [CrewStats](../Assets/Scripts/Systems/Crew/CrewStats.cs) 负责好感总量和叛变风险。`MutinyMonitor.cs` 只描述定性状态。模型只能提议。角色提示使用定性状态，不展示原始好感。只有业务系统确认的事实才通过 RecordEvent 写入长期记忆。

## 3. Unity 镜像与记忆快照

在本目录维护对话源码，纯船员系统仅在 `game/Assets/Scripts/Systems/Crew` 维护。AgentCore.csproj 按相对路径编入同一份船员源码。修改前后比对八份 .cs 文件。检查工具默认只读，发现副本分叉须逐文件审查，不能覆盖现有手工更改。双端变更后还需在 Unity 隔离工程执行编译与回归。

[CrewMemory](../Assets/Scripts/Systems/Crew/CrewMemory.cs) 的 ExportSnapshot 与内部 Restore 传输完整 MemorySnapshot。快照包含版本、CrewId、轮次、最近八轮、待摘要对话、摘要及带 UTC 时间和重要性的全部事件。每十轮默认生成原文摘录，摘要预算为 1600 个 UTF-16 代码单元。检索长期事件按重要性降序、同分按录入顺序，取前三。版本、归属或批次不一致会抛 ArgumentException，调用方保留原档并提示恢复。旧占位空快照由存档系统转换。完整记忆仅供本地存档，AgentMemory.cs 只向模型提供船长承诺优先的三条可见事件、历史摘要与最近八轮摘录。具体边界见[船员所有权](../../docs/game/design/CREW_OWNERSHIP.md)。

## 4. 占位素材工作流（先用免费素材推逻辑，后期替换）

**完全可行，这是行业标准的灰盒开发。** 纪律如下：

1. **只用免费可商用（CC0/CC-BY）占位**，别用版权不明的素材——占位阶段养成坏习惯，后期容易忘：
   - 模型/UI：**Kenney.nl**（游戏占位资产之王，CC0）、Synty 免费包、Unity Asset Store 免费包
   - 贴图：Poly Haven（CC0）、ambientCG
   - 音效：Freesound（筛选 CC0）、Kenney 音频包
   - 字体：思源黑体 / 阿里巴巴普惠体（免费商用）
2. **占位素材集中放一个目录**：`Assets/Art/Placeholder/`，替换时整目录换，不污染正式 `Art/` 目录；
3. **通过 Prefab/引用隔离**：场景只引用 Prefab，换素材时只改 Prefab 内部的模型/材质，**不重写任何逻辑代码**——这正是本骨架"逻辑与表现解耦"的意义；
4. **建替换追踪表**（Excel/Notion 一张表即可）：每个占位资产 → 待替换目标来源 → 状态，P3 前统一替换；
5. **动画/绑定成本最高**：占位角色一开始就用带骨架的（Synty 免费角色 + Mixamo 动画），避免后期重绑；
6. 换素材后仍需复验挂点、碰撞、交互与存档引用。

## 5. 给需求文档的接口约定（你要写的需求文档可以这样组织）

骨架已锁定的契约（需求文档围绕这些扩展即可）：

- **数值模型**：`CrewStats` 字段（Morale/Loyalty/Health/Fatigue/Affinity/Skills）+ 叛变风险公式参数 —— 需求文档定义各数值的初始值、上下限、成长规则；
- **结构化输出 Schema**：`{ speech, emotion, affinity_change(-10~10), action, action_args }` —— 需求文档定义 action 清单（游戏侧注册的动作名）；
- **Persona 约束模板**：`PersonaDefinition.Constraints` —— 需求文档定义船员人格库（角色、性格 Traits、背景、口吻）；
- **记忆**：`IMemoryStore` + 三层策略 —— 需求文档定义哪些事件该进长期记忆、重要性如何评定；
- **分支锁**：`MutinyMonitor.IsBranchLocked` —— 需求文档定义各对话分支的锁定数值阈值；
- **多人预留**：命名空间 `Whalebone.Agent` 全部与表现层解耦，多人阶段直接把 `DialogueSession` 挂到权威服务器即可（现阶段不做）。

## 6. 已知边界（骨架阶段刻意不做）

- 不做 UI/渲染/音频（那是 Unity 工程的事）；
- SQLite 持久化在 Systems/Save 接入，AgentCore 仅导出和恢复独立的记忆快照；
- 不做多 Agent 并发调度（P1 阶段做：空间分区 + 只模拟玩家周围船员）；
- 不做语音（TTS/ASR 后置）。
