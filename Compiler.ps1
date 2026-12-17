# Builds MPCManager2.exe with the C# compiler shipped with Windows (.NET Framework 4).
Set-Location -LiteralPath $PSScriptRoot
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) { $csc = "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\csc.exe" }
& $csc /nologo /target:winexe /optimize+ /utf8output /codepage:65001 /out:MPCManager2.exe /win32icon:MPCManager2.ico `
  /r:System.Web.Extensions.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll `
  /resource:force-script.sh,force-script.sh MPCManager2.cs Engine.cs
exit $LASTEXITCODE
