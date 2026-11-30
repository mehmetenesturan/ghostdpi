@echo off
rem Removes the GhostDPI service, the WinDivert driver service and the startup task (runs during uninstall).

sc stop GhostDPI >nul 2>&1
sc delete GhostDPI >nul 2>&1
sc stop WinDivert >nul 2>&1
sc delete WinDivert >nul 2>&1
schtasks /Delete /TN "GhostDPI-Startup" /F >nul 2>&1
exit /b 0
