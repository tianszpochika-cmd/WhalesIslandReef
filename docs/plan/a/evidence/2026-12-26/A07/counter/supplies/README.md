# A07-09 港口补给柜台候选

2026-12-26。以同批 1716/stage 的纯 C# 代码和 SQLite 插件为基线，所有新写入都在外部 provision-counter 中。未动主仓、stage、真实玩家档案和 Unity。

## 交付及复验

- baseline/game 是制作时冻结的未改动原件。game/ 是候选的相对路径，13 项既有代码修改、四个新文件和相应 meta 共 21 项。manifest.csv 为 SHA-256 前后对照，清单摘要 f258d284ff3b5711eb26263c68808015d32fa064f902aba1c406c9c75b911f0b。changes.patch 摘要 462ef6f9b774dbf218494d9c5ff3a970c9ee7f10023188f9354c47fa9f14ac83。优先使用 baseline、game 和当前工作树三方比对，避免覆盖后续已合流变更。
- 未改 SaveSystem.cs、SkiffStore.cs、MarketRulesV1.cs、十品种子、场景或 UI。仍使用本机 v3 的玩家、船舶、港口商户、税款、市场、航次和补给流水。patch.py 是在本实验目录重建既有代码差量的工具，不是安装器。
- 未改基线 342/342、候选 354/354，旧用例名称及结果完整保留。新增 Save.Tests.ProvisionCounterTests 共 12 项。证据见 evidence/public 下 tests-342.csv、tests-354.csv、replay.log、accounts.csv 及 manifest.csv。独立新旧程序分别编译，使用此前的实际三岛试航与发薪测试库生成全新只读来源的工作副本。
- 在本目录用独立 PowerShell 进程依次运行 pwsh -NoProfile -File ./run-tests.ps1 和 pwsh -NoProfile -File ./run-demo.ps1。需本机 .NET 9、NuGet 缓存与 Python。第二个脚本另依赖 1504/settlement-lab/demo-896d1f400f004f2096d59e1506c40ad7/review.db 和 1603/payroll-lab/pay-a61e2c8840af45cba244acbf90b02428/Share/save.db。每次生成新临时目录。audit.py 用于再次核验冻结的 run-2f67bfae76464505bfaddf0e6b0fd1dd、run-ddee16c470ff4b90a9c0e609b6e78fd7 和 run-counter-b076343eec8a41b99a0f1b4c643fd0c3。

## 柜台服务

| 港口 | 品种 | 初始和上限 | 日补充 | 每份基础价 | 税率 |
|---|---|---:|---:|---:|---:|
| 圣玛格丽特港 | 水 | 40 | 12 | 1 | 5% |
| 圣玛格丽特港 | 粮 | 30 | 6 | 3 | 5% |
| 海湾村 | 水 | 32 | 12 | 2 | 2.5% |

以上为试验参数。村落无口粮，礁心岛无商户。每港每种服务按剩余份数逐项定价，售出一份前若余量不超过上限的四分之一（向下取整），该份加 1 银币。整单根据原港税率向上取税，不允许 UI、模型或网络消息指定任何价款与折扣。最早的游戏午夜在 tick 40000，之后每 60000 步恢复，库存恢复到上限即止，不凭空补充商户现金。

- 允许在实船已锚泊、船长离舵并在同港实体柜台时购买。柜台原回调负责摄像机无关的实际角色、视线、跳板与距离。宿主再交叉检查真实船体、天气步、角色所在岛、泊位、授权港口和角色身份。小艇外出、未入库的收艇、艇上或母船甲板、异地柜台和礁心岛均拒绝。已提交回执可查历史，重复读回不入库。
- 食水不加入 Goods.Data，不能通过普通 Buy / Sell 取得或卖回。船体不增加货格、货物重量或改动耐久。食水实际重量尚未计入原小渔船浮力，和主线原生存系统一致。付费补给不挤占岛上采集点、不使用采集冷却，也不能伪装成免费动作。
- 船用水和口粮各上限 40。先满足当前一轮欠额，余量才进入储位。Space 包含当前未满足份数，WaterMissed/FoodMissed 累计短缺不会减少。缺货、容量不足、余额不足、过期、跨日或授权地点改变即整单拒绝。没有部分入库或未付赊账。

## UI 接口与时机

沿用同一 SaveSystem.SavedTradeHost 及 OpenSupplyHost 的真实绑定。进入页面前由当前实船柜台完成航次登记和市场日游标推进。未激活的旧档需要已经绑定有效的补给宿主。仅在打开面板、选项变化、成交或到期时查询，避免每帧完整读取 SQLite。

```csharp
var view = host.ReadProvisions();
var offer = host.QuoteProvision(ProvisionKind.Water, amount);
// 仅在玩家明确确认并且报价仍 Ready 时执行
var result = host.BuyProvisions(orderId, offer.Quote);
```

