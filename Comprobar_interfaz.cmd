@echo off
setlocal
set "WORL_D_APP=%LOCALAPPDATA%\Programs\WORL-D\WORL-D.exe"
set "WORL_D_REPORT=%TEMP%\WORL-D-interfaz-%RANDOM%-%RANDOM%"
if not exist "%WORL_D_APP%" (
    echo Instala WORL-D antes de ejecutar esta comprobacion.
    pause
    exit /b 2
)
set "WD_QA_SCREEN="
set "RESULT=0"
echo Deja libre la pantalla. Se guardaran capturas de Claro, Oscuro y Sakura.
for %%T in (light dark sakura) do call :theme %%T
if exist "%WORL_D_REPORT%\" start "" explorer.exe "%WORL_D_REPORT%"
pause
exit /b %RESULT%

:theme
set "WD_QA_THEME=%~1"
echo Tema %~1...
start "" /wait "%WORL_D_APP%" --verify-layout "%WORL_D_REPORT%\%~1"
if errorlevel 1 set "RESULT=1"
exit /b 0
