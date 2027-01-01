@echo off
set "ARIS_SELF=%~f0"
rem A copy saved with GitHub's "Download raw file" has Unix line endings, which confuse Windows: fix them once and start again.
(powershell -NoProfile -ExecutionPolicy Bypass -Command "try { $f = $env:ARIS_SELF; $b = [IO.File]::ReadAllBytes($f); if ($b -contains 13) { exit 0 }; $e = [Text.Encoding]::GetEncoding(28591); [IO.File]::WriteAllText($f, $e.GetString($b).Replace([string][char]10, [string][char]13 + [char]10), $e); exit 3 } catch { exit 2 }") & (if errorlevel 3 if not errorlevel 4 (call "%~f0" %* & exit /b)) & (if errorlevel 1 (echo  ERROR: Windows PowerShell could not prepare this file. Right-click it, choose Run as administrator, or download it again. & pause & exit /b 1))
rem ============================================================
rem  ARIS HRMS Web - get the newest version from GitHub and install it
rem
rem  How to use:
rem    Put this file in the program folder, next to ARISHrms.Web.exe
rem    (for example D:\salary\ARISHrmsWeb), right-click it and choose
rem    "Run as administrator". Nothing else needs to be installed.
rem
rem  What it does:
rem    1. downloads the newest code from GitHub (branch master); if that has a newer
rem       copy of this script, it switches to that copy first
rem    2. gets the .NET 10 SDK (downloaded the first time, kept for next time)
rem    3. gets the packages the program uses from nuget.org
rem    4. builds the program
rem    5. stops ARIS HRMS Web
rem    6. backs up ArisHRMS.db and the current program
rem    7. copies the new files - appsettings.json and the keys folder stay as they are
rem    8. starts ARIS HRMS Web and checks that it answers;
rem       if it doesn't, it puts the previous version back
rem
rem  Everything it downloads, builds and backs up goes into the folder
rem  next to this one with "-update" added, e.g. D:\salary\ARISHrmsWeb-update.
rem  The build uses its own NuGet.Config, package and temp folders there.
rem  The desktop app is not touched.
rem
rem  Another branch:   update-from-github.cmd my-branch
rem  No questions, no browser (e.g. Task Scheduler): set ARIS_UNATTENDED=1 first
rem ============================================================

setlocal
set "INSTALL_DIR=%~dp0"
if "%INSTALL_DIR:~-1%"=="\" set "INSTALL_DIR=%INSTALL_DIR:~0,-1%"
set "WORK=%INSTALL_DIR%-update"
set "REPO=heavenpatel967-lab/ARISHrms"
set "BRANCH=%~1"
if "%BRANCH%"=="" set "BRANCH=master"
set "LOG=%WORK%\update-log.txt"
rem Windows' own tools (a tar from Git for Windows can't unpack .zip files)
set "CURL=%SystemRoot%\System32\curl.exe"
set "TAR=%SystemRoot%\System32\tar.exe"
set "RESULT=1"
set "STAMP=backup"
set "ARIS_COMMIT="
rem never copied into, or back over, the program folder: settings, sign-in keys, this file, and data in case
rem the database or the documents live in the same folder
set "KEEP_FILES=appsettings.json update-from-github.cmd *.db *.db-wal *.db-shm *.db-journal SETUP-CODE.txt STARTUP-ERROR.txt"
set "KEEP_DIRS=keys Employees"

echo.
echo  ARIS HRMS Web - update from GitHub
echo  Program folder: %INSTALL_DIR%
echo  Work folder:    %WORK%
echo  Please don't click inside this window while it runs - that pauses it.
echo.

