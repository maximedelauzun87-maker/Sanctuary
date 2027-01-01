# Sanctuary

Gestionnaire de bibliothèque de jeux vidéo en français pour Windows (WPF, .NET 8) : tous vos jeux au même endroit (PC, consoles, émulation), avec jaquettes, métadonnées IGDB, succès, temps de jeu, installation et lancement en un clic, mode **Big Picture** à la manette.

## Créer le .exe

1. Installez le **SDK .NET 8** (pas seulement le runtime) : https://dotnet.microsoft.com/download/dotnet/8.0
2. **Fermez complètement Sanctuary** (Gestionnaire des tâches : Ctrl+Maj+Échap), sinon `publish\Sanctuary.exe` est verrouillé.
3. Double-cliquez sur `creer_exe.bat` → `publish\Sanctuary.exe` (un seul fichier). `creer_installateur.bat` (Inno Setup, `installateur.iss`) produit un installateur.

Si la compilation échoue, copiez le message d'erreur affiché.

## Premier lancement

Tout se règle dans **Paramètres** :
1. **Clés IGDB** (Client ID / Secret Twitch, gratuits : https://dev.twitch.tv/console/apps) : seule source des métadonnées (descriptions, genres, notes, dates, captures). Sans elles, rien n'est récupéré.
2. Facultatif : clé SteamGridDB (jaquettes verticales), clé DeepL (meilleure traduction), clé Steam, RetroAchievements, OpenXBL (Xbox).
3. Connectez vos boutiques (Steam, Epic, GOG, Ubisoft, EA, Xbox, Amazon, Rockstar, STOVE, IndieGala…) : les jeux sont détectés et importés automatiquement. Pour Xbox, « Mes jeux » de l'app Xbox est lu automatiquement une fois par jour quand le PC est inactif (ou à la demande dans Paramètres).

Tout est automatique : aucune manipulation de fichiers n'est demandée en dehors de ces réglages.

## Bibliothèque

- **Filtres épurés** en haut : **Tous · PC · Consoles · Émulation · Recompilation** (pastilles arrondies avec compteur). Un clic sur un groupe affiche directement dessous ses plateformes (Steam, Epic, GOG… / PlayStation, Switch… / RPCS3, DuckStation, PCSX2…) ; un clic sur une plateforme filtre, un second retire le filtre.
- **Émulation** : RPCS3 (PS3), **DuckStation** (PS1), **PCSX2** (PS2), **Dolphin** (Wii / GameCube), PSP, SNES… ; les jeux sont détectés dans vos dossiers de ROM/ISO (surveillés en continu : un jeu PS1/PS2 déposé est classé tout seul dans DuckStation/PCSX2, statut « Pas joué ») et portent le nom de l'émulateur. Un jeu n'est classé « Émulation » que si le nom **et** la plateforme correspondent (pas de doublon avec la version PS4, par exemple).
- Tri (nom, ajout, sortie, statut, ma note, note IGDB), barre de lettres #, A-Z, filtres enregistrables (bouton **⚙ Filtres**, panneau à la Steam à droite, avec cases à cocher et nombre de jeux : statut, genres, modes de jeu (solo, multijoueur, coop, écran partagé…), nombre de joueurs (1, 2, 3-4, plus de 4), installés / non installés, plateformes, temps de jeu, décennie et années, développeurs, éditeurs, ajouté récemment, notes, classement ; recherche dans les listes de genres, développeurs et éditeurs ; les choix d'une même section s'additionnent, ceux de sections différentes se combinent ; modes et nombre de joueurs viennent d'IGDB, récupérés en tâche de fond), statuts (Pas joué, Liste de souhaits, Joué, Terminé, En cours…), classement avec numéros sur les jaquettes.
- **Plateformes** : plus de page « Collections » ; chaque plateforme/boutique est un onglet de la bibliothèque, tenu à jour automatiquement. Dans la fiche d'un jeu, le bloc **Plateforme du jeu** permet de choisir sur quelle(s) plateforme(s) il est (la collection « RPCS3 » reflète exactement les jeux de l'émulateur).
- Page **Découvrir**, **Sorties** (calendrier Jour / Mois / Année), **Statistiques**, **Captures et vidéos** (visionneuse, bandes-annonces).

## Fiche d'un jeu

