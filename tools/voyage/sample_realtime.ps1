# Read resident and private bytes only for the marked test player.
param(
    [Parameter(Mandatory=$true)][string] $OutputDirectory
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $OutputDirectory).Path
if (!(Test-Path -LiteralPath (Join-Path $root '.voyage-lab') -PathType Leaf) -or
    !(Test-Path -LiteralPath (Join-Path $root 'game/Assets/RealtimeProbe.cs') -PathType Leaf)) {
    throw 'Expected marked external realtime build'
}
$file = Join-Path $root 'working-set.csv'
if (Test-Path -LiteralPath $file) { throw 'Choose a fresh player' }
$player = [IO.Path]::GetFullPath((Join-Path $root 'TestPlayer/WhalesIslandReef.exe'))
$trace = [IO.StreamWriter]::new($file, $false)
$trace.AutoFlush = $true
$trace.WriteLine('timestamp,wallMs,processId,elapsedMs,resident,private,handles,threads')
$clock = [Diagnostics.Stopwatch]::StartNew()
try {
    while ($clock.Elapsed.TotalMinutes -lt 95) {
        if (Test-Path -LiteralPath $player -PathType Leaf) {
            foreach ($worker in [Diagnostics.Process]::GetProcessesByName('WhalesIslandReef')) {
                try {
                    if ($worker.HasExited -or $worker.MainModule.FileName -ne $player) { continue }
                    $elapsed = [long]([DateTime]::UtcNow - $worker.StartTime.ToUniversalTime()).TotalMilliseconds
                    $trace.WriteLine((@([DateTime]::UtcNow.ToString('o'),$clock.ElapsedMilliseconds,
                        $worker.Id,$elapsed,$worker.WorkingSet64,$worker.PrivateMemorySize64,
                        $worker.HandleCount,$worker.Threads.Count) -join ','))
                } catch [InvalidOperationException] {
                    if (!$worker.HasExited) { throw }
                } catch [ComponentModel.Win32Exception] {
                    if (!$worker.HasExited) { throw }
                } finally { $worker.Dispose() }
            }
        }
        $report = Join-Path $root 'runtime.json'
        if (Test-Path -LiteralPath $report -PathType Leaf) {
            try { $data = @(Get-Content -LiteralPath $report -Raw | ConvertFrom-Json) }
            catch { $data = @() }
            if ($data.Count -ge 5 -or ($data.Count -gt 0 -and !$data[-1].stats)) { break }
        }
        Start-Sleep -Milliseconds 1000
    }
} finally { $trace.Dispose() }
