# 编译出单个文件：蓝牙电量.exe
$ErrorActionPreference = 'Stop'
$d = $PSScriptRoot
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$opt = '/nologo','/optimize+','/codepage:65001','/target:winexe','/r:System.Windows.Forms.dll','/r:System.Drawing.dll'
$out = Join-Path $d '蓝牙电量.exe'
& $csc $opt "/out:$d\tmp.exe" "$d\App.cs" "$d\Bt.cs"
if ($LASTEXITCODE) { throw '编译失败' }
Start-Process "$d\tmp.exe" -ArgumentList 'icon', "`"$d\app.ico`"" -Wait
& $csc $opt "/win32icon:$d\app.ico" "/out:$out" "$d\App.cs" "$d\Bt.cs"
if ($LASTEXITCODE) { throw '编译失败' }
Remove-Item "$d\tmp.exe"
Get-Item $out | Select-Object Name, Length
