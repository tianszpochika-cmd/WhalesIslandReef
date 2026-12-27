# WhalesIslandReef（鲸骨航线）— 纯 Agent 3D 航海游戏

> 1675 年加勒比海 · 开放世界航海沙盒 RPG ｜ 大陆个人开发者 · Steam 目标 ｜ 强逻辑 × 重交互

## 这是什么

你是一艘小渔船的主人，在英西法葡列强夹缝的加勒比海上经营船与船员、探索岛屿、贸易、寻宝、生存。
**核心卖点：每一名 AI 船员都记得你做过什么，并会为此背叛你或追随你。**

工程为三端一体：**Unity 游戏客户端 + AI 服务端（账号/token 配额/LLM 网关）+ 官网**，`contracts/` 契约桥接。

## 开发暂停 · 2026-12-27 · Roadstead

当前 Windows 开发版覆盖港口步行与登船、船员命令及记忆续档、三岛航行、两港贸易、换船改装、海战和外海巡查。海上临检支持出示货单、缴罚、留置及执勤交接。私掠委任只在隔离副本验证，当前主线尚未提供。正式发行仍需补足内容、授权、性能和人工体验验收。

[七阶段进度与待办](docs/plan/a/A00-总览与执行顺序.md) · [操作说明](docs/plan/a/evidence/2026-12-27/A09/inspection/试玩说明.txt) · [暂停与恢复记录](docs/plan/a/evidence/2026-12-27/A02/pause/README.md)

首次检出请安装 Git LFS，并在仓库根目录运行 `git lfs pull` 和 `git lfs fsck --objects HEAD`。用 Unity 6000.0.80f1 打开 `game/`，保留已有玩家存档和备份。

从根目录运行 `python -B tools/voyage/run_player.py --preview`，输出路径见命令末行。此包使用 Whalebone Studio Preview 下的独立存档。主工程检测到两个历史目录时会拒绝自动取舍，禁止将真实存档移入测试目录。v3 首次继续可升级的旧档前需明确同意，程序会先在存档旁的 Backups 文件夹留副本。旧程序不能打开 v3。

- 按 B 查看船上食水，抛锚后离舵站在甲板上可捕鱼。礁心岛上岸后，走到泉边按 F，拾柴、制工具、汲水、采果、点火和烤鱼。首次写入新版补给会留备份，旧客户端不能打开带补给记录的新档。
- 按 M 查看海图，点岛或右栏地名选择目的地，收起后看方位和距离。虚线不避障。由岛北侧接近，船艏向东，速度降低后抛锚，从实际跳板上下船。礁心岛没有商户。
- 起始跳板右侧有蓝白条纹摊位。走到柜前按 F，选商品、调数量、核对税后价格并确认。有效期 15 秒，成交即保存。Esc 退回或关闭。
- 面向跳板按 W，走到船尾按 E。空格起锚，W/S 升降帆，A/D 操舵，F5 保存，Esc 暂停。
- 在甲板按 T 交谈，可明确记录约定、直接下令或确认模型的提议。G 交出或收回舵权。回到游戏后先点继续，避免新建覆盖原体验档。
- 完全收帆且船速低于 2.3 节时，Shift + WASD 可低速划桨。目标泊位附近朝东 090°，低于约 1.45 节时抛锚。看到跳板放下再按 E 离舵下船。

## 开发约束（自动生效，开工必守）

> 根目录 `AGENTS.md` 会被 AI 编码工具自动加载（Claude Code/Cursor/Codex 等），无需手动调用。
> 铁律 5 条：**契约先行 / Systems 禁 LLM / 数据所有权唯一 / AgentCore 纯 C# / 产出留痕**。
> 完整规范：`docs/DEVELOPMENT_STANDARDS.md` ｜ 对齐页：`docs/CONTEXT.md`

## 快速入口

**当前工作从 [A00 本地工作总览](docs/plan/a/A00-总览与执行顺序.md) 开始。** [本机验证与画面](docs/plan/a/A01-本机基线与验证记录.md) · [文档地图](docs/README.md)

| 想看什么 | 去哪 |
|---|---|
| 技术架构 / 文件层级 / 命名与资源位置 | `docs/ARCHITECTURE.md` |
| 设计宪法（6 支柱 + 1675 时代） | `docs/game/DESIGN_PILLARS.md` |
| 边界总纲（玩家/船员/AI/NPC/动物/系统间） | `docs/game/design/DESIGN_BOUNDARIES.md` |
| 需求 v1.0（8 大系统 + 量化 + MVP 分级） | `docs/game/REQUIREMENTS.md` |
| 创意池（新想法登记） | `docs/game/IDEA_BANK.md` |
| Steam 上架合规 + 总计划 | `docs/game/GAME_PLAN.md` |
| 环境搭建 / 本地测试 / 素材 | `docs/game/SETUP.md` |
| Agent 核心库（纯 C#，可跑） | `game/AgentCore/`（`dotnet run -- --mock`） |
| AI 服务端（可运行骨架） | `server/`（`npm run dev`） |
| 跨端契约（单一事实源） | `contracts/` |

## 顶层结构

```
docs/        文档（目标/边界/工程/契约/验收 五层）
contracts/   跨端契约（JSON Schema + OpenAPI）
game/        Unity 客户端（Assets 分层 + AgentCore 纯 C# 核心库）
server/      AI 服务端：账号注册 / token 配额计量 / LLM 网关（NestJS）
web/         本地官网 + 用户中心 + 运营后台（Next.js，分步联调）
ops/         部署 / 监控（海外机房）
tools/       内部工具（素材管线/数据生成）
assets/      共享素材（git-lfs，占位 + 已购授权）
```

## 技术栈

| 端 | 技术 | 状态 |
|---|---|---|
| 游戏 | Unity 6 + URP（C#） | D2 离泊、风帆、天气、对话和续航已有 Windows 测试包 |
| Agent 核心 | 纯 C# | 角色投影和校验已接入，本地模型由网关调用 |
| 服务端 | NestJS 11 + TypeScript | 本机网关已联调，身份、用量和账本以合成数据分开验收 |
| 官网 | Next.js | [双语本机预览](web/landing/) 已测，未发布 |
| 契约 | JSON Schema + OpenAPI | ✅ 基础落地 |

## 当前进度

- 2026-12-26 复核。Unity 工程位于 `game/`，M0 最小数据模型已定稿。隔离副本已验证 Windows x64 Mono / IL2CPP、船员约定与半帆请求、离线操舵、跨进程重开和强风返港。
- 已验证同港买卖、三岛载货航程、备份升级与失败恢复。跨进程盈利案例仅计算市场差价和税。首航人工验收、真实账号、付款与发行未完成。
- 📌 关键决策：1675 年 / 沙盒 / 完全写实 / 不设解密门槛 / 8 大系统 / 战斗=简化格斗

## 开发原则

- **强逻辑**：确定性系统裁决一切，AI 只提议、不直接改状态
- **重交互**：自由对话 / 决策会议 / 语言喊话指挥（P2A）/ AI 叙事 / 篝火夜话
- **契约先行**：改 `contracts/` → 三端同步
- **灰盒开发**：占位素材推逻辑，后期统一替换（`Art/Placeholder/`）
- **分级推进**：M0→M3（分级=执行顺序，非删减）
