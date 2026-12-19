@echo off
setlocal EnableExtensions DisableDelayedExpansion
set "WD_APP=%LOCALAPPDATA%\Programs\WORL-D\WORL-D.exe"
set "OUT=%TEMP%\WORL-D-QA-%RANDOM%-%RANDOM%"
set "WORL_D_COMPAT="
set "WD_QA_SCREEN="
set "WD_QA_THEME=light"
set "RESULT=0"
if not exist "%WD_APP%" goto missing
mkdir "%OUT%" || goto failed
echo WORL-D / Windows x64
echo Cierra WORL-D. Se abriran ventanas de prueba y se guardaran capturas locales.
echo Close WORL-D. Test windows will open and screenshots will be saved locally.
echo "%OUT%"
pause
powershell.exe -NoProfile -NonInteractive -Command "$ErrorActionPreference='Stop'; $p=$env:WD_APP; $h=(Get-FileHash -LiteralPath $p -Algorithm SHA256).Hash; (Get-Item -LiteralPath $p).VersionInfo.ProductVersion; $h; if ($h -eq '35a1e756ffa5ffe14161051547c107e587b2045affe4b5308b41850a93246a2b') {exit 0}; exit 1" > "%OUT%\version.txt" 2>&1
if errorlevel 1 goto mismatch
call :run editor --verify
call :run saga --verify-series
call :run taller --verify-workshop
for %%T in (light dark sakura) do call :theme %%T
call :benchmark rendimiento
type "%OUT%\resumen.txt"
start "" explorer.exe "%OUT%"
pause
exit /b %RESULT%

:run
echo %~1...
start "" /wait "%WD_APP%" %~2 "%OUT%\%~1.txt"
if errorlevel 1 goto bad
if not exist "%OUT%\%~1.txt" goto bad
echo %~1 OK>>"%OUT%\resumen.txt"
exit /b 0

:benchmark
echo %~1...
set "WD_QA_THEME=light"
start "" /wait "%WD_APP%" --verify-performance --sample "%OUT%\rendimiento.csv"
if errorlevel 1 goto bad
if not exist "%OUT%\rendimiento.csv" goto bad
echo %~1 OK>>"%OUT%\resumen.txt"
exit /b 0

:theme
echo %~1...
set "WD_QA_THEME=%~1"
start "" /wait "%WD_APP%" --verify-layout "%OUT%\%~1"
if errorlevel 1 goto bad
if not exist "%OUT%\%~1\matriz.csv" goto bad
echo %~1 OK>>"%OUT%\resumen.txt"
exit /b 0

:bad
echo %~1 FALLO / FAILED>>"%OUT%\resumen.txt"
set "RESULT=1"
exit /b 0
:mismatch
echo No se pudo confirmar la compilacion. / Could not verify this build.
type "%OUT%\version.txt"
goto failed
:missing
echo Instala WORL-D para este usuario. / Install WORL-D for this account.
:failed
pause
exit /b 2
