#requires -Version 7.0
# 从仓库根目录用新的 pwsh 进程执行。仅从仓库读原始 C#，编译到内存，结果写 stdout。
[CmdletBinding()]
param([string] $Repo = (Get-Location).Path)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path $Repo).Path
$systems = Join-Path $root 'game/Assets/Scripts/Systems'
$files = @((Get-ChildItem (Join-Path $systems Crew) -File -Filter '*.cs' | Sort-Object Name).FullName)
$files += @('Save/CrewDetails.cs','Save/CrewAgentCodec.cs','Save/Json/SaveJson.cs') | ForEach-Object { Join-Path $systems $_ }
$files += Join-Path $PSScriptRoot 'RecruitmentReview.cs'
$reviewed = @((Join-Path $systems 'Save/SaveSystem.cs'), (Join-Path $root 'game/Assets/Tests/EditMode/SaveSystemTests.cs'),
    (Join-Path $root 'game/Assets/Tests/EditMode/CrewRecruitmentTests.cs'))
"PowerShell $($PSVersionTable.PSVersion) / .NET $([System.Environment]::Version) / $([System.Environment]::OSVersion.VersionString)"
foreach ($path in $files + $reviewed + $PSCommandPath) {
    "SHA256 $((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash) $(Split-Path $path -Leaf)"
}
"Inputs only for static review (not compiled): SaveSystem.cs, SaveSystemTests.cs, CrewRecruitmentTests.cs."
"Scope: rules and CrewAgentCodec in memory. No Unity, SQLite database, or player data."
"Before is a replay of the old algorithm observed during review, not a new run of the old project."
Add-Type -Path $files
[RecruitmentReview]::Verify()
