<div align="center">

# Jirynum

**Tous tes fonds d'écran au même endroit, à un raccourci de distance.**

Gestionnaire de fonds d'écran pour Windows 10 / 11 : une galerie plein écran, tes images, Wallpaper Engine et Wallhaven réunis.

[![Télécharger](https://img.shields.io/github/v/release/ilshark3/jirynum-app?label=T%C3%A9l%C3%A9charger&style=for-the-badge&logo=windows&logoColor=white&color=C2185B)](https://github.com/ilshark3/jirynum-app/releases/latest)

</div>

## Aperçus

![Widgets sur le bureau](docs/assets/previews/widgets.png)

| | |
|---|---|
| ![Galerie plein écran](docs/assets/previews/galerie.png)<br>**Galerie plein écran** | ![Éditeur de widgets](docs/assets/previews/editeur.png)<br>**Éditeur de widgets** |
| ![Styles de widgets](docs/assets/previews/styles.png)<br>**Styles de widgets** | ![Quatre interfaces au choix](docs/assets/previews/interfaces.png)<br>**Quatre interfaces au choix** |
| ![Apparence et thèmes](docs/assets/previews/parametres.png)<br>**Apparence et thèmes** | ![Collections à télécharger](docs/assets/previews/collections.png)<br>**Collections à télécharger** |
| ![Favoris](docs/assets/previews/favoris.png)<br>**Favoris** | ![Albums](docs/assets/previews/albums.png)<br>**Albums** |

---

## Installation

1. Télécharge **`jirynum-<version>.exe`** depuis la [dernière version](https://github.com/ilshark3/jirynum-app/releases/latest).
2. Lance-le : un assistant l'installe et propose le démarrage avec Windows.
3. Appuie sur **`Ctrl+W`** pour ouvrir la galerie.

> [!TIP]
> Jirynum se met à jour tout seul : quand une version sort, un bouton **« Mettre à jour »** apparaît en haut de Paramètres › Général et dans le menu de l'icône.

> [!NOTE]
> Windows SmartScreen peut afficher « Windows a protégé votre ordinateur » au premier lancement, car l'exe n'est pas signé : clique sur **Informations complémentaires**, puis **Exécuter quand même**.

---

## Fonctionnalités

- **Galerie plein écran** (`Ctrl+W` par défaut) : styles Arc, Bandes, Cartes ; fond flou ; recherche instantanée.
- **Sources** : dossier local, Favoris, Récents (historique), Wallpaper Engine (vidéo, scène, web, application), Wallhaven, Pexels, Unsplash.
- **Filtres** : couleur dominante, tri, résolution minimale et orientation (sources en ligne).
- **Rotation automatique** depuis le dossier ou les favoris, ordre aléatoire sans répétition, une image différente par écran.
- **Widgets du bureau** à la place des icônes, façon Serpantinum : horloge (chiffres, fleur, classique, material, badge, pilule), barres musicales, date, système (processeur, mémoire, température de la carte graphique, disque : tuiles qui se remplissent, anneaux ou courbes), lecteur de musique avec pochette, progression cliquable, volume à la molette et boutons (Spotify, navigateur…), météo de ta ville avec prévisions (Open-Meteo, sans compte) ; palettes (fond d'écran, Catppuccin, Tokyo Night, Nord), police, fond et arrondi réglables ; préréglages et éditeur avec grille.
- **Jour / nuit** : un dossier pour la journée, un pour la nuit, changement aux heures choisies.
- **Plusieurs écrans** : choix de l'écran visé, ajustement (remplir, ajuster, étirer, centrer, mosaïque, étendre).
- **Collections GitHub** téléchargeables en un clic, avec progression.
- **Thèmes** : couleurs tirées du fond d'écran, thèmes fixes, éditeur de thème.
- **Animations et sons** : fondu enchaîné du fond d'écran, apparitions en cascade, sons d'interface façon clavier mécanique ; vitesse, volume et chaque effet réglables.
- Couleur d'accent Windows adaptée au fond, cache limité, clés API chiffrées (DPAPI).

## Raccourcis

| Touche | Action |
| --- | --- |
| `Ctrl+W` | ouvrir la galerie (partout dans Windows) |
| `Ctrl+Alt+N` / `Ctrl+Alt+B` | fond suivant / précédent, sans ouvrir la galerie |
| ← → / molette | parcourir |
| Entrée | appliquer |
| Ctrl+D | ajouter / retirer des favoris |
| Ctrl+R | fond au hasard |
| Ctrl+E | afficher dans l'Explorateur |
| Suppr | mettre à la corbeille (images locales) |
| Ctrl+F | chercher |
| Tab | changer de style |
| Page préc. / suiv. | page de résultats (sources en ligne) |
| Échap | fermer |

Tous les raccourcis globaux se changent dans Paramètres › Raccourcis.

---

## Compiler

Sous Windows :

```bat
publish.cmd
```

Le programme est créé dans `dist\Jirynum.exe` (nécessite le runtime .NET Desktop 10).

Depuis Linux ou macOS (vérification de compilation seulement) :

```bash
dotnet build -p:EnableWindowsTargeting=true
```

## Données

Tout est dans `%APPDATA%\WallSwitch` : `config.json`, `history.json`, `favorites.json`, `textes.json` (textes de l'interface modifiables), `log.txt` (journal de diagnostic) et le cache (`thumbs`, `downloads`, `converted`).
