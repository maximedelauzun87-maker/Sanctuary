@echo off
chcp 65001 >nul
echo === Sanctuary : creation de l'installateur ===
rem 1) compile l'exe si besoin
if not exist publish\Sanctuary.exe (
  call creer_exe.bat
  if not exist publish\Sanctuary.exe exit /b 1
)
rem 2) cherche Inno Setup
set "ISCC="
for %%P in ("%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe" "%ProgramFiles%\Inno Setup 6\ISCC.exe" "%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe") do if exist %%P set "ISCC=%%~P"
if not defined ISCC (
  echo Inno Setup est absent : installation automatique via winget...
  winget install -e --id JRSoftware.InnoSetup --silent --accept-package-agreements --accept-source-agreements
  for %%P in ("%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe" "%ProgramFiles%\Inno Setup 6\ISCC.exe" "%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe") do if exist %%P set "ISCC=%%~P"
)
if not defined ISCC (
  echo.
  echo Inno Setup est introuvable. Installez-le depuis https://jrsoftware.org/isdl.php puis relancez ce script.
  pause
  exit /b 1
)
"%ISCC%" installateur.iss
if errorlevel 1 (
  echo.
  echo La creation de l'installateur a echoue : copiez le message ci-dessus et envoyez-le moi.
  pause
  exit /b 1
)
echo.
echo Termine : installateur\Sanctuary_Setup.exe
pause
