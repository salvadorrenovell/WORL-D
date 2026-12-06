@echo off
setlocal
cd /d "%~dp0.."
set "WD_QA_SCREEN=%~1"
if "%WD_QA_SCREEN%"=="" (
  echo Uso: interfaz-windows.cmd 1280x720@125 [directorio-de-evidencia]
  exit /b 2
)
set "WD_CAPTURES=%~2"
if not defined WD_CAPTURES set "WD_CAPTURES=%TEMP%\WORL-D-interfaz-%WD_QA_SCREEN%-%RANDOM%-%RANDOM%"
call tools\compilar-windows.cmd
if errorlevel 1 exit /b 1
start "" /wait "dist\WORL-D.exe" --verify-layout "%WD_CAPTURES%"
set "WD_EXIT=%ERRORLEVEL%"
if exist "%WD_CAPTURES%\matriz.csv" type "%WD_CAPTURES%\matriz.csv"
echo Capturas: "%WD_CAPTURES%"
exit /b %WD_EXIT%
