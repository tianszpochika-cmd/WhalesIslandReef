# A02-03 维护源为 game/AgentCore。全部文件核对成功后才可显式恢复硬链接。
[CmdletBinding()]
param([switch]$Link)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$source = Join-Path $root 'game/AgentCore'
$mirror = Join-Path $root 'game/Assets/Scripts/Agent/AgentCore'
$names = @(Get-ChildItem -LiteralPath $source,$mirror -File -Filter '*.cs' |
    Select-Object -ExpandProperty Name | Sort-Object -Unique)
if (!$names.Count) { throw '未找到 AgentCore 源码' }

$copies = @()
foreach ($name in $names) {
    $a = Get-Item -LiteralPath (Join-Path $source $name)
    $b = Get-Item -LiteralPath (Join-Path $mirror $name)
    if (($a.Attributes -bor $b.Attributes) -band [IO.FileAttributes]::ReparsePoint) {
        throw "拒绝符号链接 $name"
    }
    $hash = (Get-FileHash -LiteralPath $a.FullName).Hash
    if ($hash -ne (Get-FileHash -LiteralPath $b.FullName).Hash) {
        throw "分叉，未同步 $name"
    }
    # 文件可能与无关副本存在硬链接。按文件身份核对实际配对。
    $kind = python -c 'import os,sys; print("linked" if os.path.samefile(*sys.argv[1:]) else "copy")' $a.FullName $b.FullName
    if ($LASTEXITCODE -ne 0) { throw "无法检查文件身份 $name" }
    Write-Output "$kind $name"
    if ($kind -eq 'copy') {
        $copies += [pscustomobject]@{Source=$a.FullName; Target=$b.FullName; Hash=$hash}
    }
}
if (!$Link) { return }
foreach ($pair in $copies) {
    $temp = $pair.Target + '.' + [guid]::NewGuid()
    $backup = "$temp.original"
    New-Item -ItemType HardLink -Path $temp -Target $pair.Source | Out-Null
    try {
        if ((Get-FileHash -LiteralPath $temp).Hash -ne $pair.Hash -or
            (Get-FileHash -LiteralPath $pair.Target).Hash -ne $pair.Hash) {
            throw "文件已变化，停止 $($pair.Target)"
        }
        [IO.File]::Replace($temp, $pair.Target, $backup)
        if ((Get-FileHash -LiteralPath $backup).Hash -ne $pair.Hash) {
            throw "并发修改，保留旧副本 $backup"
        }
        Remove-Item -LiteralPath $backup
    } finally {
        if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp }
    }
}
