@echo off
setlocal
set "WORL_D_APP=%LOCALAPPDATA%\Programs\WORL-D\WORL-D.exe"
set "WORL_D_REPORT=%TEMP%\WORL-D-validacion-%RANDOM%-%RANDOM%.txt"
if exist "%WORL_D_APP%" goto check
echo Instala WORL-D antes de ejecutar esta comprobacion.
pause
exit /b 2

:check
echo Comprobando el editor instalado. Espera al resultado.
start "" /wait "%WORL_D_APP%" --verify "%WORL_D_REPORT%"
set "WORL_D_STATUS=%ERRORLEVEL%"
if "%WORL_D_STATUS%"=="0" (echo Resultado: OK.) else echo Resultado: FALLO.
if exist "%WORL_D_REPORT%" (
    start "" notepad.exe "%WORL_D_REPORT%"
    echo Informe: "%WORL_D_REPORT%"
) else echo WORL-D no pudo producir el informe.
pause
exit /b %WORL_D_STATUS%
