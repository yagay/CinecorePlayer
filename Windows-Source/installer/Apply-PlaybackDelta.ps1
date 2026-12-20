[CmdletBinding()]
param([string]$InstallDir, [switch]$Rollback)
$ErrorActionPreference = 'Stop'

$manifest = Get-Content (Join-Path $PSScriptRoot 'delta.json') -Raw | ConvertFrom-Json
$names = @('CinecorePlayer2026.dll', 'VideoHost/VideoHost.dll')
if ($manifest.files.Count -ne $names.Count) { throw 'Invalid patch manifest.' }
if (!$InstallDir) {
    $key = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{6F3C2B1E-8E4A-4C57-9B0D-3C1E2A7F5D21}_is1'
    $InstallDir = (Get-ItemProperty $key -Name InstallLocation -ErrorAction SilentlyContinue).InstallLocation
    if (!$InstallDir) { $InstallDir = Join-Path $env:ProgramFiles 'Cinecore Player 2026' }
}
$root = (Resolve-Path -LiteralPath $InstallDir).ProviderPath
if (!(Test-Path -LiteralPath (Join-Path $root 'CinecorePlayer2026.exe') -PathType Leaf)) { throw "CinecorePlayer not found: $root" }
if (Get-Process -Name 'CinecorePlayer2026','VideoHost' -ErrorAction SilentlyContinue) { throw 'Close CinecorePlayer and its VideoHost process before updating.' }
function Get-Hash([string]$Path) { (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash }
$backupRoot = Join-Path $root '.cinecore-playback-delta-backup'
$files = foreach ($name in $names) {
    $entries = @($manifest.files | Where-Object path -ceq $name)
    if ($entries.Count -ne 1) { throw "Invalid entry: $name" }
    $row = $entries[0]
    if ($row.before -notmatch '^[0-9a-fA-F]{64}$' -or $row.after -notmatch '^[0-9a-fA-F]{64}$') { throw "Invalid hashes: $name" }
    $target = Join-Path $root $name
    $backup = Join-Path $backupRoot $name
    $source = if ($Rollback) { $backup } else { Join-Path (Join-Path $PSScriptRoot 'payload') $name }
    $expect = if ($Rollback) { $row.after } else { $row.before }
    $result = if ($Rollback) { $row.before } else { $row.after }
    $found = Get-Hash $target
    if ($found -ine $expect -and $found -ine $result) { throw "Installed file is not from the compatible build, no files changed: $name" }
    if ($found -ine $result -and (Get-Hash $source) -ine $result) { throw "Patch or backup checksum mismatch: $name" }
    if (!$Rollback -and (Test-Path -LiteralPath $backup) -and (Get-Hash $backup) -ine $row.before) { throw "Unexpected previous backup: $name" }
    [pscustomobject]@{Target=$target; Backup=$backup; Source=$source; Expected=$found; Result=$result}
}
$changes = @($files | Where-Object { $_.Expected -ine $_.Result })
if ($changes.Count -eq 0) { Write-Host 'Already at the requested version. No files changed.'; exit 0 }
$temp = Join-Path $root ('.cinecore-update-' + [guid]::NewGuid().ToString('N'))
$done = [System.Collections.Generic.List[object]]::new()
try {
    New-Item -Path $temp -ItemType Directory | Out-Null
    for ($i = 0; $i -lt $changes.Count; $i++) {
        $file = $changes[$i]
        $stage = Join-Path $temp "$i.new"
        $undo = Join-Path $temp "$i.old"
        Copy-Item -LiteralPath $file.Source -Destination $stage
        if ((Get-Hash $stage) -ine $file.Result) { throw 'Staged file checksum mismatch.' }
        if ((Get-Hash $file.Target) -ine $file.Expected) { throw 'The installed file changed during staging.' }
        if (!$Rollback -and !(Test-Path -LiteralPath $file.Backup)) {
            New-Item -ItemType Directory -Path (Split-Path $file.Backup) -Force | Out-Null
            Copy-Item -LiteralPath $file.Target -Destination $file.Backup
            if ((Get-Hash $file.Backup) -ine $file.Expected) { throw 'Backup checksum mismatch.' }
        }
        [IO.File]::Replace($stage, $file.Target, $undo)
        $done.Add(@{Target=$file.Target;Undo=$undo})
        if ((Get-Hash $file.Target) -ine $file.Result) { throw 'Installed file checksum mismatch.' }
    }
} catch {
    $failure = $_
    for ($i = $done.Count - 1; $i -ge 0; $i--) {
        $record = $done[$i]
        try { [IO.File]::Replace($record.Undo, $record.Target, $null) }
        catch { throw "Rollback interrupted. Retained recovery files in $temp. Original failure: $failure" }
    }
    if (Test-Path $temp) { Remove-Item -LiteralPath $temp -Recurse -Force }
    throw $failure
}
Remove-Item -LiteralPath $temp -Recurse -Force
Write-Host $(if ($Rollback) { 'Previous build restored.' } else { 'CinecorePlayer updated. You can start it now.' })
