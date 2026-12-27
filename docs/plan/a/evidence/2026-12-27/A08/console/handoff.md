# A08-13 · 玩家中心本机联调

2026-12-27 以 A08-11 的已打包输入为底，完成独立回环演示与浏览器验收。该范围使用合成身份和临时模拟账本，未开放真实玩家登录、财务服务或公网访问。

## 合流顺序

1. 先按 A08-11 清单落入其 6 份源件与所需既有依赖。A08-13 的 [94 份输入](inputs.csv) 精确记录本次副本，含 76 份沿用输入、1 份修改与 17 份新增。
2. 核对 [候选文件](manifest.csv) 的 SHA-256。唯一覆盖项是 ops/scripts/test-identity-local.ps1，BeforeSHA256 对应 A08-11 版本。其余文件仅新增，禁止覆盖已有同名工作。合流范围是该表列出的 18 份文件。未更改 contracts、生成类型、生产装配或 Unity。
3. 开启预览、正常退出与离线浏览器复测方法在 web/console/README.md。测试工具独立使用 web/console/qa 的清单和锁文件。本次实测从单独的 qa 测试目录执行，交付时归在网页模块内，测试源码与锁文件逐字一致。

## 运行记录

- 基于 PowerShell 7、Node v22.14.0、npm 10.9.2、.NET 9.0.304、Next.js 16.5.3、Prisma 6.19.3 和本机 PostgreSQL 16.16。隔离脚本参数为 -PlayerConsole -ConsolePort 3227 -ConsoleSeconds 960 -SessionSeconds 16，使用 A08-11 校验过的离线 Prisma 引擎对。
- [构建与测试摘录](build.txt) 表明 OpenAPI 生成类型一致，浏览器客户端单元测试 3/3、TypeScript、Next 构建、服务端编译，请求样本 12/12、回复样本 65/65、C# 探针编译和两份数据库迁移均通过。本次执行新预览模式，原 A08-11 独立完整流程有自己的证据。
- [浏览器报告](browser1/browser.json) 共 13 项通过，保留 16 张截图。Chromium 153.0.8010.12 的 1440×900、390×844 和 WebKit 26.6 的 768×1024 都用真实回环登录和钱包接口。页面请求只限本机同源，无意外控制台或脚本错误。浏览器保持默认无持久登录，页面刷新或退出后重新选择账户。
- 点击「登录演示账户」后通过本机 Nest 测试控制器读到 5 点、16 tokens，切换「体验新账户」读到 0 点、0 tokens。刷新中隐藏旧值。桌面浏览器断网切换与恢复成功。临时数据库会话缩短到 16 秒后，刷新实际收到 401，首次观察到过期的用时 17.392 秒，清空原汇总后重新登录成功。
- 延迟响应、503、无效数据、403 和最大安全整数由浏览器测试模拟。320 像素极值布局允许单位换行，未发生裁切。浏览器模拟视口不能代表实体移动端或真人体验。没有使用 Browser 插件，采用离线 Playwright 1.63.0。
- 运行结束后测试验证上游调用计数为 0，PowerShell 与测试进程均退出成功。3227 已停止监听，按本次项目标签检查无容器、卷或网络遗留，临时运行副本已移除。既有 6 个容器的运行 ID 集合保持一致，未停用 Docker Desktop。

## 视觉记录

[文字简报](concept-prompt.txt) 与 [单屏概念](concept.png) 用于比对。帆船为另行生成的透明装饰图。文字、图标、数值和按钮均由前端渲染。保留原运营站深青页眉、浅纸色背景、四角罗盘、墨色宋体与横向双列。窄屏隐藏页眉副标题并切换纵向单列。

[桌面登录](browser1/desktop-login.png) · [桌面汇总](browser1/desktop-summary.png) · [新账户](browser1/mobile-empty.png) · [移动汇总](browser1/mobile-summary.png) · [平板汇总](browser1/webkit-summary.png) · [读取中](browser1/desktop-loading.png) · [断网](browser1/desktop-offline.png) · [过期](browser1/desktop-expired.png) · [数据缺失](browser1/desktop-invalid.png) · [服务异常](browser1/desktop-service-error.png) · [拒绝访问](browser1/desktop-denied.png) · [极值](browser1/desktop-max-count-320.png)

## 边界与后续

- 本次读取范围是现有 POST /api/v1/auth/steam 和 GET /api/v1/wallet。一次性入口只为本机合成账户签发，退出清除页面内存，未扩展服务端撤销、续签或账户绑定协议。真实 Steam 与正式账号接入待人工决定。
- 本机创建的入账和计量仅用于生成测试数据。月用量按 UTC 自然月汇总。零用量没有推断成零历史订单。逐笔明细、订单、支付、退款、额度方案和真实用户数据均未提供。后续须先确定 Q03/Q04 相关政策及正式跨端契约再接入。