rem ---- checks (nothing is changed before these pass) ----
fltmc >nul 2>&1 || goto NOT_ADMIN
if not exist "%INSTALL_DIR%\ARISHrms.Web.exe" goto NO_EXE
if not exist "%INSTALL_DIR%\appsettings.json" goto NO_EXE
if not exist "%CURL%" goto OLD_WINDOWS
if not exist "%TAR%" goto OLD_WINDOWS
rem the Windows service must run the program in this folder, otherwise the new files would never be used
set "SVC_EXE="
for /f "usebackq delims=" %%P in (`powershell -NoProfile -Command "$k = 'HKLM:\SYSTEM\CurrentControlSet\Services\ARISHrmsWeb'; if (Test-Path $k) { ([string](Get-ItemProperty $k).ImagePath).Trim([char]34, [char]32) }"`) do set "SVC_EXE=%%P"
if defined SVC_EXE if /i not "%SVC_EXE%"=="%INSTALL_DIR%\ARISHrms.Web.exe" goto WRONG_FOLDER
if not exist "%WORK%" mkdir "%WORK%"
if not exist "%WORK%" goto NO_WORK
rem one update at a time (a mark left by a window that was closed half-way is ignored after 2 hours)
if exist "%WORK%\running" powershell -NoProfile -Command "$d = Join-Path $env:WORK 'running'; if ((Get-Item -LiteralPath $d).CreationTime -lt (Get-Date).AddHours(-2)) { Remove-Item -LiteralPath $d -Recurse -Force }"
2>nul mkdir "%WORK%\running" || goto ALREADY_RUNNING
if not defined ARIS_SELF_UPDATED if exist "%LOG%" move /y "%LOG%" "%WORK%\update-log-previous.txt" >nul
>> "%LOG%" echo ARIS HRMS Web update - %DATE% %TIME% - branch %BRANCH% - %INSTALL_DIR%
rem a newer copy of this file that an earlier, stopped run left behind is not used
if exist "%INSTALL_DIR%\update-from-github.cmd.new" del /q "%INSTALL_DIR%\update-from-github.cmd.new"

rem ---- the database and the web address, from appsettings.json ----
set "CFG_DB="
set "CFG_URL="
set "CFG_ERR="
for /f "usebackq tokens=1* delims==" %%A in (`powershell -NoProfile -ExecutionPolicy Bypass -Command "try { $j = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText((Join-Path $env:INSTALL_DIR 'appsettings.json'))); if ($j.ArisHrms.DatabasePath) { 'DB=' + [IO.Path]::GetFullPath([string]$j.ArisHrms.DatabasePath) }; $u = ([string]$j.Urls).Split(';')[0].Trim(); if (-not $u) { $u = 'http://localhost:5080' }; 'URL=' + $u.Replace('://*', '://localhost').Replace('://+', '://localhost').Replace('://0.0.0.0', '://localhost').Replace('://[::]', '://localhost').TrimEnd('/') } catch { 'ERR=1' }"`) do set "CFG_%%A=%%B"
if defined CFG_ERR goto CFG_FAILED
set "DBPATH=%CFG_DB%"
set "OPEN_URL=%CFG_URL%"
if "%OPEN_URL%"=="" set "OPEN_URL=http://localhost:5080"
set "HEALTH_URL=%OPEN_URL%/Login"
>> "%LOG%" echo Database: %DBPATH%
>> "%LOG%" echo Check address: %HEALTH_URL%
if "%DBPATH%"=="" goto NO_DB
if not exist "%DBPATH%" goto NO_DB

rem ---- 1. download the code ----
call :say [1/8] Downloading the newest code from GitHub - branch %BRANCH% ...
if exist "%WORK%\source" rmdir /s /q "%WORK%\source"
if exist "%WORK%\source" goto CLEAN_FAILED
if exist "%WORK%\source.zip" del /q "%WORK%\source.zip"
"%CURL%" -fsSL --retry 3 --connect-timeout 30 --max-time 900 -o "%WORK%\source.zip" "https://api.github.com/repos/%REPO%/zipball/%BRANCH%" >> "%LOG%" 2>&1
if errorlevel 1 goto DOWNLOAD_FAILED
mkdir "%WORK%\source"
"%TAR%" -xf "%WORK%\source.zip" -C "%WORK%\source" >> "%LOG%" 2>&1
if errorlevel 1 goto UNZIP_FAILED
set "SRC="
for /d %%D in ("%WORK%\source\*") do (set "SRC=%%D" & set "ARIS_COMMIT=%%~nxD")
if "%SRC%"=="" goto UNZIP_FAILED
if not exist "%SRC%\ARISHrms.Web\ARISHrms.Web.csproj" goto UNZIP_FAILED
rem GitHub names the folder owner-repo-commit: keep just the commit. (Not in a variable called VERSION:
rem .NET reads every environment variable as a build setting, and Version=dfb2bf3 breaks the build.)
set "ARIS_COMMIT=%ARIS_COMMIT:heavenpatel967-lab-ARISHrms-=%"
call :say Version: %ARIS_COMMIT%

