@echo off
setlocal DisableDelayedExpansion
set "ERRORLEVEL="
set "ROOT=%~dp0"
if not defined DW3_GODOT_BIN set "DW3_GODOT_BIN=godot.exe"
set "DW3_DOTNET="
for /f "delims=" %%D in ('where dotnet 2^>nul') do if not defined DW3_DOTNET set "DW3_DOTNET=%%~fD"
if not defined DW3_DOTNET (
  echo DOTNET_REQUIRED: install the .NET 10 SDK and add dotnet to PATH. 1>&2
  exit /b 2
)
if exist "%DW3_GODOT_BIN%\" goto godot_missing
if not exist "%DW3_GODOT_BIN%" (
  where "%DW3_GODOT_BIN%" >nul 2>&1
  if errorlevel 1 goto godot_missing
)
if defined DW3_DOTNET_SDK_ROOT goto alternate_sdk
pushd "%ROOT%" || exit /b 2
rem Expand wrapper and project variables on CALL's second pass only.
if /i "%DW3_DOTNET:~-4%"==".exe" (
  "%DW3_DOTNET%" build "%ROOT%src\Dw3.Game\Dw3.Game.csproj" --nologo
) else (
  call "%%DW3_DOTNET%%" build "%%ROOT%%src\Dw3.Game\Dw3.Game.csproj" --nologo
)
if not "%errorlevel%"=="0" goto build_failed
if /i "%DW3_DOTNET:~-4%"==".exe" (
  "%DW3_DOTNET%" build "%ROOT%src\Dw3.Extractor\Dw3.Extractor.csproj" --nologo
) else (
  call "%%DW3_DOTNET%%" build "%%ROOT%%src\Dw3.Extractor\Dw3.Extractor.csproj" --nologo
)
if not "%errorlevel%"=="0" goto build_failed
popd
:launch
if not defined DW3_EXTRACTOR set "DW3_EXTRACTOR=%ROOT%src\Dw3.Extractor\bin\Debug\net10.0\Dw3.Extractor.exe"
"%DW3_GODOT_BIN%" --path "%ROOT%src\Dw3.Game" --rendering-driver opengl3 %*
exit /b %errorlevel%

:alternate_sdk
set "DW3_LAUNCHER_ROOT=%ROOT%"
set "DW3_LAUNCHER_DOTNET=%DW3_DOTNET%"
if defined DW3_LAUNCHER_TRACE echo DIAG cmd-before-powershell 1>&2
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "%ROOT%tools\Run-WindowsBuild.ps1"
if not "%errorlevel%"=="0" exit /b %errorlevel%
goto launch

:godot_missing
echo GODOT_REQUIRED: set DW3_GODOT_BIN to the Godot .NET executable or add godot.exe to PATH. 1>&2
exit /b 2

:build_failed
set "BUILD_EXIT=%errorlevel%"
popd
exit /b %BUILD_EXIT%
