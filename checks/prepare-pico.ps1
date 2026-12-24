param(
    [Parameter(Mandatory = $true)][string]$SourceXRProject,
    [Parameter(Mandatory = $true)][string]$TargetProject
)
$ErrorActionPreference = 'Stop'
$desktopProject = (Resolve-Path (Join-Path $PSScriptRoot '../unity')).Path
$referenceProject = (Resolve-Path -LiteralPath $SourceXRProject).Path
$outputProject = [System.IO.Path]::GetFullPath($TargetProject)
if (Test-Path -LiteralPath $outputProject) {
    throw 'Choose a new staging directory for the PICO build.'
}

$loader = Join-Path $referenceProject 'Assets/XR/Settings/XRSettingsPerBuildTarget.asset'
$sdk = Join-Path $referenceProject 'LocalPackages/com.unity.xr.picoxr'
if (!(Test-Path -LiteralPath $loader) -or !(Test-Path -LiteralPath (Join-Path $sdk 'package.json'))) {
    throw 'The reference project must have an enabled Android PICO loader and a local PICO SDK.'
}

New-Item -Path $outputProject -ItemType Directory | Out-Null
foreach ($name in 'Assets','ProjectSettings','Packages') {
    Copy-Item -LiteralPath (Join-Path $desktopProject $name) -Destination $outputProject -Recurse
}
Copy-Item -LiteralPath (Join-Path $referenceProject 'Assets/XR') -Destination (Join-Path $outputProject 'Assets') -Recurse
Copy-Item -LiteralPath (Join-Path $referenceProject 'Assets/XR.meta') -Destination (Join-Path $outputProject 'Assets')
Get-ChildItem -LiteralPath (Join-Path $referenceProject 'Assets/Resources') -Filter 'PXR_*' -File |
    Copy-Item -Destination (Join-Path $outputProject 'Assets/Resources')
Copy-Item -LiteralPath (Join-Path $referenceProject 'ProjectSettings/XRPackageSettings.asset') -Destination (Join-Path $outputProject 'ProjectSettings')
$localPackages = New-Item -Path (Join-Path $outputProject 'LocalPackages') -ItemType Directory
Copy-Item -LiteralPath $sdk -Destination $localPackages.FullName -Recurse
# The reference may omit CLIB (optional online services). Keep the XR runtime intact.
$platform = Join-Path $localPackages.FullName 'com.unity.xr.picoxr/Platform'
if ((Test-Path $platform) -and !(Test-Path "$platform/Scripts/CLIB")) {
    Rename-Item -LiteralPath $platform -NewName 'Platform~'
    if (Test-Path "$platform.meta") { Rename-Item -LiteralPath "$platform.meta" -NewName 'Platform.meta~' }
    Write-Warning 'PICO Platform CLIB absent. Staging XR without optional online services.'
}
$packagesFile = Join-Path $outputProject 'Packages/manifest.json'
$manifest = Get-Content -LiteralPath $packagesFile -Raw | ConvertFrom-Json -AsHashtable
$reference = Get-Content -LiteralPath (Join-Path $referenceProject 'Packages/manifest.json') -Raw | ConvertFrom-Json -AsHashtable
foreach ($key in $reference.dependencies.Keys) {
    if ($key -ne 'com.unity.xr.picoxr') {
        $manifest.dependencies[$key] = $reference.dependencies[$key]
    }
}
$manifest.dependencies['com.unity.xr.picoxr'] = 'file:../LocalPackages/com.unity.xr.picoxr'
$manifest | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $packagesFile -Encoding utf8
Write-Output $outputProject