rem ---- the code comes with the newest copy of this script: switch to it first, so fixes to the
rem      script arrive by themselves, also when a build fails ----
if defined ARIS_SELF_UPDATED goto SCRIPT_CURRENT
if not exist "%SRC%\ARISHrms.Web\update-from-github.cmd" goto SCRIPT_CURRENT
fc /b "%SRC%\ARISHrms.Web\update-from-github.cmd" "%~f0" >nul 2>&1
if not errorlevel 1 goto SCRIPT_CURRENT
call :say The code comes with a different copy of this update script - switching to that copy ...
copy /y "%SRC%\ARISHrms.Web\update-from-github.cmd" "%INSTALL_DIR%\update-from-github.cmd.new" >nul
if errorlevel 1 goto SCRIPT_CURRENT
if exist "%WORK%\running" rmdir "%WORK%\running"
set "ARIS_SELF_UPDATED=1"
rem one block: Windows has read all of it before the file is replaced, then the new copy runs from the start
(move /y "%INSTALL_DIR%\update-from-github.cmd.new" "%~f0" >nul & call "%~f0" %* & exit /b)
:SCRIPT_CURRENT

rem ---- the build gets its own settings, package and temp folders inside the work folder, so nothing in
rem      this PC's own .NET / NuGet settings (or a full C: drive) can get in the way ----
set "NUGET_CFG=%WORK%\NuGet.Config"
set "NUGET_PACKAGES=%WORK%\nuget-packages"
set "NUGET_HTTP_CACHE_PATH=%WORK%\nuget-cache"
set "NUGET_SCRATCH=%WORK%\nuget-scratch"
set "NUGET_PLUGINS_CACHE_PATH=%WORK%\nuget-plugins"
set "DOTNET_CLI_TELEMETRY_OPTOUT=1"
set "DOTNET_NOLOGO=1"
set "DOTNET_ADD_GLOBAL_TOOLS_TO_PATH=false"
set "DOTNET_GENERATE_ASPNET_CERTIFICATE=false"
set "DOTNET_SKIP_WORKLOAD_INTEGRITY_CHECK=true"
set "MSBuildSDKsPath="
set "MSBuildExtensionsPath="
set "MSBUILD_EXE_PATH="
rem .NET reads every environment variable as a build setting: some PCs (e.g. HP laptops) set PLATFORM, for example
for %%V in (Version VersionPrefix VersionSuffix PackageVersion AssemblyVersion FileVersion InformationalVersion Platform Configuration TargetFramework TargetFrameworks RuntimeIdentifier OutputPath OutDir BaseOutputPath BaseIntermediateOutputPath IntermediateOutputPath) do set "%%V="
set "ORIG_TEMP=%TEMP%"
set "ORIG_TMP=%TMP%"
if exist "%WORK%\temp" rmdir /s /q "%WORK%\temp"
if not exist "%WORK%\temp" mkdir "%WORK%\temp"
set "TEMP=%WORK%\temp"
set "TMP=%WORK%\temp"
rem only nuget.org, nothing from this PC's NuGet settings
(
echo ^<?xml version="1.0" encoding="utf-8"?^>
echo ^<configuration^>
echo   ^<packageSources^>
echo     ^<clear /^>
echo     ^<add key="nuget.org" value="https://api.nuget.org/v3/index.json" protocolVersion="3" /^>
echo   ^</packageSources^>
echo   ^<fallbackPackageFolders^>
echo     ^<clear /^>
echo   ^</fallbackPackageFolders^>
echo ^</configuration^>
) > "%NUGET_CFG%"