- ProvisionKind 只有 Water、Food。ReadProvisions 在不可用或仍未推进到当前行情日时返回 null。返回的不可变 ProvisionView 包括 PortId、Money、Tick、Day、Revision、NextRefreshTick、Water/Food、WaterDebt/FoodDebt、船上 WaterLimit/FoodLimit、商户 WaterStock/FoodStock 与 WaterStockLimit/FoodStockLimit。Offers(kind) 判断当地是否提供。Available(kind) 是当前港余量，Space(kind) 是本船可接受的总量。
- QuoteProvision 和 BuyProvisions 返回原 TradeResult。TradeQuote 的 Side 为 Provision，ItemId 为 ship_water 或 ship_food，Gross、Tax、Delta、Issued、Expires 及市场修订号均来自规则。默认有效 750 物理步，午夜可能早于超时触发失效。报价页显示总价、其中税款、优先满足欠额及本次储位增量。失败不自动减量或自动改价。
- 同一次确认必须复用同一个订单 ID 和原报价。Applied 与 Replay 才含成交凭证。RequiresReload 为真时即使读取到 Replay，也不得显示当前进程旧余额为最新余额。应走现有重新加载入口。成交后刷新账目、当前补给与界面持有的航程快照。
- TradeStatement.ProvisionSpend 单列含税食水支出。TradeResult 仍为货物销售和修理口径；OperatingBeforeWages 为 TradeResult 减 ProvisionSpend。按扣付费补给、再扣应付工资后的正余额分红。工资页“分配后盈亏”须显示 OperatingBeforeWages 减 pay.Total，不能继续使用 TradeResult 减 pay.Total。TaxesIncluded 是已含税合计，不能重复扣。未知成本继续阻断分红。

## 保存顺序与核对

1. 复用当前确认号的世界内唯一约束，先查原始回执。重复确认返回原凭证，同号异单拒绝。已变化世界要求重开。
2. 基于只读快照和当前船长位置预检。在 Persist 的同一写事务中重新读取报价上下文、库存、当前泊位、余额与时间。未启用原生存系统时沿用 ProtectSupply 的备份；已有基础生存记录、尚无付费记录时另行创建并核验升级前备份。失败不会发布内存。若升级前已备份而后续 SQL 写失败，仍可保留已核验的备份。
3. 市场所有者重新计价并向原商户记毛额、税库记税、船长记负 Delta。按同一 orderId 将 TradeSide.Provision 回执落入 trade_receipts，asset_postings 单列 provision-v1，仍以 sequence 维护整条资产流水。普通十品与工资的旧版规则保持不变。服务占一笔柜台订单和一个市场修订，与航次边界一起排序。两港的食水库存由版本化起始量、已提交服务订单和行情日重演，不在船舱和市场重复保存第二份余额。
4. Survival 在实际供给候选完成当步消费后，以内部事件 101/102 记水/粮入库。先清当前短缺再入实际容器。原免费动作接口无法调用这两种来源。写前后重新核对授权，交易、物资、事件、值更和航程通过现有一次提交与回读校验。COMMIT 前不发布新的钱或储量。
5. SQLite user_version 仍为 3。仅读取或核算历史账目不会创建新版本。无付费入库记录时保留 survival.version=1；首次成功购买才写 version=2。读取时先重演生存时序和容量，再以真实市场规则重演每份柜台货源、收据及资金，按行校验入库命令号、类型、数量、时刻与服务笔数。最后按已核准回执重建航次和历史工资。旧程序遇到不认识的新快照拒绝写回，并可加载升级前副本。

## 实验结果与不足

| 对照 | 原始值 | 实际结果 |
|---|---|---|
| 镇购 10 水及 6 粮 | 船长 500，商户 6000 | 船长 470，商户 6028，税款 2，船上水 30、粮 26，货舱仍空 |
| 村购 32 水 | 零水起始 | 税前 72 加税 2，库存 0。首次午夜回补 12，再次读取未重复补充 |
| 未封账旧航次 | 贸易收益 53、余额 553 | 购水 10 花 11。营运收益 42，三日工资 3、分红 7，余额 532 |
| 已付薪旧航次 | 先前实付 13、余额 540 | 下一期购粮 5 花 16，余额 524。先前成交与支付金额未变 |

三组并发分别为同号同单、同号改选和异号同版，每组仅一进程成交，另一进程未发布内存且 RequiresReload 为真。本次冻结记录中败者依次为 Replay、Conflict、Stale。五份独立世界的同一交易号均只入仓一次，原有 v1 数据和备份完整逻辑导出一致。旧程序拒绝覆盖并可读备份。含工资、两地商户、港税和玩家余额的总额均为 8300。

未在 Unity 操作柜台，测试通过实际母船和柜台资格回调模拟已核验的视线与距离。未验证长期大量订单读档性能、磁盘断电恢复或后续版本行情变动。消耗品价格是调试参数，未引入谈判或新事件经济规则。
