# Builds the Microsoft Store package (.msix) for Sinhala Screen Translator.
#
#   powershell -ExecutionPolicy Bypass -File packaging\build-msix.ps1
#   powershell -ExecutionPolicy Bypass -File packaging\build-msix.ps1 -Version 1.0.1
#   powershell -ExecutionPolicy Bypass -File packaging\build-msix.ps1 -Install    (try it on this PC; needs Developer Mode)
#
# The package is left unsigned on purpose: the Microsoft Store signs it when you upload it.
# Before uploading, put the three values from Partner Center into packaging\store-identity.json.

param(
    # Three numbers. The Store requires the fourth part of the version to be 0, so it is added for you.
    [string]$Version = '1.0.0',
    # Register the package folder on this PC so you can try the packaged app before uploading.
    [switch]$Install
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $PSScriptRoot 'out'
$layout = Join-Path $out 'layout'

if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Version must look like 1.0.0 (got '$Version')." }
$fullVersion = "$Version.0"

function Invoke-Tool([string]$exe, [string[]]$arguments) {
    & $exe @arguments
    if ($LASTEXITCODE -ne 0) { throw "$(Split-Path $exe -Leaf) failed with exit code $LASTEXITCODE." }
}

# ---- identity -----------------------------------------------------------------------------
$identity = Get-Content (Join-Path $PSScriptRoot 'store-identity.json') -Raw | ConvertFrom-Json
# Values pasted from Partner Center often pick up a stray tab or space, which the Store rejects.
foreach ($name in 'identityName', 'publisher', 'publisherDisplayName') { $identity.$name = ([string]$identity.$name).Trim() }
$isPlaceholder =$identity.publisher -eq 'CN=00000000-0000-0000-0000-000000000000'
if ($isPlaceholder) {
    Write-Warning "store-identity.json still has the placeholder values. The package will build and can be tried with -Install, but the Store will reject it until you fill in your own values from Partner Center."
}

# ---- icons --------------------------------------------------------------------------------
$assets = Join-Path $PSScriptRoot 'Assets'
if (-not (Test-Path (Join-Path $assets 'StoreLogo.scale-100.png'))) {
    & (Join-Path $PSScriptRoot 'make-assets.ps1')
}

# ---- packaging tools ----------------------------------------------------------------------
Write-Host "`n== Getting Microsoft's packaging tools" -ForegroundColor Cyan
Invoke-Tool 'dotnet' @('restore', (Join-Path $PSScriptRoot 'tools\tools.csproj'), '--nologo', '-v', 'q')
# NuGet may keep the package in any of its folders (your own cache, or one shared with Visual Studio).
$restored = Get-Content (Join-Path $PSScriptRoot 'tools\obj\project.assets.json') -Raw | ConvertFrom-Json
$makeappx = $restored.packageFolders.PSObject.Properties.Name |
    ForEach-Object { Join-Path $_ 'microsoft.windows.sdk.buildtools' } |
    Where-Object { Test-Path $_ } |
    ForEach-Object { Get-ChildItem $_ -Recurse -Filter makeappx.exe } |
    Where-Object { $_.FullName -match '\\x64\\' } | Sort-Object FullName | Select-Object -Last 1
if (-not $makeappx) { throw 'makeappx.exe was not found in the Microsoft.Windows.SDK.BuildTools NuGet package.' }
$makepri = Join-Path $makeappx.DirectoryName 'makepri.exe'

# ---- manifest and icons -------------------------------------------------------------------
if (Test-Path $layout) { Remove-Item $layout -Recurse -Force }
New-Item -ItemType Directory -Force $layout | Out-Null
Copy-Item $assets (Join-Path $layout 'Assets') -Recurse
$manifest = Get-Content (Join-Path $PSScriptRoot 'AppxManifest.xml') -Raw
$manifest = $manifest.Replace('{{IdentityName}}', $identity.identityName).
    Replace('{{Publisher}}', $identity.publisher).
    Replace('{{PublisherDisplayName}}', $identity.publisherDisplayName).
    Replace('{{Version}}', $fullVersion)
[System.IO.File]::WriteAllText((Join-Path $layout 'AppxManifest.xml'), $manifest, (New-Object System.Text.UTF8Encoding($false)))

# resources.pri tells Windows which icon file to use for each size and scale.
# It is built now, while the folder holds only the icons, so the app's own files are not indexed.
Write-Host "`n== Indexing icons" -ForegroundColor Cyan
$priConfig = Join-Path $out 'priconfig.xml'
Invoke-Tool $makepri @('createconfig', '/cf', $priConfig, '/dq', 'en-US', '/o')
# Keep every icon size in the one resources.pri; separate per-scale files only work inside a bundle.
$config = [xml](Get-Content $priConfig -Raw)
$config.SelectNodes('//packaging') | ForEach-Object { [void]$_.ParentNode.RemoveChild($_) }
$config.Save($priConfig)
Invoke-Tool $makepri @('new', '/pr', $layout, '/cf', $priConfig, '/mn', (Join-Path $layout 'AppxManifest.xml'), '/of', (Join-Path $layout 'resources.pri'), '/o')

# ---- publish the app ----------------------------------------------------------------------
Write-Host "`n== Publishing the app (Release, self-contained)" -ForegroundColor Cyan
Invoke-Tool 'dotnet' @(
    'publish', (Join-Path $root 'SinhalaTranslator'), '-c', 'Release', '-r', 'win-x64',
    '--self-contained', 'true', '-p:PublishReadyToRun=true', '-p:DebugType=none',
    "-p:Version=$Version", '-o', $layout, '--nologo', '-v', 'q')

# ---- pack ---------------------------------------------------------------------------------
Write-Host "`n== Packing" -ForegroundColor Cyan
$msix = Join-Path $out "SinhalaScreenTranslator_${fullVersion}_x64.msix"
Invoke-Tool $makeappx.FullName @('pack', '/d', $layout, '/p', $msix, '/o')

$sizeMb = [Math]::Round((Get-Item $msix).Length / 1MB, 1)
Write-Host "`nPackage ready ($sizeMb MB):" -ForegroundColor Green
Write-Host "  $msix"

if ($Install) {
    Write-Host "`n== Installing on this PC for a test run" -ForegroundColor Cyan
    Add-AppxPackage -Register (Join-Path $layout 'AppxManifest.xml')
    Write-Host "Installed. Find 'Sinhala Screen Translator' in the Start menu. Uninstall it from there when you're done."
}
elseif ($isPlaceholder) {
    Write-Host "`nNext: fill in packaging\store-identity.json, then run this script again. See packaging\PUBLISHING.md."
}
else {
    Write-Host "`nNext: upload this file in Partner Center under Packages. See packaging\PUBLISHING.md."
}
