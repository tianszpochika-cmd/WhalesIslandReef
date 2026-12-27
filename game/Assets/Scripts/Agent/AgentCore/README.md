# AgentCore · Unity 镜像目录

维护源为 [game/AgentCore](../../../../AgentCore/README.md)，本目录仅供 Unity 编译。Git 检出后可能是独立副本，不能假设两个目录是同一物理文件。修改前后在仓库根目录运行 `pwsh -File tools/rebuild_agentcore_links.ps1` 核对内容与链接状态。分叉须人工对照处理，工具会停止。需要 NTFS 链接时，确认两边完全相同后再显式使用 `-Link`。

## 镜像文件

| Unity 侧（本目录） | 源（game/AgentCore/） |
|---|---|
| AgentCoreTests.cs | AgentCoreTests.cs |
| AgentMemory.cs | AgentMemory.cs |
| AgentModels.cs | AgentModels.cs |
| Bootstrap.cs | Bootstrap.cs |
| CrewAgent.cs | CrewAgent.cs |
| DialogueSession.cs | DialogueSession.cs |
| LLMClient.cs | LLMClient.cs |
| MutinyMonitor.cs | MutinyMonitor.cs |

## 归属程序集

本目录归属 `Whalebone.Agent.Runtime`。Unity 编译排除 CLI 和直接访问回环 Ollama 的诊断适配器。网络及模型接入只能在 Agent 层处理，不能下移到 Systems。
