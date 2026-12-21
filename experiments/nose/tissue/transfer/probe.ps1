# Run from the repository root. Build a disposable copy so that automatic
# player build migrations never touch the shared project settings.
param(
    [string]$Editor = 'D:\apps\Unity\6000.3.31f1\Editor\Unity.exe',
    [string]$Cli = "$env:LOCALAPPDATA\Packages\UnityTechnologies.UnityHub_2vrhnee42bhxm\LocalCache\Local\Unity\bin\unity.exe"
)
$ErrorActionPreference = 'Stop'
$logs = "$PWD/Game/Logs/A22"
$copy = "$PWD/Game/Builds/Transfer-$([guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Path $copy,$logs -Force | Out-Null
Copy-Item -LiteralPath Game/Assets,Game/Packages,Game/ProjectSettings -Destination $copy -Recurse
& $Cli run $copy --editor-path $Editor --log-file "$logs/probe-build.log" --no-tail -- -buildTarget Win64 -executeMethod Blackheads.Face.Editor.TissueReview.BuildProbe
if ($LASTEXITCODE) { throw "Probe build failed" }
foreach ($rate in 0,60,30) {
    $log = "$logs/player-$rate.log"
    $arguments = "-tissueBench -transferBench -tissue$rate -screen-fullscreen 0 -screen-width 720 -screen-height 960 -force-d3d11 -logFile `"$log`""
    $player = Start-Process -FilePath "$copy/Builds/A21/Nose.exe" -WindowStyle Hidden -ArgumentList $arguments -PassThru
    $sample = @()
    $time = [Diagnostics.Stopwatch]::StartNew()
    while (!$player.HasExited -and $time.Elapsed.TotalSeconds -lt 90) {
        Start-Sleep -Milliseconds 1000
        if (!$rate -or $player.HasExited -or !(Test-Path -LiteralPath $log)) { continue }
        $before = @(Select-String -LiteralPath $log -Pattern 'A2.1 start pass').Count
        if (!$before) { continue }
        $counters = Get-CimInstance Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine -Filter "Name LIKE 'pid_$($player.Id)_%engtype_3D'"
        $after = @(Select-String -LiteralPath $log -Pattern 'A2.1 start pass').Count
        if ($before -eq $after -and $counters) {
            $sample += [pscustomobject]@{
                pass = $before-1
                seconds = [math]::Round($time.Elapsed.TotalSeconds,2)
                percent = ($counters | Measure-Object -Property UtilizationPercentage -Sum).Sum
            }
        }
    }
    if (!$player.HasExited -or $player.ExitCode) { throw "Check $log" }
    if ($sample) { $sample | Export-Csv "$logs/gpu-$rate.csv" -NoTypeInformation }
    Select-String -LiteralPath $log -Pattern 'A2.1 pass|A2.1 device|A22 carried' | ForEach-Object Line
}
