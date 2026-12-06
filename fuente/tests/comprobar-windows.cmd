@echo off
setlocal
cd /d "%~dp0.."
call tools\compilar-windows.cmd
if errorlevel 1 exit /b 1
set "WD_LOG=%TEMP%\WORL-D-QA-%RANDOM%-%RANDOM%.txt"
start "" /wait "dist\WORL-D.exe" --verify "%WD_LOG%"
set "WD_RESULT=%ERRORLEVEL%"
if exist "%WD_LOG%" type "%WD_LOG%"
echo Informe: "%WD_LOG%"
exit /b %WD_RESULT%
