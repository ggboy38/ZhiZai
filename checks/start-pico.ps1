param([int]$Seconds = 120)
$ErrorActionPreference = 'Stop'
$serials = @(adb devices -l | Select-String '\sdevice\s+.*model:Pico_Neo_3\s' |
    ForEach-Object { ($_.Line -split '\s+')[0] })
if ($serials.Count -ne 1) { throw 'Connect exactly one authorized PICO Neo 3 over USB.' }
$serial = $serials[0]
$package = 'com.zhizai.rehearsal'
if (!(adb -s $serial shell pm path $package)) { throw 'Install the ZhiZai APK first.' }
$until = (Get-Date).AddSeconds($Seconds)
$launched = $false
$message = ''
while ((Get-Date) -lt $until) {
    if ((adb -s $serial get-state) -ne 'device') { throw 'USB disconnected.' }
    $screen = adb -s $serial shell dumpsys power | Select-String 'mWakefulness=Awake'
    $top = (adb -s $serial shell dumpsys activity activities |
        Select-String 'mResumedActivity' | ForEach-Object { $_.Line }) -join ' '
    if (!$screen) {
        $current = 'Wear the headset and wake both controllers.'
    } elseif ($top -match 'HandDialogActivity') {
        $current = 'Complete the controller prompt inside the headset.'
    } elseif ($top -match 'com\.zhizai\.rehearsal/') {
        $appId = adb -s $serial shell pidof $package
        $current = 'Waiting for Unity...'
        if ($appId) {
            $events = @(adb -s $serial logcat -d --pid=$appId -s Unity |
                Select-String 'Invalid serialized file version|DOCK_READY|DOCK_TRACKING_|DOCK_RUN|DOCK_PAUSE|PORTAL_FAILED')
            if ($events.Count) {
                $current = $events[-1].Line
                if ($current -match 'Invalid serialized file version|PORTAL_FAILED') { throw $current }
                if ($current -match 'DOCK_RUN') { Write-Output $current; exit 0 }
                if ($current -match 'DOCK_TRACKING_READY|DOCK_PAUSE') { $current += '  Press A to run.' }
            }
        }
    } elseif (!$launched -and $top -match 'com\.pvr\.(tobhome|vrshell)/') {
        adb -s $serial shell am start -n "$package/com.unity3d.player.UnityPlayerActivity"
        $launched = $true
        $current = 'Starting ZhiZai...'
    } else {
        $current = 'Return to the PICO home screen or open ZhiZai.'
    }
    if ($message -ne $current) { Write-Output $current; $message = $current }
    Start-Sleep -Seconds 2
}
Write-Warning 'No DOCK_RUN event before timeout. Check the headset and retry.'
exit 2
