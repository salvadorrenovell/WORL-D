@echo off
setlocal
set "APP=%LOCALAPPDATA%\Programs\WORL-D\WORL-D.exe"
set "REPORT=%TEMP%\WORL-D-saga-%RANDOM%-%RANDOM%.txt"
if not exist "%APP%" (
    echo Instala WORL-D antes de continuar.
    pause
    exit /b 2
)
echo Verificando dos ventanas y el guardado de una saga temporal.
echo No escribas en las ventanas mientras dura la prueba.
start "" /wait "%APP%" --verify-series "%REPORT%"
set "RESULT=%ERRORLEVEL%"
if not exist "%REPORT%" (
    echo No se genero el informe. Comprueba que has instalado la edicion correcta.
    pause
    exit /b 1
)
if "%RESULT%"=="0" (echo Resultado OK) else echo Resultado FALLO
echo Informe en "%REPORT%"
start "" notepad.exe "%REPORT%"
pause
exit /b %RESULT%
