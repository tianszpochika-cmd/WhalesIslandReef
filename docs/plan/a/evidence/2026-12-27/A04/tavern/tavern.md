# A07-09　贸易镇酒馆与招募点

2026 年 12 月 27 日。Blender 4.5.18 LTS 回导，Unity 6000.0.80f1 D3D11 编辑器独立副本验收。没有修改主仓场景、真实存档和运行时系统。照片中店员与迎宾是现场模型的临时预览，游戏输入、正式签约、NPC 台词和存档仍由集成测试核验。

| 场景 | 白天 12:30 | 夜间 00:48 |
|---|---|---|
| 门前全景 | [屋顶与浮雕招牌](day-angle.png) | [夜间入口](night-angle.png) |
| 正门 | [白天](day-house.png) | [夜间](night-house.png) |
| 门廊 | [白天](day-entrance.png) | [夜间](night-entrance.png) |
| 室内 | [白天](day-interior.png) | [夜间](night-interior.png) |
| 业主和吧台 | [白天](day-counter.png) | [夜间](night-counter.png) |

## 形制与来源

外廊、青色窗扇、墙板木架、石基、四级台阶、双坡屋顶、酒杯浮雕招牌、圆桌和带靠背座椅、木桶、瓶架、杯具、灯笼与账本由本次 Blender 脚本构造。建筑合并为一个可见网格，沿用既有港口仓屋的纹理图集和材质。外壳尺寸及服饰为航海游戏的设计值，尚未完成历史考证。

业主采用现有 crew_trader_v1 蒙皮、原 41 骨和待机姿态，围裙所在材质槽 0 沿用 crew_trader_v1_apron，通过独立属性块设为 (0.13, 0.34, 0.55)。槽 1 使用另制的 crew_tavern_keeper_v1_detail.mat 和 crew_tavern_keeper_v1_albedo.png。迎宾预览使用一般船员临时形象，棕色上衣。两位人物不占船员名额，已有站位胶囊，无需再叠第二个碰撞体。既有角色骨架和动作的发行来源仍需连同原资产复核。此轮未采购或下载新素材。

[四份运行资产及四个 meta](delta.csv) · [三个制备与复查脚本](tools.csv) · [已有工具依赖](helpers.csv) · [回导记录](roundtrip.json)

- FBX 回读后为 34,072 个三角形、20,328 个建模顶点，网格流形与面积检查通过，未发现退化 UV。UV 位于 0.00390625 到 0.99609375。重复生成的结构测量和店员图集哈希相同。门洞按宽 2.26 米、高约 2.7 米检查 7,128 条射线。
- 建筑占用按既有沙地碰撞面测得，范围可见 [场地测量](survey.txt)。屋根置于 TownIsland 下，世界坐标 (6, 3.41, −18.2)，绕 Y 轴转 142°。本场景下局部坐标为 (6, 3.41, −21.65)。酒馆模型和脚下碰撞使用同一米制。
- 只将 Walkable 下 Floor 和 Step1 至 Step4 五块 BoxCollider 加入原行走面，Barriers 拼成其他实体阻挡。Anchors/Door 在局部 (0, 0, −1.76)，BarService 在 (0, 0, 0.12)，Bartender 在 (0, 0, 1.91)，Greeter 在 (−1.85, 0, −2.335)。业主和迎宾朝局部 −Z。SeatLeft 与 SeatRight 是椅面中心，高 0.46 米。吧台顶高 1.04 米。
- 玩家从柜台客位 (0.40, −4.85) 或栈桥登陆点出发，按世界平面 XZ 经 (0.5, −10.85)、(2.86, −14.18)、(3.199, −14.615)，穿过门廊至吧台 (6.074, −18.295)。首阶顶面高 2.73 米，其后 2.90、3.07、3.24，门内 3.41 米。建议验收顾客有地面支撑、距柜台局部 X 在 ±1.12 米内、Z 为 −0.69 至 0.55 米、高差不超过 0.20 米，视线目标用吧台上方的 (0, 1.44, 1.51)，避免误撞业主自己的胶囊。
- 使用实际 HarborWalker.TryStep，在编辑器中逐步探测两条往返路径、17 列台阶上下与 85 个柜前位置。共 [5,899 个落脚点](walk.csv)，最大单步高度变化 0.22303 米，85 条服务视线均无阻挡。墙壁、柜台、桌子和站位共 10 个不能通行的反例全部拒绝，详见 [数值摘要](walk.txt)。本检查没有向键盘注入事件，没有验证玩家自动寻路或在服务点的存档重读。

