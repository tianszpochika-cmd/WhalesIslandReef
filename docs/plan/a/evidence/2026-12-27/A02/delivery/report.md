# 航次账本在 .NET 9 与 Unity Mono 之间的互读

2026-12-27，Windows x64，Unity 6000.0.80f1 附带的 Mono 6.13。全部操作使用离线夹具副本。没有启动 Unity 编辑器或打开正式玩家存档。

## 原因与修复

旧验证器在独立 Mono 上读取两份 .NET 新档时进入 `PassageTrail.Decode`，均报“航次凭证不一致”。起初用 Unity 自带 x86 的 `mono.exe` 及 Windows x86 SQLite 复现，最终用 Unity 附带的 x64 嵌入式 Mono 和项目原始 x64 SQLite 库验证。

[原始样本的数字对照](numbers.json)显示，重存的正文从 26,754 个字符变为 26,901 个字符。两边各 5,911 个 JSON 词元，仅 147 个浮点词元书写不同，逐一按 binary64 还原后 0 个数值改变。例如同一个数的两种写法为 `0.03362030480467528` 与 `0.033620304804675281`。原因是两个运行库的 R 输出形式不同。原有 `NET5_0_OR_GREATER` 仅对 .NET 读取 Mono 的情况提供额外数字格式核验。

兼容处理保留现有数值、结构、历史关联及常规校验。解析器对最后一项为 check 的航次对象额外保留正文。常规校验失败时，只在原始字节的摘要完全匹配，且按当前运行库重新解析后严格等于已经通过校验的类型化正文时接受。未加入数值容差，不向存档写入新版本。读取同一历史时采用原有数值规则。

## 验证

- [使用两个运行库独立生成的世界](independent-worlds.json)与[使用首轮原档经对端重存](roundtrip.json)均通过。每轮从 .NET 交给 Mono 和反向各覆盖换购前后重读、对端重存和原端再读。独立副本还在对端运行真实交船事务并由原运行库重读。两端都从 2,862 扣去 2,778，余 84，船型 sloop，保留 11 个已结航次。
- [精简回归日志](checks.txt)包含每次 9 份 SQLite 结构合法的异常快照。一个 ULP 的变化、另一数值替换、错误摘要、非有限数、重复键、重复标记、额外字段、顶层重排后按非规范顺序重签，以及折返相同角度的非规范输入，均被两端拒绝，拒绝后文件字节不变。
- 兼容处理不改变原有类型校验对普通对象键顺序的行为。原 .NET 常规路径会接受只互换顶层 version、owner 并保留原类型化摘要，也会接受仅对嵌套船体字典调序并按该顺序重算摘要。独立试验中的更严船体键序核验只对新后备路径生效，未纳入已交付候选。摘要是本地一致性检查，未提供防主动重签的授权机制。
- 不涵盖 Unity 场景加载、真实键鼠或发行版 IL2CPP。需要使用 x64 Python，且本机有项目指定 Unity 版本、.NET 9 和原生 SQLite 库。

## 运行

在已集成项目根目录执行。第二条命令可另传 `--mono-fixtures` 指向独立生成的 Mono 样本目录。省略该项时使用第一轮 Mono 的已核验重存件。

```powershell
$job = Join-Path $env:USERPROFILE ("WhalesIslandReef-Local\yard-interop-" + (Get-Date -Format "yyyyMMdd-HHmmss"))
python -B tools/yard-review/run.py --out (Join-Path $job 'sailing')
python -B tools/yard-review/interop.py --fixtures (Join-Path $job 'sailing/fixtures') --out (Join-Path $job 'check')
```
