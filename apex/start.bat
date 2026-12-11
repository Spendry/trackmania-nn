@echo off
rem The all-in-one start for the Apex driver. It opens the game windows that are missing,
rem starts training in them, opens the dashboard page and keeps one window as the show window.
rem See start.py for what it does and its options: anything typed after start.bat goes to it.
rem Ctrl-C stops it and saves the network. (Answer N if asked whether to end the batch job.)
setlocal
cd /d "%~dp0"
rem Which Python: APEX_PYTHON if it is set, else the path on the first line of python.txt
rem beside this file (kept out of the repository), else the python on the PATH.
set "PY=%APEX_PYTHON%"
if not defined PY if exist "%~dp0python.txt" set /p PY=<"%~dp0python.txt"
if not defined PY set "PY=python"
"%PY%" -c "import torch" 2>nul
if errorlevel 1 (
  echo Apex needs a Python with PyTorch, and "%PY%" is not one.
  echo Put the path of one in apex\python.txt, or set APEX_PYTHON to it.
  pause
  exit /b 1
)
"%PY%" "%~dp0start.py" %*
echo.
pause
