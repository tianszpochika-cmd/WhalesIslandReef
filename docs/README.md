# 鲸骨航线 · 文档地图

先读 [项目上下文](CONTEXT.md) 和 [开发规范](DEVELOPMENT_STANDARDS.md)。接手工作从 [A00](plan/a/A00-总览与执行顺序.md) 选择编号。按编号只加载对应模块、依赖、设计与验收资料。

## A 系列 · 本地工作计划

- [A00 总览与执行顺序](plan/a/A00-总览与执行顺序.md)　A 系列工作入口、首轮五项与交付顺序
- [A01 本机基线与验证记录](plan/a/A01-本机基线与验证记录.md)　硬件环境、工具入口、验证范围与截图
- [A02 工程与存档保护](plan/a/A02-工程与存档保护.md)　工程、源码、Git 与 SQLite 保护
- [A03 契约与船员智能](plan/a/A03-契约与船员智能.md)　AgentReply、记忆、数值、命令与离线降级
- [A04 美术资产与港口](plan/a/A04-美术资产与港口.md)　Blender 制作、资产复核与港口样板
- [A05 海洋航行与人物操作](plan/a/A05-海洋航行与人物操作.md)　天气、水面、船舶操控和玩家动作
- [A06 界面音频与首航验收](plan/a/A06-界面音频与首航验收.md)　UI、混音与六步首航
- [A07 完整航程与内容扩展](plan/a/A07-完整航程与内容扩展.md)　八大系统、M1–M3 内容与回归
- [A08 本地服务与官网](plan/a/A08-本地服务与官网.md)　NestJS、模型网关、账本、官网与运维
- [A09 测试性能与交付](plan/a/A09-测试性能与交付.md)　本机测试、性能、构建和交接模板
- [A10 设计分歧与外部依赖](plan/a/A10-设计分歧与外部依赖.md)　待决事项与外部条件

## 产品与设计依据

- [设计支柱](game/DESIGN_PILLARS.md) · [设计边界与裁决权](game/design/DESIGN_BOUNDARIES.md) · [需求与 M0–M3](game/REQUIREMENTS.md) · [创意池](game/IDEA_BANK.md)
- [D1–D5 路线图](game/DEV_ROADMAP.md) · [原始游戏计划](game/GAME_PLAN.md) · [环境搭建历史清单](game/SETUP.md)
- [M0 数据模型](game/design/DATA_MODELS.md) · [数值平衡草案](game/design/BALANCE.md) · [存档设计](game/design/SAVE_SYSTEM.md) · [动作清单](game/ACTIONS.md) · [船员数据写入与迁移](game/design/CREW_OWNERSHIP.md) · [M1 航程经济设计](game/design/VOYAGE_ECONOMY.md)
- [D1 静态审核](game/design/REVIEW_D1.md) · [D1 历史任务](game/prompts/D1/00_总览与调度.md) · [最近一次 D1 交接](../.workbuddy/memory/2026-08-09.md)

## 工程与接口

- [根约定](../AGENTS.md) · [三端架构与目录](ARCHITECTURE.md) · [AgentCore](../game/AgentCore/README.md) · [占位资产来源](../game/Assets/Art/Placeholder/PH_ASSET_SOURCES.md)
- [回复 Schema](../contracts/agent-reply.schema.json) · [OpenAPI](../contracts/openapi/v1.yaml) · [服务端架构](server/ARCHITECTURE.md) · [计量与降级](server/TOKEN_SYSTEM.md) · [服务端启动](../server/README.md)

- [复测与体验包](plan/a/A09-测试性能与交付.md) · [只读基线](../tools/check_baseline.py) · [本机分组测试](../tools/verify_local.py) · [独立进程回放](../tools/voyage/run_player.py) · [船员实机测试](../tools/voyage/run_crew.py) · [长航线回放](../tools/voyage/run_long.py) · [行尾与二进制审查](plan/a/evidence/2026-12-26/A02/git-rules.md) · [本地官网设计与浏览器验收](plan/a/evidence/2026-12-26/A08/landing/review.md)

旧计划中的安装路径、测试数量、阶段清单、费用和时间按当时记录阅读。当前实测见 A01，涉及规范差异先查 A10。新增文档在本页登记。
