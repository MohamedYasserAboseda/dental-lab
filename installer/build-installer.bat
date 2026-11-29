@echo off
REM Builds installer\DentalLab-Setup-1.0.0.exe from the current source.
REM Needs: .NET 10 SDK (already used for the app) + NSIS 3 (https://nsis.sourceforge.io/Download)
cd /d %~dp0\..
echo === Publishing the app (self-contained, no .NET needed on the other PC)...
dotnet publish src\DentalLab.Desktop -c Release -r win-x64 --self-contained true -o installer\publish || (pause & exit /b 1)
echo === Building the installer...
set MAKENSIS=
where makensis >nul 2>nul && set MAKENSIS=makensis
if not defined MAKENSIS if exist "%ProgramFiles(x86)%\NSIS\makensis.exe" set "MAKENSIS=%ProgramFiles(x86)%\NSIS\makensis.exe"
if not defined MAKENSIS if exist "%ProgramFiles%\NSIS\makensis.exe" set "MAKENSIS=%ProgramFiles%\NSIS\makensis.exe"
if not defined MAKENSIS (
  echo NSIS is not installed. Download it from https://nsis.sourceforge.io/Download then run this file again.
  pause & exit /b 1
)
pushd installer
"%MAKENSIS%" installer.nsi || (popd & pause & exit /b 1)
popd
echo === Done: installer\DentalLab-Setup-1.0.0.exe
pause