rem ---- 2. the .NET 10 SDK, kept in the work folder ----
call :say [2/8] Getting the .NET 10 SDK - the first time this downloads about 300 MB ...
set "DOTNET_DIR=%WORK%\dotnet"
set "DOTNET_ROOT=%DOTNET_DIR%"
set "DOTNET=%DOTNET_DIR%\dotnet.exe"
set "SDK_OK=%DOTNET_DIR%\aris-sdk-complete.txt"
rem the mark is written only when an install finished: without it the folder may be half written
rem (for example when the window was closed during the download), so it is downloaded again
if not exist "%DOTNET_DIR%" goto SDK_GET
if exist "%SDK_OK%" goto SDK_GET
call :say The .NET SDK from an earlier run may be incomplete - downloading it again.
rmdir /s /q "%DOTNET_DIR%"
if exist "%DOTNET_DIR%" goto CLEAN_FAILED
:SDK_GET
"%CURL%" -fsSL --retry 3 --connect-timeout 30 --max-time 300 -o "%WORK%\dotnet-install.ps1" "https://dot.net/v1/dotnet-install.ps1" >> "%LOG%" 2>&1
if errorlevel 1 goto SDK_NO_INSTALLER
set "SDK_WAS_OK="
if exist "%SDK_OK%" set "SDK_WAS_OK=1"
call :sdk_folders > "%WORK%\sdk-before.txt"
if exist "%SDK_OK%" del /q "%SDK_OK%"
powershell -NoProfile -ExecutionPolicy Bypass -File "%WORK%\dotnet-install.ps1" -Channel 10.0 -InstallDir "%DOTNET_DIR%" -NoPath >> "%LOG%" 2>&1
if errorlevel 1 goto SDK_INSTALL_FAILED
if not exist "%DOTNET%" goto SDK_INSTALL_FAILED
> "%SDK_OK%" echo installed %DATE% %TIME%
rem keep only the newest SDK and runtimes, so the folder doesn't grow with every monthly .NET patch
powershell -NoProfile -ExecutionPolicy Bypass -Command "$r = Join-Path $env:WORK 'dotnet'; $dirs = @(Join-Path $r 'sdk') + @(Get-ChildItem -LiteralPath (Join-Path $r 'shared') -Directory -ErrorAction SilentlyContinue | ForEach-Object { $_.FullName }); foreach ($d in $dirs) { if (Test-Path -LiteralPath $d) { Get-ChildItem -LiteralPath $d -Directory | Where-Object { $_.Name -match '^\d+\.\d+\.\d+$' } | Sort-Object { [version]$_.Name } -Descending | Select-Object -Skip 1 | Remove-Item -Recurse -Force } }" >> "%LOG%" 2>&1
goto SDK_READY
:SDK_NO_INSTALLER
rem the installer could not be downloaded: the SDK from last time is fine if that install finished
if exist "%SDK_OK%" goto SDK_READY
goto SDK_FAILED
:SDK_INSTALL_FAILED
rem nothing new was unpacked (e.g. the check for a newer version failed): the SDK from last time is still fine
if not defined SDK_WAS_OK goto SDK_REMOVE
call :sdk_folders > "%WORK%\sdk-after.txt"
fc "%WORK%\sdk-before.txt" "%WORK%\sdk-after.txt" >nul 2>&1
if errorlevel 1 goto SDK_REMOVE
call :say Could not check for a newer .NET SDK - using the one from last time.
> "%SDK_OK%" echo kept %DATE% %TIME%
goto SDK_READY
:SDK_REMOVE
rem the folder may be half written now: remove it, the next run downloads it again
if exist "%DOTNET_DIR%" rmdir /s /q "%DOTNET_DIR%"
goto SDK_FAILED
:SDK_READY
if not exist "%DOTNET%" goto SDK_FAILED
>> "%LOG%" echo ---- dotnet --info ----
"%DOTNET%" --info >> "%LOG%" 2>&1
set "NUGET_ORG=000"
for /f %%C in ('%CURL% -s -o nul -w "%%{http_code}" --max-time 30 "https://api.nuget.org/v3/index.json"') do set "NUGET_ORG=%%C"
>> "%LOG%" echo nuget.org answers: %NUGET_ORG% (200 = OK)

