param([string]$Name = 'Siphon')
$ErrorActionPreference = 'Stop'
$sourceRoot = $PSScriptRoot
$appRoot = Split-Path -Parent $sourceRoot
$compilerPath = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$wpfRoot = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\WPF'
& $compilerPath /nologo /target:winexe /optimize+ /platform:x64 "/out:$appRoot\$Name.exe" "/win32icon:$appRoot\app.ico" "/win32manifest:$sourceRoot\app.manifest" /reference:System.dll /reference:System.Core.dll /reference:System.Xaml.dll /reference:System.Windows.Forms.dll /reference:System.Web.Extensions.dll "/reference:$wpfRoot\PresentationCore.dll" "/reference:$wpfRoot\PresentationFramework.dll" "/reference:$wpfRoot\WindowsBase.dll" "/resource:$sourceRoot\Ui.xaml,Siphon.Ui.xaml" (Join-Path $sourceRoot 'Core.cs') (Join-Path $sourceRoot 'App.cs') (Join-Path $sourceRoot 'Update.cs') (Join-Path $sourceRoot 'Tests.cs')
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
Write-Output "Built: $appRoot\$Name.exe"
