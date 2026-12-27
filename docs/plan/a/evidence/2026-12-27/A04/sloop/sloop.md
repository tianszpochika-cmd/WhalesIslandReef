# A04 / A07-13.2 单桅纵帆船独立样船

2026-12-27，sloop-art。用途为船型尺寸、纹理美术、甲板布局及挂点审查。模型属于独立候选，尚未接入换船、航行动力或存档。原游戏、主场景、其余副本、真实玩家档均未修改。

[Unity 全船](report/unity-broadside.png) · [Unity 艉侧](report/unity-stern.png) · [Unity 左舷](report/unity-port.png) · [甲板](report/unity-deck.png) · [舵位](report/unity-helm.png) · [缝线和补丁](report/unity-stitch.png)

[Blender 斜视](report/quarter.png) · [露出水下船体](report/profile.png) · [艉部细节](report/stern.png) · [移除桅帆的甲板布局](report/layout.png) · [可编辑工程](../../../../../../../assets/source/ships/sloop/ship_sloop_v1.blend)

## 测量

船中静水面为原点。Unity 采用 X 正向船艏、Y 向上、Z 正向左舷，与已有渔船美术根对齐。Blender 成品中船艏朝负 X，左舷朝负 Y，Z 向上，米制。表中为 FBX 独立回读与 Unity 6000.0.80f1、URP、D3D11 核对结果。

| 项目 | 结果 |
|---|---|
| 船体、总长、宽 | 船体 13.99865 米。含舵和艏斜桅总长 17.99920 米，艉 −7.500 至艏 +10.4992。最大外宽 4.200 米 |
| 吃水、水线 | 静水 Y=0，龙骨 Y=−1.600 米。主壳在该平面围成 40.04280769 平方米。保持原场景平均海面 −0.02 时，船根同样放在 −0.02 |
| 水下几何 | 从回读网格的连通部分提取封闭水下主壳，按有向三角面四面体积求和，得 38.19158977 立方米。未并入独立龙骨、舵与外饰重叠体积。该值仅供当前外形试算 |
| 甲板、桅帆 | 主甲板 Y=+1.200 米，旗杆顶 +14.280 米，主帆及下桁最低点比甲板高 2.28006 米。双侧登船开口扣去边柱后约 1.189 米 |
| 舵与站位 | 舵位 (−4.80, 1.20, 0)，左右舷登船点 (−1.15, 1.20, ±1.755)。12 个船员脚点加舵位的最小两点间距 1.346 米 |
| 模型 | 9 个分件，57,768 三角面，1 份共享材质。各节点单位缩放，回读退化三角形、无效 UV、非流形边均为 0。已修正后支索穿入帆腹，复测中央抽查区域相交三角对数 0 |
| 纹理 | 2048² sRGB 颜色图和线性法线图各一，16 个材质区。Unity 按 BC7 和 12 级 Mipmap 导入，编辑器原生对象读数各 11,185,760 字节，未作为独立显存测量 |

[Blender 建模统计](report/model.json) · [FBX 回读](report/roundtrip.json) · [Unity 回读](report/unity.txt) · [摄像机参数](report/cameras.csv) · [合并审查](report/audit.json)

## 角色通路

复用 HarborWalker.TryStep 的探地和障碍过滤逻辑。独立编辑器进程临时将船长的船根、舵位和可走面指向候选，按不大于 6 厘米的间距采样。再对角色位置做直径 60 厘米、高 2.05 米的竖直胶囊检查，分别查询简化障碍与临时外观网格。该外观检查只用于发现代理遗漏，交付 prefab 保留 11 块可走代理、15 块障碍代理，无动态 MeshCollider 或游戏逻辑组件。

首轮 544 个落点的行走代理均放行，实际模型在盘绳、前帆拉索、舵柄处分别有 38、22、2 个净空冲突。盘绳移到侧边，抬高前帆后角并调整拉索，缩短舵柄。保留上述全部采样，增加艏瞭望脚点后复验。