Description traduite en français, jeux similaires, captures et vidéos, temps de jeu (Steam, Epic, GOG, Xbox, lancements locaux), succès, notes. Boutons **JOUER / INSTALLER** selon la plateforme, et liens vers chaque boutique où le jeu est possédé.

## Installation et téléchargements

Le bouton INSTALLER passe par l'outil de la boutique, avec une **barre de progression et les boutons ⏸ Pause / ▶ Reprendre / ⏹ Arrêter** sur toutes les installations :

| Boutique | Outil |
|---|---|
| Steam | client Steam (progression estimée par le réseau si Steam ne la met pas à jour ; Arrêter annule le téléchargement) |
| Epic | **Legendary** |
| GOG | **gogdl** (Heroic) + **Comet** (communication GOG Galaxy : succès, temps de jeu) |
| Amazon | Nile |
| STOVE | installation par identifiant uniquement |
| IndieGala, Ubisoft, EA, Xbox PC, Rockstar | clients et liens dédiés |

Les outils sont dans le dossier `outils` (à côté de l'exe ou `C:\Sanctuary\outils`) : `legendary_windows_x64.exe`, `gogdl_windows_x86_64.exe`, `comet.exe` (Paramètres > GOG : « Choisir comet.exe »).

## Succès

Page **🏆 Succès** : progression de tous vos jeux (Steam, PlayStation, Xbox, Epic via Legendary, GOG, RetroAchievements, trophées PS3 de RPCS3…), filtres par plateforme, tris, badge ⭐ 100 %.

Pendant une partie, l'**overlay** liste les succès ; **Ⓐ** sur un succès affiche son **astuce en français** (guide PSTHC pour PlayStation, TrueAchievements pour Xbox, TrueSteamAchievements pour Steam…), uniquement pour le succès choisi ; **Ⓑ** ferme l'astuce. Les pages sont lues par un navigateur intégré (WebView2) caché. Pour un jeu PC, le **jeu est mis en pause** tant que l'overlay est ouvert (option dans Paramètres > Overlay), ce qui évite d'isoler la manette ; il reprend à la fermeture. Pendant un jeu Wii ou GameCube, **1 + 2** maintenus sur la Wiimote ouvrent l'overlay (habillage clair façon menu Wii, avec les succès du jeu ; Dolphin est mis en pause) ; avec une manette Xbox, c'est **LB + RB + Y** maintenus. Sur GameCube / Wii avec une manette Xbox : bouton **Guide** = overlay, **Menu + Back** maintenus 1,5 s = ferme le jeu. La page **Manettes** liste les manettes détectées (Xbox, PlayStation, Switch Pro, Wiimote, SHIELD, génériques) et montre les boutons pressés en direct. Super Nintendo et Nintendo 64 se lancent dans **RetroArch** (téléchargé automatiquement, avec les cœurs Snes9x et Mupen64Plus-Next) pour que les succès RetroAchievements se débloquent : connecte-toi une fois à RetroAchievements dans RetroArch (Paramètres > Succès). Les consoles **Sega** (Master System, Mega Drive, Saturn, Dreamcast) passent aussi par RetroArch (cœurs Genesis Plus GX, Beetle Saturn et Flycast) : le Saturn demande son BIOS, à placer dans le dossier `system` de RetroArch. Les logos de la Wii, GameCube, SNES, N64, Master System, Mega Drive, Saturn et Dreamcast sont livrés dans le dossier `logos` du projet (vignettes, collections, fiches de jeux) et peuvent être remplacés par ton propre logo : dépose `n64.png`, `dc.png`, `saturn.png`, `md.png`, `sms.png` (ou `snes`, `wii`, `ps1`, `ps2`, `ps3`) dans `%APPDATA%\Sanctuary\logos`.

## RPCS3

Dossier de RPCS3 (celui qui contient `dev_hdd0`) à indiquer dans Paramètres. Les jeux en **ISO** (et les jeux en dossier `PS3_GAME`) sont détectés dans le dossier ISO des Paramètres ; s'il est vide, `F:\Emulation\PS3` (puis `F:\PS3 ISO`) est utilisé automatiquement. Les jeux installés (et les ISO) sont reliés à IGDB (jamais un jeu au hasard : sinon fiche locale au nom du titre ; le titre lu dans l'ISO est cherché d'abord, puis le **nom du fichier ISO**), listés dans **PS3 (RPCS3)** et lancés avec « ▶ Lancer avec RPCS3 ». Chaque jeu est relié à son fichier ISO (le lancement ouvre cet ISO) et à sa fiche IGDB automatiquement à la synchro, sans scan manuel, **dès le démarrage** de Sanctuary. Les trophées sont lus dans `dev_hdd0/home/<utilisateur>/trophy/<jeu>/` (`TROPUSR.DAT`). Exophase n'est **pas** utilisé pour RPCS3.

## Recompilation

La plateforme **Recompilation** de ta bibliothèque a son propre filtre **Recompilation**, à côté de PC, Consoles et Émulation, et regroupe tes portages PC faits par des fans à partir de jeux console. Mets-les dans **`F:\Recompilation`** (dossier et sous-dossier « Games » parcourus, un sous-dossier par jeu avec son `.exe`) : Sanctuary les détecte au démarrage et les ajoute avec leur jaquette IGDB.  Dossier et détection à la main : **Paramètres > Launchers > Recompilation**.

## Big Picture (manette)

Interface plein écran pensée pour la manette (XInput, DualShock/DualSense, Switch, Wiimote…), **sans curseur de souris** (sauf dans les sous-fenêtres). À l'ouverture, un **écran d'entrée** propose deux grandes tuiles : **PC** ou **Rétro** (B revient à cet écran). Bibliothèque par familles (Jeux PC / Émulation, avec le nom de l'émulateur : DuckStation, PCSX2, RPCS3), fiches, lancement, overlay en jeu avec succès (Guide l'ouvre aussi par-dessus un émulateur, sans sortir du plein écran), musique d'ambiance et sons.

**Style Steam Deck** (activé par défaut, **F8** pour l'activer / le désactiver) : l'accueil s'ouvre sur « Récents », avec les boutons **Jouer** / **Fiche** sous le titre, le fond du jeu sélectionné, et une barre d'état au centre du haut (catégorie courante ; l'heure et les batteries restent à droite). Le **menu ☰** (pastille en haut à droite, **F5**) donne accès à toute la bibliothèque, au passage PC / Émulation, à la recherche, aux filtres, aux **offres** (prix bas de la liste de souhaits, A ouvre l'offre), aux contacts et aux captures ; les catégories (dont « En cours » et « Histoire terminée ») se parcourent avec LB / RB. Les catégories (Tous, Récents, Installés, Non installés, En cours, Histoire terminée, puis les plateformes) se parcourent avec LB / RB. Les aides du bas et de la fiche de jeu suivent la manette branchée (Xbox, PlayStation, Nintendo / 8BitDo : A et B inversés). Sur la fiche, « Captures et vidéos » suit la description, la note IGDB / Metacritic s'affiche en pastilles et l'édition des métadonnées est un discret ✎.

## Données

`%APPDATA%\Sanctuary` : `config.json`, bibliothèque, collections, caches (jaquettes, descriptions, traductions, RPCS3, émulateurs), `achievements.json`, journal. Rien n'est envoyé à un serveur autre que les services utilisés (IGDB, boutiques, SteamGridDB, DeepL, Exophase pour le profil de succès).

Les listes personnelles sont réservées à l'utilisateur Windows concerné.

## Journal

Paramètres > **Journal** : toutes les opérations (installations, synchros, succès, erreurs) y sont écrites. En cas de problème, copiez les lignes concernées.

## Fichiers (organisation du code)

L'application est une classe partielle `MainWindow` répartie en `MainWindow.<Sujet>.cs`.

| Fichier(s) | Rôle |
|---|---|
| `MainWindow.xaml(.cs)`, `MainWindow.Pages.cs`, `Collections.cs` | Fenêtre principale, bibliothèque, familles, collections |
| `DetailWindow.xaml(.cs)` | Fiche d'un jeu, boutons de plateformes, progression d'installation |
| `BigPictureWindow.cs`, `BigPictureWindow.Menu.cs` (menu ☰), `BigPictureWindow.Deck.cs` (style Steam Deck), `BigSheet.cs`, `BigSound.cs` | Mode Big Picture |
| `MainWindow.Overlay.cs`, `MainWindow.AchGuide.cs`, `AchGuideWindow.cs`, `GuideBrowser.cs` | Overlay en jeu et astuces de succès |
| `MainWindow.Ach.cs`, `Achievements.cs`, `AchSources.cs`, `MainWindow.EpicAch.cs` | Succès (toutes sources) |
| `MainWindow.Downloads.cs`, `SteamLocal.cs`, `ProcTree.cs`, `MainWindow.SteamInstall.cs` | Steam : installation, pause, arrêt |
| `MainWindow.Gog.cs`, `MainWindow.GogComet.cs`, `MainWindow.Nile.cs`, `MainWindow.Legendary.cs`, `StoveClientInstall.cs`, `IndieGala\` | Autres boutiques |
| `LauncherLocal.cs`, `EpicLocal.cs`, `UbiLibrary.cs`, `RockstarScan.cs` | Détection et lancement locaux |
| `MainWindow.Emu.cs`, `Emulators.cs`, `MainWindow.Rpcs3.cs`, `Rpcs3Library.cs`, `Rpcs3Client.cs` | Émulation (RPCS3, DuckStation, PCSX2…) |
| `IgdbClient.cs`, `MetaSources.cs`, `MetaOverrides.cs`, `CoverService.cs`, `Translator.cs` | Métadonnées, jaquettes, traduction |
| `RawPad.cs`, `MainWindow.Pad*.cs`, `WiimotePad.cs`, `PadIsolation.cs` | Manettes |
| `Models.cs`, `Paths.cs`, `PlatformIcons.cs` | Données, dossiers, icônes de plateformes |

## Travailler à plusieurs (développement)

1. Installez le **SDK .NET 8** et clonez le dépôt.
2. Copiez `secrets.example.json` en `secrets.json` avec VOS identifiants IGDB. Ce fichier est ignoré par git et intégré à l'exe à la compilation ; sans lui, l'utilisateur saisit ses clés dans Paramètres. **Ne mettez jamais de clé personnelle (Steam, RetroAchievements, IGDB, OpenXBL…) dans le dépôt** ; en cas de fuite, régénérez-la.
3. Lancez `creer_exe.bat`.
4. Une branche par fonctionnalité, puis une « pull request ».

Métadonnées fournies par IGDB (igdb.com).


## Site de métadonnées par jeu
Dans l'éditeur de métadonnées d'un jeu, **Chercher par nom** propose un sélecteur de site : Tous / IGDB / Steam / **RAWG**. RAWG demande une clé gratuite (rawg.io/apidocs) à coller dans **Paramètres > Clés et services**. Le dernier choix est mémorisé. Tu peux aussi **coller l'adresse de la fiche d'un jeu** (Steam, RAWG, IGDB, ou toute page avec titre, description et image) à la place du nom.


## Nouveaux jeux
Tout jeu ajouté ou détecté par Sanctuary (boutiques, recompilation, émulation) est classé automatiquement dans **Pas joué**.


## Temps de jeu
Le temps de jeu de chaque jeu s'affiche sous sa jaquette dans la bibliothèque (« 2005 · Action · ⏱ 12 h »), dans sa fiche et dans les Statistiques.

## Sauvegardes d'émulateurs, boutiques multiples, bilan
- **Paramètres > Données > Sauvegardes des émulateurs** : choisis un dossier ; à la fermeture d'un émulateur (RPCS3, Cemu, RetroArch, DuckStation, PCSX2, Dolphin, PPSSPP), Sanctuary y copie ses sauvegardes (un sous-dossier par jour, 7 jours gardés). Bouton « Sauvegarder maintenant ».
- Pastille **🛒 Aussi sur …** et filtre « Dans plusieurs boutiques » pour les jeux présents sur au moins deux boutiques.
- **Statistiques > Bilan de l'année** : jeux lancés, temps cumulé, plus joués, ajouts, genres préférés.

## Arcade
Les jeux d'arcade viennent de deux sources : les profils configurés de **TeknoParrot** et tes **ROM d'arcade (.zip MAME / FBNeo)**. Pour les ROM : Paramètres > Émulateurs > ligne Arcade > « Dossier des ROM… » (ou un dossier nommé arcade / mame / fbneo / cps sous ton dossier de ROM). Elles se lancent avec RetroArch et le cœur FBNeo (téléchargé automatiquement) ; les BIOS (neogeo.zip, pgm.zip…) sont ignorés. Les noms de fichiers courts (sf2, mslug…) sont traduits en vrais titres pour les jeux connus ; renomme les autres si besoin.