## 场地和照明

- 首轮左前方远摄受到树冠遮挡。另一棵棕榈有 40 个叶片顶点进入门口走廊。最终预览仅在内存副本移动这棵树，由原点 (0, 2.278844, −16) 移至 (−2.139824, 2.040926, −17.07232)，保留原入沙 3 厘米的偏移，角度和尺寸不变。对照 [移动前](palm-before.png) 与 [移动后](day-angle.png)。复查 [19 株在场棕榈](palms.csv) 共 905,236 个渲染顶点，覆盖的门口与室内空间中未见顶点残留。此项为区域采样，未做逐三角面穿插检验。
- 预制件的三盏实时点灯默认关闭。脚本在独立场景中按 WeatherClock 的种子 68 分别采第 11250 与 42000 物理步。为减少夜间檐下过曝并补足白天深处亮度，最终拍摄中按 SignLamp、BarLamp、TableLamp 顺序，白天强度 0.25、0.62、0.42，夜间 1.05、1.65、1.25。正式运行时由表现层读取昼夜变化。远处岛组停用时不用单独照明。日夜图为固定机位的独立测量，不代表实际 GPU 帧时。

## 复验与版本保护

在仓库外新建含 .tavern-lab 标志的独立工程副本，保留 game/Assets、game/Packages、game/ProjectSettings 和 tools/asset-pipeline 下列出的脚本。仅在没有酒馆的预备场景中重建。成品副本只需放入两份临时编辑器检查工具并执行最后一项，不要把检查器带入玩家构建。已存在运行资产时不要覆盖同名原件。FBX 含生成器环境元数据，实物交付以本次清单、原 meta 和预制件引用为准。

~~~powershell
$blender = "$env:USERPROFILE\Tools\blender-4.5.18-windows-x64\blender.exe"
$unity = "C:\Program Files\Unity 6000.0.80f1\Editor\Unity.exe"
& $blender --background --factory-startup --python-exit-code 1 --python tools/asset-pipeline/export_tavern.py -- --directory model/new
if ($LASTEXITCODE -ne 0) { throw "Blender failed" }
Copy-Item -LiteralPath model/new/house_port_tavern_v1.fbx -Destination game/Assets/Art/Models/Island/
Copy-Item -LiteralPath model/new/crew_tavern_keeper_v1_albedo.png -Destination game/Assets/Art/Textures/Crew/
Copy-Item -LiteralPath tools/asset-pipeline/ImportTavern.cs,tools/asset-pipeline/CheckTavern.cs -Destination game/Assets/Editor/
Set-Content -LiteralPath .tavern-lab -Value "A07-09"
$project = Join-Path $PWD "game"
foreach ($method in "ImportTavern.Inspect","ImportTavern.Build","CheckTavern.Run") {
    $job = Start-Process -FilePath $unity -ArgumentList @("-batchmode","-projectPath",$project,"-force-d3d11","-executeMethod",$method,"-quit","-logFile",(Join-Path $PWD "$method.log")) -WindowStyle Hidden -Wait -PassThru
    if ($job.ExitCode -ne 0) { throw "$method failed" }
}
~~~

中断前的临时检查器为空，已重建并在副本复跑。Unity 编辑器自动改写过临时工程的 ph_linen、ph_trousers 和一份 ShaderGraph 设置。移出临时编辑器工具后恢复三份原件并按清单核对，669 个基线文件字节不变。交付仅包含四份运行资源、对应 meta、三份工具和验收记录。
