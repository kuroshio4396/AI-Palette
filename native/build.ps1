$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (!(Test-Path -LiteralPath $framework)) { $framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319' }
$options = @('/nologo','/optimize+','/codepage:65001','/platform:anycpu','/target:exe',"/out:$PSScriptRoot\PaletteHost.exe","/resource:$PSScriptRoot\colors.json,colors.json")
foreach ($dll in 'System','System.Core','System.Net.Http','System.Security','System.Xaml','System.Xml','System.Drawing','System.Windows.Forms','System.Web.Extensions','WPF\WindowsBase','WPF\PresentationFramework','WPF\PresentationCore','WPF\UIAutomationProvider','WPF\UIAutomationTypes') {
    $options += '/reference:' + (Join-Path $framework ($dll + '.dll'))
}
foreach ($file in Get-ChildItem -LiteralPath "$PSScriptRoot\source" -Filter '*.xaml') { $options += '/resource:' + $file.FullName + ',' + $file.Name }
$code = @(Get-ChildItem -LiteralPath "$PSScriptRoot\source" -Filter '*.cs' | ForEach-Object FullName)
& (Join-Path $framework 'csc.exe') @options @code "$PSScriptRoot\PaletteHost.cs"
exit $LASTEXITCODE
