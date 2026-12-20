@echo off
setlocal
cd /d "%~dp0"
set "GS_DOTNET=dotnet"
dotnet --list-sdks 2>nul | findstr /r /c:"^10\." >nul
if errorlevel 1 if exist "%ProgramFiles%\dotnet\dotnet.exe" set "GS_DOTNET=%ProgramFiles%\dotnet\dotnet.exe"
"%GS_DOTNET%" build GameStudio.App.csproj -c Release --no-restore
if errorlevel 1 (
  "%GS_DOTNET%" restore GameStudio.App.csproj --locked-mode
  if errorlevel 1 exit /b 1
  "%GS_DOTNET%" build GameStudio.App.csproj -c Release --no-restore
  if errorlevel 1 exit /b 1
)
start "" "%~dp0bin\Release\net10.0-windows\GameStudio.App.exe" --authoring
