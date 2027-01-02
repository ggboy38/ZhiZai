# PowerShell 7. Run after installing the app and before launching a session.
param(
    [Parameter(Mandatory)][ValidatePattern('^[A-Za-z0-9_-]{1,32}$')][string]$OperatorId,
    [ValidateRange(0,2)][int]$ProbeViews = 0
)
$ErrorActionPreference = 'Stop'
if ($OperatorId -eq 'local') { throw 'Choose a unique operator code.' }
function Invoke-StudioAdb {
    & adb @args
    if ($LASTEXITCODE -ne 0) { throw "ADB failed: $args" }
}
$devices = @(Invoke-StudioAdb devices | Where-Object { $_ -match '^\S+\s+device$' })
if ($devices.Count -ne 1) { throw 'Connect exactly one authorized PICO via USB.' }
$package = 'com.zhizai.studio'
if (-not (Invoke-StudioAdb shell pm path $package)) { throw 'Install ZhiZai-Studio.apk first.' }
$process = Invoke-StudioAdb shell ps -A | Select-String 'com\.zhizai\.studio$'
if ($process) { throw 'Finish recording and close the app before changing operator.' }
$api = 'http://127.0.0.1:8765'
$info = Invoke-RestMethod "$api/openapi.json" -TimeoutSec 5
if (-not $info.paths.'/api/v2/episodes') { throw 'Studio service is not available.' }
Invoke-StudioAdb reverse tcp:8765 tcp:8765
$folder = "/sdcard/Android/data/$package/files/studio"
Invoke-StudioAdb shell mkdir -p $folder
$settings = @{endpoint=$api; operator_id=$OperatorId; probeViews=$ProbeViews} | ConvertTo-Json -Compress
$temp = New-TemporaryFile
try {
    Set-Content -LiteralPath $temp.FullName -Value $settings -Encoding utf8NoBOM -NoNewline
    Invoke-StudioAdb push $temp.FullName "$folder/settings.json"
    $readback = Invoke-StudioAdb shell cat "$folder/settings.json"
    if ($readback -cne $settings) { throw 'Operator settings readback failed.' }
} finally {
    Remove-Item -LiteralPath $temp.FullName
}
Write-Output "Ready for $OperatorId. Launch ZhiZai Studio and select FETCH."
