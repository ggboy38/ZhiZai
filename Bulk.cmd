@echo off
setlocal
cd /d "%~dp0"
set "PY=.venv\Scripts\python.exe"
if exist "%PY%" goto run
if exist "..\..\ZhiZai\.venv\Scripts\python.exe" (
  set "PY=..\..\ZhiZai\.venv\Scripts\python.exe"
  goto run
)
uv sync --locked --python 3.12
if errorlevel 1 (
  echo Install uv and retry: https://docs.astral.sh/uv/
  pause
  exit /b 1
)
:run
"%PY%" bulk_start.py %*
if errorlevel 1 pause
