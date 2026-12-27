# A04-05 与 A05 小渔船收帆和受风表现

2026-12-27，独立目录 sail-art，来源为 20261227-1025/ferry 的本地副本。Unity 6000.0.80f1、URP、D3D11、RTX 4070 Ti，Blender 4.5.18 LTS。独立验收后主线已接入。来源清单为验证副本，包含编辑器导入时自动补全的 _MainTex 与旧版对照资产，主线保持 URP 原有 _BaseMap 贴图引用。只归档实测数据和输出，不重复存放源资产。

[固定机位 6 秒影片](sail-motion.mp4) · [汇总数据](verify.json) · [来源及产物校验值](source-sha256.txt)

## 来源与实现

复用项目内 harbor_study.py 和 export_fishing_boat.py 的原始程序化曲面、木杆、收帆绳、补丁、包边、针脚和图集分区。没有下载第三方模型和贴图。主帆原件的 SHA-256 为 6c51ee8ba2efc3519f8e1c1a40260d54162d63589977cb98b9dfa681c05420fa，交付件为 557ad5e0e1ac6bad1e02f1c04b2fbb85269e74ae2d49bfe613e7e8a4b57a9a2c。文件由 1,647,980 增至 2,201,884 字节。Unity 导入后为 53,068 顶点、43,508 三角形，单槽，仍关闭 CPU 读取。

- Reef 将帆布收成横褶，缝线与补丁跟随。十一道帆圈沿桅杆滑动。升帆绳和后角拉索的两端各自跟随连接点。
- SpritArc 为斜撑绕下桁处铰点旋转补足圆弧。底桁、桅杆、甲板与碰撞体维持原状。
- Backwind 根据现有天气风速减船速在帆法向上的投影控制帆腹，投影在 ±6 米每秒处到达两侧极值。LuffSin、LuffCos 只带动帆后缘，按整数时钟定位。暂停和续档无须积累额外状态。
- 航速、风压、船舶转动、舵权、碰撞与保存仍归现有系统。表现层不创建独立物理模拟、碰撞体、材质实例、存档字段或网络请求。

## 实测结果

| 项目 | 结果 | 证据 |
|---|---|---|
| 索具与帆桁几何 | Blender 回导 51 个姿态，斜撑各顶点间距离最大偏差 0.000000954 米，底桁 0。Unity 测得最低帆具距甲板 2.131 米。 | [回导](geometry.csv) · [Unity](sweep.csv) |
| 同机位对照 | 旧版整片压扁。新版可见横褶、滑动帆圈、后角拉索和保持直径的撑杆。 | [旧收帆](old-00.png) · [新收帆](hoist-00.png) · [半帆](hoist-50.png) · [满帆](hoist-100.png) |
| 近看 | 近景可辨补丁和缝线，舵位画面可见帆脚高于视平线。 | [收](detail-00.png) · [半](detail-50.png) · [满](detail-100.png) · [舵位](helm-100.png) |
| 受风夹具 | 帆法向投影正负 6 米每秒的最大位移差为 0.480 米。同风隔 9 tick 后缘变化为 0.021914 米，回到同 tick 顶点最大偏差为 0。 | [反风](wind--6.png) · [静风](wind-0.png) · [正风](wind-6.png) · [后缘](flutter.png) · [检查报告](check.txt) |
| 航行回归 | 相同初始船、天气和输入，调用实际 HarborVoyage.FixedUpdate 对比独立 FishingBoat.Step。锚泊 300 步、离泊自动调帆与转舵 900 步，21 项船快照共 25,200 项完全一致。900 步均为 Advanced，东移 24.728001 米，航向 90° 至 57.935237°。 | [锚泊](dynamic.csv) · [航行](underway.csv) |
| 甲板往返 | 在帆量 0、0.494、1 三帧以 HarborWalker.TryStep 的真实探地、碰撞和登船逻辑走过栈桥、跳板、甲板，到达舵位并原路返回。三次各 82 点，合计 246 点，未阻断。 | [往返坐标](walk.csv) |
| 影片 | 锚泊阶段实际控制器与天气连续运行。固定世界机位、无 UI，1280×720，25 fps，150 帧全量解码。离泊部分另以逐步数据比较。 | [视频](sail-motion.mp4) · [满帆调角](dynamic-075.png) |

## 在独立工程中复验

- 在本地独立目录建空标志文件 .sail-lab，复制 game 和 tools 的必要源文件。保留旧 FBX 作为 game/Assets/Editor/SailOriginal.fbx。此标志仅供编辑器验收脚本识别副本。
- Blender 用 --background --factory-startup --python-exit-code 1 --python tools/asset-pipeline/export_reef_sail.py -- report 导出，再以 check_reef_sail.py 运行同一组参数核对 FBX。基础船体导出器仍生成静态基准，重新生成整船后须最后运行本主帆导出器并只替换主帆。
- 将两个验收 C# 文件临时放到独立 game/Assets/Scripts/Gameplay 下，使其可访问内部表现接口。静态检查以 -batchmode -force-d3d11 -projectPath <独立game> -executeMethod ReefPreview.Run -quit 运行。独立相机在同一编辑器帧切换姿态时手动刷新渲染器以避免缓存旧网格。动态检查另起进程以 -executeMethod ReefMotion.Run 运行，去掉 -quit，由逐帧检查自行退出。
- 运行 python tools/asset-pipeline/audit_reef_sail.py，依赖本地 OpenCV，核验帧数、解码、步数、字段、通行、姿态和文件哈希。仅分发报告与测量文件，不分发包含本机环境信息的完整编辑器日志。

## 验收边界

这套近似几何表现保留船上原有帆脚轴心、帆角公式及操纵手感。没有模拟帆布自碰撞、滑轮受力或水手手动拉索。收帆后斜撑向艉伸出约 0.95 米，高于行走空间。检验在独立 Unity 编辑器中执行，现场键鼠手感、其他硬件表现、IL2CPP 包、历史索具考证和审美签收需另行验收。
