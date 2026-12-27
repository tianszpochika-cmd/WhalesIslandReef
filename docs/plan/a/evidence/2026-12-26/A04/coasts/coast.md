# A07-04.2　三岛静态场景合流

2026-12-26 · Unity 6000.0.80f1 · InitialHarbor 编辑器隔离副本

[静态验收](coast-check.txt) · [游戏工程差量](delta.csv) · [制作工具指纹](tools.csv)

[初始镇](town-arrival.png) · [镇仓屋](town-warehouse.png) · [海湾村](village-arrival.png) · [村栈桥](village-deck.png) · [村仓屋](village-warehouse.png) · [村海岸](village-aerial.png) · [礁心岛](reef-arrival.png) · [采集空地](reef-grove.png) · [礁岛海岸](reef-aerial.png)

## 场景接入

三个根物体的轴向均保持世界坐标，原点为泊位 XZ、Y = 0。静态岛岸整体切换显隐。保持 Sea、FishingBoat、Main Camera、PlayerSpawn、唯一 Gangplank 在根外，避免切岛时一并关闭船只与跳板。现有船、船员、控制器、相机、跳板和海面均无副本。实际岛屿切换、访问权限、存读档与航行气象由独立联调负责。

| 根和地点 ID | 跳板脚 | 上岸点 | 柜前或采集点 | 仓屋廊板 |
|---|---|---|---|---|
| TownIsland · santa_margarita | (−0.86, 0.48, 1.21) | (−0.86, 0.28, −4.5) | (0.4, 0.28, −4.85) | (−4.7, 2.23, −13.63) |
| VillageIsland · cove_village | (649.14, 0.48, 337.76) | (649.14, 0.28, 332.05) | (650.4, 0.28, 331.7) | (644.694, 1.27, 326.938) |
| ReefIsland · reef_islet | (254.14, 0.48, 457.76) | (254.14, 0.28, 452.05) | (255.9, 0.628, 446.4) | 无 |

- TownIsland 下 PortMarket 保留原始 MarketCounter 引用 1411165909。VillageIsland 下 VillageMarket 原点 (652.1, 0.28, 331.7)，旋转 Y 90°，静态场景 MarketCounter 的 fileID 为 1857569235。多柜台运行时请按场景物体引用绑定。fileID 仅用于核对本次场景文件，重建后可能变化。
- ReefIsland 下 ReefGatherPoint 仅为预留锚点，没有市场、商户或仓屋。村岛有 12 株椰树、8 块带碰撞岩石和分组地被。礁岛有 10 株椰树和 14 块带碰撞岩石，东面内凹，木栈桥保留简易系缆桩。镇原栈桥和市场保留世界变换，旧岩石补碰撞。
- HarborWalker.walkable 从 6 项增至 18 项，原跳板碰撞体 fileID 540429183 与船控制器指向同一物件。村、礁各加入海岸 MeshCollider、桥面和坡道。镇、村各加入下阶、上阶和廊板。柜台、屋身与货物、树干、岩石和栏柱均为障碍。镇栏柱使用原整段栏杆代理，村口按立柱单设碰撞。海图椭圆外各有 1 m 沉水网格裙边。
- 复用已有材质、沙地、码头构件、植被和岩石。仓屋为本轮 Blender 程序化资产。场景引用独立仓屋 Prefab，单实例含 15 个网格，共用一张 2048² 颜色图集。静态岛根按首子网格计，镇 497,884、村 339,346、礁岛 241,292 三角形。没有据此推算帧率或显存。椰树占比较高，远岸显隐与 LOD 另测。旧球状岩石、箱桶、小草及沙地纹理的远景重复仍属样板限制。

## 制作与检查

用新空目录复制单港基线的 game/Assets、game/Packages 和 game/ProjectSettings。没有复制 Library。工程根的上一级使用 .coast-install 标记。临时编译输入只读自 island-study 的 IslandChart.cs、对应 meta 和 PortAccess.cs，正式合流须从该导航候选重取。工具使用 IslandChart.Town、Village、Islet 的泊位、半径、栈桥宽度与坡道常量。

重建只接受已安装 PortMarket、尚未生成三岛及仓屋 Prefab 的单港基线。把新仓屋 FBX 与 PNG 按 delta.csv 路径放入，准备匹配的正式海图脚本，将 tools/asset-pipeline 下 InstallCoasts.cs、CoastAcceptance.cs、CoastPreview.cs 临时复制进该副本的 Assets/Editor。CoastInventory.cs 只用于原场景测量，按需在建岛前运行 CoastInventory.Scan。在隔离副本目录下用 PowerShell 执行。

~~~powershell
$unity = "C:\Program Files\Unity 6000.0.80f1\Editor\Unity.exe"
$project = Join-Path $PWD "game"
Set-Content -LiteralPath .coast-install -Value "A07-04.2"
$job = Start-Process -FilePath $unity -ArgumentList @("-batchmode","-projectPath",$project,"-nographics","-executeMethod","InstallCoasts.Build","-quit","-logFile",(Join-Path $PWD "coast-build.log")) -Wait -PassThru -WindowStyle Hidden
if ($job.ExitCode -ne 0) { throw "Coast build failed" }
$job = Start-Process -FilePath $unity -ArgumentList @("-batchmode","-projectPath",$project,"-force-d3d11","-executeMethod","CoastPreview.Render","-quit","-logFile",(Join-Path $PWD "coast-preview.log")) -Wait -PassThru -WindowStyle Hidden
if ($job.ExitCode -ne 0) { throw "Coast preview failed" }
~~~

- 保存前、保存重开后和独立 D3D11 编辑器进程均执行物理检查。双向分段每次至多 6.5 cm，按步行角色的 .34 m 起点、.72 m 探地、.23 m 胶囊半径检查可站、净空、归属和台阶落差。三岛共 1,488 个采样点，柜前视线无遮挡。镇仓屋第一步最大落差约 0.2724 m，村仓屋 0.12 m。角色动态运动、镜头和波浪未在此步骤验收。
- 九张图由同一相机在编辑器内拍摄。静态预览暂将平面扩大到 240 倍，使用既有水面着色器及其程序纹理，未开局或启用默认存档。初次截图发现首帧贴图串色，预热后复拍，航拍扩大取景使木桥完整入镜。拍完恢复场景参数，并核对序列化场景字节相同。此时水面近岸颜色仅在起始镇实现，新增浅水颜色属于另行合流。farClip 保持 500 m。
- 重复执行制作工具触发单港输入保护，按预期退出 1，已有场景 SHA-256 未变。Unity 导入器自动改写的 8 份已有材质和 ShaderGraphSettings 已按初始指纹复原。临时编译副本从项目移出，海图源单独合流。游戏目录差量严格为 1 份场景、6 份新资产与 6 个 meta。检查了 253 个资源 GUID，无重复，新增 6 个均能从保存场景或嵌套资产追溯。
- 原始单港场景 SHA-256 为 7C583D3FBAF4B853C77CB3A1A862A681E6DA1CF1DB3A5B476F9F248CB4B6A80E，三岛静态候选为 C43A4C63F923E0B0411F7AB651EE6805EDD2ED97F9BCFBFFDBDD879682D6E401。后续脚本引用合流后将有新指纹。回退时恢复单港场景和与其匹配的玩法引用。仓屋和地形资产可独立保留，不改变真实玩家文件。
