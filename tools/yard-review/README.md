# 500 银币新档与船坞交付回归

Windows x64，Python 3.10+ 与 .NET 9 SDK。使用当前项目的纯 C# 系统、`IslandPilot` 航行夹具、离线 Shim 和本地 `sqlite3.dll`。不需要 Unity 编辑器、账号、网关或模型。

在已合入交船、报价跨日与船体身份检查的项目根目录运行。输出必须选择项目和实际存档目录之外的新路径，启动器会创建目录并放入隔离标记。

```powershell
$out = Join-Path $env:USERPROFILE ("WhalesIslandReef-Local\yard-review-" + (Get-Date -Format "yyyyMMdd-HHmmss"))
python -B tools/yard-review/run.py --out $out
```

## 路线和计时

- 通过 `SaveSystem.NewGame` 创建初始 500 银币与小渔船。使用种子 68 的沿岸天气。每段按原有操舵器逐物理步行驶，不发放资金、传送船体、改库存、改折价或改时钟。泊位核对后以合成岸上角色模拟柜台可达。没有运行角色步行、Unity 碰撞检测、按键、界面或场景切换。
- 直接往返首镇与海湾村。按风雨价格择时，每次观察窗口上限为 18,000 物理步。每件商品每趟最多 4 份，并按村民商户可用现金、现有舱位和船长余额限量。正常结清工资，按需购买水和食物，每次返航实际保存和重读。
- 这是离线物理与经济重放。港令版 1,243,860 步、旧天气版 1,367,652 步分别描述仿真时钟，不能作为真人游玩或真实经过时长。测试不改变游戏内速度选项。

## 记录与复用

- `route/route.csv` 包含开局及每次结账后的余额、采购与补给回执数、交易日、船坞差额、港口现金及船上食水。`route/result.log` 为路线输出。
- `fixtures/before.db` 由游戏实际自动备份中筛出。港令版在交易日序 21 完成第 10 次结算，2,795 银币，首船为满耐久小渔船。该交易日需补 2,778。执行 `python -B tools/voyage/run_islands.py --delivery --fixtures "$out/fixtures"` 可在新建的隔离测试播放器中完成交付、重启及历史核对。脚本只读取原件并操作测试副本。
- `fixtures/after.db` 是交付后冷读成功的单桅纵帆船存档，余 84 银币。`fixtures/checks.json` 记录这两份文件的校验和。不同新世界会产生新的角色和世界标识，二进制哈希不要求跨轮相同。
- `boundaries/result.log` 记录 24 个回归用例。`audit.json` 是独立 Python 对所有货单、补给、声望、港税和现金的逐行重算。全部异常副本均在另一个独立子目录内操作。源件校验和见 `sources.json`。

遇到非预期变化时优先检查交易记录、首船折价、轮值与补给时钟、商户现金及状态变更。不要通过更新余额期望值来掩盖过账差异。

## 两种运行库的交叉校验

完成上面的普通开局回放后，可以在另一个新目录运行互读检测。用本机 Unity 附带的 x64 Mono 和 .NET 9 编译两个独立进程，交换交船前后数据并重放付款。不启动编辑器，不打开玩家存档。

```powershell
python -B tools/yard-review/interop.py --fixtures (Join-Path $out 'fixtures') --out (Join-Path $out 'interop')
```

同一原件在另一个运行库重存后，浮点数字的十进制末位和长度可能不同。复核会检查数值、船型、船籍、工资记录、交付结果及异常副本，保留原始文件。

## 对照旧天气版

保留旧版本模拟器的完整隔离输出，以下示例以 $old 表示其根目录，以 $next 表示另一个不存在的外部目录。

~~~powershell
python -B tools/yard-review/run.py --out $next --legacy-fixtures (Join-Path $old 'fixtures')
python -B tools/yard-review/audit_flags.py $next --legacy $old --orders
python -B tools/yard-review/interop.py --weather-only --fixtures (Join-Path $old 'fixtures') --out (Join-Path $next 'weather-interop')
~~~

旧档固定 11 次发薪、208 张订单、交付前 2,862 银币、交付后 84。新版固定 10 次发薪、188 张订单、交付前 2,795、交付后 17。两组换船均付 2,778。验收按独立档案的时钟、资产序号、日期、货单和备份摘要共同判定。两版前十趟货量与操作时间相同，战时木材毛收入多 50，声望抵税 90，溢价增税 4。合计多 136，恰好提前一趟达到换船门槛。

本机旧档对照还可以加 --mono-fixtures 指定同口径的历史 Mono 样本。缺少独立样本时沿用已复验的 Mono 重存件，记录两者的区别。
