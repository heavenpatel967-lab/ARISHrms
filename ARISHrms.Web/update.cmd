@echo off
rem ============================================================
rem  ARIS HRMS Web - one-click update + restart
rem
rem  How to use:
rem    1. Stop the service first: Win + R, services.msc, ARIS HRMS Web, Stop.
rem       Windows does not let you replace the program files while it runs.
rem    2. Copy the new publish-web folder here (D:\salary\ARISHrmsWeb)
rem       but do NOT overwrite appsettings.json or the keys folder.
rem    3. Right-click this file and choose "Run as administrator".
rem    4. Done.  Open http://localhost:5080 to check.
rem
rem  What it does:
rem    - Stops the ARIS HRMS Web Windows service
rem    - Waits until the process has fully stopped
rem    - Starts the service again with the new files
rem    - Opens http://localhost:5080 in your browser
rem ============================================================

setlocal
set "INSTALL_DIR=%~dp0"
rem remove trailing backslash
if "%INSTALL_DIR:~-1%"=="\" set "INSTALL_DIR=%INSTALL_DIR:~0,-1%"

rem ---- must be run as administrator ----
net session >nul 2>&1
if %errorlevel% neq 0 (
    echo.
    echo  ERROR: Please right-click update.cmd and choose
    echo         "Run as administrator".
    echo.
    pause
    exit /b 1
)

rem ---- check the exe is here ----
if not exist "%INSTALL_DIR%\ARISHrms.Web.exe" (
    echo.
    echo  ERROR: ARISHrms.Web.exe not found in %INSTALL_DIR%
    echo  Make sure update.cmd is in the same folder as ARISHrms.Web.exe.
    echo.
    pause
    exit /b 1
)

echo.
echo  ARIS HRMS Web - Update ^& Restart
echo  Folder: %INSTALL_DIR%
echo.

rem ---- stop the service if it is installed and running ----
rem Plain goto steps on purpose: inside an if-block cmd reads WAIT only once, before the
rem loop runs, and the script stopped here with "20 was unexpected at this time."
sc query ARISHrmsWeb >nul 2>&1
if errorlevel 1 goto NO_SERVICE

echo  [1/4]  Stopping ARIS HRMS Web service...
sc stop ARISHrmsWeb >nul 2>&1

rem wait up to 20 seconds for the process to exit
set /a WAIT=0
:WAIT_LOOP
tasklist /fi "IMAGENAME eq ARISHrms.Web.exe" 2>nul | find /i "ARISHrms.Web.exe" >nul 2>&1
if errorlevel 1 goto STOPPED
if %WAIT% geq 20 goto FORCE_KILL
timeout /t 1 /nobreak >nul
set /a WAIT+=1
goto WAIT_LOOP

:FORCE_KILL
echo  WARNING: process did not stop after 20 s - killing it.
taskkill /f /im ARISHrms.Web.exe >nul 2>&1
timeout /t 2 /nobreak >nul

:STOPPED
echo  [1/4]  Service stopped.
goto INSTALL_CHECK

:NO_SERVICE
rem service not installed - kill any stray window copies
echo  [1/4]  Service not found. Closing any open windows...
taskkill /f /im ARISHrms.Web.exe >nul 2>&1
timeout /t 2 /nobreak >nul

:INSTALL_CHECK
rem ---- install the service if it is not there yet ----
sc query ARISHrmsWeb >nul 2>&1
if errorlevel 1 (
    echo  [2/4]  Installing ARIS HRMS Web as a Windows service...
    sc create ARISHrmsWeb binPath= "\"%INSTALL_DIR%\ARISHrms.Web.exe\"" start= auto DisplayName= "ARIS HRMS Web" >nul
    sc description ARISHrmsWeb "ARIS HRMS for phones - serves ArisHRMS.db on http://localhost:5080" >nul
    sc failure ARISHrmsWeb reset= 86400 actions= restart/60000/restart/60000/restart/60000 >nul
    echo  [2/4]  Service installed.
) else (
    echo  [2/4]  Service already installed.
)

rem ---- start the service ----
echo  [3/4]  Starting ARIS HRMS Web service...
sc start ARISHrmsWeb >nul 2>&1

rem wait a moment, then verify it came up
timeout /t 4 /nobreak >nul
sc query ARISHrmsWeb | find /i "RUNNING" >nul 2>&1
if errorlevel 1 (
    echo.
    echo  WARNING: Service may not have started.
    echo  Look for STARTUP-ERROR.txt in %INSTALL_DIR%
    echo  Or open services.msc and check "ARIS HRMS Web".
    echo.
) else (
    echo  [3/4]  Service is running.
)

rem ---- open the browser ----
echo  [4/4]  Opening http://localhost:5080 ...
start "" "http://localhost:5080"

echo.
echo  Done.  If the page does not load within 10 seconds,
echo  check STARTUP-ERROR.txt or services.msc.
echo.
pause
