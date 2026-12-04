$exe = Join-Path $env:TEMP "dispatch_tests_$PID.exe"
& "$PSScriptRoot\Build.ps1" -Test -OutExe $exe
& $exe
$code = $LASTEXITCODE
Remove-Item $exe
exit $code
