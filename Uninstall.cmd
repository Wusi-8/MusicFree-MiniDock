@echo off
setlocal
if exist "%~dp0MusicFreeMini.exe" (
    "%~dp0MusicFreeMini.exe" --uninstall
) else if exist "%~dp0bin\MusicFreeMini.exe" (
    "%~dp0bin\MusicFreeMini.exe" --uninstall
) else (
    echo MusicFreeMini.exe was not found.
    echo Download the Windows ZIP from Releases and extract all files before running Uninstall.cmd.
    pause
    exit /b 1
)
exit /b %errorlevel%
