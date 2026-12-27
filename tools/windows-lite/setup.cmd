@echo off
setlocal
cd /d "%~dp0" || exit /b 1
set "run=HKCU\Software\Microsoft\Windows\CurrentVersion\Run"
if /i "%~1"=="remove" goto remove
".\misterdownloadmanager-nmhost.exe" --register || exit /b 1
reg add "%run%" /v MisterDownloadManagerLite /t REG_SZ /d "\"%~dp0misterdownloadmanager.exe\" /startup" /f || exit /b 1
start "" "%~dp0misterdownloadmanager.exe" /startup
exit /b 0
:remove
".\misterdownloadmanager-nmhost.exe" --unregister || exit /b 1
reg delete "%run%" /v MisterDownloadManagerLite /f
