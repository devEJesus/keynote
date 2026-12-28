# Runs a test project (Release, like the release build) and, when something fails, repeats each failure as a workflow annotation:
# the job's log can only be downloaded with admin rights, the annotations can be read by anyone looking at the run.
param([Parameter(Mandatory)] [string] $Project)

$log = "$Project.log"
dotnet test $Project -c Release 2>&1 | Tee-Object -FilePath $log
$code = $LASTEXITCODE

if ($code -ne 0) {
    $lines = Get-Content $log
    for ($i = 0; $i -lt $lines.Count; $i++) {
        if ($lines[$i] -match '^\s+Failed ') {
            $end = [Math]::Min($i + 14, $lines.Count - 1)
            $text = ($lines[$i..$end] | ForEach-Object { $_.TrimEnd() }) -join '%0A'
            Write-Host "::error title=Test failed::$text"
        }
    }
}

exit $code
