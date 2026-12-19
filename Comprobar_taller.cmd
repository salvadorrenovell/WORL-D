@echo off
setlocal
set "APP=%LOCALAPPDATA%\Programs\WORL-D\WORL-D.exe"
if not exist "%APP%" (
    echo Instala WORL-D antes de continuar.
    pause
    exit /b 2
)
set "REPORT=%TEMP%\WORL-D-Taller-%RANDOM%-%RANDOM%"
mkdir "%REPORT%" || exit /b 2
set "RESULT=0"
for %%T in (workshop research) do call :run %%T
echo Informes en "%REPORT%"
start "" explorer.exe "%REPORT%"
pause
exit /b %RESULT%
:run
echo Comprobando %1...
start "" /wait "%APP%" --verify-%1 "%REPORT%\%1.txt"
if errorlevel 1 goto fail
if not exist "%REPORT%\%1.txt" goto fail
for %%F in ("%REPORT%\%1.txt") do if %%~zF EQU 0 goto fail
echo OK %1
exit /b 0
:fail
echo FALLO %1
set "RESULT=1"
exit /b 1
