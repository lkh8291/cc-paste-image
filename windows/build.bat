@echo off
rem build.bat — compile ccimg.exe with the in-box .NET Framework C# compiler.
rem No SDK, no internet, no install. Produces a portable ccimg.exe next to this file.
rem
rem Keep ccimg.cs, build.bat AND ccimg.ico together in the same folder before running.
setlocal
pushd "%~dp0"

set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
  echo.
  echo Could not find csc.exe ^(.NET Framework 4.x^).
  echo .NET Framework 4 is preinstalled on Windows 10/11; if missing, install it from Microsoft.
  echo.
  popd & pause & exit /b 1
)

rem Embed the icon two ways: as the EXE's Win32 icon (Explorer) and as a managed
rem resource named "CcImg.icon" (loaded at runtime for the tray). Relative paths avoid
rem any spaces-in-path quoting problems.
rem ON icon = ccimg.ico (also the EXE/Explorer icon). OFF icon = ccimg-off.ico.
set "ICONARGS="
if exist "ccimg.ico" (
  set "ICONARGS=/win32icon:ccimg.ico /resource:ccimg.ico,CcImg.on.icon"
  echo Using icon: ccimg.ico
) else (
  echo WARNING: ccimg.ico NOT found next to build.bat -- the exe will have the default icon.
)
if exist "ccimg-off.ico" (
  set "ICONARGS=%ICONARGS% /resource:ccimg-off.ico,CcImg.off.icon"
  echo Using paused icon: ccimg-off.ico
) else (
  echo NOTE: ccimg-off.ico not found -- paused state will fall back to a greyscale icon.
)

echo Compiling ccimg.exe ...
"%CSC%" /nologo /target:winexe /platform:anycpu /optimize+ %ICONARGS% /out:ccimg.exe ^
  /reference:System.dll ^
  /reference:System.Drawing.dll ^
  /reference:System.Windows.Forms.dll ^
  ccimg.cs

if %errorlevel%==0 (
  echo.
  echo Done -^> "%~dp0ccimg.exe"
  echo Double-click ccimg.exe to run the tray watcher. It is fully portable.
) else (
  echo.
  echo Build FAILED.
)
echo.
popd
pause
