@echo off
rem Double-click: log in with your own MitID and connect Alfred Test to Aula.
chcp 65001 >nul
set "PY=%LOCALAPPDATA%\Alfred\aula-trial\venv\Scripts\python.exe"
if not exist "%PY%" (
  echo Aula-proeven findes ikke paa denne pc: "%PY%"
  pause
  exit /b 1
)
"%PY%" -I -B "%~dp0connect.py"
echo.
pause
