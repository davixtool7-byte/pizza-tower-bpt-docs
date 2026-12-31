@echo off
setlocal
cd /d "%~dp0"

if "%~1"=="" (
    echo Drag a mod onto this file.
    goto end
)

set "CLI="
for /r utmt %%F in (UndertaleModCli.exe) do if exist "%%F" set "CLI=%%F"
if not defined CLI (
    echo UndertaleModTool CLI is missing from the utmt folder.
    goto end
)

set "PT_APK="
for %%F in (base\*.apk) do set "PT_APK=%%~fF"
if not defined PT_APK (
    echo The port's APK is missing from the base folder.
    goto end
)

set "PT_ORG=%~dp0base\data.win"
if not exist "%PT_ORG%" (
    echo The original data.win is missing from the base folder.
    goto end
)

set "PT_MOD=%~f1"
set "PT_NAME=%~n1"
if not "%~2"=="" set "PT_NAME=%~2"
set "PT_OUT=%~dp0output\%PT_NAME%.bptmod"

if not exist output mkdir output
if exist "%PT_OUT%" del "%PT_OUT%"
echo Converting %PT_NAME%...
"%CLI%" load "%PT_ORG%" -s converter.csx < nul
if not exist "%PT_OUT%" echo The mod was not converted.

:end
pause
