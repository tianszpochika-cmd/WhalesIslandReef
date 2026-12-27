# A07　航海见闻图版检查

2026-12-26 · 独立 Unity 6000.0.80f1 编辑器 D3D11 预览

[八图总览](gallery.png) · [顶点与范围](geometry.csv) · [画面可见像素](visibility.csv)

[阵风扫帆](Squall.png) · [雾中迷向](FogWatch.png) · [飞火溅起](Embers.png) · [争抢配给](RationFight.png) · [人心浮动](Agitation.png) · [酒后口角](TavernQuarrel.png) · [沉船线索](WreckClue.png) · [鹦鹉引路](ParrotGrove.png)

- 唯一组件为 Whalebone.Gameplay.UI.IncidentSketch，调用 Show(VoyageEvent kind) 切图。建议 CrewLedger 子节点居中锚点，位置 (0, −43)，尺寸 632 × 208。使用默认白色材质，raycastTarget 关闭，maskable 开启。零或未知枚举清空网格。同一图只在画布需要重建时绘制。
- 八幅原创图版均直接生成 UI 顶点，使用深青、墨褐与赭金。组件没有贴图、字体、额外对象、Update、随机状态或外部模型依赖。截图中纸底、标题和船长头像由工程现有手册提供。预览使用现有 LogbookPanel 与合成记录，日期和地点是排版样本，不代表实际触发条件。
- 首次预览出现空白。显式要求 CanvasRenderer 并改用非旧式网格生成后重新编译、拍摄。检查八图全部顶点 Z = 0，含 Alpha 0 与 255，顶点数 2,583–8,769。没有越过中心原点 ±316、±104 的区域。无退化三角形。切至未知值、清空、再显示原图，网格顶点与索引一致。
- 手册以 1280 × 720 渲染，实测插图区约 421 × 139 像素。统计相对米色纸面任意 RGB 通道相差超过 10 的区域，八图各有 14,192–19,724 个可见像素。每一幅图案区域的像素 SHA-256 均不同，均留出周边空隙。检查覆盖编辑器预览，实际玩家交互和事件接线由主线另验。
- 源码 SHA-256 为 427CBFDCF71C9F88A3447480BCCFE3311347AC30B9CF5917B01E4675B96136D5，meta 为 56DAE82A5911A7196D105928D69415A13959DE349ADDF2F576036B77DAA2B6B2，GUID 为 ca7111be7c66bd14c9ed9c2d872825db。交付文件与实际编译的源码和 meta 逐字节一致。
