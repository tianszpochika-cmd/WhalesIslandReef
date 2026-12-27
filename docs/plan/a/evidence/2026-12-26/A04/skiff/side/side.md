# A07-04　单侧收桨候选

2026-12-26 · 独立工程 side-lab · Blender 4.5.18 LTS 与 Unity 6000.0.80f1 D3D11

[左舷收回](unity-port-stowed-0.png) · [右桨入水](unity-port-stowed-9.png) · [右舷收回](unity-starboard-stowed-18.png) · [左桨复位](unity-starboard-stowed-27.png)

[姿态摘要](skiff-check.txt) · [全部 800 个动作样本](skiff-motion.csv) · [364 个单侧动作样本](side-sweep.csv) · [1,620 组几何扫掠](side-bvh.csv) · [三份脚本指纹](side-delta.csv)

## 变化和调用

- 相对冻结双桨版，游戏工程仅更换 SkiffRowPose.cs 的内容，保留其 meta、预制体、模型、材质和贴图。所有姿态只影响显示。未在该副本中改动场景、船体控制、泊位、推力、存档和碰撞逻辑。
- 保留 Bind(model, boat)、Restore()、Stow(boat) 和原四参数 Apply。新增 Apply(phaseRadians, leftStroke, rightStroke, stowPort, stowStarboard)。按小艇局部坐标区分，左舷为 −X，右舷为 +X。船长坐向艇尾，右手使用左舷桨。
- 双放时仍按原 ±20°，双收时两桨回到内舷。仅一侧收回时，另一侧摆幅上限改为 ±12°。被挡侧的手放开，空旷侧握住活动桨。动作相位为弧度，原 Idle 求值前 Restore、求值后 Apply。离艇或停用时 Restore 并 Stow。
- 靠帮状态由主线判断。建议按艇中线至少 1.58 m 预留活动侧的横向空间，并考虑动态转向和船身横倾。单侧划桨只缩小前后行程，无法在横向狭窄的两艘船中间展开。被挡侧动作归零，另一侧依照自身输入，不把被挡侧的转向输入投射到反侧。若双方均无净空，主线仍需决定如何处理推力。
- 收桨与展开是离散切换，不包含抽出桨架到放回舷内的过渡动画。静态几何检测只校验已收纳与实际划桨姿态，不保证过渡期间或动态障碍物接触安全。

## 检查

- 首次扩展测试发现验收器中的临时局部变量重名，改用独立的桨坐标变量后重新编译。Unity 新旧接口合计 800 样本，包含左右各自靠帮、逆向、单侧零输入、不同划幅以及远端倾斜艇根。最大握持点偏差 0.129 mm、踝点偏差 0.012 mm，最低腿部净距 16.81 mm。座板处仍保留约 3.4 mm 的衣料压合。
- 单侧 364 样本内，最大握持点偏差 0.097 mm，最低腿部净距 25.395 mm。收纳侧最外缘距中线 0.379015 m，留在 0.48 m 的船体半宽以内。展开侧最大 1.559664 m。满幅短划时握点沿纵向的行程约 0.1372 m，桨尖 Y 从 −0.1312 到 +0.0732 m。
- Blender 直接读取三个 FBX，通过两侧、九档划幅、每 4° 一次采样，合计 1,620 组。BVH 逐三角面检测未检出艇身与两桨或双桨之间的交叉。实际玩家靠帮、动态显示变化、船只漂移和碰撞裁决由主线另验。

## 复跑

以已有完整小艇预制体和船长的独立项目为输入。用单侧版 CheckSkiff.cs 临时放入副本的 Assets/Scripts/Gameplay，脚本受 UNITY_EDITOR 条件编译保护。根目录放置 .skiff-art 标记，使用 −executeMethod Whalebone.Gameplay.CheckSkiff.Run。若要重做几何检查，使用以下命令，输出 CSV 路径须未被占用。

~~~powershell
$blender = "$env:USERPROFILE\Tools\blender-4.5.18-windows-x64\blender.exe"
& $blender --background --factory-startup --python-exit-code 1 --python tools/asset-pipeline/check_skiff_side.py -- --models game/Assets/Art/Models/Ships --tools tools/asset-pipeline --report report/side-bvh.csv
~~~
