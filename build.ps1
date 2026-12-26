# Builds Caffeine.exe with the C# compiler that ships with Windows (.NET Framework 4).
$ErrorActionPreference = 'Stop'
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /target:winexe /optimize+ "/out:$PSScriptRoot\Caffeine.exe" /r:System.Windows.Forms.dll /r:System.Drawing.dll "$PSScriptRoot\Caffeine.cs"
exit $LASTEXITCODE