rem ---- 3. the packages the program uses, from nuget.org ----
call :say [3/8] Getting the packages the program uses ...
set "CSPROJ=%SRC%\ARISHrms.Web\ARISHrms.Web.csproj"
if exist "%WORK%\restore-details.txt" del /q "%WORK%\restore-details.txt"
rem settings for the package step and the build; the second try adds NuGet's older, long-used way of working
set "BUILD_PROPS=-p:NuGetAudit=false"
"%DOTNET%" restore "%CSPROJ%" -r win-x64 -p:SelfContained=true -p:Configuration=Release %BUILD_PROPS% --configfile "%NUGET_CFG%" --disable-build-servers -v:n >> "%LOG%" 2>&1
if not errorlevel 1 goto RESTORED
call :say The first try failed - trying once more with other settings. Details go to restore-details.txt ...
set "BUILD_PROPS=-p:NuGetAudit=false -p:RestoreUseLegacyDependencyResolver=true -p:RestoreEnablePackagePruning=false"
"%DOTNET%" restore "%CSPROJ%" -r win-x64 -p:SelfContained=true -p:Configuration=Release %BUILD_PROPS% --configfile "%NUGET_CFG%" --force --disable-parallel --disable-build-servers -v:d > "%WORK%\restore-details.txt" 2>&1
if not errorlevel 1 goto RESTORED
>> "%LOG%" echo ---- the lines of restore-details.txt that say what went wrong ----
powershell -NoProfile -ExecutionPolicy Bypass -Command "Get-Content -LiteralPath (Join-Path $env:WORK 'restore-details.txt') | Where-Object { $_ -match '(error|warning) (NU|MSB|NETSDK)\d|Exception|Unable to|Failed to|denied|NotFound http|Restored ' -and $_ -notmatch 'Task Parameter|Property reassignment' } | Select-Object -Last 60" >> "%LOG%" 2>&1
>> "%LOG%" echo ---- the end of restore-details.txt ----
powershell -NoProfile -ExecutionPolicy Bypass -Command "Get-Content -LiteralPath (Join-Path $env:WORK 'restore-details.txt') -Tail 30" >> "%LOG%" 2>&1
call :show_assets_errors
goto RESTORE_FAILED
:RESTORED
>> "%LOG%" echo Packages OK. Settings: %BUILD_PROPS%

rem ---- 4. build ----
call :say [4/8] Building the program - a few minutes the first time ...
if exist "%WORK%\publish-web" rmdir /s /q "%WORK%\publish-web"
if exist "%WORK%\publish-web" goto CLEAN_FAILED
"%DOTNET%" publish "%CSPROJ%" -c Release -r win-x64 --self-contained true %BUILD_PROPS% "-p:RestoreConfigFile=%NUGET_CFG%" --disable-build-servers -o "%WORK%\publish-web" >> "%LOG%" 2>&1
set "BUILD_RC=%ERRORLEVEL%"
rem the SDK's helper processes would otherwise keep files in the work folder locked
"%DOTNET%" build-server shutdown >> "%LOG%" 2>&1
if not "%BUILD_RC%"=="0" goto BUILD_FAILED
if not exist "%WORK%\publish-web\ARISHrms.Web.exe" goto BUILD_FAILED
set "TEMP=%ORIG_TEMP%"
set "TMP=%ORIG_TMP%"

