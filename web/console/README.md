# 鲸骨航线 · 本机玩家中心

这是 A08-13 的双账户本机演示，依赖 A08-11 的隔离身份与钱包夹具和仓库的 web/types/api.d.ts。不要将测试身份装进生产服务器。页面只在临时测试进程提供的回环地址工作，单独启动 Next 不会签发测试身份。

## 打开演示

从项目根目录，在具备 PowerShell 7.4+、Node 22、.NET 9 和本机 Docker Desktop 的环境里运行。需要已有的 PostgreSQL 16 Alpine 测试镜像、锁文件对应的离线 npm 缓存以及经 A08-11 校验的 Windows Prisma 6.19.3 引擎文件。默认引擎目录为 server/node_modules/@prisma/engines，可传 -EngineDirectory 指定已有引擎目录。

    pwsh -NoProfile -File ./ops/scripts/test-identity-local.ps1 -PlayerConsole

脚本新建一次性项目副本、构建并迁移临时库，在 127.0.0.1:3227 提供页面。如果端口已有服务，换用 -ConsolePort 指定空闲端口。看到 Preview ready 后打开日志中的本机 URL，点击「登录演示账户」或「体验新账户」。入口票据仅当页一分钟有效，每次重新加载都会创建新的测试账户。每次预览最多可创建约 48 组，请勿作持续服务使用。

默认 900 秒后停止，也可按终端给出的 stop.preview 绝对路径创建空文件提前结束。等待脚本记录本次临时项目清理结果。已有 A08-11 全链路测试仍使用不带 -PlayerConsole 的原命令独立执行。

## 页面与数据

- 登录只走 POST /api/v1/auth/steam，使用 A08-11 本地单次合成票据。页面从服务器渲染环境只接收测试入口票据，没有邮箱、密码、真实 Steam 数据或其他账户标识。登录后只在当前页面内存持有访问令牌。退出按钮清除本地登录状态，当前公共契约没有撤销或刷新接口。
- 读取只走 GET /api/v1/wallet。演示账户在临时库中模拟入账 6 点和一次消耗 1 点的已完成计量，输入 10 tokens，输出 6 tokens。可用点数及当月云端用量由钱包查询计算，分别为 5 和 16。新账户为 0 和 0。按 UTC 自然月统计，跨月后点数与月用量独立变化。
- 更新中、断网或读取失败时会隐藏旧值。401 或 403 会清除本页登录状态。服务故障、异常数据与无法连接各有提示。空态只表示本月云端用量为零，无法推断历史交易是否存在。
- 仅提供已声明的汇总，未接入真实 Steam、资金、支付、订单、退款、限额方案、逐笔记录或上游调用。没有新增 OpenAPI 字段。真实账户接入、计费政策与后续契约需另行评审。

## 复核界面

使用上述命令追加 -SessionSeconds 16 -ConsoleSeconds 600，在默认端口启动。脚本只缩短临时测试会话的数据库有效期。另开终端，从项目根目录运行以下命令。需要已缓存 Playwright 1.63.0、对应 Chromium 与 WebKit 浏览器。测试目录使用独立锁文件，不增加网页构建依赖。

    Push-Location -LiteralPath web/console/qa
    try {
        if ((npm.cmd prefix) -ne $PWD.Path) { throw 'Unexpected npm prefix' }
        npm.cmd ci --offline --ignore-scripts --no-fund --no-audit
        node browser.cjs (Join-Path $env:TEMP ('wir-console-' + [guid]::NewGuid()))
    } finally {
        Pop-Location
    }

报告保留运行时版本、视口、截图、接口状态和错误计数。桌面浏览器实测会话到期，另用浏览器离线模式及仅限测试的响应替换检查异常状态。浏览器视口模拟不能替代实体移动设备或真人可用性评审。

## 图像与设计

沿用运营端罗盘图形、字标、宋体和深青色页眉。public/sloop.png 是此次为玩家中心生成的透明背景帆船装饰，未引入外部字体、远程资源或第三方数据。
