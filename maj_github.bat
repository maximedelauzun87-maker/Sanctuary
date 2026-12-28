@echo off
chcp 65001 >nul
rem === Envoie la version actuelle de Sanctuary sur GitHub (appele automatiquement par creer_exe.bat) ===
set REPO=https://github.com/maximedelauzun87-maker/Sanctuary.git
where git >nul 2>nul
if errorlevel 1 (
  echo [GitHub] Git est introuvable : installez-le depuis https://git-scm.com puis relancez. Envoi ignore.
  exit /b 0
)
if not exist ".git" (
  echo [GitHub] Premiere fois : liaison du dossier avec le depot...
  git init -b main >nul
  git remote add origin %REPO% >nul 2>nul
  git fetch origin main
  if errorlevel 1 (
    echo [GitHub] Impossible de joindre le depot ^(connexion ou identifiants GitHub^). Envoi ignore.
    exit /b 0
  )
  rem garde tes fichiers tels quels, repart de l'historique du depot
  git reset --soft origin/main >nul
)
rem identite Git (obligatoire pour valider) : definie seulement si absente
git config user.email >nul 2>nul
if errorlevel 1 git config user.email "362068448+maximedelauzun87-maker@users.noreply.github.com"
git config user.name >nul 2>nul
if errorlevel 1 git config user.name "maximedelauzun87-maker"
rem securite : jamais de cles ni d'exe dans le depot
git rm --cached -q --ignore-unmatch secrets.json >nul 2>nul
git config core.safecrlf false >nul 2>nul
git config core.autocrlf false >nul 2>nul
git add -A >nul 2>nul
git diff --cached --quiet
if not errorlevel 1 (
  echo [GitHub] Rien de nouveau a envoyer.
  exit /b 0
)
for /f "tokens=*" %%d in ('powershell -nologo -command "Get-Date -Format \"yyyy-MM-dd HH:mm\""') do set NOW=%%d
git commit -q -m "Mise a jour Sanctuary %NOW%" >nul 2>nul
if errorlevel 1 (
  echo [GitHub] Echec du commit : rien n'a ete envoye.
  exit /b 0
)
git push -q -u origin main 2>nul
if errorlevel 1 (
  echo [GitHub] Echec de l'envoi. Verifiez votre connexion GitHub ^(git push manuel dans ce dossier pour vous identifier^).
) else (
  echo [GitHub] Envoye sur %REPO%
)
exit /b 0
