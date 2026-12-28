param([string]$Exe, [string]$Data, [int]$Runs = 3)
# Starts the app on a data folder; reports time until the window exists, and memory after it has settled.
$env:NETNOTE_DATA = $Data
$rows = @()
for ($i = 0; $i -lt $Runs; $i++) {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $p = Start-Process -FilePath $Exe -PassThru
    $window = $null
    while ($watch.Elapsed.TotalSeconds -lt 30) {
        $p.Refresh()
        if ($p.MainWindowHandle -ne 0) { $window = $watch.Elapsed.TotalMilliseconds; break }
        Start-Sleep -Milliseconds 10
    }
    Start-Sleep -Seconds 4
    $p.Refresh()
    $rows += [pscustomobject]@{
        WindowMs = [math]::Round($window)
        WorkingSetMB = [math]::Round($p.WorkingSet64 / 1MB, 1)
        PrivateMB = [math]::Round($p.PrivateMemorySize64 / 1MB, 1)
        Threads = $p.Threads.Count
    }
    $p.Kill(); $p.WaitForExit()
    Start-Sleep -Milliseconds 500
}
$rows | Format-Table -AutoSize | Out-String
