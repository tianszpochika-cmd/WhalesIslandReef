# A02-02 · 原始检出与规范化候选

2026-12-26，Windows，Git 2.46.2.windows.1，Git LFS 3.5.1，`core.autocrlf=true`。仅在仓库外新建两个本机克隆，均禁用 Git 对象硬链接。不接触当前工作区文件、规则和索引，不改全局配置，不重写历史，不推送。

## 结论和审查建议

- 基准为 `ff065e72e2536cefb62562ba7627dd3567fd3c66`。重新检出 HEAD 的 361 份文件后，状态显示 97 个修改。这与原工作区的状态缓存、真实编辑、未跟踪项分开统计。不能拿 97 替代 [A02-01](../../../A02-工程与存档保护.md) 的工作区清单。
- HEAD 中 84 个文本对象为 CRLF，3 个混合行尾文件是 GameManager.cs、CameraFollow.cs、MainMenuController.cs。另 10 个对象受 [game/.gitattributes](../../../../../../game/.gitattributes) 的 LFS 规则管理，但 HEAD 留的是完整二进制。初次检出告警 10 项，`git lfs ls-files` 为空。忽略行尾 CR 后只剩这 10 项。
- 建议保留现有规则，只在干净基底单独规范化 `game`，让索引文本存 LF、工作区依规则检出 CRLF，把旧二进制纳入现行 LFS。候选提交 `e6c6843e96de9c94eda6d56ef04190e72d39df64` 只存在于本机隔离克隆。逐个核对 Git 对象，87 项仅 CRLF 变 LF，10 项变为三行 LFS 指针，其余 264 项不变。
- 再从候选本地克隆，`git status --porcelain` 为空，`git lfs fsck --objects HEAD` 和 `--pointers HEAD` 均通过。两份工作树 361 个文件逐字节一致。旧提交 10 份二进制内容、指针中的 SHA-256 及大小、再次检出文件逐一吻合，合计 22,157,814 字节。
- 主 Agent 在另一份隔离工程用 Unity 6000.0.80f1 导入。复核本机 gitimport.log 的 FBX 和字体导入记录，gitimport.xml 中 7 项 EditMode 原始用例与 [A01 CSV](../EditMode-summary.csv) 逐名相符，全部通过，耗时 1.3022254 秒。导入后重新核对 10 份二进制散列，均与下表一致。该结果只适用于旧基准的重新检出与导入，当前工作区新增测试另验。
- 主工作区尚未采用候选。合流前独立审查与当日编辑冲突。不要整批套用或在脏工作区运行规范化。若后续获准发布，须额外校验远端 LFS 可用性及容量；仅复制补丁不会携带二进制对象。保留完整原文件和 LFS 对象，禁止重写旧历史。

## 十份二进制的原始 SHA-256

| 路径（相对 game/Assets） | 字节 | SHA-256 |
|---|---:|---|
| `Art/Placeholder/Models/Crew/ph_crew_male.fbx` | 2399964 | `edd4fde3a73afe2a22ddb5a10a215373a0880d9a4ee32a0815879a260b8e8445` |
| `Art/Placeholder/Models/Ships/ph_ship_fishing.fbx` | 33516 | `703bf8f7f2127030e02b97d1851897dc38c72da83622a0a0b2eef07f23c66bed` |
| `Art/Placeholder/Textures/ph_crew_clothed_light.png` | 189 | `c8a975424739500699e27618f1e57ece309dff5ffeff657f4ae3c3c7a309eb57` |
| `Art/Placeholder/Textures/ph_flower.png` | 187 | `ad1d9a6f9c27456e57039381788762ef22e12fa7ee49a8958c169a4c38a64b81` |
| `Art/Placeholder/Textures/ph_flower2.png` | 557 | `12518ebf285cdcc9a07bdb5a0a6acc680265fb73e15c7fe8cbd59990427a2133` |
| `Art/Placeholder/Textures/ph_grass.png` | 161 | `68dd696becf6d86daf429da989bf2c600dee90315966f85f25783e062856faa2` |
| `Art/Placeholder/Textures/ph_palm_leaves.png` | 189 | `9fa3f2044eb723c00fb9f81f2576931fedfa3ba29ab6e8525cd1766c2837df31` |
| `Art/Placeholder/Textures/ph_rock.png` | 183 | `1f9778d24f647a9d035883c3013a2dfdfe46c005809618f7caebc543b8f1f455` |
| `Plugins/x86_64/sqlite3.dll` | 3285504 | `ab57d0437795ecc757cb693f32ea224173fa9856594d95cfa6b5033e645cd1ec` |
| `Resources/Fonts/ph_font_noto_sans_cjk_sc.otf` | 16437364 | `2c76254f6fc379fddfce0a7e84fb5385bb135d3e399294f6eeb6680d0365b74b` |

## 复跑

在仓库根用 PowerShell 7.4+ 执行，所有暂存和本地提交都限定在新建克隆。复跑时提交时间和候选提交号会变。核验结果以检出字节、属性和 LFS 对象为准。

```powershell
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$source = (Resolve-Path '.').Path
$base = Join-Path ([IO.Path]::GetTempPath()) ("wir-a02-" + [guid]::NewGuid())
$raw = Join-Path $base 'raw'
$check = Join-Path $base 'recheck'
New-Item -ItemType Directory -Path $base | Out-Null
git clone --local --no-hardlinks --no-checkout --no-tags --single-branch $source $raw
git -C $raw checkout --detach ff065e72e2536cefb62562ba7627dd3567fd3c66
git -C $raw status --short
git -C $raw diff --ignore-cr-at-eol --numstat
git -C $raw ls-files --eol
git -C $raw lfs ls-files
git -C $raw switch -c wir-normalization
git -C $raw add --renormalize -- game
$diff = @(git -C $raw diff --cached --ignore-cr-at-eol --numstat)
if ($diff.Count -ne 10 -or @($diff | Where-Object { $_ -notmatch '^-\s+-\s+game/' }).Count) {
    throw 'Unexpected content change'
}
git -C $raw -c user.name="WIR isolated QA" -c user.email="qa@example.invalid" commit --no-gpg-sign -m "QA: test CRLF and LFS normalization in disposable clone"
git clone --local --no-hardlinks --branch wir-normalization --single-branch $raw $check
if (git -C $check status --porcelain) { throw 'Changed files on re-checkout' }
git -C $check lfs fsck --objects HEAD
git -C $check lfs fsck --pointers HEAD
$items = @(git -C $check lfs ls-files -l)
if ($items.Count -ne 10) { throw 'Unexpected LFS count' }
foreach ($line in $items) {
    if ($line -notmatch '^([0-9a-f]{64}) \* (.+)$') { throw $line }
    $hash = $Matches[1]
    $name = $Matches[2]
    if ((Get-FileHash -LiteralPath (Join-Path $check $name)).Hash -ne $hash) { throw $name }
    $old = git -C $check rev-parse "HEAD^:$name"
    if ((git -C $check hash-object --no-filters -- $name) -ne $old) { throw $name }
}
```

失败时只保留本次临时克隆和日志供分析，原工程无需回滚。主工作区的合流按 A02 独立审查，不把用户正在编辑的文件混入候选。
