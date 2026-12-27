# A04-06.1　老水手外观与原骨架兼容样板

2026-12-26 · Blender 4.5.18 LTS，Unity 6000.0.80f1 独立编辑器副本，D3D11 手动 Playables

[正面](sailor-front.png) · [侧面](sailor-side.png) · [背面](sailor-back.png) · [脸部](sailor-portrait.png) · [行走](sailor-walk.png)

| 同一机位与动作 | 既有角色 | 候选网格 |
|---|---|---|
| Unity 待机第 96 帧，面部 | [原面部](old-face.png) | [新面部](new-face.png) |
| Unity 待机第 96 帧，全身 | [原全身](old-front.png) | [新全身](new-front.png) |
| Unity 行走第 4 帧 | [原姿态](old-walk-4.png) | [新姿态](new-walk-4.png) |
| Unity 行走第 9 帧 | [原姿态](old-walk-9.png) | [新姿态](new-walk-9.png) |
| Unity 行走第 16 帧 | [原姿态](old-walk-16.png) | [新姿态](new-walk-16.png) |

[Unity 逐帧数据](playables.csv) · [Unity 摘要](unity-sailor.txt) · [Blender 回导](sailor.json) · [头像边距与捕获检查](pixels.txt) · [引擎资产指纹](delta.csv) · [制作脚本指纹](tools.csv) · [Blender 产物指纹](blender-files.csv)

## 制作和来源

本轮为老水手独立绘制网格和程序图集，包含眉弓、眼睑、虹膜、鼻翼、风霜纹、灰白须发、耳环、蓝绿色系头巾、旧亚麻衬衣、腰巾、皮带铜扣、随身小袋、补缀长裤、皮靴和手指。人物设定为游戏中的创作，衣饰和年代细节有待考据。未下载外部模型、图片或动作。

兼容性检查使用本项目原 ph_crew_male.fbx、ph_sailor_clothing.asset 及游戏既有 Idle、Walk、Run 片段。项目占位清单记录 Quaternius Man Animated 与 CC0 来源，具体资源的发行授权仍需项目复核。原人物只作为标尺、骨架和动作输入，未把其身体网格并入新网格。Blender 独立 FBX 保留测试骨架、不含动作。Unity 交付采用新网格 asset 与原绑定矩阵，不再引入一套游戏人物骨架或额外动画。使用既有动作与绑定信息仍有原素材来源依赖。

## 接入

| 资源 | GUID | 用途 |
|---|---|---|
| Art/Models/Crew/crew_old_sailor_v1.asset | 03cec84a742b6ad42808db4da5a3d2c5 | 21,460 个分缝顶点，21,894 个三角形，41 个 bindpose |
| Art/Materials/Harbor/crew_old_sailor_v1_linen.mat | 791658188fef86448980e4ea2d5a14fa | 0 号槽，衬衫及其织物，2,692 三角形 |
| Art/Materials/Harbor/crew_old_sailor_v1_detail.mat | 9ba45d3552fa51f4a83fe0a3a1f402eb | 1 号槽，肤发及其余细节，19,202 三角形 |
| Art/Textures/Crew/crew_old_sailor_v1_albedo.png | 6fa10407256db124ca1d2ac3e4f554a2 | 2048²、sRGB、带 Mipmap 的共享底色 |
| Art/Textures/Crew/crew_old_sailor_v1_portrait.png | 8baf8d77fffedfb47a5ca82b583018d7 | 512² 透明单图 Sprite，RGBA，左右与头顶各 26 px 留白 |

- 先按原逻辑完成其他人物克隆。再在老水手原 Human_Mesh 下新建 VeteranDisplay，局部零位、旋转单位、缩放一，使用独立 SkinnedMeshRenderer，共享原 41 个 bones、rootBone = Hips、Animator 与动作。只在该子节点绑定新网格及上述两槽材质，随后关闭原渲染器。原动作控制器和引用不改名。建议 localBounds 为中心零、尺寸 (0.06, 0.10, 0.08)，验收样本启用了 updateWhenOffscreen。
- 保持旧角色根缩放 0.3327396。老水手相对甲板的原高度补偿为 0.0019621 m。测试在参考平面上测脚底，未移动人物或重写动画关键帧修正读数。原骨架有独立拇指与一条其余手指关节链。新模型形成五指，后四指共用同一条屈曲链。手部不增加骨头。
- 中间 JSON 通过 Blender 本地坐标 (−x, y, z) × 0.01 提交绑定顶点，同时反转绕序。旧 Unity 网格的 41 个逆绑定头点与变换后骨架最大差 2.15 × 10⁻⁷ 个网格局部单位。导入器按名称映射骨权重，再使用原网格的 bindposes。请勿直接将中间 FBX 的局部顶点作为原渲染器顶点。
- 清理临时编译文件、复原 Unity 自动改写的已有材质和工程设置后，游戏目录仅新增五份资源及其 meta 和两个文件夹 meta。核对了 266 个 GUID，无重复。原 InitialHarbor、角色、脚本和 Prefab 字节未变。若需回退，停止创建新显示节点并恢复原渲染器即可。

