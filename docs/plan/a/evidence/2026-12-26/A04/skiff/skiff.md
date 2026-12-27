# A07-04　单人木划艇与船长双桨试样

2026-12-26 · Blender 4.5.18 LTS、Unity 6000.0.80f1 D3D11 · 独立空场景

[离水外观](skiff-dry.png) · [舱内构造](skiff-thwart.png) · [桨叶入水](skiff-row.png) · [舷内收纳](skiff-stowed.png)

[船长握桨](unity-row-9.png) · [手与桨架](unity-seat.png) · [入水前](unity-row-0.png) · [回桨](unity-row-27.png) · [侧视](unity-side-9.png) · [收桨坐姿](unity-stowed-crewed.png) · [空艇](unity-stowed.png)

[Blender 回导](skiff.json) · [桨位扫掠](sweep.json) · [Unity 姿态汇总](skiff-check.txt) · [436 组数据](skiff-motion.csv) · [游戏文件](delta.csv) · [制作工具](tools.csv)

## 造型与来源

本轮独立建制。舷侧为沿龙骨弯曲的搭接木板，内有肋骨、防潮底衬、脚板、踏脚木和横座。另有双叉桨架、艏艉系缆桩、卷绳、铜钉、沥青接缝及青漆磨损。木纹按构件长轴铺设。船体和两支桨各一个独立 FBX，共用一张 2048² 的 sRGB 底色图集和一份 URP/Lit 材质，非金属、平滑度 0.255。船体 12,090 三角面，双桨各 792，共 13,674 个。无外部模型、图像或付费素材。具体船型、年代和用材为设计样板，未做史实复原或航海工程安全评估。

坐姿验证使用项目已有船长网格与旧占位骨架，后者的授权继续按角色资产清单复核。船长、海面、相机、灯光和检查脚本都不在划艇 Prefab 中。船体各构件独立闭合，接头处允许交叠，不宜直接作为浮力体、排水体或 MeshCollider。导航和避障仍由海图与船体系统负责。

## 位置与调用

根为 Assets/Prefabs/Ships/ship_skiff_v1.prefab，GUID 76935efb236475849be8b015c2e8a037，根 fileID 8934057306859501469。米制中心水线原点，Unity +Z 船艏，+X 右舷。长 2.16 m、宽 0.96 m，局部 Y 从 −0.16 到 +0.373 m。静水面为局部 Y = 0。中部舷缘踏面 Y = 0.25 m。静态外廓尺寸已与 SkiffWater 半长、半宽和 SkiffSession 吃水核对。

| 直接子节点 | 小艇局部坐标 (X, Y, Z)，米 | 用途 |
|---|---|---|
| Hull | (0, 0, 0) | 实际外观 |
| Seat | (0, 0.205, 0.275) | 横座表面 |
| Hip | (0, 0.402, 0.2865) | 船长骨盆 |
| LeftFoot / RightFoot | (±0.12, 0.09182, −0.458) | 踝部，角色面艇尾，左脚在右舷 |
| PortPin / StarboardPin | (∓0.47, 0.33, −0.06) | 桨架铰点 |
| PortOar / StarboardOar | 工作时对齐各自 Pin | 独立桨柄与叶片 |
| 两支桨的收纳位 | (∓0.307, 0.31, −0.396) | 收在舷内，桨叶向艇首 |

- 使用 SkiffRowPose.Bind(model, boat)，其中 model 是原船长克隆，父物体 PlayerSpawn 位于艇根下，局部位置为零、旋转为单位。保持原模型缩放 0.3327396。原 41 骨蒙皮只在表现层临时覆盖。服装显示器建议用 Hips 空间 localBounds 中心 0、尺寸 (0.06, 0.10, 0.10)，给坐姿前伸的小腿留余量。
- 每步先 Restore，执行原 Idle 求值，再 Apply(phaseRadians, leftStroke, rightStroke, stowed)。相位单调增加，0 到 2π 为一周期。左右为左舷及右舷，各自取 −1 到 1，反号倒划，零为停桨。船长朝 −Z，左手握右舷桨。暂无换乘过程动画。离艇或停用时 Restore，空艇使用 SkiffRowPose.Stow(boat)。
- 每支桨以 s 表示舷侧，左舷 −1、右舷 +1。柄位位于局部 X = −s × 0.349。全幅摆角 ±20°，下压 13.4°–24.6°。预制体默认收桨，收桨坐姿双手搭近腿部。收纳和展开为直接切换，调用方应在贴岸或靠母船前切入收纳，待周围净空足够后恢复展开。外摆半宽最保守值 1.578 m，收纳半宽约 0.379 m。艇壳的导航半宽 0.48 m 不涵盖展开的双桨。

