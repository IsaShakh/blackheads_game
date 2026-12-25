#requires -Version 7
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/../../../../Game").Path
$work = "$root/Logs/A416/player"
New-Item -ItemType Directory -Force $work | Out-Null
foreach ($variant in 'legacy','reference','local') {
    $log = "$work/$variant.log"
    # A previous player's marker must never be treated as this player's startup.
    [System.IO.File]::WriteAllText($log, '')
    $capture = Join-Path $work ([Guid]::NewGuid().ToString())
    New-Item -ItemType Directory -Path $capture | Out-Null
    $options = "-faceBench -$variant -engineMarkers -screen-fullscreen 0 -screen-width 720 -screen-height 1280 -force-d3d11 -logFile `"$log`""
    $probe = Start-Process -FilePath "$root/Builds/A416/Face.exe" -WorkingDirectory $capture -WindowStyle Hidden -ArgumentList $options -PassThru
    $readings = [ordered]@{}
    $markers = foreach ($phase in 'rest','macro','press','extract','wipe1') {
        "$variant-$phase-start"
        "$variant-$phase-end"
    }
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $peak = 0
    $loading = 0
    while (!$probe.WaitForExit(15)) {
        if ($timer.ElapsedMilliseconds -gt 180000) { throw "Check $log" }
        $probe.Refresh()
        if ($probe.HasExited) { break }
        $peak = [Math]::Max([long] $peak, $probe.PeakWorkingSet64)
        if (!$loading -and (Test-Path $log) -and (Select-String -Quiet -Path $log -Pattern "A416 $variant loadMs=")) {
            $loading = $peak
        }
        if ($readings.Count -ge $markers.Length) { continue }
        $key = $markers[$readings.Count]
        $marker = "$capture/$key.request"
        if (Test-Path -LiteralPath $marker) {
            $ticks = $null
            try {
                $counters = Get-CimInstance -ClassName Win32_PerfRawData_GPUPerformanceCounters_GPUEngine -Filter "Name LIKE 'pid_$($probe.Id)_%engtype_3D'" |
                    Where-Object { $_.Name.StartsWith("pid_$($probe.Id)_") }
                if ($counters) { $ticks = ($counters | Measure-Object -Property RunningTime -Sum).Sum }
            } catch { Write-Warning $_ }
            $readings[$key] = $ticks
            [System.IO.File]::WriteAllText("$marker.done", 'ok')
        }
    }
    if ($probe.ExitCode) { throw "Check $log" }
    "$loading,$peak" | Set-Content "$work/$variant-peak.txt"
    $readings | ConvertTo-Json | Set-Content "$work/$variant-engine.json"
    Get-ChildItem -LiteralPath $capture -Filter "$variant-*.csv" | Copy-Item -Destination $work
    $summary = Select-String -LiteralPath $log -Pattern 'A416 |Exception:|Shader error' | ForEach-Object Line
    $summary
    if (!($summary -match 'collected=1 ') -or ($summary -match 'Exception:|Shader error')) { throw "Check $log" }
}
