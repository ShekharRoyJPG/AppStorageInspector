@echo off
set MSBUILD="C:\Windows\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe"

echo Building App Storage Inspector ^& Cleaner...
%MSBUILD% "%~dp0AppStorageInspector.csproj" /t:Rebuild /p:Configuration=Release /p:Platform=x64 /v:minimal
if %ERRORLEVEL% NEQ 0 (
    echo Main app build failed!
    exit /b %ERRORLEVEL%
)

echo Building Setup Installer...
%MSBUILD% "%~dp0installer\Installer.csproj" /t:Rebuild /p:Configuration=Release /p:Platform=x64 /v:minimal
if %ERRORLEVEL% NEQ 0 (
    echo Installer build failed!
    exit /b %ERRORLEVEL%
)

echo.
echo Build succeeded!
echo   App:       %~dp0AppStorageInspector.exe
echo   Installer: %~dp0AppStorageInspector_Setup.exe
