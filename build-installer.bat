@echo off
setlocal EnableExtensions
rem ======================================================================
rem  Builds Simple Firewall and, if Inno Setup 6 is installed, the installer.
rem
rem  Usage (double-click, or run from a command prompt in this folder):
rem      build-installer.bat           STANDALONE: one SimpleFirewall.exe that
rem                                    runs on any Windows 10/11 x64 PC without
rem                                    installing .NET (self-contained, single file)
rem      build-installer.bat fd        smaller single file, but the PC needs the
rem                                    .NET 10 Desktop Runtime
rem      build-installer.bat folder    self-contained, but as a folder of files
rem
rem  Results:
rem      publish\SimpleFirewall.exe                        (the standalone program)
rem      installer-output\SimpleFirewall-Setup-2.0.0.exe   (if Inno Setup 7 or 6 is installed)
rem  Inno Setup 7 or 6: https://jrsoftware.org/isdl.php
rem ======================================================================

set "ROOT=%~dp0"
set "PROJECT=%ROOT%SimpleFirewall\SimpleFirewall.vbproj"
set "PUBLISH=%ROOT%publish"
set "SELFCONTAINED=true"
set "SINGLE=true"
set "COMPRESS=true"
if /I "%~1"=="fd" set "SELFCONTAINED=false"
if /I "%~1"=="fd" set "COMPRESS=false"
if /I "%~1"=="-FrameworkDependent" set "SELFCONTAINED=false"
if /I "%~1"=="-FrameworkDependent" set "COMPRESS=false"
if /I "%~1"=="folder" set "SINGLE=false"
if /I "%~1"=="folder" set "COMPRESS=false"

where dotnet >nul 2>nul
if errorlevel 1 goto nodotnet

if exist "%PUBLISH%" rmdir /s /q "%PUBLISH%"

echo.
echo === Publishing Simple Firewall ===
echo     self-contained = %SELFCONTAINED%   single file = %SINGLE%
dotnet publish "%PROJECT%" -c Release -r win-x64 --self-contained %SELFCONTAINED% -p:PublishSingleFile=%SINGLE% -p:IncludeNativeLibrariesForSelfExtract=%SINGLE% -p:EnableCompressionInSingleFile=%COMPRESS% -p:DebugType=none -o "%PUBLISH%"
if errorlevel 1 goto publishfailed

echo.
echo Standalone program: %PUBLISH%\SimpleFirewall.exe

rem ---- look for Inno Setup (7 first, then 6, then PATH) ----
set "ISCC="
if exist "%ProgramFiles%\Inno Setup 7\ISCC.exe" set "ISCC=%ProgramFiles%\Inno Setup 7\ISCC.exe"
if not defined ISCC if exist "%ProgramFiles(x86)%\Inno Setup 7\ISCC.exe" set "ISCC=%ProgramFiles(x86)%\Inno Setup 7\ISCC.exe"
if not defined ISCC if exist "%LOCALAPPDATA%\Programs\Inno Setup 7\ISCC.exe" set "ISCC=%LOCALAPPDATA%\Programs\Inno Setup 7\ISCC.exe"
if not defined ISCC if exist "%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe" set "ISCC=%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe"
if not defined ISCC if exist "%ProgramFiles%\Inno Setup 6\ISCC.exe" set "ISCC=%ProgramFiles%\Inno Setup 6\ISCC.exe"
if not defined ISCC if exist "%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe" set "ISCC=%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe"
if not defined ISCC for /f "delims=" %%I in ('where ISCC.exe 2^>nul') do if not defined ISCC set "ISCC=%%I"
if not defined ISCC goto noinno

echo.
echo === Building the installer ===
"%ISCC%" "%ROOT%installer\SimpleFirewall.iss"
if errorlevel 1 goto innofailed

echo.
echo Done. The installer is in the "installer-output" folder.
goto end

:nodotnet
echo.
echo ERROR: the .NET SDK was not found. Install the .NET 10 SDK and run this file again.
goto fail

:publishfailed
echo.
echo ERROR: dotnet publish failed. Fix the errors above and run this file again.
goto fail

:noinno
echo.
echo Inno Setup was not found, so no installer was built.
echo The standalone program is ready in: %PUBLISH%
echo For an installer, install Inno Setup 7 from https://jrsoftware.org/isdl.php and run this file again.
goto end

:innofailed
echo.
echo ERROR: Inno Setup failed. See the messages above.
goto fail

:fail
echo.
pause
exit /b 1

:end
echo.
pause
endlocal
