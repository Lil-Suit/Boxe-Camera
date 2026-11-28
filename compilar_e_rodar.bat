@echo off
chcp 65001 >nul
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
set KDLL=%KINECTSDK10_DIR%Assemblies\Microsoft.Kinect.dll
if not exist "%KDLL%" set KDLL=C:\Program Files\Microsoft SDKs\Kinect\v1.8\Assemblies\Microsoft.Kinect.dll
if not exist "%KDLL%" (
  echo Nao achei o Kinect for Windows SDK 1.8. Instale-o e rode este arquivo de novo.
  pause
  exit /b 1
)
if not exist KinectPonte.exe (
  echo Compilando a ponte...
  copy /y "%KDLL%" . >nul
  "%CSC%" /nologo /codepage:65001 /optimize /out:KinectPonte.exe /r:"%KDLL%" KinectPonte.cs
  if errorlevel 1 ( pause & exit /b 1 )
)
KinectPonte.exe
pause
