@echo off
rem ARIS HRMS web - remove the Windows service (the program files and ArisHRMS.db are not touched).
rem Right-click this file -> "Run as administrator".

net session >nul 2>&1
if errorlevel 1 (
    echo Please right-click uninstall-service.cmd and choose "Run as administrator".
    pause
    exit /b 1
)

sc.exe stop ARISHrmsWeb >nul 2>&1
timeout /t 3 /nobreak >nul
sc.exe delete ARISHrmsWeb
echo.
echo Service removed. Run install-service.cmd again to put it back.
pause
