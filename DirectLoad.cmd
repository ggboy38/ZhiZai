@echo off
cd /d "%~dp0"
if exist "Windows\ZhiZai.exe" (
  start "" "Windows\ZhiZai.exe" -dock practice -direct-bay
) else (
  start "" "unity\dist\Windows\ZhiZai.exe" -dock practice -direct-bay
)
