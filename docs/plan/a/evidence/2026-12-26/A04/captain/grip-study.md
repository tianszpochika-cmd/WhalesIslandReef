# A04-06.2　手持火把离线姿态试验

2026-12-26 · Unity 6000.0.80f1 · 只在原船长独立副本进行，冻结网格、贴图、材质和基础动画没有变化。

当前采用限角方案。回放在仓库外的新副本进行，上级目录放置 .captain-lab。LimitedGrip.cs 已位于 Gameplay，不能再引入旧的同名类型。使用新副本时把 tools/asset-pipeline 里的 StudyLimited.cs 与 ImportCaptain.cs 临时复制到 game/Assets 根层，使它们和运行组件在同一编辑器编译单元。在编辑器批模式执行 -batchmode -force-d3d11 -executeMethod StudyLimited.Run -quit。此副本仅做离线测量，不能用作玩家打包输入。

| 对照 | 同机位近景 | 测量 | 结果 |
|---|---|---|---|
| 只弯两组指骨 | [手指弯曲](grip/idle-96-front.png) | [282 帧](grip/grip.csv) | 腕点稳定，但原动画中杆轴部分帧接近掌面法线，手指合拢后仍抓空 |
| 整腕朝向原杆轴 | [原转腕](wrist/idle-96-front.png) | [转角和释放](wrist/grip.csv) | 握持轮廓改善，行走时附加角最大约 116.49° |
| 前臂分担扭转并限制腕角 | [待机](limited/idle-96-front.png) · [走路](limited/walk-4-front.png) · [跑步](limited/run-5-outer.png) | [限角](limited/grip.csv) · [包络](limited/captain-motion.csv) · [摘要](limited/captain-check.txt) | 新增腕部转角 ≤50°、前臂扭转 ≤56°、杆轴偏离原偏好 ≤22.974°，相对竖直方向 ≤60°。火焰上轴误差 0° |

- 直接使用现有骨骼和 CampEffects.MeshFor 的杆与焰网格，临时变换只影响前臂长轴、腕和两条三节指骨链。拇指独立，其余四指共用 Index 链，指尖不做单独 IK。
- 282 个采样帧的杆体近似包络与非握持身体顶点最小净距 32.808 mm，与前臂最小净距 62.965 mm。腕骨位置最大偏差 0.34 微米，释放恢复指尖与拇指末端最大偏差 0.235 微米。此处按主骨权重划分顶点。没有计算动态火舌表面与衣物的逐三角形接触。极近景仍可辨指甲与指端接缝。
- 接入按帧先 Restore，还原上一轮局部旋转；再让原 PlayableGraph 执行 Evaluate。角色位置、朝向更新后，用世界空间首选轴和人物右方向调用一次 Apply。读取返回的 Handle 放握杆，以 Axis 定杆朝向，焰头单独设为世界单位旋转。停止持有、切换对象或休眠停更前也要 Restore。避免在同一姿态已应用时重复调用 Apply。该试验以整权重和原片段为准，混合动作、切换、暂停和浪中驾驶需主线复验。
