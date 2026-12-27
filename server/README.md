# Whalebone Server · 本地验证

NestJS 11 + TypeScript 7 + Express。服务端使用 Prisma 6.19.3 和 PostgreSQL。Redis 已验证隔离启动，业务层尚未接入。游戏 SQLite 与账号账本分开。

## 编译和回归

在包含同一版 `contracts/`、`tools/contract-check/` 和 `server/` 的独立工作副本运行。首选 Node 22。以下命令以 `server` 为当前目录。离线安装需要已有的 npm 缓存。

```powershell
npm.cmd ci --offline --ignore-scripts --no-audit --no-fund
npm.cmd run test:gateway
```

这一组先编译，再用实际接收边界检查共享请求和回复样本，最后启动回环 Nest 与临时假上游做集成测试。独立契约回归可执行 `npm.cmd run test:contract`。在仓库根执行 `./ops/scripts/test-local-server.ps1 -Storage` 可另验数据库升级、重启与恢复，见 [A08](../docs/plan/a/A08-本地服务与官网.md)。

## 真实本机模型

先单独启动预期的模型并等待就绪，再选对应命令。脚本不会下载模型或启动模型进程，若命中降级模板会返回失败退出码。

```powershell
node tests/gateway-smoke.cjs --backend llama
node tests/gateway-smoke.cjs --backend ollama
```

| 后端 | 唯一地址 | 默认模型 |
|---|---|---|
| llama | 127.0.0.1:9931/v1/chat/completions | qwen4-35b-a3b-uncensored |
| ollama | 127.0.0.1:11434/api/chat | qwen2.5-local:7b |
| offline | 不访问模型 | 中性模板 |

## Unity 联调

在隔离副本的 `server` 下启动 [测试入口](tests/gateway-lab.cjs)。先执行上面的编译回归。使用仓库外全新目录，且不要将连接文件、令牌或原始玩家文字提交或放进游戏包。

```powershell
$lab = Join-Path ([IO.Path]::GetTempPath()) ("wir-chat-" + [guid]::NewGuid())
Write-Output $lab
node tests/gateway-lab.cjs --backend llama --evidence $lab
```

1. 入口仅监听回环随机端口。可加 `--model` 指定同端口上的本机模型，或 `--crew` 仅授权一个测试船员。缺省接受 M0 的 `crew_` 加 32 位小写十六进制 ID，无法证明真实玩家归属。
2. [本地启动器](../tools/voyage/play_with_crew.py) 读取新会话的 `gateway.json`，核对网关进程号 `pid` 和有效期。只在游戏子进程中设置三项环境变量。完整聊天地址 `url` 对应 `WIR_GATEWAY_URL`，裸 JWT `token` 对应 `WIR_SESSION_JWT`，到期时间 `expiresAt` 对应 `WIR_GATEWAY_EXPIRES_AT_MS`（UTC Unix 毫秒，十进制字符串）。缺少有效到期时间或会话已过期时，客户端不再发送新请求，仍可使用离线命令。不要写入系统环境、命令行参数、日志或 PlayerPrefs。Windows 下连接文件单独限制为当前用户可读写。
3. 每次启动只接受本进程签发的一枚令牌，20 分钟有效，测试身份并发 1，每分钟最多 20 条。模拟额度只用于测试拒绝和放行，不产生收费。中断游戏 HTTP 请求时，网关取消等待并释放名额。正常退出使用 Ctrl+C 或由启动器在同目录创建空文件 `gateway.stop`。关闭后清除连接文件，异常强杀后旧票据随进程失效。
4. [OpenAPI](../contracts/openapi/v1.yaml) 的 `POST /api/v1/agent/chat` 使用 `Authorization: Bearer <JWT>`。请求为 JSON。调用层限制 `crew_id` 最多 96、`player_input` 最多 512 个 UTF-16 单元，均不接受空白。可选 `persona_snapshot` 最多 4096 个 UTF-16 单元，只提供精选角色资料和已知事实。身份、额度和状态均不接受快照赋值。额外字段不会转发模型。
5. `200` 只含符合 [AgentReply](../contracts/agent-reply.schema.json) 的完整提议或中性模板。非法候选由网关最多重试一次，两次共享 18 秒预算。游戏客户端应设置 `retryInvalid: false`。服务端诊断 `gateway-events.jsonl` 仅含后端、尝试次数、耗时和来源或降级原因。模型台词不能证明命令已执行。

## 交付边界

正式 AppModule 的聊天身份提供者默认拒绝，测试装配禁止在 `NODE_ENV=production` 启动。正式鉴权、实际限流计费、重复请求持久幂等、云路由和流式协议仍待 A08-09 至 A08-11 及 Q03、Q04。Steam 和钱包入口保留原型行为。普通 `npm run start` 仍使用原有 main.ts 监听策略，回环验收请使用本文的隔离脚本。测试凭据及提权入口不进入 `dist`。运行授权聊天入口时须保留 `server` 与相邻 `contracts` 的目录关系。
