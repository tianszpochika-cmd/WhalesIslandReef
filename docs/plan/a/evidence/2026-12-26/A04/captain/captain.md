# A04-06.2　船长外观与原骨架对照

2026-12-26 · Blender 4.5.18 LTS 与 Unity 6000.0.80f1 D3D11 独立编辑器检查

[Blender 正面](captain-front.png) · [背面](captain-back.png) · [侧面](captain-side.png) · [面部](captain-portrait.png) · [行走](captain-walk.png)

| Unity 同机位 | 原船长克隆 | 新网格 |
|---|---|---|
| 背面 | [原](old-back.png) | [新](new-back.png) |
| 正面 | [原](old-front.png) | [新](new-front.png) |
| 近景 | [原](old-face.png) | [新](new-face.png) |
| 行走第 4 帧 | [原](old-walk-4.png) | [新](new-walk-4.png) |
| 行走第 16 帧 | [原](old-walk-16.png) | [新](new-walk-16.png) |
| 火把挂点 | [腕部](captain-grip.png) | [掌心候选](palm/captain-grip.png) |
| 跑步第 5 帧 | [腕部](captain-run-close.png) | [掌心候选](palm/captain-run-close.png) |

[原挂点测量](captain-check.txt) · [原逐帧](captain-motion.csv) · [掌心候选测量](palm/captain-check.txt) · [掌心逐帧](palm/captain-motion.csv) · [回导](captain.json) · [图像复核](compare.txt) · [引擎交付](delta.csv) · [源工具](tools.csv) · [外部产物](blender-files.csv)

## 来源与接入

本轮独立建制的成年船长。深海蓝短外套、后肩防磨布、斜挎带、铜扣、束袖、姜红腰巾、腰袋、皮靴、深色卷发、发绳、短髭与下颌须均以自制几何和 2048² 程序图集表现。与既有老水手共用建模工具的截面、加权和校验方法。服装为题材造型，具体年代与地方细节尚未考证。没有下载外部模型、动作、图像或新依赖。

使用现有 ph_crew_male.fbx 检查骨架和动作，ph_sailor_clothing.asset 用于核对绑定矩阵。既有资料记为 Quaternius Man Animated，项目发行前需继续复核来源及授权。独立 FBX 仅作工具回导，保留校验用骨架，不含动作。游戏只接入原创 mesh、两份材质和两张图及各自 meta，不新增 FBX 或重复骨架。五对资产哈希见 delta.csv。

| 路径，相对 game/Assets | GUID | 用途 |
|---|---|---|
| Art/Models/Crew/crew_captain_v1.asset | e248deb932d54ea40bdd5d687baabbce | 29,922 个分缝顶点、29,294 三角形 |
| Art/Materials/Harbor/crew_captain_v1_coat.mat | d8bfa04279fc5de42ad8030f145daf6b | 槽 0，外套 4,096 三角形 |
| Art/Materials/Harbor/crew_captain_v1_detail.mat | c355b5f64c27a0d4ab62840ed60b0708 | 槽 1，其余 25,198 三角形 |
| Art/Textures/Crew/crew_captain_v1_albedo.png | 0f94d1dc7630ff04995c52eb5b12f8ac | 2048² sRGB 共用底色 |
| Art/Textures/Crew/crew_captain_v1_portrait.png | b64eca05a670c0048b7f5fec5890b8e9 | 512² RGBA 透明 Sprite，左右和上边各 26 px |

- 船长原型克隆完成后，在克隆的 Human_Mesh 下增加 CaptainDisplay，位置与旋转归零，局部缩放设 1，使用独立 SkinnedMeshRenderer 并共享原 41 个 bones、rootBone Hips 和 Animator。绑定以上两槽，不复制旧原型上衣染色属性块，停用克隆的原渲染器。其他角色与原模型不改。Hips 空间 localBounds 建议中心 0、尺寸 (0.06, 0.10, 0.08)。
- Blender 47 帧 FBX 前后最大顶点误差约 2.61 μm。Unity 中两份临时角色播放相同 24 fps 原片段，共 282 帧，八个骨变换矩阵最大漂移 0。BakeMesh 与逐顶点加权最大差小于 0.000001 m。双鞋待机最大绝对高差 4.176 mm，足底参考平面已计入 1.962 mm 的原根偏移。待机最高点 1.757–1.764 m，行走最低鞋底 −3.322 至 +2.433 mm，跑步含腾空帧。
- 新人物外观没有增加碰撞体。三岛桥面至市场或营地往返采用原脚底范围和角色胶囊采样 874 点，均有支撑且无阻挡。未检查所有动态门、波浪和跳板的运行期接触。
- 第一次检查工具中 Avatar 与引擎同名类型冲突，已限定为 ImportCaptain.Avatar。另发现一帧内人工跳播多次导致直接渲染姿势迟于实际骨骼。最终检查只在临时对象设置 forceMatrixRecalculationPerRender，分别拍下高频跳播的直接渲染和独立烘焙。两张握持图和两张跑步图的同机位平均通道差均小于 0.001/255。
- 火把沿用 CampEffects 的 MeshFor、贴图着色器和原杆方向。基线为 RightHand 腕部挂点。保守半径 23 mm 的握杆段和 50 mm 的包扎段与身体顶点比对，跑步第 5 帧髋部边距 −6.106 mm。候选以 RightHandIndex1 和 RightHandThumb1 的 0.65 / 0.35 插值，再沿玩家右、前各移 30 mm。其余身体最小估算净距 +47.138 mm，右前臂 +23.096 mm。各帧至少一个手部顶点距握杆中心线不超过 9.584 mm。该指标只评估静态包络与锚点，未模拟动态火舌和逐三角面碰撞。原动作手指不会自动闭合，握持收拢另测。

## 复跑

在新空白隔离目录内复制 game/Assets、game/Packages、game/ProjectSettings，使用尚无这五份船长资源的三岛基线。保留工具目录既有 export_old_sailor.py，和本次三份脚本放在一起。Blender 输出路径 model/candidate 须为空。若已经安装成品，仅运行 CheckCaptain.Run 或 CheckCaptain.RunPalm。检查在编辑器模式下进行，不进入默认开局、交易或存档。

~~~powershell
$blender = "$env:USERPROFILE\Tools\blender-4.5.18-windows-x64\blender.exe"
$unity = "C:\Program Files\Unity 6000.0.80f1\Editor\Unity.exe"
& $blender --background --factory-startup --python-exit-code 1 --python tools/asset-pipeline/export_captain.py -- --source game/Assets/Art/Placeholder/Models/Crew/ph_crew_male.fbx --directory model/candidate --preview
if ($LASTEXITCODE -ne 0) { throw "Blender failed" }
Copy-Item -LiteralPath model/candidate/crew_captain_v1_albedo.png,model/candidate/crew_captain_v1_portrait.png -Destination game/Assets/Art/Textures/Crew/
Copy-Item -LiteralPath tools/asset-pipeline/ImportCaptain.cs,tools/asset-pipeline/CheckCaptain.cs -Destination game/Assets/Editor/
Set-Content -LiteralPath .captain-lab -Value "A04-06.2"
$project = Join-Path $PWD "game"
foreach ($method in "ImportCaptain.Build","CheckCaptain.Run","CheckCaptain.RunPalm") {
    $job = Start-Process -FilePath $unity -ArgumentList @("-batchmode","-projectPath",$project,"-force-d3d11","-executeMethod",$method,"-quit","-logFile",(Join-Path $PWD "$method.log")) -Wait -PassThru -WindowStyle Hidden
    if ($job.ExitCode -ne 0) { throw "$method failed" }
}
~~~