## 实测与局限

1. 首版近景发现眼白过多、胡须分缝与头巾条纹断裂，已修整眼球前片、眼睑、须根、头巾、袖口、腰带和鞋口。头像来自同一回导模型的待机第 97 帧（Blender 从 1 开始），正交相机约 12° 偏角，使用透明背景。alpha 范围 0–255。
2. Blender 清场后创建新网格，导出 FBX 并回读，检查 48 根骨链（含 7 个末端节点）、两槽、三角数量及 UV。47 帧回导前后顶点最大偏差 0.00000261 m。
3. 初次 Unity 测量曾把 BakeMesh(false) 顶点再次乘以整体缩放。现按烘焙帧仅加旋转与位移，以每顶点所有权重乘骨骼矩阵复算。另一处初版问题是在单一绘制帧频繁替换不同缓冲布局的网格，产生 vertex stride 错误和空白图。改为两个独立角色对照，候选在原动作图启动后新增 VeteranDisplay，原渲染器保持关闭。最终 10 张新旧同机位图均有效，未复现此错误。
4. 24 fps 逐帧采样 Idle 241 帧、Walk 25 帧、Run 16 帧。新旧八个锚点（髋、头、双手、双脚、双脚趾）矩阵最大差 0。BakeMesh 与独立骨骼加权最大误差 0.000000666 m。Idle 双鞋底最大绝对误差 4.362 mm，头顶高度 1.750–1.756 m。Walk 最低鞋底范围 −3.662 至 +2.319 mm。Run 最低鞋底范围 −6.387 至 +80.665 mm，包含腾空。三段新旧最低鞋底最大差分别为 1.402、4.072、5.687 mm。
5. 这些检查覆盖同一骨架的动画兼容与静态合成图。远距眼周细纹有高频锯齿，握拳时手腕拼接和手指形变仍可改进。尚未验证扶舵、火把握持、口型、长期滑步、航行中甲板触地与实机帧时。其他人物仍用原网格。

## 复跑

仅在独立副本运行。复制三岛版 game/Assets、Packages 和 ProjectSettings，保留工程已有骨架和动作。将三个制作工具放入 tools/asset-pipeline。以下路径以隔离工程根为基准。新生成 FBX 及 JSON 位于 model/final。Blender 输出目录必须为空。若已有导入后的成品，跳过生成和导入，直接调用 CheckOldSailor.Verify。

~~~powershell
$blender = "$env:USERPROFILE\Tools\blender-4.5.18-windows-x64\blender.exe"
$unity = "C:\Program Files\Unity 6000.0.80f1\Editor\Unity.exe"
& $blender --background --factory-startup --python-exit-code 1 --python tools/asset-pipeline/export_old_sailor.py -- --source game/Assets/Art/Placeholder/Models/Crew/ph_crew_male.fbx --directory model/final --preview
if ($LASTEXITCODE -ne 0) { throw "Blender failed" }
New-Item -ItemType Directory -Force -Path game/Assets/Art/Models/Crew,game/Assets/Art/Textures/Crew
Copy-Item -LiteralPath model/final/crew_old_sailor_v1_albedo.png,model/final/crew_old_sailor_v1_portrait.png -Destination game/Assets/Art/Textures/Crew/
Copy-Item -LiteralPath tools/asset-pipeline/ImportOldSailor.cs,tools/asset-pipeline/CheckOldSailor.cs -Destination game/Assets/Editor/
Set-Content -LiteralPath .sailor-lab -Value "A04-06.1"
$project = Join-Path $PWD "game"
foreach ($method in "ImportOldSailor.Build","CheckOldSailor.Verify") {
    $job = Start-Process -FilePath $unity -ArgumentList @("-batchmode","-projectPath",$project,"-force-d3d11","-executeMethod",$method,"-quit","-logFile",(Join-Path $PWD "$method.log")) -Wait -PassThru -WindowStyle Hidden
    if ($job.ExitCode -ne 0) { throw "$method failed" }
}
~~~
