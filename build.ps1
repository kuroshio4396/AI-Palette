param(
    [string]$CatalogPath,
    [string]$OutDir = (Join-Path $PSScriptRoot 'bin'),
    [switch]$Verify
)
$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (!(Test-Path -LiteralPath $framework)) { $framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319' }
if (!$CatalogPath) {
    $CatalogPath = Join-Path $PSScriptRoot 'colors.json'
    if (!(Test-Path -LiteralPath $CatalogPath)) { $CatalogPath = Join-Path (Split-Path $PSScriptRoot) 'colors.json' }
}
$catalog = (Resolve-Path -LiteralPath $CatalogPath).Path
$dest = [IO.Directory]::CreateDirectory($OutDir).FullName
$compiler = Join-Path $framework 'csc.exe'
$refs = @('System.dll','System.Core.dll','System.Net.Http.dll','System.Security.dll','System.Xaml.dll','System.Xml.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Web.Extensions.dll','WPF\WindowsBase.dll','WPF\PresentationFramework.dll','WPF\PresentationCore.dll','WPF\UIAutomationProvider.dll','WPF\UIAutomationTypes.dll')
$options = @('/nologo','/optimize+','/codepage:65001','/platform:anycpu',"/win32manifest:$PSScriptRoot\app.manifest","/win32icon:$PSScriptRoot\palette.ico","/resource:$catalog,colors.json")
foreach ($ref in $refs) { $options += '/reference:' + (Join-Path $framework $ref) }
foreach ($folder in 'Views','Themes') {
    foreach ($file in Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot $folder) -Filter '*.xaml') {
        $options += '/resource:' + $file.FullName + ',' + $file.Name
    }
}
$code = @(Get-ChildItem -Path "$PSScriptRoot\Core\*.cs","$PSScriptRoot\Client\*.cs" | ForEach-Object FullName)
$exeName = 'AI' + [char]0x8C03 + [char]0x8272 + [char]0x76D8 + '.exe'
& $compiler @options '/target:winexe' "/out:$dest\$exeName" @code
if ($LASTEXITCODE) { throw "Build failed ($LASTEXITCODE)" }
if ($Verify) {
    $checker = Join-Path $dest 'Verify.exe'
    $tests = @(Get-ChildItem -Path "$PSScriptRoot\Tests\*.cs" | ForEach-Object FullName)
    & $compiler @options '/target:exe'  '/main:Palette.Verify' "/out:$checker" @code @tests
    if ($LASTEXITCODE) { throw "Test build failed ($LASTEXITCODE)" }
    & $checker $dest
    if ($LASTEXITCODE) { throw "Verification failed ($LASTEXITCODE)" }
}
