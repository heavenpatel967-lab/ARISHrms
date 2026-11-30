@echo off
rem ARIS HRMS web - install as a Windows service.
rem After this it starts by itself every time the PC is switched on, even if nobody signs in to Windows.
rem Right-click this file -> "Run as administrator".

net session >nul 2>&1
if errorlevel 1 (
    echo Please right-click install-service.cmd and choose "Run as administrator".
    pause
    exit /b 1
)

set "EXE=%~dp0ARISHrms.Web.exe"
if not exist "%EXE%" (
    echo ARISHrms.Web.exe not found next to this file.
    pause
    exit /b 1
)

sc.exe query ARISHrmsWeb >nul 2>&1
if not errorlevel 1 (
    echo The service is already installed - restarting it.
    sc.exe stop ARISHrmsWeb >nul 2>&1
    timeout /t 3 /nobreak >nul
    sc.exe start ARISHrmsWeb
    pause
    exit /b 0
)

sc.exe create ARISHrmsWeb binPath= "\"%EXE%\"" start= auto DisplayName= "ARIS HRMS Web"
if errorlevel 1 (
    echo Could not create the service.
    pause
    exit /b 1
)
sc.exe description ARISHrmsWeb "ARIS HRMS for phones - serves ArisHRMS.db on http://localhost:5080"
rem if it ever stops by itself, start it again after 1 minute
sc.exe failure ARISHrmsWeb reset= 86400 actions= restart/60000/restart/60000/restart/60000
sc.exe start ARISHrmsWeb

echo.
echo Done. Check http://localhost:5080 in a browser on this PC.
echo If it does not open, look for STARTUP-ERROR.txt in this folder.
pause
