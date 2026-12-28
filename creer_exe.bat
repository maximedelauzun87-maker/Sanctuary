@echo off
chcp 65001 >nul
echo === Sanctuary : creation de l'exe ===
rem anciens fichiers supprimes du projet (l'extraction du zip ne les efface pas)
for %%F in (MainWindow.Abandon.cs MainWindow.AbandonHttp.cs MainWindow.AbanPad.cs SplashWindow.cs MainWindow.Intro.cs MainWindow.Splash.cs) do if exist "%~dp0%%F" del /q "%~dp0%%F"
where dotnet >nul 2>nul
if errorlevel 1 (
  echo.
  echo Le SDK .NET 8 est introuvable. Installez-le depuis :
  echo   https://dotnet.microsoft.com/download/dotnet/8.0   ^(SDK, Windows x64^)
  echo puis relancez ce script.
  pause
  exit /b 1
)
rem ferme Sanctuary s'il tourne encore (sinon publish\Sanctuary.exe est verrouille)
taskkill /f /t /im Sanctuary.exe >nul 2>nul
timeout /t 1 /nobreak >nul
rem repart de zero pour que la nouvelle icone soit bien integree
rmdir /s /q obj >nul 2>nul
rmdir /s /q bin >nul 2>nul
rmdir /s /q publish >nul 2>nul
dotnet publish Sanctuary.csproj -nologo -clp:ErrorsOnly -c Release -r win-x64 --self-contained false ^
  -p:PublishSingleFile=true -p:DebugType=none -p:DebugSymbols=false ^
  -o publish
if errorlevel 1 (
  echo.
  echo La compilation a echoue : copiez le message d'erreur ci-dessus et envoyez-le moi.
  pause
  exit /b 1
)
echo.
echo Termine : publish\Sanctuary.exe  ^(leger : utilise le .NET 8 Desktop Runtime deja installe avec le SDK^)
call maj_github.bat
pause
