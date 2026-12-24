@echo off
cd /d "%~dp0"
if exist "Windows\ZhiZai.exe" (
  start "" "Windows\ZhiZai.exe" -dock fleet
) else (
  start "" "unity\dist\Windows\ZhiZai.exe" -dock fleet
)
