@echo off
setlocal
set "WORL_D_COMPAT=1"
set "WD_APP=%LOCALAPPDATA%\Programs\WORL-D\WORL-D.exe"
if not exist "%WD_APP%" (
 echo No se encontro WORL-D. / WORL-D is not installed for this user.
 pause
 exit /b 2
)
start "" "%WD_APP%"