- 左右两舷至前甲板各 144 点，至舵位各 122 点，均到达目标。两条艉向路线末端均触发 AtHelm。
- 另测船员站位 12 点、艏瞭望 1 点，总计 545 点。角色探地、代理和外观净空冲突均为 0。
- [初测明细](report/routes-before.csv)与[复测明细](report/routes.csv)给出每个位置及冲突来源。两份文件中的共同路径坐标逐行一致。

## 交付与来源

模型、配色和程序纹理均在本次工作中原创。沿用项目已确认的 Q01 纹理低模方向，参考现有渔船的单位、舵柄操作方式和材质组织。没有下载其他模型、图片、动作或付费资源。船长和场景仅在编辑器中作为已有比例参照，未被打进新船 prefab。角色原骨架的授权核验沿用项目已有待办。新船未引入需要第三方署名的资产，时代细节、商业上线和发行权审查仍需项目方验收。

- [可编辑 Blender 文件](../../../../../../../assets/source/ships/sloop/ship_sloop_v1.blend)内嵌图集，Hull、Deck、Fittings、Mast、Rig、Main、Jib、Rudder、Tiller 分件可编辑。顶点组按船板、补丁、绳结、炮架等标记。Study only 集合提供水面、灯光、相机和检查定位点，未导入 Unity。
- [FBX](../../../../../../../game/Assets/Art/Models/Ships/ship_sloop_v1.fbx)、[颜色图](../../../../../../../game/Assets/Art/Textures/Ships/ship_sloop_v1_albedo.png)、[法线图](../../../../../../../game/Assets/Art/Textures/Ships/ship_sloop_v1_normal.png)、[URP 材质](../../../../../../../game/Assets/Art/Materials/Harbor/ship_sloop_v1.mat)、[Prefab](../../../../../../../game/Assets/Prefabs/Ships/ship_sloop_v1.prefab)共五件，入库时需要保留对应五个 .meta。模型 GUID 为 6407c63a14493eb4f9655b71c10085e5，prefab GUID 为 122794edf2febfa43889b50dac23d878。
- [40 个挂点](../../../../../../../assets/source/ships/sloop/ship_sloop_v1_anchors.csv)和[26 个代理](../../../../../../../assets/source/ships/sloop/ship_sloop_v1_boxes.csv)使用 Unity 本地坐标。两组数据供编辑器一次性建模，成品挂点直接保存在 prefab 下的 Anchors，运行时无须加载 CSV。包含八个炮位、两个锚、两个登船点、舱口、主帆前帆转轴、舵叶和舵柄转轴、舵手和 12 个船员脚点等。
- [生成脚本](../../../../../../../tools/asset-pipeline/export_sloop.py)使用 Blender 4.5.18 LTS 附带的 Python 和 NumPy。从独立目录创建 work、report 后，运行 Blender --background --factory-startup --python-exit-code 1 --python tools/asset-pipeline/export_sloop.py -- <独立目录>。以[回读脚本](../../../../../../../tools/asset-pipeline/check_sloop.py)和同一组参数核对输出。
- [Unity 检查脚本](../../../../../../../tools/asset-pipeline/CheckSloop.cs)只在有 .sloop-lab 标记的独立副本运行。将生成后的 FBX、PNG 置于上方目标路径，临时将脚本放在独立 game/Assets/Scripts/Gameplay 以访问内部接口。使用 -batchmode -force-d3d11 -projectPath <独立 game> -executeMethod CheckSloop.Run -quit 导入、生成 prefab、检查和拍摄。无须保存 InitialHarbor。该检查脚本无需随模型入包。
- [证据核验](../../../../../../../tools/asset-pipeline/audit_sloop.py)复核引用、布局、路线、前后文件及[交付清单](report/SHA256SUMS)。初测 CSV 单独保留供比较。

## 后续边界

样船尚未接入选船、泊位调整、收放帆动画、动态滑索、炮击、受损或存档。外置炮管与舱盖当前只做造型及挂点。CabinFloor 仅为下层空间参考点，未切开主壳或做可进入内舱，不能据此验收 1.85 米舱内净高。通路验证覆盖静态甲板和所列脚点，尚未覆盖满员避让、摇摆甲板、码头跳板或装载后的水线。两侧和远处细绳的亚像素闪烁、LOD 与实机帧时需继续实测。
