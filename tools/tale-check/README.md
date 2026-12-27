# 港口传闻离线验收

从工程根目录在 Windows x64、Python 3.10 以上和 .NET 9 环境下运行。还需使用项目现有的 SQLite DLL 与本地 NuGet 缓存中的 Microsoft.NET.Test.Sdk 17.12.0、NUnit 3.14.0 和 NUnit3TestAdapter 4.6.0。两个入口都不启动真实模型或玩家。

~~~powershell
python -B tools/tale-check/replay.py
python -B tools/tale-check/launcher_test.py
~~~

## 角色与交易边界

第一条命令在工程及玩家存档之外建立新目录。可加 --output 指定一个尚不存在的外部目录。脚本仅在临时副本中把 Checks.csproj.in 复制为 Checks.csproj，引用当前 Systems、AgentCore、三份讲述脚本、IslandPilot.cs 和工程自带的 SQLite。Unity 存档路径和实际请求序列化均由 Shim.cs 拒绝。每个测试强制绑定独立临时数据库。程序通过交易系统完成买糖、登临礁岛水域、村买草药和返港结算货款，村内强风档、回镇无价格调整，得到余额 566 的合成样本，并在冷读后核对话题。测试不携带旧库存档。

33 项断言按 required.txt 逐名验收。覆盖最小问询、来源头、未授权身份、角色选择、拒绝越权内容、取消、过期、异步重入和世界替换。测试按工程源码共同编译以注入合成通道，不能代替正式 Unity 程序集与真实模型验证。结果目录包含 tales.csv、tales.trx 及 test.log，日志和原始报告可能有机器路径，跨环境归档仅使用 CSV。

## 启动器边界

第二条命令封闭子进程和网络入口，实际调用 play_with_crew.main 与 counter_results.check_tale 的分支，使用仅含测试员编号的临时表，检查 8 种配置、2 项本机预加载约束和 1 项无交易表拒绝用例。两个合法发起用例只模拟测试订单版本查询，版本和金额另由真实三岛回放验证。启动错误、旧继承变量、其他程序、缺失标记、单独 --tale、明确离线和 --replay --tale 的分支分别验收。未实测任何有权限的远端服务、模型延迟或真实个人信息。

## 回归事项

若一名船员的问询占用队列，另一位船员更换话题得到 Busy，旧确认应失效。Review_NewBusyPreviewRevokesPriorConsent 能复现旧候选返回 Received 的错误，修复后应返回 Changed 且未发送。原有 26 个测试外，还包含 3 个授权时效用例和 4 个复查用例。新增或更名测试时需同步检查 required.txt。
