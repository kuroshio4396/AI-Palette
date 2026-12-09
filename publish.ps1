param(
    [string]$OutDir = (Join-Path $PSScriptRoot 'dist'),
    [string]$CatalogPath
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
if (!$CatalogPath) {
    $CatalogPath = Join-Path $PSScriptRoot 'colors.json'
    if (!(Test-Path -LiteralPath $CatalogPath)) { $CatalogPath = Join-Path (Split-Path $PSScriptRoot) 'colors.json' }
}
# Publish from an explicit inventory. The build only sees the clean source tree.
$publicFiles = @(
    '.gitignore','README.md','app.manifest','palette.ico','build.ps1','publish.ps1',
    'Core/Catalog.cs','Core/PerceptualColor.cs','Core/AiConnection.cs','Core/AiColorService.cs',
    'Client/Shell.cs','Client/Browser.cs','Client/Converters.cs','Client/Flowers.cs','Client/AiFinder.cs','Client/ApiDialog.cs',
    'Client/DesignHandoff.cs','Client/HandoffPanel.cs','Views/Handoff.xaml',
    'Views/Main.xaml','Views/Browser.xaml','Views/ApiSettings.xaml',
    'Themes/Gallery.xaml','Themes/Paper.xaml','Themes/Studio.xaml','Themes/Celadon.xaml','Themes/Indigo.xaml',
    'Tests/Verify.cs','Tests/AiVerify.cs','Tests/MemoryVerify.cs',
    'Design/UI委托书.md','Design/Gallery.md','Design/Paper.md','Design/Studio.md','Design/Celadon.md','Design/Indigo.md'
)
$temporaryRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$workName = 'ai-palette-publish-' + [guid]::NewGuid().ToString('N')
$work = Join-Path $temporaryRoot $workName
$clean = Join-Path $work 'source'
$runtime = Join-Path $work 'app'
$output = [IO.Directory]::CreateDirectory($OutDir).FullName
[void][IO.Directory]::CreateDirectory($clean)
try {
    foreach ($relative in @($publicFiles + 'colors.json')) {
        $source = if ($relative -eq 'colors.json') { $CatalogPath } else { Join-Path $PSScriptRoot $relative }
        $item = Get-Item -LiteralPath $source
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Unexpected link in release: $relative" }
        $target = Join-Path $clean $relative
        [void][IO.Directory]::CreateDirectory((Split-Path $target))
        [IO.File]::Copy($item.FullName,$target)
        if ($relative -ne 'palette.ico') {
            $text = [IO.File]::ReadAllText($target)
            if ($text -cmatch '(?<![A-Za-z0-9])(?:sk-[A-Za-z0-9_-]{20,}|AIza[0-9A-Za-z_-]{35}|github_pat_[A-Za-z0-9_]{24,}|gh[pousr]_[0-9A-Za-z]{30,})|-----BEGIN (?:RSA |EC |OPENSSH )?PRIVATE KEY-----') {
                throw "Possible credential in $relative. Review that file before publishing."
            }
        }
    }
    & (Join-Path $clean 'build.ps1') -CatalogPath (Join-Path $clean 'colors.json') -OutDir $runtime
    $exe = 'AI调色盘.exe'
    if (@(Get-ChildItem -LiteralPath $runtime -Force).Count -ne 1 -or !(Test-Path -LiteralPath (Join-Path $runtime $exe) -PathType Leaf)) { throw 'Unexpected runtime package contents' }
    $packages = [ordered]@{'AI调色盘-Windows.zip'=$runtime; 'AI调色盘-GitHub源码.zip'=$clean}
    foreach ($name in $packages.Keys) {
        $zip = Join-Path $work $name
        [IO.Compression.ZipFile]::CreateFromDirectory($packages[$name],$zip,[IO.Compression.CompressionLevel]::Optimal,$false)
        $archive = [IO.Compression.ZipFile]::OpenRead($zip)
        try {
            $expected = if ($name -eq 'AI调色盘-Windows.zip') { @($exe) } else { $publicFiles + 'colors.json' }
            $actual = @($archive.Entries | ForEach-Object { $_.FullName.Replace('\','/') })
            if (Compare-Object -CaseSensitive -ReferenceObject @($expected) -DifferenceObject $actual) { throw "Archive contents changed: $name" }
        } finally { $archive.Dispose() }
    }
    foreach ($name in $packages.Keys) {
        $target = Join-Path $output $name
        $incoming = Join-Path $output ($name+'.'+[guid]::NewGuid().ToString('N')+'.tmp')
        try {
            [IO.File]::Copy((Join-Path $work $name),$incoming)
            if ([IO.File]::Exists($target)) { [IO.File]::Replace($incoming,$target,[System.Management.Automation.Language.NullString]::Value) } else { [IO.File]::Move($incoming,$target) }
        } finally { if ([IO.File]::Exists($incoming)) { [IO.File]::Delete($incoming) } }
        Write-Output $target
    }
} finally {
    $resolved = (Resolve-Path -LiteralPath $work).Path
    $expectedPath = [IO.Path]::GetFullPath((Join-Path $temporaryRoot $workName))
    if ($resolved -eq $expectedPath -and (Split-Path $resolved -Leaf) -eq $workName) { Remove-Item -LiteralPath $resolved -Recurse -Force }
}
