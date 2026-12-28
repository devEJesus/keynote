param([string]$Exe, [string]$Data, [string]$Label)
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class W {
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int h2, uint flags);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
}
"@
$env:NETNOTE_DATA = $Data
$p = Start-Process -FilePath $Exe -PassThru
while ($p.MainWindowHandle -eq 0) { Start-Sleep -Milliseconds 20; $p.Refresh() }
Start-Sleep -Seconds 3
$h = $p.MainWindowHandle
$p.Refresh(); $idleCpu0 = $p.TotalProcessorTime.TotalMilliseconds
Start-Sleep -Seconds 5
$p.Refresh(); $idleCpu = $p.TotalProcessorTime.TotalMilliseconds - $idleCpu0

# Resize: 120 steps, as fast as the window answers
$cpu0 = $p.TotalProcessorTime.TotalMilliseconds
$watch = [Diagnostics.Stopwatch]::StartNew()
for ($i = 0; $i -lt 120; $i++) {
    $w = 900 + ($i % 40) * 15
    [W]::SetWindowPos($h, [IntPtr]::Zero, 100, 100, $w, 700, 0x0014) | Out-Null  # NOZORDER|NOACTIVATE
}
$resizeMs = $watch.Elapsed.TotalMilliseconds
Start-Sleep -Milliseconds 500

# Scroll: 200 wheel notches, down, over the page
$watch.Restart()
$rect = New-Object W+RECT; [W]::GetWindowRect($h, [ref]$rect) | Out-Null
$lparam = [IntPtr](((($rect.T + 400)) -shl 16) -bor (($rect.L + 700) -band 0xFFFF))
for ($i = 0; $i -lt 200; $i++) {
    [W]::PostMessage($h, 0x020A, [IntPtr](-120 -shl 16), $lparam) | Out-Null   # WM_MOUSEWHEEL down
    Start-Sleep -Milliseconds 8
}
Start-Sleep -Milliseconds 800
$scrollMs = $watch.Elapsed.TotalMilliseconds
$p.Refresh()
$cpu = $p.TotalProcessorTime.TotalMilliseconds - $cpu0
[pscustomobject]@{
    Mode = $Label
    IdleCpuMsPer5s = [math]::Round($idleCpu)
    Resize120Ms = [math]::Round($resizeMs)
    ScrollSendMs = [math]::Round($scrollMs)
    CpuMsResizeAndScroll = [math]::Round($cpu)
    WorkingSetMB = [math]::Round($p.WorkingSet64 / 1MB, 1)
    PrivateMB = [math]::Round($p.PrivateMemorySize64 / 1MB, 1)
}
$p.Kill(); $p.WaitForExit()
