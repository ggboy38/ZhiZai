@echo off
setlocal
cd /d "%~dp0"
if exist Windows\ZhiZai.exe (
  Windows\ZhiZai.exe -robot
) else (
  unity\dist\Windows\ZhiZai.exe -robot
)
