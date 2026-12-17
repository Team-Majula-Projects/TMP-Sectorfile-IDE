[CmdletBinding()]
param(
    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'artifacts'),
    [ValidatePattern('^\d+\.\d+\.\d+$')]
    [string]$Version = '1.0.0',
    [string]$Dotnet = 'dotnet',
    [string]$MakeNsis = 'makensis'
)

$ErrorActionPreference = 'Stop'
$dotnetPath = (Get-Command $Dotnet -CommandType Application).Source
$nsisPath = (Get-Command $MakeNsis -CommandType Application).Source
$nsisLicense = Join-Path (Split-Path -Parent $nsisPath) 'COPYING'
if (-not (Test-Path -LiteralPath $nsisLicense)) {
    $nsisLicense = Join-Path (Split-Path -Parent (Split-Path -Parent $nsisPath)) 'COPYING'
}

$projectDirectory = Join-Path $PSScriptRoot 'CSharp/TmpSectorEditor'
$project = Join-Path $projectDirectory 'TmpSectorEditor.csproj'
$packageName = "TMP-Sectorfile-IDE-$Version-win-x64"
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
$temporaryRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$staging = Join-Path $temporaryRoot ("tmp-sector-build-" + [Guid]::NewGuid().ToString('N'))

try {
    $publish = Join-Path $staging 'publish'
    & $dotnetPath publish $project -c Release -r win-x64 --self-contained true `
        '-p:PublishSingleFile=true' '-p:IncludeNativeLibrariesForSelfExtract=true' `
        '-p:EnableCompressionInSingleFile=true' '-p:DebugType=embedded' "-p:Version=$Version" `
        -o $publish --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Application publish failed.' }

    $app = Join-Path $publish 'TmpSectorEditor.exe'
    if (-not (Test-Path -LiteralPath $app) -or @(Get-ChildItem -LiteralPath $publish -Force).Count -ne 1) {
        throw 'Expected a single, self-contained application executable.'
    }

    $assets = Get-Content -LiteralPath (Join-Path $projectDirectory 'obj/project.assets.json') -Raw | ConvertFrom-Json
    $packages = $assets.packageFolders.PSObject.Properties.Name
    $runtime = $assets.project.frameworks.PSObject.Properties.Value.downloadDependencies |
        Where-Object name -eq 'Microsoft.NETCore.App.Runtime.win-x64'
    $runtimeVersion = $runtime.version.Trim('[',']').Split(',')[0].Trim()
    $runtimeRoot = $packages | ForEach-Object {
        Join-Path $_ "microsoft.netcore.app.runtime.win-x64/$runtimeVersion"
    } | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
    $desktopRoot = $packages | ForEach-Object {
        Join-Path $_ "microsoft.windowsdesktop.app.runtime.win-x64/$runtimeVersion"
    } | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1

    $notices = Join-Path $staging 'ThirdPartyNotices.txt'
    @(
        'TMP Sectorfile IDE — Third-party notices'
        ''
        ".NET Runtime $runtimeVersion and Microsoft.Data.Sqlite"
        (Get-Content -LiteralPath (Join-Path $runtimeRoot 'LICENSE.TXT') -Raw)
        (Get-Content -LiteralPath (Join-Path $runtimeRoot 'THIRD-PARTY-NOTICES.TXT') -Raw)
        ".NET Windows Desktop Runtime $runtimeVersion"
        (Get-Content -LiteralPath (Join-Path $desktopRoot 'LICENSE') -Raw)
        'SQLitePCLRaw: Copyright 2014–2026 SourceGear, LLC'
        (Get-Content -LiteralPath (Join-Path $PSScriptRoot 'packaging/notices/SQLitePCLRaw.txt') -Raw)
        'SQLite is in the public domain: https://sqlite.org/copyright.html'
        'Coordinate reference data: https://github.com/OSGeo/PROJ/tree/9.5.1/data/sql'
        'EPSG terms of use: https://epsg.org/terms-of-use.html'
        ''
        'Installer components from NSIS'
        (Get-Content -LiteralPath $nsisLicense -Raw)
    ) | Set-Content -LiteralPath $notices -Encoding UTF8

    $setup = Join-Path $staging "$packageName-Setup.exe"
    $installer = Join-Path $PSScriptRoot 'packaging/TmpSectorEditor.nsi'
    $formats = Get-Content -LiteralPath (Join-Path $projectDirectory 'Resources/formats.json') -Raw | ConvertFrom-Json
    $extensions = @($formats.extensions | Where-Object { $_ -ne '.txt' } | Sort-Object -Unique)
    if (-not $extensions.Count -or ($extensions -notmatch '^\.[a-z0-9]+$')) {
        throw 'Invalid sector file extensions in formats.json.'
    }
    $associationInclude = Join-Path $staging 'SectorExtensions.nsh'
    @(
        '!macro ForEachSectorExtension CALLBACK'
        foreach ($extension in $extensions) {
            '  !insertmacro ${{CALLBACK}} "{0}"' -f $extension
        }
        '!macroend'
    ) | Set-Content -LiteralPath $associationInclude -Encoding ascii
    & $nsisPath /WX /INPUTCHARSET UTF8 "/DPACKAGE_VERSION=$Version" "/DAPP_EXE=$app" "/DSETUP_EXE=$setup" "/DNOTICES_FILE=$notices" "/DASSOCIATION_INCLUDE=$associationInclude" $installer
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $setup)) { throw 'Installer build failed.' }

    New-Item -ItemType Directory -Force -Path $output | Out-Null
    Copy-Item -LiteralPath $app -Destination (Join-Path $output "$packageName.exe")
    Copy-Item -LiteralPath $setup,$notices -Destination $output
    Get-ChildItem -LiteralPath $output -File |
        Where-Object Name -In "$packageName.exe","$packageName-Setup.exe",'ThirdPartyNotices.txt' |
        ForEach-Object { "$((Get-FileHash -LiteralPath $_.FullName).Hash)  $($_.Name)" } |
        Set-Content -LiteralPath (Join-Path $output 'SHA256SUMS.txt') -Encoding ascii
}
finally {
    if (Test-Path -LiteralPath $staging) {
        $stagingPath = (Resolve-Path -LiteralPath $staging).ProviderPath
        $tempPrefix = [IO.Path]::TrimEndingDirectorySeparator($temporaryRoot) + [IO.Path]::DirectorySeparatorChar
        if ($stagingPath.StartsWith($tempPrefix + 'tmp-sector-build-', [StringComparison]::OrdinalIgnoreCase)) {
            Remove-Item -LiteralPath $stagingPath -Recurse -Force
        }
    }
}
