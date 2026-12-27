# A07-05　礁心岛补给点与营火位置

2026-12-26 · Blender 4.5.18 LTS、Unity 6000.0.80f1 隔离副本静态验收

[补给齐全](forage-full.png) · [同机位取完三类资源](forage-empty.png) · [步行机位](forage-walk.png) · [从海岸看过来](forage-trail.png) · [渗泉](forage-spring.png) · [果丛](forage-fruit.png) · [未点火石圈](forage-firepit.png)

[Blender 回导图](forage-angle.png) · [回导数据](forage.json) · [Unity 实测](forage-check.txt) · [游戏文件差量](delta.csv) · [工具指纹](tools.csv)

## 接入位置

沿用 ReefIsland/ReefGatherPoint，世界坐标 (255.9, 0.628132, 446.4)。组合实例为该锚点的直接子节点 ForageSet，以下分件均可由此获取。独立组件没有自动启动脚本、计时器或库存逻辑。运行时在资源结算后分别更新可见性。

| 节点 | 世界坐标，米 | 用途 |
|---|---|---|
| SpringRocks | (257.30, 0.732101, 445.24) | 保留石床、苔藓、岩缝和蕨类，带胶囊碰撞 |
| SpringWater | 同上 | 水面、涌流、水花与涟漪，可隐藏 |
| FruitTree | (254.58, 0.704851, 445.47) | 低矮果树、枝叶和未熟青果，带胶囊碰撞 |
| RipeFruit | 同上 | 成熟果与果梗，可隐藏 |
| DryBranches | (257.02, 0.651468, 446.93) | 可隐藏枝堆，关闭物体后小盒碰撞一并消失 |
| Firepit | (254.24, 0.722979, 447.28) | 未点火石圈、炭灰和短薪，带胶囊碰撞 |
| Firepit/FireOrigin | (254.24, 0.842979, 447.28) | 空挂点，局部 Y 向上。建议火焰底部直径 0.42–0.50 m，动画和照明另接 |

三类资源共用原锚点。建议按角色脚底对该点的水平距离 ≤ 0.8 m、竖直差 ≤ 0.25 m，另核实确在本岛陆地、当前输入状态和业务权限。从玩家视角望向营地，渗泉位于左后方，果丛在右后方，枝堆在左前方，石圈在右前方。资源中心到锚点的平面距离分别约 1.818、1.615、1.239 m。面板在同一站位交互，避免玩家必须穿过各自碰撞才能操作。

## 证据和限制

- 本轮原创建模、叶脉、木纹、风化石、果皮和水底纹理由制作脚本生成。地形输入为本项目已有 shore_reef_islet.asset，按网格的实际三角剖分插值放置树根、草叶、石块和短枝。没有引入外部图片、模型、字体或收费工具。所用定位、植被和淡水涌出点为玩法试验，未做具体岛屿历史或水文考证。水纹为静态几何与底色。
- Blender 清场回导 6 件共 24,830 个三角面、1 张 1024² sRGB 图集。最大世界顶点往返误差约 0.000000169 m。未发现退化面、非连续边、UV 越界或 UV 退化。独立进程重建的 PNG 与回导 JSON 指纹一致。Unity 各分件三角数与 Blender 一致，根部投射到原地面时高差均小于 2 mm。
- Unity 编辑器制作前后、保存重开和独立 D3D11 进程检查。18 个原始可行走碰撞体不变。4 cm 方格内 1,257 点及圆周每度 360 点实测，最大脚底高差 0.02469 m，探地、角色胶囊、区域归属和对锚点的视线均合格。公共半径为交互建议，未测试真实按键、UI 点击和交易权限。
- 路径从跳板脚 (254.14, 0.48, 457.76) 沿码头到岸上 (254.14, 0.28, 452.05)，再直达原锚点。往返 394 个步行样本，单次步进至多 6 cm。静态角色探测参数与 HarborWalker 一致。未运行默认场景逻辑，不涉及真实存档。
- 开关节点逐个实测并与同机位截图比对。七张 Unity 编辑器图均为 1600 × 900，拍摄未改写场景。取完后的图通过关掉三个显示节点取得；补给扣减、刷新、存档恢复、火焰和夜间亮度待运行时验证。
- 场景仅增加组合 Prefab 引用并填充原锚点子项。原始 SHA-256 为 C43A4C63F923E0B0411F7AB651EE6805EDD2ED97F9BCFBFFDBDD879682D6E401，成品为 2DADEBD2D6C5F0BFD30B9F14F7FA3F242470EB9730ACCFE3600BA73284C83794。263 份 GUID 无重号，4 个新 GUID 均有引用。重复安装被拒绝，场景哈希不变。提交范围为一份场景、新材质、模型、贴图与 Prefab 各一及其 meta。回退时还原场景与对应玩法绑定。未改变既有跳板、海面、地形、船、摄像机、村镇和 UI。

## 复跑

在空的隔离目录复制已有三岛版 game/Assets、Packages、ProjectSettings，不带 Library。将 tools/asset-pipeline 四份工具放入对应相对路径。在该副本的根目录执行以下命令。只在原锚点没有子项的三岛基线使用 InstallForage.Build。已有成品时可跳过安装，直接用 ForageCheck.Verify 或 ForagePreview.Render。

~~~powershell
$blender = "$env:USERPROFILE\Tools\blender-4.5.18-windows-x64\blender.exe"
$unity = "C:\Program Files\Unity 6000.0.80f1\Editor\Unity.exe"
$out = Join-Path $PWD ("model-" + [guid]::NewGuid())
& $blender --background --factory-startup --python-exit-code 1 --python tools/asset-pipeline/export_reef_forage.py -- --terrain game/Assets/Art/Models/Island/shore_reef_islet.asset --directory $out --preview
if ($LASTEXITCODE -ne 0) { throw "Blender failed" }
Copy-Item -LiteralPath "$out/island_reef_forage_v1.fbx" -Destination game/Assets/Art/Models/Island/
Copy-Item -LiteralPath "$out/island_reef_forage_v1_albedo.png" -Destination game/Assets/Art/Textures/Island/
Copy-Item -LiteralPath tools/asset-pipeline/InstallForage.cs,tools/asset-pipeline/ForageCheck.cs,tools/asset-pipeline/ForagePreview.cs -Destination game/Assets/Editor/
Set-Content -LiteralPath .forage-install -Value "A07-05.1"
$project = Join-Path $PWD "game"
foreach ($method in "InstallForage.Build","ForagePreview.Render") {
    $job = Start-Process -FilePath $unity -ArgumentList @("-batchmode","-projectPath",$project,"-force-d3d11","-executeMethod",$method,"-quit","-logFile",(Join-Path $PWD "$method.log")) -Wait -PassThru -WindowStyle Hidden
    if ($job.ExitCode -ne 0) { throw "$method failed" }
}
~~~
