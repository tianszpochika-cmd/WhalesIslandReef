# 三岛常速回放与独立物理复算

适用于 A07-12 与 A09-06 的盈利线自动检查。将本目录文件与现有 `tools/voyage` 放在一起，保留原有 `run_player.py`、`run_islands.py`、`book_results.py` 及其驱动。项目根目录须有完整 `game/Assets`、`game/Packages`、`game/ProjectSettings`。Windows 上使用 Python 3.10 或更高版本，Unity 编辑器版本由 `ProjectVersion.txt` 读取，物理复算另用 .NET 9 SDK。无需更改正式游戏脚本、真实存档或在线服务。

## 两套定价分别验证

新启动固定使用 `trade-weather-v1`。该工具依赖含 `RouteProfile` 与 `MarketWeather` 的三岛版本，沿用原生 `book-sail` 分支。实测旧账由只读审计和物理复算继续支持。两版从 500 银币出发，支付三天工资及扣除工资后利润的 20%，分红向下取整。

| 口径 | 礁心岛 | 海湾村 | 返港未付 | 工资 | 分红 | 分红后 | 再离港 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| `trade-v1` | 361 | 440 | 553 | 3 | 10 | 540 | 540 |
| `trade-weather-v1` | 361 | 453 | 569 | 3 | 13 | 553 | 553 |

审计从首笔交易凭证确认定价版本，每个存档重查来源、报价有效期、税额、净额和余额。新记录还须保有相应的天气证明。物理复算用原有 `MarketWeather` 再查报价与提交两端的风速、雨量和能见度所对应的档位，四笔天气计价倍率依次为 10000、11200、11200、10400 基点。对旧账只展示按同一气候观测得出的档位，旧账所有金额仍按原有口径核对。时间取自每份记录的实际物理步，不要求地图界面的操作帧完全相同。

## 建立独立副本并运行

先在项目根目录打开 PowerShell，选择位于项目树和真实存档之外的新目录。示例由当前时间生成，若目录已存在则脚本停止。命令在临时子目录内保留 Unity 构建、五次启动和按秒采样数据。

```powershell
$job = Join-Path $env:USERPROFILE ("WhalesIslandReef-Local\realtime-" + (Get-Date -Format "yyyyMMdd-HHmmss"))
New-Item -ItemType Directory -Path $job -ErrorAction Stop | Out-Null
$run = Join-Path $job 'voyage'
python -B tools/voyage/run_realtime.py --output $run
```

若要额外采集 Windows 进程的工作集和私有内存，可在同一个工程目录的第二个 PowerShell 中设置同一 `$run`，在 `$run/.voyage-lab` 生成后、玩家启动前执行以下命令。该脚本仅采样可执行文件路径与本次构建完全相同的进程，输出 `working-set.csv`。完整报告要求采样覆盖各长航段。没有该文件时只统计 Unity 分配量、保留量和托管堆。两组数据不能相加。

```powershell
& tools/voyage/sample_realtime.ps1 -OutputDirectory $run
```

可在单个 PowerShell 进程中启动两个独立任务，做法见下方。只选择一种启动方式。

```powershell
$job = Join-Path $env:USERPROFILE ("WhalesIslandReef-Local\realtime-" + (Get-Date -Format "yyyyMMdd-HHmmss"))
New-Item -ItemType Directory -Path $job -ErrorAction Stop | Out-Null
$run = Join-Path $job 'voyage'
$probe = (Resolve-Path tools/voyage/sample_realtime.ps1).Path
$meter = Start-Job -ArgumentList $run,$probe -ScriptBlock {
    param($outPath, $script)
    $deadline = [DateTime]::UtcNow.AddMinutes(10)
    while (!(Test-Path -LiteralPath (Join-Path $outPath '.voyage-lab'))) {
        if ([DateTime]::UtcNow -gt $deadline) { throw 'No marked laboratory build' }
        Start-Sleep -Milliseconds 500
    }
    & $script -OutputDirectory $outPath
}
try {
    python -B tools/voyage/run_realtime.py --output $run
    if ($LASTEXITCODE -ne 0) { throw 'Player verification failed' }
    Receive-Job -Job $meter -Wait -ErrorAction Stop
} finally {
    Stop-Job -Job $meter
    Remove-Job -Job $meter
}
```

## 从原始记录复核

以下命令用于新结果。复核旧账时，将 `--expect trade-weather-v1` 改成 `--expect trade-v1` 并将 `$run` 指向原始回放目录。两条路线分别使用新的复算工作目录。

```powershell
python -B tools/voyage/audit_realtime.py --output $run --expect trade-weather-v1
if ($LASTEXITCODE -ne 0) { throw 'Cross-check failed' }
python -B tools/voyage/replay_helm.py --output $run --work (Join-Path $job 'replay')
if ($LASTEXITCODE -ne 0) { throw 'Physics replay failed' }
```

- `run_realtime.py` 通过现有的外部副本构建逻辑指定测试数据库和随机设置前缀，移除本路线的时间倍率。每帧及每条驾驶输入都检查时钟。暂停时允许倍率 0，航行时倍率 1，固定步约 0.02 秒。五个玩家进程按序执行，不改写存档来生成中间状态。海上 F5 后同步保留当前数据库，进程结束后另存港口或下一航次快照。
- `audit_realtime.py` 只读检查 UTC 时间与进程单调时钟、帧与物理步、航迹连续性、海上快照、四笔交易、补给、结算和再次出港。航行时长为各航段首尾驾驶输入的单调时钟差之和。总运行时长为五次启动各自的进程实际耗时之和，包括启动和读档，不含编译或进程间检查。二者均须落在 30–60 分钟内。内存取每段进程启动后第 30–90 秒和退出前第 70–10 秒的中位数，分段独立比较。
- `replay_helm.py` 在新的外部目录中组装只含标准库与原有导航、交易类型的 C# 复算工具。每段先从开局或上一段靠岸存档重演全部操舵，再从实际海上 F5 船只快照重演余程。逐物理步重放记录的起锚、帆、舵、桨和抛锚输入，检查天气、载重、吃水、航迹、航向、航速与最终泊位。位置误差须低于 1 厘米，航向误差须低于 0.05 度，速度误差须低于每秒 1 厘米。只读原始证据，复算耗时不计入常速时长。可用 `--legs 1` 或 `--legs 2` 先复算已完成的前段，每次使用新的工作目录。

## 解释范围

岸上步行、交互、地图、交易、补给、分红与二次出航由 Unity Input System 虚拟键鼠执行，合成船长的名字由测试夹具写入输入框。海上常速三段使用 `IslandPilot` 在原有 FixedUpdate 前提交船舶指令，船只、风浪、泊位和时钟由游戏系统处理。每段七个安全航点，抵达航点后抛锚、重新起锚，路线带有测试控制器的操纵特点。未测真人操作体验。独立物理复算不涵盖整套场景、玩家 UI 或船员决策。玩家跨进程续档在岸上执行，海上续档由独立物理复算核对。未覆盖亏损线、百小时耐久、单个进程不间断航行或发布包性能。

完整构建日志可能含机器本地路径和运行环境信息，交接时优先提供数值摘要、经过筛选的游戏回放截图和合成记录。无需上传构建缓存或账户配置。
