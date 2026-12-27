# A07-16　岸边与浅水动物

2026-12-27，在 littoral-art 独立目录完成美术、姿态适配、导入工具和小型 Unity 检查。五种 FBX 已按主线要求冻结。没有改动原海洋动物、共享目录 .meta、主仓、主场景或存档。所有图示均为从交付 FBX 和本地生态采样计算的 Blender 审图。

[可编辑工程](../../../../../../../assets/source/animals/littoral_animals_v1.blend) · [共用图集](../../../../../../../game/Assets/Art/Textures/Animals/animal_littoral_v1_albedo.png) · [导入入口](../../../../../../../tools/asset-pipeline/ImportLittoral.cs) · [核验汇总](report/audit.json) · [交付 SHA-256](report/SHA256SUMS)

## 样件与动作

| 物种 | 游戏体长 | 三角面 | 形态键 | 审图 |
|---|---:|---:|---:|---|
| [绿海龟](../../../../../../../game/Assets/Art/Models/Animals/animal_green_turtle_v1.fbx) | 1.00 米 | 5,202 | 19 | [划水觅食](report/greenturtle-forage.png)、[滩上筑巢姿态](report/greenturtle-nest.png) |
| [蝠鲼](../../../../../../../game/Assets/Art/Models/Animals/animal_manta_v1.fbx) | 2.80 米 | 3,788 | 13 | [翼状胸鳍](report/manta-forage.png)、[跃水](report/manta-leap.png) |
| [绯红金刚鹦鹉](../../../../../../../game/Assets/Art/Models/Animals/animal_macaw_v1.fbx) | 0.73 米 | 8,080 | 14 | [向陆飞行](report/macaw-landward.png)、[栖枝](report/macaw-perch.png)、[平地停栖](report/macaw-perch-ground.png) |
| [绿鬣蜥](../../../../../../../game/Assets/Art/Models/Animals/animal_iguana_v1.fbx) | 1.10 米 | 4,552 | 14 | [晒背](report/iguana-bask.png)、[警戒](report/iguana-alert.png) |
| [加勒比陆寄居蟹](../../../../../../../game/Assets/Art/Models/Animals/animal_hermit_crab_v1.fbx) | 0.09 米 | 4,668 | 13 | [行走](report/hermitcrab-forage.png)、[缩壳](report/hermitcrab-shelter.png) |

体长采用 AnimalPose.Length，Unity 使用 +Z 头向、+Y 向上。每种模型有独立体态和形态键，共用一张 1024² 颜色图。背甲、鳍缘、螺壳、覆羽与长尾使用程序化几何和色纹。模型仅表现生态模块已给出的行为，无独立觅食、寻路、警戒或奖励判断。水面喷溅、展示用地面和树枝仅供审图。

## 接入方式

1. 将 game/Assets 下十个文件按原路径并入目标工程，保留两个 C# 文件的 .meta。已有 Animals 目录的 .meta 必须原样保留，FBX 和颜色图由 Unity 导入生成或保留目标已有的 .meta。
2. [LittoralCatalog](../../../../../../../game/Assets/Scripts/Gameplay/LittoralCatalog.cs) 和 [LittoralDisplay](../../../../../../../game/Assets/Scripts/Gameplay/LittoralDisplay.cs) 与现有 MarineCatalog、MarineDisplay 分开。预制体、目录资产和材质由 ImportLittoral.Run 在目标项目生成，路径分别为 Assets/Prefabs/Animals、Assets/Settings/Animals/LittoralCatalog.asset、Assets/Art/Materials/Animals/animal_littoral_v1.mat。
3. 将 ImportLittoral.cs 临时置于 Assets/Editor 中。执行 ImportLittoral.Run 导入并逐顶点核验，结果在 Library/littoral-import.csv。ImportLittoral.Bind 只给 InitialHarbor 的 HarborVoyage.littoralLife 字段赋值。需要两者时运行 ImportLittoral.RunAndBind。
4. 用 littoralLife.Get(pose.Kind) 取得预制体，按 Track 缓存实例和 new LittoralDisplay(instance.transform, pose.Kind)。每次调用 display.Render(in pose, tick, groundY, groundNormal)。Ground 必须由场景提供真实脚下高度。无支撑时返回 false，由主线隐藏对应实例。水中直接使用 pose.Y 和纵倾，避免再次叠加 SurfaceOffset。水中动作按 StrokePhase，飞行与陆地姿态按已有物理 tick 与 Track 定位。
5. 鹦鹉 Perch 收到地面高度时选择 FoldedGround，并贴合传入法线。没有地面参数时按 Rest 尾羽自然垂在枝面以下，使用生态层 Y。无实际树枝时应从现场传入有效支撑点。行为状态不因姿态选择而改变。

