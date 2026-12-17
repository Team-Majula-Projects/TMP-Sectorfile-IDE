param([switch]$OpenSettings)

$ErrorActionPreference = 'Stop'
$editorPath = Join-Path $PSScriptRoot 'dist\TmpSectorEditor.exe'
if (-not (Test-Path -LiteralPath $editorPath -PathType Leaf)) {
    throw 'Build the editor first: dist\TmpSectorEditor.exe was not found.'
}
$formats = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'CSharp\TmpSectorEditor\Resources\formats.json') -Raw | ConvertFrom-Json
$extensions = @($formats.extensions | Where-Object { $_ -ne '.txt' } | Sort-Object -Unique)
$classes = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey('Software\Classes')
$progId = 'TMP.SectorEditor.SectorFile'
$productName = 'TMP Sectorfile IDE'
$capabilities = 'Software\TMP\SectorEditor\Capabilities'
$backupPath = Join-Path $PSScriptRoot ('file-associations-backup-' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff') + '.json')
$backup = foreach ($extension in $extensions) {
    $key = $classes.OpenSubKey($extension)
    try {
        [pscustomobject]@{ Extension = $extension; Default = $(if ($key) { $key.GetValue('') } else { $null }) }
    } finally { if ($key) { $key.Dispose() } }
}
$backup | ConvertTo-Json | Set-Content -LiteralPath $backupPath -Encoding UTF8
function Set-RegistryValue([string]$Path, [string]$Name, [string]$Value) {
    $key = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey($Path)
    try { $key.SetValue($Name, $Value, [Microsoft.Win32.RegistryValueKind]::String) }
    finally { $key.Dispose() }
}
try {
    Set-RegistryValue "Software\Classes\$progId" '' 'TMP / Aurora sector file'
    Set-RegistryValue "Software\Classes\$progId\DefaultIcon" '' ('"' + $editorPath + '",0')
    Set-RegistryValue "Software\Classes\$progId\shell\open\command" '' ('"' + $editorPath + '" "%1"')
    Set-RegistryValue $capabilities 'ApplicationName' $productName
    Set-RegistryValue $capabilities 'ApplicationDescription' 'IVAO Aurora sector file editor'
    $applications = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey('Software\RegisteredApplications')
    try {
        $applications.SetValue($productName,$capabilities,[Microsoft.Win32.RegistryValueKind]::String)
        if ($applications.GetValue('TMP Sector Editor') -eq $capabilities) { $applications.DeleteValue('TMP Sector Editor',$false) }
    } finally { $applications.Dispose() }
    $overrides = @()
    foreach ($extension in $extensions) {
        Set-RegistryValue "Software\Classes\$extension" '' $progId
        Set-RegistryValue "Software\Classes\$extension\OpenWithProgids" $progId ''
        Set-RegistryValue 'Software\TMP\SectorEditor\Capabilities\FileAssociations' $extension $progId
        $choice = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey("Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\$extension\UserChoice")
        try { if ($choice -and $choice.GetValue('ProgId') -ne $progId) { $overrides += $extension } }
        finally { if ($choice) { $choice.Dispose() } }
    }
} finally { $classes.Dispose() }
if (-not ('TmpAssociationShell' -as [type])) {
    Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class TmpAssociationShell {
    [DllImport("shell32.dll")]
    public static extern void SHChangeNotify(uint eventId, uint flags, IntPtr item1, IntPtr item2);
}
'@
}
[TmpAssociationShell]::SHChangeNotify(0x08000000, 0, [IntPtr]::Zero, [IntPtr]::Zero)
Write-Output "Registered $($extensions.Count) extensions for $editorPath"
Write-Output "Previous extension defaults saved to $backupPath"
if ($overrides.Count) { Write-Output "Windows user defaults require manual selection: $($overrides -join ', ')" }
if ($OpenSettings) { Start-Process 'ms-settings:defaultapps' }
