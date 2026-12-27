# A07-04.2 · 海图候选独立检查

本轮只在外部候选目录编写 [3 个 C# 文件和相应元数据](candidate.csv)，未改主工作区、场景或其他代码。基于真实 IslandChart、PortAccess、FishingBoat 的位置与方位约定，读数以船根和各岛北岸泊位为端点，岛屿按同一米制比例绘制。岸边水色只表示近岸，没有虚构深度。虚线只连接两个位置，不能用于自动避障。船位超出固定图幅时标明图外，取消虚线并保留真实距离和方位。

## 接入与复核

- HarborChart 由控制器传入 close、select 两个回调。Open、Refresh 接受当前小船和目标，Hide 禁用并释放画布。选点只调用 select，外层负责保管 HUD 目的地、按键优先级、物理时钟与鼠标。SiteName 供 HUD 复用。目标与船根重合时真方位为“—”。
- Canvas 为 HarborChartPanel。地图的 ChartMapTown、ChartMapVillage、ChartMapIslet 与侧栏的 ChartTown、ChartVillage、ChartIslet 应分别返回相同的地点。ChartClose 交由控制器关闭。文字读取 ChartDestination、ChartDistance、ChartBearing、ChartHeading、ChartSpeed、ChartOutside 和 ChartSafety。
- [外部编译](compile.txt) 按 C# 9、Unity 6000.0.80f1 现有程序集与输入模块，读取候选岛屿规则、现有 Systems 和 Gameplay。Roslyn 编译通过，32 个 CS0649 来自既有场景序列化字段。未启动 Unity、未运行场景。
- [几何检查](geometry.txt) 在内存以等价基础向量和顶点接收器执行原 ChartPaper 与 ChartProjection 的绘制计算。三处泊位、区内点和正负越界点分别对三处目标和无目标共 24 组。确认所有顶点有限、索引有效，单次最多 20,549 顶点。正北到正西、角度回绕与同点无方向分别检查。以圣玛格丽特港为起点，到海湾村泊位 731.96 m、063°，到礁心岛 522.94 m、029°。两轴单格距离相等。地名、上框、底部标尺不冲突。
- [静态字体与元数据](audit.txt) 使用项目自带字体表核对 17 条中英字符串的字形进宽，3 个 GUID 互异且未与候选资产重复。720p 画板约 1104×645，侧栏点击范围约 287×59，关闭约 137×44。1080p 分别为 1656×968、430×88、206×66。

这些检查没有验证 Unity 最终渲染、文字回退、指针路由、交互互斥或运行时帧率。需要在实际 Player 内另行比对画面与交互。图面不提供海底测量、最短路径、自动转舵或世界状态写入。
