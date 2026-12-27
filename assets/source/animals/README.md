# 动物原件 · 2026-12-27

- marine_animals_v1.blend 为座头鲸、宽吻海豚和加勒比礁鲨，12 帧循环形态。
- littoral_animals_v1.blend 为绿海龟、蝠鲼、绿鬣蜥、金刚鹦鹉和寄居蟹，含地面、飞行和水中的专用姿态。
- 模型、形态与纹理由本项目生成。见 [外形参考](SOURCES.md)，没有引入第三方模型文件。真实地理分布与商业发行前的授权清单仍需复核。

Unity 侧模型、材质、纹理、Prefab 与目录资源分开保存。工具位于 tools/asset-pipeline 的 export_marine.py、check_marine.py、ImportMarine.cs 与对应 littoral 文件。先在带标记的隔离工程完成导入和姿态回放，保留现有目录和资源标识。按场景物理步观察，不新增独立存档时钟。
