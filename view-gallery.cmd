@echo off
setlocal
pushd "%~dp0"
set "output=%CD%\artifacts\check\gallery"
dotnet build "source\GameStudio.Gallery\GameStudio.Gallery.csproj" --artifacts-path "%output%" -c Debug --nologo -v:q
if errorlevel 1 (
    popd
    pause
    exit /b 1
)
if /i "%~1"=="--smoke" (
    start "" /wait "%output%\bin\GameStudio.Gallery\debug\GameStudio.Gallery.exe" --smoke
    if errorlevel 1 (
        echo Check the report in "%LOCALAPPDATA%\GameStudio.Gallery".
        popd
        exit /b 1
    )
) else (
    start "" "%output%\bin\GameStudio.Gallery\debug\GameStudio.Gallery.exe" %*
)
popd
endlocal
