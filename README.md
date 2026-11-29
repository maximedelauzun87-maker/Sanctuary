@ -0,0 +1,135 @@
﻿# Sanctuary

Gestionnaire de jeux vidéo en français, basé sur RAWG : jaquettes, bibliothèque synchronisée avec votre compte, filtres personnalisés, jeux similaires, descriptions traduites.

## Créer le .exe

1. Installez le **SDK .NET 8** (pas seulement le runtime) : https://dotnet.microsoft.com/download/dotnet/8.0
2. Double-cliquez sur `creer_exe.bat`.
3. Votre programme est dans `publish\Sanctuary.exe` (un seul fichier, aucune installation requise pour l'utiliser).

Si la compilation échoue, copiez le message d'erreur affiché et envoyez-le pour correction.

## Premier lancement

1. **Paramètres** : collez votre clé API RAWG (gratuite sur rawg.io/apidocs).
2. Facultatif : une clé SteamGridDB (jaquettes verticales pour les jeux hors Steam) et une clé DeepL (traduction de meilleure qualité).
3. Facultatif : connectez votre compte RAWG pour synchroniser votre bibliothèque.

Vos données de la version « Mes Jeux » sont reprises automatiquement au premier lancement.

## Plein écran

RAWGame démarre toujours en plein écran. **Échap** passe en fenêtre agrandie ; le bouton « ⏻ Quitter » du menu de gauche ferme le logiciel (Alt+F4 fonctionne aussi).

## Synchronisation

RAWG fait foi. À chaque synchro :
- les jeux de votre compte sont repris (statuts compris) ;
- seules les modifications faites dans RAWGame sont envoyées à RAWG ;
- un jeu présent en local mais absent de RAWG, et jamais modifié dans RAWGame, est retiré de la bibliothèque locale (uniquement si la lecture du compte est complète) ;
- le message de la barre d'état indique le total lu sur RAWG, celui annoncé par votre profil, et le nombre de jeux retirés. Le « Journal de synchro » détaille le nombre de jeux par statut.

## Statuts (mêmes noms que RAWG)

Pas joué (Not played) · Liste de souhaits (Wishlist) · Joué (Played) · Terminé (Completed) · En cours (Currently playing) · Non classé (Uncategorized).
Le total affiché par RAWG sur votre profil (2009) inclut la liste de souhaits. « Ma collection » (par défaut) l'exclut ; « Tous (comme RAWG) » la compte.

## Classement de la bibliothèque

La liste de tri de **Ma bibliothèque** propose : nom (A→Z / Z→A), ajout récent / ancien, sortie récente / ancienne, statut, et deux classements : **ma note** et **note RAWG** (meilleurs d'abord). Dans ces deux classements, un numéro #1, #2… s'affiche sur chaque jaquette (seuls les jeux notés sont numérotés). Le filtre **🏆 Classement** (dans « Mes filtres ») va plus loin : « Selon ma note » ou « Selon la note RAWG », avec « Afficher » Top 10 / 25 / 50 / 100 ou Tous ; il prime sur le tri et s'enregistre avec vos filtres nommés. Les filtres de « Mes filtres » et les pastilles de statut s'appliquent avant le classement : on peut ainsi classer seulement les jeux « Terminé », par exemple.

## Ordre alphabétique et lettres

Le bouton **A → Z / Z → A** à côté du tri inverse l'ordre alphabétique d'un clic. Sous les pastilles de statut, une barre de lettres **# A B C …** filtre les jeux par initiale (les lettres sans jeu sont grisées) ; recliquer sur la lettre retire le filtre.

## Mes filtres

Dans **Ma bibliothèque**, bouton « Mes filtres » : genre, plateforme, années de sortie, ma note, note RAWG. « Enregistrer ce filtre » le garde sous un nom (⭐ en haut de la liste) ; la croix le supprime.

## Collections

Page **Collections** : vos collections RAWG sont importées avec « Actualiser depuis RAWG » (compte connecté requis), puis consultables hors ligne.

## Ranger un jeu dans une collection

Dans la fiche d'un jeu, la section « Collections RAWG » liste vos collections : cochez pour ajouter le jeu (envoyé à votre compte RAWG), décochez pour le retirer. Si RAWG refuse, la case revient à son état réel et le « Journal de synchro » indique le code HTTP.

## Ajouter un jeu

Dans **Ma bibliothèque**, bouton « ➕ Ajouter un jeu » : moteur de recherche sur toute la base RAWG (résultats au fil de la frappe, « Afficher plus » ou défilement pour la suite). Pour chaque jeu, la liste « Ajouter comme… » choisit le statut (le jeu est ajouté et envoyé à votre compte RAWG) ; « Voir la fiche » ouvre les détails.

## Découvrir

Par défaut, la case « Masquer les jeux que j'ai déjà » cache les jeux de votre bibliothèque (ceux de la liste de souhaits restent visibles) : vous ne voyez que des jeux que vous n'avez pas. Décochez-la pour tout voir.

## Jaquettes (SteamGridDB)

La capture RAWG s'affiche aussitôt ; la jaquette verticale la remplace ensuite. Avec une clé SteamGridDB (Paramètres : « Obtenir une clé gratuite », puis « Tester la clé »), SteamGridDB est utilisé en priorité (par identifiant Steam, sinon par nom), puis Steam ; la case « SteamGridDB en priorité » inverse l'ordre. Les jaquettes déjà enregistrées sont conservées : pour tout refaire avec SteamGridDB, Paramètres > vider le cache des jaquettes. Les erreurs éventuelles sont dans le « Journal de synchro ».

## Page Succès

La page **🏆 Succès** affiche, depuis Exophase, le résumé de votre profil et la progression de chaque jeu (barre, succès obtenus / total, dernière activité, badge ⭐ 100 %). Filtre par plateforme (Steam, PlayStation, Xbox, Nintendo, Epic, Ubisoft, EA, GOG…), masquage des jeux à 0 %, tris (progression, presque terminés, terminés d'abord, activité récente, nom). Un clic sur un jeu ouvre sa fiche s'il est dans votre bibliothèque RAWG. Le bouton « Actualiser Exophase » relit votre profil ; les résultats sont gardés dans `achievements.json`.





## Jeux RPCS3 dans la bibliothèque
La page **🎮 PS3 (RPCS3)** liste les jeux installés dans RPCS3 (`config/games.yml`, `dev_hdd0/game`) reliés à leur fiche RAWG (« Scanner RPCS3 »). Ils apparaissent aussi dans **Ma bibliothèque**, filtre « 🎮 PS3 (RPCS3) », **sans être ajoutés à votre compte RAWG** ; « Tout ajouter à mon compte RAWG » (confirmation demandée) les passe en « Pas joué ». Fiche d'un jeu PS3 : bouton « ▶ Lancer avec RPCS3 ». Pour le 4K, réglez « Resolution Scale » à 300 % dans RPCS3.

## RPCS3 / RPCN (trophées PS3)
RPCN est le réseau en ligne de RPCS3 ; les trophées sont enregistrés localement par RPCS3 (`dev_hdd0/home/<utilisateur>/trophy/<jeu>/`), qu'on joue en ligne ou non. Dans Paramètres, indiquez le dossier de RPCS3 (celui qui contient `dev_hdd0`) puis « Actualiser RPCS3 » dans la page Succès : les jeux PS3 apparaissent avec leur progression (filtre « PS3 (RPCS3) »), dans les statistiques et sur la fiche du jeu. Un jeu présent aussi dans Exophase (PlayStation) n'apparaît qu'une fois (meilleure progression des deux). Aucun jeu n'est ajouté à la bibliothèque RAWG. Le fichier `TROPUSR.DAT` est lu d'après la documentation de RPCS3 : en cas d'écart avec RPCS3, envoyez-moi le journal.

## Exophase
Exophase n'a pas d'API publique : RAWGame lit le **résumé** de votre profil public (pseudo préremplis : Maxi87) — total et détail par plateforme (PlayStation, Xbox, Nintendo, Epic, Ubisoft, EA, GOG…) — via « Actualiser Exophase » dans la page Succès. La **liste des jeux** (succès obtenus / total, par plateforme) est lue par le navigateur intégré via l'API interne d'Exophase ; elle apparaît dans la page Succès avec le filtre « Exophase seulement » (la source « Toutes » peut donc montrer en double des jeux déjà lus via Steam/PlayStation). Exophase refuse parfois les requêtes directes (HTTP 403) : une petite fenêtre de navigateur intégré (WebView2, déjà présent sur Windows 10/11) s'ouvre alors pour lire la page ; si Exophase demande de prouver que vous êtes humain, cochez simplement la case dans cette fenêtre. Si la lecture échoue, le début du texte reçu est écrit dans le journal.



## Sorties (calendrier)

Page **Sorties**, trois vues (boutons Jour / Mois / Année) :
- **Mois** : grille mensuelle ; les jours passés sont estompés, aujourd'hui est entouré, le nombre de sorties est affiché sur chaque jour. Clic = voir les jeux du jour ; double-clic = vue Jour.
- **Jour** : tous les jeux sortis (ou à sortir) ce jour-là, avec « hier / aujourd'hui / demain / dans N jours / il y a N jours ».
- **Année** : 12 tuiles (une par mois) avec le nombre de sorties et les jeux les plus attendus ; clic sur un tuile = détail du mois.

◀ ▶ avance ou recule d'un jour, d'un mois ou d'un an selon la vue ; « Aujourd'hui » revient à la date du jour. Filtre par plateforme. ★ = jeu déjà dans votre bibliothèque. Les jeux les plus attendus (les plus ajoutés sur RAWG) passent en premier.

## Captures et vidéos

Dans la fiche d'un jeu : bande de miniatures (captures d'écran, et vidéos marquées ▶ quand RAWG en possède). Un clic ouvre la visionneuse (flèches ← → du clavier, Espace = lecture/pause, Échap = fermer, « Ouvrir dans le navigateur »). Les médias sont ceux de RAWG : clip de la fiche, vidéos RAWG, vidéos YouTube référencées par RAWG (ouvertes dans le navigateur) et captures d'écran. Sans vidéo RAWG, un bouton lance la recherche de la bande-annonce sur YouTube.

## Données

`%APPDATA%\RAWGame` : config.json, bibliotheque.json, collections.json, traductions.json et le dossier jaquettes.

## Fichiers

| Fichier | Rôle |
|---|---|
| `MainWindow.xaml(.cs)` | Fenêtre principale : Découvrir, Sorties, Bibliothèque, Collections, Statistiques, Paramètres |
| `DetailWindow.xaml(.cs)` | Fiche d'un jeu : statut, note, description traduite, jeux similaires |
| `App.xaml` | Thème sombre et modèle de jaquette |
| `RawgClient.cs` | Appels à RAWG (recherche, compte, jeux similaires) |
| `SyncService.cs` | Synchronisation |
| `MainWindow.Ach.cs`, `Achievements.cs` | Page Succès (progression de tous les jeux) |
| `Rpcs3Library.cs`, `MainWindow.Rpcs3.cs` | Liste des jeux RPCS3 et lancement |
| `Rpcs3Client.cs` | Trophées PS3 locaux de RPCS3 |
| `ExophaseClient.cs` | Résumé du profil Exophase |
| `CoverService.cs` | Jaquettes : Steam, SteamGridDB, sinon capture RAWG |
| `Translator.cs` | Traduction des descriptions (DeepL ou Google Traduction) |
| `MainWindow.Pages.cs`, `Collections.cs` | Pages Collections et Sorties |
| `AddGameWindow.xaml(.cs)` | Recherche RAWG pour ajouter des jeux |
| `MediaWindow.xaml(.cs)` | Visionneuse de captures et vidéos |
| `Models.cs`, `Paths.cs` | Données et dossiers |

Données de jeux fournies par RAWG (rawg.io).

## Travailler à plusieurs (développement)

1. Installez le **SDK .NET 8** et clonez le dépôt.
2. Copiez `secrets.example.json` en `secrets.json` et mettez-y VOS identifiants IGDB (gratuits : https://dev.twitch.tv/console/apps). Ce fichier est ignoré par git et intégré à l'exe à la compilation ; sans lui, l'utilisateur saisit ses clés dans Paramètres.
3. Lancez `creer_exe.bat` : l'exe est dans `publish\Sanctuary.exe`.
4. Une branche par fonctionnalité, puis une « pull request ». Ne commitez jamais `secrets.json`, ni de clés (Steam, RetroAchievements, OpenXBL…).

Organisation : l'application est une classe partielle `MainWindow` répartie en fichiers `MainWindow.<Sujet>.cs` (Big Picture : `BigPictureWindow.cs`, fiche jeu : `DetailWindow.*`, launchers : `LauncherLocal.cs`, métadonnées : `IgdbClient.cs`/`MetaSources.cs`). Les données de l'utilisateur sont dans `%APPDATA%\RAWGame`.
