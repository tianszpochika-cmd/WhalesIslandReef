# A04-06.3　摊主与双港柜台

2026-12-26 · Blender 4.5.18 LTS、Unity 6000.0.80f1 D3D11 隔离编辑器样本

[正面](trader-front.png) · [近景](trader-portrait.png) · [侧面](trader-side.png) · [背面](trader-back.png) · [行走](trader-walk.png)

| 站位 | 原型 | 新商人 |
|---|---|---|
| 圣玛格丽特港正面 | [原柜前](town-old-counter.png) | [暖赭围裙](town-new-counter.png) |
| 镇市集整体 | [原](town-old-market.png) | [新](town-new-market.png) |
| 海湾村正面 | [原柜前](village-old-counter.png) | [绿松石围裙](village-new-counter.png) |
| 村集市整体 | [原](village-old-market.png) | [新](village-new-market.png) |

[镇近景](town-face.png) · [村近景](village-face.png) · [动作结果](trader-check.txt) · [逐帧记录](trader-motion.csv) · [柜前视线](trader-sight.csv) · [摊位与角色几何检测](final-stall.json) · [Blender 回导](trader.json)

## 资产及来源

项目原创成年本地商人外观。暖黄包头布、低发髻、耳环、珠链、卷袖亚麻衫、交叉背带、围裙、长裙、腰带零钱袋和鞋均由制作脚本生成。沿用 export_old_sailor.py 的曲面与动作检查工具，未复制旧人物可见几何。原 ph_crew_male.fbx、ph_sailor_clothing.asset 用于兼容现有 41 个绑定骨和动画，项目占位清单中登记为 Quaternius Man Animated。现有骨架和动作的具体发行授权仍需项目复核。没有下载新素材、字体、动作或外部贴图。造型为游戏美术设计，年代细节尚未考证。

| 文件，相对 game/Assets | GUID | 绑定 |
|---|---|---|
| Art/Models/Crew/crew_trader_v1.asset | adc0dbd82644b894995f30b4078caba0 | 22,865 个拆缝顶点，24,566 三角面 |
| Art/Materials/Harbor/crew_trader_v1_apron.mat | 5ed3c129b1264e14c830de1c05ec3865 | 槽 0，围裙及带子，镇默认暖赭 |
| Art/Materials/Harbor/crew_trader_v1_detail.mat | 84a9c7db81f7b4740b749afb95c9e8b3 | 槽 1，其他细节 |
| Art/Textures/Crew/crew_trader_v1_albedo.png | 08e98e989ad8f5244b5abe6e9e23f82f | 共享 2048² sRGB 图集 |
| Art/Textures/Crew/crew_trader_v1_portrait.png | d0a9e70b103f4f248aef53f582544505 | 镇默认配色的 512² 透明 Sprite |

[五对新增资源及 SHA-256](delta.csv) · [制作工具](tools.csv) · [外部中间文件指纹](blender-files.csv)。临时导入器移出后，628 份原始工程文件指纹不变。FBX 仅作外部骨架测试。town_preview_only.png 为镇默认围裙颜色的预览中间贴图，游戏应使用中性图集并按材质染色。

## 姿态和挂接

- 保留 StaffCounter 原有柜台引用。只在商人克隆 Human_Mesh 下建 TraderDisplay，局部零位、单位旋转和缩放。新 SkinnedMeshRenderer 复用原 bones、Hips、Animator 与片段，localBounds 中心 0，建议尺寸 (0.06, 0.10, 0.08)。在此克隆禁用原渲染器。不要改动原水手、船长或另一商人实例。
- 根站位保持相对柜台 (0, 0.001962, 0.08)，局部旋转 Y 180°。按原待机片段长度的 82% 和 90% 拍摄，分别对应镇、村。镇材质默认颜色为 (0.79, 0.305, 0.175)，村使用 MaterialPropertyBlock 对新渲染器仅在槽 0 设置 _BaseColor 为 (0.168, 0.569, 0.545)。金属配件、皮肤、上衣和裙子不换色。两港共用同一身形和脸，头像是镇版。
- Blender 在原始 FBX 的两组网格间测量。按柜台内原站位逐帧将新蒙皮与摊位构件做 BVH 三角面相交检测。241 帧待机均未检出交叉。角色自遮挡和极端动作另测。含待机抽样、完整走路与跑步的 49 帧 FBX 往返，顶点最大误差约 2.60 微米。
- Unity 在真实柜台挂临时克隆。每个市场各 282 帧，共 564 个动作样本。待机双鞋底相对参考面最大高差 4.334 mm，BakeMesh 与独立骨骼加权的最差位置偏差 0.18563 mm。行走与跑步仅作骨架压力检查，未把商人设为巡游人物。长裙无布料物理，迈大步时褶皱需要另行打磨。
- 眼位为角色设计面片的左右中心。顾客在局部 X 为 −1.24、−0.62、0、0.62、1.24 m，正前方深度 1.17、1.72、2.27 m，高 1.40 m。先用已知柜面 0.895 m 校准摊位细网格射线，再逐待机帧检查。各港 7,230 条射线均未被棚布、招牌、秤或货物挡住。此检查衡量摊位本身遮挡；棚下脸部偏暗，真实夜间和 UI 叠加后另验。
- 角色不额外占用实体碰撞。编辑器过程中不进入 Play，拍摄调整不保存，未写入玩家存档。回退时禁用新显示节点并恢复旧商人克隆的渲染器。

## 重建

使用独立副本的 Assets、Packages、ProjectSettings，保留已有三岛、两柜台、首个通用角色及 export_old_sailor.py。输出目录 model/release 必须为空。已有新成品时只需执行 CheckTrader.Run 验收。

~~~powershell
$blender = "$env:USERPROFILE\Tools\blender-4.5.18-windows-x64\blender.exe"
$unity = "C:\Program Files\Unity 6000.0.80f1\Editor\Unity.exe"
& $blender --background --factory-startup --python-exit-code 1 --python tools/asset-pipeline/export_trader.py -- --source game/Assets/Art/Placeholder/Models/Crew/ph_crew_male.fbx --directory model/release --preview
if ($LASTEXITCODE -ne 0) { throw "Character build failed" }
& $blender --background --factory-startup --python-exit-code 1 --python tools/asset-pipeline/check_trader_stall.py -- --candidate model/release/crew_trader_v1.fbx --game game --report report/final-stall.json
if ($LASTEXITCODE -ne 0) { throw "Stall checks failed" }
Copy-Item -LiteralPath model/release/crew_trader_v1_albedo.png,model/release/crew_trader_v1_portrait.png -Destination game/Assets/Art/Textures/Crew/
Copy-Item -LiteralPath tools/asset-pipeline/ImportTrader.cs,tools/asset-pipeline/CheckTrader.cs -Destination game/Assets/Editor/
Set-Content -LiteralPath .trader-lab -Value "A04-06.3"
$project = Join-Path $PWD "game"
foreach ($method in "ImportTrader.Build","CheckTrader.Run") {
    $job = Start-Process -FilePath $unity -ArgumentList @("-batchmode","-projectPath",$project,"-force-d3d11","-executeMethod",$method,"-quit","-logFile",(Join-Path $PWD "$method.log")) -Wait -PassThru -WindowStyle Hidden
    if ($job.ExitCode -ne 0) { throw "$method failed" }
}
~~~
