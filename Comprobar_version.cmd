@echo off
setlocal
set "WD_APP=%LOCALAPPDATA%\Programs\WORL-D\WORL-D.exe"
echo WORL-D / Comprobar instalacion - Check installation
if not exist "%WD_APP%" (
    echo No se encontro WORL-D para este usuario. / WORL-D not found for this account.
    pause
    exit /b 2
)
powershell.exe -NoProfile -NonInteractive -Command "$ErrorActionPreference='Stop'; $path=$env:WD_APP; $ver=(Get-Item -LiteralPath $path).VersionInfo.ProductVersion; $hash=(Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash; Write-Host $path; Write-Host ('WORL-D '+$ver); Write-Host ('SHA-256 '+$hash); if($hash -eq '35a1e756ffa5ffe14161051547c107e587b2045affe4b5308b41850a93246a2b'){Write-Host 'OK - Coincide con este paquete. / Matches this package.';exit 0}; Write-Host 'DIFERENTE - Otra compilacion o archivo modificado. / Different build or changed file.';exit 1"
set "RESULT=%ERRORLEVEL%"
pause
exit /b %RESULT%
