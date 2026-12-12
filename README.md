# WallSwitch

Gestionnaire de fonds d'écran pour Windows 10 / 11 (.NET 10, WPF).

## Fonctionnalités

- **Galerie plein écran** (raccourci `Ctrl+Alt+W` par défaut) : styles Arc, Bandes, Cartes ; fond flou ; recherche instantanée.
- **Sources** : dossier local, Favoris, Récents (historique), Wallpaper Engine (vidéo, scène, web, application), Wallhaven, Pexels, Unsplash.
- **Filtres en ligne** : résolution minimale, orientation (paramètres) et couleur dominante (bouton « Couleur » de la galerie).
- **Rotation automatique** depuis le dossier ou les favoris, ordre aléatoire sans répétition, une image différente par écran.
- **Jour / nuit** : un dossier pour la journée, un pour la nuit, changement automatique aux heures choisies.
- **Plusieurs écrans** : choix de l'écran ciblé dans la galerie, ajustement (remplir, ajuster, étirer, centrer, mosaïque, étendre).
- **Raccourcis globaux** fond suivant (`Ctrl+Alt+N`) et précédent (`Ctrl+Alt+B`), aussi dans le menu de l'icône.
- **Gestion des fichiers** : corbeille (`Suppr`), afficher dans l'Explorateur (`Ctrl+E`), recherche des doublons.
- **Collections GitHub** téléchargeables avec barre de progression, vitesse et temps restant.
- Couleur d'accent Windows adaptée au fond, démarrage avec Windows, cache limité, clés API chiffrées (DPAPI).

## Raccourcis de la galerie

| Touche | Action |
| --- | --- |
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

## Compiler

Sous Windows :

```bat
publish.cmd
```

Le programme est créé dans `dist\WallSwitch.exe` (nécessite le runtime .NET Desktop 10).

Depuis Linux ou macOS (vérification de compilation seulement) :

```bash
dotnet build -p:EnableWindowsTargeting=true
```

## Données

Tout est dans `%APPDATA%\WallSwitch` : `config.json`, `history.json`, `favorites.json`, `log.txt` (journal de diagnostic) et le cache (`thumbs`, `downloads`, `converted`).
