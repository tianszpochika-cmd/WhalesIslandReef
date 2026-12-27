# A09-04 · 新气象与生存存档下的回归夹具

2026-12-26。仅涉及 [tools/voyage 六项测试文件](whitelist.csv)，没有改游戏或改写玩家存档。将阶段性源码和本次夹具复制到两个仓库外的专用项目，分别执行 run_menu.py 和 run_audio.py。[Windows Mono、D3D11 构建](builds.csv) 各 0 错误、0 警告。两个包都只指向各自 TestPlayer/lab 的测试数据库，使用独立的测试设置键。脚本在回放工程中插入不同的测试访问点，因此程序集摘要不相同。

## 旧夹具为何失效

[独立合成数据复现](crew-data.txt) 从真实 Systems 和项目原生 SQLite DLL 创建两份已启用补给记录的临时档。此前只改航行 seed 的音频夹具与此前只写船员表、名册的双人夹具均被 SaveSystem.Preview 判为 Corrupt。补给记录同时核对种子、航行步、船只身份、库存和人数。新的测试不在 Python 中代算补给校验值，不改写已有航行的天气种子。

## 菜单

[21 个实际 Player 进程，138 项通过](menu.csv)。限定从刚创建尚未出航的新船副本生成旧档。检查新世界 weather_model=1，再为旧档移除该字段及三张市场表，v1 还原旧空记忆并移除修订表，v2 保留一轮合成对话。已有航行或补给历史时拒绝降级。旧样本不得包含 survival、supply1_ 前缀或额外物资字段。普通继续升级后保持 Legacy，新建替换产生新的 Coastal 船只。

[5 份保留副本](menu-backups.csv) 包括 2 份 v1、2 份 v2 和 1 份首次启用补给前的 v3。两份相同 v2 源样本分别生成内容相同的独立备份。return_fault 在正常保存之后注入切场景失败，暂停界面保持可恢复，首次写补给事务已完成。补入该项首写验证后，在全新隔离目录复用同一测试包，[再跑 seed 与 return_fault 两阶段](return-fault.txt)，核对原 v3 起点的全库逻辑内容、船只归属、人数，以及保存后的气象模型和补给记录。

## 音频

[4 个实际 Player 进程](audio.csv) 通过 [63 个探针断言](audio-checks.txt)。[22 个采样窗](audio-windows.csv) 含原晴航 15、原雨航 3、增补晴航冷读 2、雨航新建 2。保留原音源、总输出、暂停恢复、音乐或效果单独静音、主音量零、冷启动不重播起锚落锚及收放帆检查。

1. dry 在新世界实际走上甲板、操舵升帆、收帆和起落锚，经 F5 保存及返回菜单。主音量零窗口的混音峰值和监听 RMS 均为 0。
2. dry-reopen 再次启动，读取同一份原晴航，检查存储的混音设置、船舶操作不重放、无雨声。额外核验原文件 SHA-256 不变，随后把本次创建的晴航测试文件保留为 dry.db。
3. rain-setup 在独立音频测试副本里仅为新建的另一世界指定种子 1，再经键鼠上船、升帆、起锚、F5，实际执行正常保存。未复制旧航行快照或修改数据库字段。
4. rain 再次启动继续该雨航。雨源峰值 0.037859，雷声峰值 0.056585，出现船身吱响。未出现起落锚和收放帆动作的重播。

[两份独立世界摘要](audio-states.csv) 均为 Coastal，晴航种子 68、tick 718，雨航种子 1、tick 329。各自航行和补给的种子与 tick 一致，两轮冷读后原件哈希保持不变。只测本机 Unity 内部 DSP，不调整系统音量，未录制麦克风或导出声音内容。未涵盖无音频设备、不同声卡和主观听感。

## 船员

[独立编译](crew-compile.txt) 使用现有 Unity 引用检查非预览分支注入的测试入口。原船员档先做只读检查并保留副本。由 crew-pair 读回单名舵手，通过专用测试复制工程内的 AddPairProbeMember 加入水手，正常 Save 由补给系统记载 2 人到 3 人，之后通过 BtnContinue 再次读取。Python 继续核对旧的身份、回合、好感及异步交互条件，新增对气象、补给时钟、原始库存和唯一增员流水的核对。独立合成档复验记录为 [[580,"",0,3]]，第二名角色好感 2 且有一次对话，第一名好感和回合均为 0。实际测试用的 tick 以当次原始存档为准。本页的船员结论只覆盖独立数据重载与编译，完整键鼠交互由主集成另验。生成体验包的 preview 分支不复制上述测试入口。

## 在完整工程复跑

~~~powershell
python -B tools/voyage/run_audio.py --output <新的仓库外目录>
python -B tools/voyage/run_menu.py --backend mono --output <另一全新仓库外目录>
python -B tools/voyage/run_player.py --build-only --backend mono --output <第三个全新仓库外目录>
python -B tools/voyage/run_crew.py <第三个目录下的TestPlayer> --stage crew-start
python -B tools/voyage/run_crew.py <同一TestPlayer> --stage crew-pair
~~~

本轮菜单和音频复制输入时还未引入专供 crew-pair 的 GameState 辅助方法，该方法单独进行了通用测试装配编译与 .NET 数据验证。未把这两份旧测试包当作后续其他模块变更后的整体验收。
