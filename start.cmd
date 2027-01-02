@echo off
setlocal
cd /d "%~dp0"
set UV_PROJECT_ENVIRONMENT=.studio-env
if exist .studio-env\Scripts\python.exe (
  .studio-env\Scripts\python.exe start.py
) else (
  uv run --locked python start.py
)
if errorlevel 1 pause
