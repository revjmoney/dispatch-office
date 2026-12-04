param([string]$OutExe = "$PSScriptRoot\DispatchOffice.exe", [switch]$Test)
$ErrorActionPreference = 'Stop'
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$src = @(Get-ChildItem "$PSScriptRoot\src" -Filter *.cs | ForEach-Object { $_.FullName })
$opt = @('/nologo', '/warn:4', '/optimize+', '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll', '/r:System.Management.dll', "/out:$OutExe")
$opt += "/resource:$PSScriptRoot\assets\icon.ico,icon.ico"
if ($Test) { $opt += '/target:exe', '/main:Tests'; $src += @(Get-ChildItem "$PSScriptRoot\tests" -Filter *.cs | ForEach-Object { $_.FullName }) }
else { $opt += '/target:winexe', '/main:Program', "/win32icon:$PSScriptRoot\assets\icon.ico" }
& "$fw\csc.exe" $opt $src
if ($LASTEXITCODE -ne 0) { throw "csc failed ($LASTEXITCODE)" }
"Built $OutExe"
