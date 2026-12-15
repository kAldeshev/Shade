@echo off
rem Builds Shade.exe into dist\ (needs .NET SDK; runtime is .NET Framework 4.8, built into Windows 10/11)
rem and, if Inno Setup 6 is installed, the installer dist\Shade-Setup-<version>.exe
dotnet build "%~dp0Shade.csproj" -c Release -nologo -v q || exit /b 1
if not exist "%~dp0dist" mkdir "%~dp0dist"
copy /y "%~dp0bin\Release\net48\Shade.exe" "%~dp0dist\" >nul || echo Note: dist\Shade.exe is in use (Shade is running) - not replaced.
copy /y "%~dp0bin\Release\net48\Shade.exe.config" "%~dp0dist\" >nul

set "ISCC="
if exist "%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe" set "ISCC=%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe"
if exist "%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe" set "ISCC=%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe"
if exist "%ProgramFiles%\Inno Setup 6\ISCC.exe" set "ISCC=%ProgramFiles%\Inno Setup 6\ISCC.exe"
if defined ISCC (
  "%ISCC%" /Q "%~dp0installer\Shade.iss" || exit /b 1
  rem sign the new installer; Shade installs only updates signed with the release key
  powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0installer\signing.ps1" -SignNewest "%~dp0dist" || echo Note: the installer is NOT signed - Shade will refuse it as an update.
) else (
  echo Inno Setup 6 not found - installer skipped.
)
echo.
echo Done: %~dp0dist