## 验收范围

- 首次斜视发现平面水从舱边露出，极端下压时裹皮段碰到桨架。补齐底衬且调低桨架横托后，回导主体上方 2,201 个静水覆盖射线、44 个横座与脚板落点通过。单桨摆角 −30° 到 +30° 共 21 档，各 7 个下压角，加抽出收纳位合计 148 组，逐三角面检查，桨和船体、两桨之间均未检出交叉。该结果不覆盖收桨过程中人为插值的中间形态或大浪。
- Unity 首次检查撞到同名动画预览资源，已改用全名 Human Armature|Idle。最初只测骨盆会漏掉大腿后侧压板，最终将横座由 0.265 m 降为 0.205 m，重标髋踝，保持船体边界与现有 Prefab GUID 和根 ID 不变。
- 用实际船长、双桨、原关节长度和 24 fps 动作图做 436 组测试。包含正划、倒划、单桨、原地反向、半幅、不同左右幅度、停桨和收纳，部分样本使用 (650, 0.02, 340) 及俯仰、偏航、侧倾。握柄锚点最大误差 0.129 mm，踝点最大误差 0.012 mm。鞋底 Y = 0.024983–0.025015 m。大腿接触区保留约 3.4 mm 的衣物压合。桨杆到非手部采样顶点的保守估算最小间距 16.81 mm。未计算逐指皮肤或衣料的连续接触。
- 本轮仅验视觉和动作，不进入实际开局、存读档、交易或操船逻辑。未验证波浪穿舱、靠泊动态、防止岸边桨叶穿插、实际输入时序与上岸切换。回退需先解除主线对新姿态和 Prefab 的使用。没有直接修改现有三岛场景。

## 复跑

使用包含船长资源的独立工程副本，复制游戏 Assets、Packages 和 ProjectSettings，保留 SkiffRowPose.cs 和三个外部工具。只在尚无同名 Prefab 和材质的新目录执行导入。已有成品时仅调 CheckSkiff.Run。

~~~powershell
$blender = "$env:USERPROFILE\Tools\blender-4.5.18-windows-x64\blender.exe"
$unity = "C:\Program Files\Unity 6000.0.80f1\Editor\Unity.exe"
& $blender --background --factory-startup --python-exit-code 1 --python tools/asset-pipeline/export_skiff.py -- --directory model/final --preview
if ($LASTEXITCODE -ne 0) { throw "Blender failed" }
Copy-Item -Path model/final/ship_skiff*.fbx -Destination game/Assets/Art/Models/Ships/
Copy-Item -LiteralPath model/final/ship_skiff_v1_albedo.png -Destination game/Assets/Art/Textures/Ships/
Copy-Item -LiteralPath tools/asset-pipeline/ImportSkiff.cs -Destination game/Assets/Editor/
Copy-Item -LiteralPath tools/asset-pipeline/CheckSkiff.cs -Destination game/Assets/Scripts/Gameplay/
Set-Content -LiteralPath .skiff-art -Value "A07-04"
$project = Join-Path $PWD "game"
foreach ($method in "ImportSkiff.Build","Whalebone.Gameplay.CheckSkiff.Run") {
    $job = Start-Process -FilePath $unity -ArgumentList @("-batchmode","-projectPath",$project,"-force-d3d11","-executeMethod",$method,"-quit","-logFile",(Join-Path $PWD "$method.log")) -Wait -PassThru -WindowStyle Hidden
    if ($job.ExitCode -ne 0) { throw "$method failed" }
}
~~~
