# A07-06 五天气与潮流 · 纯逻辑候选独立验收

2026-12-26，Windows x64，.NET 9.0.304，50 Hz。只在仓库外副本运行。初始输入为三岛工程当时的 176 个既有 EditMode 测试、游戏原始规则、项目 SQLite 原生库，以及未改动的 IslandPilot。所有数据库均为本次临时目录下新建的合成档案。测试中的 persistentDataPath 一经访问即抛错。未运行 Unity，未访问真实玩家数据。

## 范围和接口

只交付[白名单九项](whitelist.csv)。五个既有 C# 文件涉及 WeatherClock、WeatherFrame、FishingBoat、SeaSampler 与 SeaSample。新增 CoastalWater 和 CoastalWeatherTests 各一份源码及 meta。原测例与原目标均保留。没有改写存档、游戏操作、三岛坐标、试航控制器或跨端协议。

| 调用方式 | 结果 |
|---|---|
| `new WeatherClock(seed, tick)` | 继续使用 WeatherModel.Legacy = 0，三种天气，没有自动潮流。旧语义和参数不变 |
| `new WeatherClock(seed, tick, WeatherModel.Coastal)` | 启用 Coastal = 1。Model 可从时钟和帧读取。非法模型拒绝构造 |
| `clock.Current`、`clock.Next` | 同一时刻无副作用。按种子和整数步直接定位，暂停不补墙钟时间。模型固定后不允许中途隐式更换 |
| `WeatherKind` | Clear=0、Rain=1、Gale=2、Cloudy=3、Fog=4。旧值不变 |
| `frame.CloudCover`、`frame.Fog` | 云量和雾混合权重 0–1。与瞬时雨量、时刻、日照分别读取 |
| `frame.Tide`、`frame.TideRate` | 相对海平面的米数、对物理秒求导的升降速率 |
| `CoastalWater.At(x,z,frame)` | 只读当前地点的 Tide、TideRate、CurrentEast、CurrentNorth 和 IsFallback。+X 向东、+Z 向北，流速单位 m/s |
| `boat.Step(clock.Next, sea, IslandChart.CanOccupy)` | 原有入口自动加入沿岸模型。船根解析一次潮流，原五点水深探测和碰撞仍由船只系统裁决 |
| `sea.Sample(x,z,frame)` | 近场表面与船只使用同一潮高。VerticalSpeed 含模型的潮位导数。显式 tide/current 参数是额外输入，不应再次传入模型值 |

天气类型只用于图标和名称。沿岸模型只细分旧晴段且保留首段；60 秒区段末 18 秒执行三次平滑过渡，雾的能见距离按对数插值，稳定浓雾为 135 m，多云为 7300 m。雨量、风向、风速、日照和昼夜时刻的计算完全沿用原时序。过渡时名称与瞬时雨量可以不同，生火、灭火与声音须读取 Rain。船只系统保留对运动状态的唯一写权限，天气不写健康、货物、疲劳、事件或钱款。

潮位采用 30000 和 31050 步的两个压缩近半日试验周期，振幅分别 .024 与 .011 m，合成潮位最多 ±.035 m。潮流按实际岛心和半径计算切向速度，涨落反向，转潮经过零，随离岸距离平滑衰减。栈桥在岛北侧，因此北岸港池和外侧转向区域受遮蔽，南侧起流距离较近。参数均为可玩性试值，未采用真实港口潮汐表。没有海床资料时 Depth 保持空，不能据此断定安全水深。实船仍按既有岸线和栈桥边界判撞。

## 对照测试