rem ---- the desktop app writes to the same database: ask to close it, so the backup is complete ----
tasklist /fi "IMAGENAME eq ARISHrms.exe" 2>nul | find /i "ARISHrms.exe" >nul
if errorlevel 1 goto STOP_WEB
call :say The ARIS HRMS desktop app is open on this PC. Please close it, so the database backup is complete.
if not defined ARIS_UNATTENDED pause

:STOP_WEB
rem ---- 5. stop the running program (from here on phones can't use it until step 8) ----
call :say [5/8] Stopping ARIS HRMS Web ...
call :stop_service

rem ---- 6. backups ----
call :say [6/8] Backing up the database and the current program ...
for /f "usebackq delims=" %%T in (`powershell -NoProfile -Command "Get-Date -Format yyyyMMdd-HHmmss"`) do set "STAMP=%%T"
if not exist "%WORK%\backups" mkdir "%WORK%\backups"
copy /y "%DBPATH%" "%WORK%\backups\ArisHRMS-%STAMP%.db" >> "%LOG%" 2>&1
if errorlevel 1 goto BACKUP_FAILED
if exist "%DBPATH%-wal" copy /y "%DBPATH%-wal" "%WORK%\backups\ArisHRMS-%STAMP%.db-wal" >> "%LOG%" 2>&1
if exist "%DBPATH%-journal" copy /y "%DBPATH%-journal" "%WORK%\backups\ArisHRMS-%STAMP%.db-journal" >> "%LOG%" 2>&1
robocopy "%INSTALL_DIR%" "%WORK%\previous" /MIR /XF %KEEP_FILES% /XD %KEEP_DIRS% /R:2 /W:1 /NFL /NDL /NJH /NP >> "%LOG%" 2>&1
if errorlevel 8 goto BACKUP_FAILED
rem keep the 10 newest database backups
powershell -NoProfile -ExecutionPolicy Bypass -Command "Get-ChildItem -LiteralPath (Join-Path $env:WORK 'backups') -Filter 'ArisHRMS-*' -File | Where-Object { $_.Name.Length -ge 24 } | Group-Object { $_.Name.Substring(9, 15) } | Sort-Object Name -Descending | Select-Object -Skip 10 | ForEach-Object { $_.Group | Remove-Item -Force }" >> "%LOG%" 2>&1

rem ---- 7. copy the new files: appsettings.json, the keys folder, this file and any data stay as they are ----
call :say [7/8] Copying the new program files ...
robocopy "%WORK%\publish-web" "%INSTALL_DIR%" /E /XF %KEEP_FILES% /XD %KEEP_DIRS% /R:3 /W:2 /NFL /NDL /NJH /NP >> "%LOG%" 2>&1
if errorlevel 8 goto COPY_FAILED

rem ---- 8. start it and check that it answers ----
call :say [8/8] Starting ARIS HRMS Web and checking that it answers ...
call :start_service
call :health
if "%HEALTHY%"=="1" goto SUCCESS
call :say The new version did not start.
goto ROLLBACK

:SUCCESS
set "RESULT=0"
> "%INSTALL_DIR%\VERSION.txt" echo %ARIS_COMMIT% - branch %BRANCH% - installed %DATE% %TIME%
call :say Done. ARIS HRMS Web is running the new version: %ARIS_COMMIT%
call :say Database backup: %WORK%\backups\ArisHRMS-%STAMP%.db
call :say Previous program: %WORK%\previous
if not defined ARIS_UNATTENDED start "" "%OPEN_URL%"
goto FINISH

:ROLLBACK
call :say Putting the previous version back ...
if exist "%INSTALL_DIR%\STARTUP-ERROR.txt" type "%INSTALL_DIR%\STARTUP-ERROR.txt"
if exist "%INSTALL_DIR%\STARTUP-ERROR.txt" type "%INSTALL_DIR%\STARTUP-ERROR.txt" >> "%LOG%"
call :stop_service
robocopy "%WORK%\previous" "%INSTALL_DIR%" /E /XF %KEEP_FILES% /XD %KEEP_DIRS% /R:3 /W:2 /NFL /NDL /NJH /NP >> "%LOG%" 2>&1
if errorlevel 8 call :say WARNING: some files of the previous version could not be put back. Details: %LOG%
call :start_service
call :health
if "%HEALTHY%"=="1" call :say The previous version is running again. Database backup: %WORK%\backups\ArisHRMS-%STAMP%.db
if not "%HEALTHY%"=="1" call :say WARNING: the previous version does not answer either. Open services.msc, look at ARIS HRMS Web, and send update-log.txt.
goto FINISH

rem ---- problems ----
:NOT_ADMIN
echo  ERROR: right-click update-from-github.cmd and choose "Run as administrator".
goto FINISH_EARLY

:NO_EXE
echo  ERROR: put update-from-github.cmd in the program folder,
echo         next to ARISHrms.Web.exe and appsettings.json, and run it from there.
goto FINISH_EARLY

:WRONG_FOLDER
echo  ERROR: the ARIS HRMS Web service runs %SVC_EXE%
echo         Put update-from-github.cmd in that folder and run it from there. Nothing was changed.
goto FINISH_EARLY

:OLD_WINDOWS
echo  ERROR: curl.exe or tar.exe is missing. This needs Windows 10 (version 1803 or newer) or Windows 11.
goto FINISH_EARLY

:NO_WORK
echo  ERROR: could not create the folder %WORK%
goto FINISH_EARLY

:ALREADY_RUNNING
echo  ERROR: another update is already running. If none is, delete the folder %WORK%\running and run this again.
goto FINISH_EARLY

:CFG_FAILED
call :say ERROR: could not read appsettings.json in %INSTALL_DIR%. Nothing was changed.
goto FINISH

:NO_DB
call :say ERROR: the database set in appsettings.json was not found: %DBPATH%
call :say Nothing was changed.
goto FINISH

:DOWNLOAD_FAILED
call :say ERROR: could not download the code from GitHub. Check the internet connection and the branch name: %BRANCH%
call :say If it keeps failing, GitHub may be limiting downloads from this connection - try again in an hour.
goto NOTHING_CHANGED

:UNZIP_FAILED
call :say ERROR: the downloaded code could not be unpacked.
goto NOTHING_CHANGED

:CLEAN_FAILED
call :say ERROR: could not delete old files in %WORK%. Restart the PC and run this again.
goto NOTHING_CHANGED

:SDK_FAILED
call :say ERROR: could not get the .NET 10 SDK. Check the internet connection and try again. The last lines of the log:
call :show_log_tail
goto NOTHING_CHANGED

:RESTORE_FAILED
call :say ERROR: getting the packages the program uses failed. The last lines of the log:
call :show_log_tail
call :say If it keeps failing, send update-log.txt from %WORK%
goto NOTHING_CHANGED

:BUILD_FAILED
call :show_assets_errors
call :say ERROR: the build failed. The last lines of the log:
call :show_log_tail
call :say If it keeps failing, send update-log.txt from %WORK%
goto NOTHING_CHANGED

:NOTHING_CHANGED
call :say Nothing was changed on this PC.
goto FINISH

:BACKUP_FAILED
call :say ERROR: the backup failed, so nothing was copied. Starting ARIS HRMS Web again ...
call :start_service
goto FINISH

:COPY_FAILED
call :say ERROR: copying the new files failed.
goto ROLLBACK

rem ---- the end ----
:FINISH
if exist "%WORK%\running" rmdir "%WORK%\running"
echo.
echo  Full details: %LOG%
if not defined ARIS_UNATTENDED pause
exit /b %RESULT%

:FINISH_EARLY
echo.
if not defined ARIS_UNATTENDED pause
exit /b 1

rem ============================================================
rem  helpers
rem ============================================================

rem show a line and write it to the log
:say
echo  %*
>> "%LOG%" echo %*
exit /b 0

rem wait about N seconds (works without a keyboard, unlike timeout)
:sleep
set /a "PINGS=%~1+1"
ping -n %PINGS% 127.0.0.1 >nul
exit /b 0

rem stop the service (or a copy started in a window) and wait until the process is gone;
rem ASP.NET Core takes up to 30 seconds to finish open requests, so it gets 45
:stop_service
sc query ARISHrmsWeb >nul 2>&1
if errorlevel 1 goto STOP_KILL
sc stop ARISHrmsWeb >> "%LOG%" 2>&1
set /a WAITED=0
:STOP_WAIT
tasklist /fi "IMAGENAME eq ARISHrms.Web.exe" 2>nul | find /i "ARISHrms.Web.exe" >nul
if errorlevel 1 exit /b 0
if %WAITED% geq 45 goto STOP_KILL
call :sleep 1
set /a WAITED+=1
goto STOP_WAIT
:STOP_KILL
tasklist /fi "IMAGENAME eq ARISHrms.Web.exe" 2>nul | find /i "ARISHrms.Web.exe" >nul
if errorlevel 1 exit /b 0
taskkill /f /im ARISHrms.Web.exe >> "%LOG%" 2>&1
call :sleep 2
exit /b 0

rem start the service; install it first if it isn't there (same settings as install-service.cmd)
:start_service
sc query ARISHrmsWeb >nul 2>&1
if not errorlevel 1 goto START_NOW
sc create ARISHrmsWeb binPath= "\"%INSTALL_DIR%\ARISHrms.Web.exe\"" start= auto DisplayName= "ARIS HRMS Web" >> "%LOG%" 2>&1
sc description ARISHrmsWeb "ARIS HRMS for phones - serves ArisHRMS.db on http://localhost:5080" >> "%LOG%" 2>&1
sc failure ARISHrmsWeb reset= 86400 actions= restart/60000/restart/60000/restart/60000 >> "%LOG%" 2>&1
:START_NOW
sc start ARISHrmsWeb >> "%LOG%" 2>&1
exit /b 0

rem HEALTHY=1 when the sign-in page answers (it gets about a minute and a half)
:health
set "HEALTHY=0"
set /a TRIES=0
:HEALTH_WAIT
set "CODE=000"
rem (%CURL% stays unquoted here: a quoted program at the start of a FOR /F command loses its quotes)
for /f %%C in ('%CURL% -s -o nul -w "%%{http_code}" --noproxy "*" --max-time 5 "%HEALTH_URL%"') do set "CODE=%%C"
>> "%LOG%" echo Check %HEALTH_URL%: %CODE%
if "%CODE%"=="200" set "HEALTHY=1"
if "%HEALTHY%"=="1" exit /b 0
if %TRIES% geq 30 exit /b 0
call :sleep 2
set /a TRIES+=1
goto HEALTH_WAIT

rem the SDK folders that are there now (to see whether an install unpacked anything)
:sdk_folders
for %%S in (sdk host\fxr shared\Microsoft.NETCore.App shared\Microsoft.AspNetCore.App shared\Microsoft.WindowsDesktop.App) do if exist "%DOTNET_DIR%\%%S" dir /b /ad "%DOTNET_DIR%\%%S"
exit /b 0

rem some NuGet errors are only written into project.assets.json, not shown: copy them into the log
:show_assets_errors
>> "%LOG%" echo ---- errors NuGet wrote into project.assets.json ----
powershell -NoProfile -ExecutionPolicy Bypass -Command "$f = Join-Path $env:SRC 'ARISHrms.Web\obj\project.assets.json'; if (Test-Path -LiteralPath $f) { Select-String -LiteralPath $f -Pattern '^\s*.(code|level|message).\s*:' | ForEach-Object { $_.Line.Trim() } } else { 'project.assets.json was not written' }" >> "%LOG%" 2>&1
exit /b 0

rem the last lines of the log, for errors
:show_log_tail
powershell -NoProfile -ExecutionPolicy Bypass -Command "Get-Content -LiteralPath $env:LOG -Tail 25"
exit /b 0
