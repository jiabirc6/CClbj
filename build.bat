@echo off
chcp 65001 >nul
set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" (
    echo [ERROR] Built-in .NET Framework csc.exe not found: %CSC%
    pause
    exit /b 1
)
"%CSC%" /target:winexe /optimize+ /codepage:65001 /win32icon:CClbj.ico /reference:System.dll,System.Drawing.dll,System.Windows.Forms.dll,System.Runtime.Serialization.dll,System.Xml.dll /out:CClbj.exe CClbj.cs
if errorlevel 1 (
    echo [ERROR] Build failed.
    pause
    exit /b 1
)
echo [OK] Built CClbj.exe successfully!
pause
