# A09-01、A09-02 候选独立复核

2026-12-26。本次验证始终在项目外的临时目录进行，没有操作真实玩家文件。候选源码相对路径及核对时的 SHA-256 见 [candidates.csv](candidates.csv)。先执行独立规则与验收工具检查，后启动隔离的 Unity 工程测试菜单。全程未打开主工程。

## A09-01

Python 3.10.11。候选导出工程不带 Git 目录，复核时在独立目录初始化临时仓库，只创建本地空基准，复制正式验收器、测试源文件、历史七项 CSV、编辑器入口和 Unity 版本文件。未放宽正式脚本的 Git 约束。

- [历史报告摘要](history.txt) 来自真实的 trade-combined.xml。第一步核对旧有 98 项加 51 项市场存档用例，149 项均按名称通过。第二步固定新增的 10 项存档升级和 5 项柜台授权，最终门槛升为 164 项。旧的 149 项 XML 在第二步按预期失败。
- [清单核对](manifest.txt) 将当前声明的 51 项 MarketSaveTests、34 项 SaveSystemTests、10 项 MigrationTests 和 5 项 PortAccessTests 与独立 Python 清单比较。带参方法逐个比较包括 SQL 和转义在内的完整实例名。确认现有 149 条真实 XML 名称全部保留。校验入口另检查四个读写数据库的测试类使用临时路径。
- [16 项自测](test-164.txt) 使用合成报告并检查 CLI 退出码。覆盖空文件和截断文件、缺失且总数同步缩小、重复且计数同步增大、保持数量替换同一方法的参数、空全名、标签自相矛盾、失败和跳过等。额外新增用例也必须通过。
- 菜单项 D1Acceptance 的最低数量随清单调整。完整核名仍以命令行读取 EditMode XML 为准。在独立验证副本读取集成负责人新生成的 [market-ed2.xml 摘要](market-ed2-summary.txt)，实际 164/164 逐名通过。该结果对应船型与炮位补充限制合并之前的版本。复测命令如下。

~~~powershell
python -B tools/test_verify_local.py
python -B tools/verify_local.py report --xml <实际EditMode结果文件>
~~~

## A09-02

- [编译记录](menu-csc-with-tests.txt) 使用 .NET SDK 9.0.304 的 Roslyn 和机器已有的 Unity 6000.0.80f1 依赖。菜单仅在隔离副本注入，分别编译 Systems、含探针的 Gameplay 和 GameManager、D1Acceptance、Save.Tests。四组均通过。外部编译器报告 32 条 CS0649，涉及游戏序列化字段，在此检查中无法核验场景赋值。
- [十组临时 SQLite 数据分支](menu-fixtures.txt) 使用 PowerShell 7.6.9 内存编译 Systems 源码和工程自带 sqlite3.dll，把 Application.persistentDataPath 替换为一经访问即抛错的测试属性。从本次新建的 v3 库出发，使用实际菜单夹具降为 v1 或 v2。v1 去除市场三表和 save_revision 并还原空记忆，v2 去除市场三表并保留一轮合成对话。两组均设置为 777 金币、耐久 42 以及 15 件货物。
- v1、v2 取消在本次数据测试中只做预览并核验原文件哈希。未知商品 salt 拒绝升级。v1 同一玩家 ID 下改变金额使既有确认失效。普通文件占据备份目录时保留原档。提交时通过 SQLite 触发器注错，原档不变且备份完整。两项正常升级均保留货物、角色、开账与记忆，重复批准旧预览无效。合法 v2 覆盖必须有完整确认，旧版先行备份。备份按版本、结构、外键、完整性及全部逻辑内容对照。
- [冻结后十组复测](menu-fixtures-final.txt) 同样通过。上述两次规则检查均未触发按键或渲染。独立菜单工具共 21 个进程阶段，需在全新项目外目录执行下列命令验证输入、焦点和画面。兼容性与故障提示截图可能带有机器路径，归档应先复核。

~~~powershell
python -B tools/voyage/run_menu.py --backend mono --output <全新独立测试目录>
~~~

### 第一轮 Windows Mono 实机

在全新项目副本运行 run_menu.py，以项目自带 SQLite DLL 创建独立合成库。测试包使用专属公司名，PlayerPrefs 键为隔离前缀，两个数据库路径强制指向 TestPlayer/lab。测试驱动还要核实路径和标志文件后才继续。执行 1280×720、Direct3D 11、Mono、batchmode 的 Windows x64 游戏进程，键鼠事件经 Input System 注入。第一轮构建 0 错误、0 警告，[21 个进程、138 个断言与 4 份备份](menu-summary-r1.json) 全部通过。[逐项检查](menu-checks-r1.txt) 含 UI、数据库和场景故障。设置与输入设备为本机测试装配，不能代替真实物理键盘、操作系统输入法或手动焦点测试。

[源码对照](menu-build-inputs.csv) 中 menuMonoCopy 为第一轮回放使用的工程，stage 为冻结后的候选。两份 SaveSystem.cs 还包含测试数据库绑定与创建计数的注入差异，Localization.cs 的差异来自隔离偏好键。第一轮之后修改的船型限制、异常处理与迁移测试采用第二轮复测。两轮保留同一份市集场景、主菜单和探针。

### 第二轮 Windows Mono 实机

第一轮所有输出已单独保存。复用同一工程及 Library，只刷新 [SaveSystem、SaveMigration 与 MigrationTests](menu-round2-inputs.csv)，保留数据库目录与写入计数隔离。重新构建后 [运行时程序集 SHA-256 已更新](builds.json)，Unity 构建仍为 0 错误、0 警告。使用新生成的测试包及独立空目录再次完整执行，[21 个进程、138 个断言和 4 份回滚备份](menu-summary.json) 全部通过。[检查明细](menu-checks.txt) 与第一轮逐行相同。两轮均不是对玩家存档执行迁移。

- **取消和旧档保护**。v1 点击“暂不升级”，v2 通过 Esc 取消。回到继续按钮，文件哈希不变。v1/v2 的未知货物同时阻止“继续”和“新游戏”，尝试点击不打开覆盖入口。v1 保持玩家 ID 不变，外部将金额从 777 改为 778，旧确认失效并禁止再次提交，保留新金额。
- **备份和升级**。备份目录被占用，确认失败且原档不变。升级事务触发异常，原档不变且已核验的备份仍可读取。v1/v2 升级各自保留旧档，确认同帧双击只进入一次港口，核对资金 777、耐久 42、15 份糖和 0 或 1 轮记忆。覆盖有效 v2 先备份，再创建身份不同、资金 500 的新航程。备份与旧档按 SQLite 完整逻辑和版本对比。至此共四份备份，含两份由相同 v2 合成样本分别生成的独立文件。
- **场景与常规回归**。空档建档、确认失焦、过时版本、损坏和未来版本、继续前损坏、入口缺失、异步加载抛错或返回空值、返回主菜单失败仍能恢复暂停控制、正常覆盖各通过。合计 21 项中的 11 项常规与 10 项旧档回放。
- **截图范围**。只归档不含用户目录的 [v1 确认](v1_cancel-approval.png)、[v2 确认](v2_cancel-approval.png)、[备份失败](backup_fault-rollback.png)、[提交回滚](migration-rollback.png)。批处理模式下仅抓图时将当前 Canvas 临时交由主相机渲染，交互仍走原始 Overlay。未把这些画面作为物理显示器或原生输入法验收凭据。未回放市场交易操作和真实玩家数据。
