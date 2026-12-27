# A07-09 港口消息只读候选 · 2026-12-26

## 范围

按 A07-09、VOYAGE_ECONOMY 和 DESIGN_BOUNDARIES 实现柜台消息的事实层。商人可说明本港现货、风吹向、单件成交条件，以及船长在另一港亲手完成的交易和邻近海域见闻。查阅不会提交交易、优惠、锁货或改变价格、余额、库存、时钟和存档。纯系统没有加入生成式叙事。传闻措辞、人物演出、酒馆和界面应由后续角色层或表现层处理，叙事不能作为交易、价格或事件的新事实来源。

初读根仓后，按集成要求使用含小艇的 1716/stage 冻结镜像作为编译基线。候选对原来的 SavedTradeHost 仅加 partial 一词，允许同一类在单独文件复用私有授权和现场采集。候选、修改片段和编译副本均位于独立实验目录，没有改根仓、stage、用户档、SQL 结构或跨端契约。

- 导入只看 manifest.csv，SHA256 为 DB89941795C3C4B155E9E62C432EF1A91B4648335A59DE2F3107C55021A82D2F。7 项均可在 merged 的相对路径读取。6 项新增位于 candidate，1 项声明补丁位于 patch。若目标已有其他修订，请只给 SavedTradeHost 声明加 partial，保留其余原始逻辑。没有移除小艇保护。
- 原声明为 `public sealed class SavedTradeHost : ITradeHost`，补丁为 `public sealed partial class SavedTradeHost : ITradeHost`。其余改动在 Economy/PortNews.cs、Save/SavedPortNews.cs、EditMode/PortNewsTests.cs 和各自 .meta。

## 接口与接线

在 MarketSheet 里使用原有 host，按玩家明确操作调用 `var news = SaveSystem.ReadPortNews(host);`。参数类型为 `SaveSystem.SavedTradeHost`，返回 `Whalebone.Systems.Economy.PortNews`。它是这次问话时的只读快照。每次读取都核对本机数据库和回执，不要在每帧调用。离柜、切档、重新成交、玩家再次询问或换日后需要刷新。失败返回 null，关闭当次消息，不继续把旧界面数据当作现况。

- 场景继续负责 CurrentPort 的真实实例、跳板、视线、角色与柜台距离。系统在同一只读事务复用 Capture、Context、存档身份、时钟、船体、真实泊位和岸上检查。未下船、持舵、离艇、无权、换世界、修订冲突、过旧或坏档不交付消息。回调期间若角色或授权改变，也拒绝本次问询。
- `PortId` 是实际柜台，`OtherPortId` 仅为另一个已登记港口标识。`Tick` 为问询步，`DayNumber` 第一日为 1，开局当地 8 时，39999 与 40000 两步跨越首次午夜。`WindToward` 是风吹往的方向，北 0°、东 90°。`WindSpeed` 为米每秒，`Weather` 为当前 WeatherKind。不暴露世界种子和未来天气。
- `Items` 按商品 ID 稳定排序，每项 `PortItemNews` 含 ItemId、本港 Stock、船舱 Held、单件 BuyStatus 和 SellStatus。只有正式市场 PriceAt 与 Prepare 都通过，BuyCost 或 SellProceeds 才提供单件含税开销或净收入，均正数。零库存、港满、资金、买家现金、货舱不足等沿用 TradeStatus。NeedsMarketRefresh 为真表示市场日游标滞后，Stock 和建议为空，须由正常市场流程刷新，消息接口无权补库。
- `SuggestedPurchase` 是当前可买的一件中含税开销最低的商品，`SuggestedSale` 是船舱已有且当下可卖的一件中净收入最高的商品。并列则按 ID 序。没有适合交易的货品时为空。它们未核算采购成本或航程损耗，不能写成利润、航线收益、锁定报价或下一港承诺。实际买卖仍要独立重新报价与确认。
- `OtherTrade` 是另一港最后一笔已批准的商品成交，每个商品也有自己的 `OtherTrade`。按当前玩家、船、世界及物理步筛选，同一步按原资产流水顺序。只显示 ItemId、Side、Units、Tax、NetDelta（整单含税、有符号）、DayNumber、Age。维修、工资和未成交报价不算。未保存远港实时库存、预计进货或未来价格。
- `OtherEvent` 来自本人存档内已命中的见闻，给出 Kind、NearIslandId、DayNumber、Age。只允许阵风、雾中瞭望、沉船线索和酒馆争执。最近岛只说明“曾在附近”，不能作为上岸、到柜或当前行情的证据。私人纠纷、个人记忆、事件概率、随机数、船员身份等未对外提供。
- `OtherTradeAge` 和 `OtherEventAge` 使用 NewsAge。Unknown 对应没有明确记录，EarlierToday 也只能按当日历史叙述，Outdated 从下一个本地午夜开始标示过时。两个来源独立。另一港没有已确认交易时，不能声称玩家从未到过，现有存档没有独立的访问轨迹。

## 证据

基线 342 项加 Save.Tests.PortNewsTests 的 12 项，独立 .NET 9 Release 合计 354/354，逐名无重复无跳过。见 suite.csv、names.txt 和 source.csv。每个使用 SQLite 的用例核验 Path.GetTempPath、唯一 GUID 目录、显式 DbPath、禁用旧目录及空库守卫。新夹具还测试从未交易、同一步多单、换日不写入、交易资格与负担能力、未付订单、错误世界和时间、无艇授权、无权柜台、换档冲突、陈旧或坏账簿、无远程库存和无订单执行句柄。

Unity 6000.0.80f1 引用静态编译第一次 /warnaserror 在原 SkiffAssistTests.cs 发现未赋值 Trace 字段，见 static.txt。新文件单独静态编译通过，见 own-static.txt。集成方将该字段改为属性后，用其修正版 7CC3F615 输入复跑，Systems 83、Agent 6、EditMode 30 个文件通过，见 current-static.txt。未启动 Unity。

### 双港实际系统试航

独立 .NET 试验使用项目工具 IslandPilot.cs（哈希前缀 811418F3）、正式 FishingBoat、天气、值更、补给、事件、市场、招募与 SQL。采用能命中酒馆事件的合成种子 12，未设置成交后资产或物理抵达结果。每步只给合法船舶控制指令，按真实物理抵达另一港并返回。柜台视线、步行到柜和交互由外部合成夹具模拟，未做玩家键鼠、实际三维门槛或性能验收。

1. 第 1 日贸易镇，开局没有远港消息。买 3 糖后库存 42 到 39，含税花费 38。26250 步命中真实酒馆争执。
2. 第 2 日 69587 步抵达海湾村。镇上第一日成交与争执都标过时。日游标未推进时不报库存和建议。正常市场流程更新后卖 3 糖，净收入 52，税 2。冷读后保留原镇消息。
3. 第 3 日 127726 步回镇并再次冷读，只能见村落第二日的已成交旧消息，村落见闻为未知。余额按成交从 500 到 462 再到 514。6 次问询前后主库字节和修订均保持不变。另以 SQLite 只读查询核对两条成交、事件、最终余额、快照时刻、完整性和外键。详见 trial.csv、receipts.csv、hits.csv、world.txt。该试航是额外集成试验，不重复计入 EditMode 数量。

实验根目录执行 `pwsh -NoProfile -File ./recheck.ps1` 可重复套件、跨港试航、SQLite 独立检查和静态引用编译。仅核对已有证据可执行 `python -B qa/audit.py full1` 及 `python -B qa/check_cross.py cross1`。原始 TRX、临时数据库和机器路径日志不随脱敏证据导入。