- [原版 179/179](baseline-tests.csv) = 原测试 176 项加本地原版签名和两种航线。 [候选 193/193](candidate-tests.csv) = 同一批 176 项、新增九个正式 NUnit 测试和八个外部对照。区分新增测试与外部对照，未将其直接记为 Unity 通过数。[独立编译](compile.txt) 使用 Unity 6000.0.80f1 现有引用和官方 NUnit 定制 DLL，C# 9 的 Systems、同源 Agent 逻辑、Save.Tests 均通过，警告视为错误。
- [旧版签名](legacy-signatures.csv) 与 [前后逐文件比对](legacy-check.csv) 覆盖 0、68、1675、int.MinValue、int.MaxValue 共 30 万帧。每步写入原天气属性、固定点海面值、法线、垂直速度和实船运动采样。五组摘要一致，原版的正反试航、各自直航和读档轨迹也逐字一致。结论限当前同机运行时。
- [气象扫描](sweep.csv) 对上述五种子各扫 0–120000 步。沿岸与原版每步同风同雨同日照。最大风速变化 0.833332 m/s²，最大风向变化 5.833324°/s。港外固定点 (0,−126) 峰值流速 0.043515 m/s，最大单步对数能见度变化 0.007479，潮位速率与中心差分最大偏差低于 3×10⁻¹² m/s。[种子 68 逐段示例](weather.csv) 在 tick 0、3000、6000、24000、30000 依次可见晴、雨、多云、浓雾与大风。
- [风帆](sail.csv) 在流场外，使用种子 68 起始真实风，顺风满帆 40 s 前进 37.232 m，半帆 24.390 m。横风自动配平 19.783 m，横风泄风及正逆风近零。两版水平速度、航程与纵横摇相符。另有实船自然漂移、锚泊与同水深涨落潮改变搁浅结论的独立用例。
- [两组三岛闭环](routes.csv) 由原 IslandPilot 逐步发送起锚、帆量、舵、桨和抛锚指令，货物只由真实买卖加载。种子 68 从镇到礁心岛、海湾村再回镇，1675 逆向。两版各跑直航和 10 次重载，终点与每 500 步采样一致。沿岸版在 128741 和 128923 步完成，旧版分别为 129087 和 129012。12 条分段记录均无碰撞，最大泊位误差 0.15885 m。最初未遮蔽北岸操纵区的流场曾使两个方向在第 3 号航点超时。现已改为平滑遮蔽，未放宽控制器或通过阈值。
- [靠泊和跳板](gangplank.csv) 用 0、68、1675 三种子，三处正中泊位向东，0、180、720、1255 kg 各 60000 步，共 216 万步，实船无水平漂移，始终满足原停泊及岸区许可。720 kg 为当前货表单格 18 kg × 40 格，1255 kg 只作额外物理压力测试。依 HarborVoyage 中相同的姿态变换计算跳板船端，当前货物上限内最低 0.238546 m，最陡 8.679°。包含压力测试则最低 0.132652 m，最陡 12.002°，水平每 .07 m 非平面步进的高度差小于 .015 m。实际人物碰撞体、岸边遮挡、动画、边缘系泊与渲染仍需 Player 验证。

## 交接与复测

本地独立目录内先将环境变量 NUGET_PACKAGES 指向机器已有的 NuGet 目录，所有命令都在 weather-lab 运行。复建只读本地 NuGet 缓存。原始规则与新规则使用同一套 QA 输入，分开构建，输出目录每轮唯一。

~~~powershell
$env:NUGET_PACKAGES = Join-Path $env:USERPROFILE '.nuget/packages'
$env:DOTNET_CLI_HOME = Join-Path (Get-Location) 'dotnet-home'
dotnet restore qa/Weather.csproj --source $env:NUGET_PACKAGES
pwsh -NoProfile -File run.ps1 -Original -Label baseline
pwsh -NoProfile -File run.ps1 -Label integrated
python -B qa/compile.py
~~~

独立规则试验的 SQLite 重载以夹具保留的同一模型重新构造时钟，只验证种子、步数、船体、交易与登岸快照。合流须由存档所有者在新世界明确记录模型，旧档缺字段为 Legacy，非法值不回退。空档、首次建档未航行、存档迁移、交易写入、保存后重开都要保留模型。不能按种子或有无航行快照猜测。接入后的三岛实机、天气画面、存档模型号与操作验收不在这次结果内。

