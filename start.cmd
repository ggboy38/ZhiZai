@echo off
setlocal
cd /d "%~dp0"
if exist .venv\Scripts\python.exe goto run
where uv >nul 2>nul
if errorlevel 1 (
  echo Install uv first: https://docs.astral.sh/uv/
  pause
  exit /b 1
)
uv sync --locked --python 3.12
if errorlevel 1 (
  pause
  exit /b 1
)
:run
.venv\Scripts\python.exe start.py
if errorlevel 1 pause