## 实测与已知边界

- Blender 4.5.18 LTS 独立回读五件 FBX。共 26,290 个三角面，73 个形态键，非流形边与退化 UV 均为 0。所有形态顶点最大回读误差约 0.000000108 米。[模型统计](report/models.json)与[几何审查](report/geometry.json)按物种保留结果。
- 微型 Unity 6000.0.80f1 项目采用本地轻量检查材质，调用实际 ImportLittoral.Make 与 Verify。五个变体共 622 个烘焙姿态，回环最大偏差 0。每帧落地模型最低点距基准平面的最大绝对偏差约 0.011 毫米，出现在寄居蟹。完整 URP 材质、主场景采样与打包验收由主线执行。这里的 prefab GUID 只属于微型测试工程。
- 上述最低点度量不等于左右爪逐一贴地。静止鹦鹉没有拍翅或抬脚帧。平地姿态一侧爪底约 0，另一侧 +0.21619 毫米，未达到两侧同时在 10 微米内的细查条件，已记录 both_within_10um=false。最低尾羽 +16.3977 毫米、翼尖 +19.6428 毫米、躯干 +11.5531 毫米。原枝面姿态尾端 −351.2003 毫米。按主线冻结要求记录微差，未改动已导入版本。
- [实态采样](report/poses.csv)由现有 FaunaField 产生。Unity 小工程按记录回放 8,608 个姿态，验证高度与指定斜面法线。包含 998 条 Perch 地面适配，另有 3,382 条 Ground 在无地面时正确返回 false。[分种核验](report/unity-fixture.csv)列出网格与姿态检查数。十一张审图对应的同名 JSON 可追溯到原始物种、Track、tick、动作及相位。
- 当前验证没有在游戏船上运行新 AI 或新服务。尚未覆盖所有复杂地形、树枝碰撞、真实地面接入、地表与水面的连续过渡、不同显卡的运行成本及远距 LOD。动作是有限形态间的插值，复杂转身和自然栖息仍需实际游玩复核。

## 复现与来源

- [建模器](../../../../../../../tools/asset-pipeline/export_littoral.py)从空白场景生成网格、形态键、图集和工程。按原目录结构准备 work、temp、report 及游戏美术目录，以 Blender --background --factory-startup --threads 2 --python-exit-code 1 --python tools/asset-pipeline/export_littoral.py -- <独立目录> 运行。不要覆盖已冻结的资产。
- [回读器](../../../../../../../tools/asset-pipeline/check_littoral.py)按同一命令参数检查导出结果。[姿态采样](../../../../../../../tools/asset-pipeline/ObserveLittoral.cs)以现有系统程序集构建。[审图器](../../../../../../../tools/asset-pipeline/preview_littoral.py)使用相同 Blender 参数并在最后依次追加 hero、rest、recheck 和 branch 作为独立批次。[证据审计](../../../../../../../tools/asset-pipeline/audit_littoral.py)核对临时工程、图像、采样记录与文件哈希。
- 造型和色纹为本项目本次程序化原创，未导入外部图片、模型、材质或动作。形态文字参考和先前海洋三种的来源见 [SOURCES.md](SOURCES.md)。体长、行踪和行为由现有项目定义，未据此宣称生物测量或历史分布精度。
