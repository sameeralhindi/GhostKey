@echo off
rem Builds release\GhostKey.exe (or, while that one is running, "build.bat build" for build\GhostKey.exe) with the compiler that ships inside Windows. Nothing to install.
setlocal
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
set OUT=release
if not "%~1"=="" set OUT=%~1
if not exist build mkdir build
if not exist "%OUT%" mkdir "%OUT%"
"%CSC%" /nologo /out:build\Tests.exe /r:System.Web.Extensions.dll Vault.cs Taps.cs Tests.cs || exit /b 1
build\Tests.exe || exit /b 1
set ART=
for %%f in (art\*.png) do call set ART=%%ART%% /res:%%f,%%~nxf
"%CSC%" /nologo /target:winexe /platform:x64 /optimize+ /out:"%OUT%\GhostKey.exe" /win32icon:ghostkey.ico /win32manifest:app.manifest ^
 /lib:"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\WPF" /r:PresentationFramework.dll /r:PresentationCore.dll /r:WindowsBase.dll /r:System.Xaml.dll ^
 /r:System.Web.Extensions.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll ^
 /res:Fantasy.xaml,Fantasy.xaml /res:Professional.xaml,Professional.xaml /res:ghostkey.ico,ghostkey.ico %ART% Vault.cs Taps.cs Native.cs App.cs || exit /b 1
echo Built %OUT%\GhostKey.exe
