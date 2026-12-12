using System.ComponentModel;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows.Controls;

namespace WallSwitch;

/// <summary>
/// Langue de l'interface. Le texte du code est en français ; en anglais, T() le remplace par sa traduction.
/// Une clé avec {0}, {1}… est un modèle : « ✓ Thème « {0} » supprimé » traduit aussi « ✓ Thème « Lin » supprimé ».
/// Un texte absent de la table reste en français.
/// </summary>
static class L
{
    public static bool En { get; private set; }

    /// <summary>"" = langue de Windows, "fr" ou "en".</summary>
    public static void Set(string lang) => En = lang == "en" || lang == "" && CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "fr";

    public static string T(string fr)
    {
        if (!En || string.IsNullOrEmpty(fr)) return fr;
        if (Map.TryGetValue(fr, out var en)) return en;
        foreach (var (re, tpl) in Templates)
        {
            var m = re.Match(fr);
            if (m.Success) return string.Format(tpl, m.Groups.Values.Skip(1).Select(g => (object)T(g.Value)).ToArray());
        }
        return fr;
    }

    /// <summary>Traduit le texte d'un TextBlock à chaque fois qu'il change (messages, état, légendes).</summary>
    public static void Hook(TextBlock tb) =>
        DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock)).AddValueChanged(tb, (_, _) => { if (En) { var t = T(tb.Text); if (t != tb.Text) tb.Text = t; } });

    static readonly List<(Regex, string)> Templates = new();
    static readonly Dictionary<string, string> Map = new();

    static L()
    {
        foreach (var (fr, en) in Pairs)
        {
            if (!fr.Contains("{0}")) { Map[fr] = en; continue; }
            var pattern = "^" + Regex.Replace(Regex.Escape(fr), @"\\\{\d}", "(.*?)") + "$";
            Templates.Add((new Regex(pattern, RegexOptions.Singleline), en));
        }
    }

    static readonly (string, string)[] Pairs =
    {
        // Navigation et pages
        ("Général", "General"), ("Raccourcis", "Shortcuts"), ("Fonds d'écran", "Wallpapers"), ("Rotation", "Rotation"),
        ("Sources en ligne", "Online sources"), ("Apparence", "Appearance"), ("Paramètres", "Settings"),

        // Général
        ("Système", "System"), ("Langue", "Language"), ("Taille de l'interface", "Interface size"), ("Paramètres et barres de la galerie", "Settings and gallery bars"), ("Automatique (langue de Windows)", "Automatic (Windows language)"),
        ("Lancer WallSwitch au démarrage de Windows", "Start WallSwitch with Windows"),
        ("Adapter la couleur d'accent de Windows", "Match the Windows accent color"), ("Elle suit le fond d'écran choisi", "It follows the chosen wallpaper"),
        ("Stockage", "Storage"), ("Taille maximale du cache", "Maximum cache size"), ("Miniatures, images téléchargées, conversions", "Thumbnails, downloaded images, conversions"),
        ("Vider le cache", "Clear the cache"), ("Taille actuelle : {0}", "Current size: {0}"),
        ("Journal de diagnostic", "Diagnostic log"), ("Erreurs et événements notés par WallSwitch", "Errors and events recorded by WallSwitch"),
        ("Ouvrir le journal", "Open the log"), ("Aucun journal pour l'instant.", "No log yet."),
        ("✓ Cache vidé : {0} fichier(s), {1} libérés (favoris et derniers fonds gardés)", "✓ Cache cleared: {0} file(s), {1} freed (favorites and recent wallpapers kept)"),

        // Raccourcis
        ("Partout dans Windows", "Anywhere in Windows"), ("Dans la galerie", "In the gallery"),
        ("Ouvrir la galerie", "Open the gallery"), ("Fond suivant", "Next wallpaper"), ("Sans ouvrir la galerie", "Without opening the gallery"),
        ("Fond précédent", "Previous wallpaper"), ("Remonte l'historique", "Goes back through the history"),
        ("Clique dans un champ, puis appuie sur la combinaison (avec Ctrl, Alt, Maj ou Win). Elle est appliquée tout de suite ; Échap annule, Suppr désactive (suivant / précédent).",
         "Click a field, then press the key combination (with Ctrl, Alt, Shift or Win). It applies right away; Esc cancels, Delete turns it off (next / previous)."),
        ("Clique dans un champ, puis appuie sur la touche ou la combinaison. Échap ferme toujours la galerie. Dans la recherche, seules les combinaisons avec Ctrl ou Alt agissent.",
         "Click a field, then press the key or combination. Esc always closes the gallery. While typing a search, only combinations with Ctrl or Alt work."),
        ("Appliquer le fond", "Apply the wallpaper"), ("Ajouter aux favoris / retirer", "Add to / remove from favorites"), ("Fond au hasard", "Random wallpaper"),
        ("Montrer dans l'Explorateur", "Show in File Explorer"), ("Mettre à la corbeille", "Move to the Recycle Bin"), ("Changer de disposition", "Change layout"),
        ("Aller à la recherche", "Go to search"), ("Page précédente", "Previous page"), ("Page suivante", "Next page"),
        ("Rétablir", "Restore"), ("Touches par défaut", "Default keys"), ("Remet toutes les touches de la galerie comme au départ", "Puts every gallery key back as it was"), ("Appuie sur une touche…", "Press a key…"), ("Appuie sur la combinaison…", "Press the combination…"),
        ("(désactivé)", "(off)"), ("✓ Raccourci désactivé", "✓ Shortcut turned off"), ("⚠ Ajoute Ctrl, Alt, Maj ou Win à la touche.", "⚠ Add Ctrl, Alt, Shift or Win to the key."),
        ("⚠ {0} est déjà utilisé par un autre raccourci de WallSwitch.", "⚠ {0} is already used by another WallSwitch shortcut."),
        ("✓ Raccourci enregistré : {0}", "✓ Shortcut saved: {0}"), ("⚠ {0} est invalide ou déjà utilisé par une autre application.", "⚠ {0} is invalid or already used by another app."),
        ("⚠ {0} sert déjà à « {1} ».", "⚠ {0} is already used for “{1}”."),
        ("Entrée", "Enter"), ("Suppr", "Delete"), ("Échap", "Esc"), ("Page préc.", "Page Up"), ("Page suiv.", "Page Down"), ("Retour arrière", "Backspace"), ("Espace", "Space"), ("Maj", "Shift"),
        ("Raccourci invalide ou déjà utilisé : {0}", "Invalid or already used shortcut: {0}"),

        // Fonds d'écran
        ("Dossier local", "Local folder"), ("Dossier de fonds d'écran", "Wallpaper folder"), ("Collections GitHub", "GitHub collections"),
        ("Télécharge des packs de fonds d'écran dans ce dossier", "Downloads wallpaper packs into this folder"), ("Parcourir les collections…", "Browse collections…"),
        ("Dossier par défaut : {0} (créé automatiquement). Dépose-y tes images (jpg, png, bmp, webp).", "Default folder: {0} (created automatically). Put your images in it (jpg, png, bmp, webp)."),
        ("Ajustement de l'image à l'écran", "Fit to screen"),
        ("« Remplir » couvre tout l'écran (bords recadrés) ; « Ajuster » montre l'image entière ; « Étendre » répartit une seule image sur tous les écrans.",
         "“Fill” covers the whole screen (edges cropped); “Fit” shows the whole image; “Span” stretches one image across all screens."),
        ("Remplir", "Fill"), ("Ajuster", "Fit"), ("Étirer", "Stretch"), ("Mosaïque", "Tile"), ("Centrer", "Center"), ("Étendre sur tous les écrans", "Span across all screens"),
        ("Affichage", "Display"), ("Nettoyage", "Cleanup"), ("Doublons", "Duplicates"), ("Cherche les images identiques (même contenu, même si le nom diffère). Un exemplaire de chaque image est toujours gardé.",
         "Finds identical images (same content, even with a different name). One copy of each image is always kept."),
        ("Mettre les doublons à la corbeille", "Move duplicates to the Recycle Bin"), ("Analyse… {0} / {1}", "Scanning… {0} / {1}"), ("✓ Aucun doublon.", "✓ No duplicates."),
        ("{0} doublon(s) dans {1} groupe(s), {2}.\nExemple : {3} = {4}", "{0} duplicate(s) in {1} group(s), {2}.\nExample: {3} = {4}"),
        ("Mettre {0} doublon(s) à la corbeille ?\nUn exemplaire de chaque image est gardé.", "Move {0} duplicate(s) to the Recycle Bin?\nOne copy of each image is kept."),
        ("✓ {0} doublon(s) mis à la corbeille.", "✓ {0} duplicate(s) moved to the Recycle Bin."),
        ("⚠ Certains fichiers n'ont pas pu être supprimés (utilisés par une autre application ?).", "⚠ Some files could not be deleted (in use by another app?)."),
        ("Analyse du dossier…", "Scanning the folder…"), ("Aucun dossier choisi. Clique sur « Parcourir… » pour en ajouter un.", "No folder chosen. Click “Browse…” to add one."),
        ("Ce dossier est introuvable.", "This folder can't be found."), ("Ce dossier ne contient aucune image (jpg, png, bmp, webp).", "This folder has no images (jpg, png, bmp, webp)."),
        ("{0} fond(s) d'écran trouvé(s).", "{0} wallpaper(s) found."),
        ("Ouvrir", "Open"), ("Parcourir…", "Browse…"), ("Rechercher", "Search"),

        // Rotation
        ("Rotation automatique", "Automatic rotation"), ("Changer de fond d'écran automatiquement", "Change the wallpaper automatically"), ("Fréquence", "Frequency"),
        ("Toutes les {0} minutes", "Every {0} minutes"), ("Toutes les heures", "Every hour"), ("Toutes les {0} heures", "Every {0} hours"), ("Une fois par jour", "Once a day"),
        ("Images utilisées", "Images used"), ("Favoris", "Favorites"), ("Favoris : dans la galerie, Ctrl+D ajoute ou retire le fond sélectionné", "Favorites: in the gallery, Ctrl+D adds or removes the selected wallpaper"),
        ("Ordre aléatoire", "Shuffle"), ("Chaque image passe une fois avant de revenir", "Each image shows once before repeating"),
        ("Une image différente sur chaque écran", "A different image on each screen"), ("Un seul écran détecté", "Only one screen detected"),
        ("Changer de fond maintenant", "Change wallpaper now"),
        ("Le menu de l'icône WallSwitch (zone de notification) permet aussi de passer au fond suivant / précédent et de suspendre la rotation",
         "The WallSwitch icon menu (notification area) can also go to the next / previous wallpaper and pause rotation"),
        ("Jour et nuit", "Day and night"), ("Fonds différents le jour et la nuit", "Different wallpapers by day and night"),
        ("Un dossier pour la journée, un autre pour la nuit ; le fond change tout seul au passage de l'un à l'autre. Avec la rotation, les images sont tirées de ces dossiers.",
         "One folder for the day, another for the night; the wallpaper changes by itself when switching. With rotation, images come from these folders."),
        ("Dossier du jour", "Day folder"), ("Dossier de la nuit", "Night folder"), ("Vide = dossier de fonds principal", "Empty = main wallpaper folder"),
        ("Horaires", "Times"), ("Jour", "Day"), ("Nuit", "Night"), ("Format HH:MM, par exemple 07:00 et 20:30", "HH:MM format, for example 07:00 and 20:30"),
        ("⚠ Heures jour / nuit invalides : utilise le format HH:MM (ex. 07:00).", "⚠ Invalid day / night times: use the HH:MM format (e.g. 07:00)."),

        // Sources en ligne
        ("Filtres", "Filters"), ("Résolution minimale", "Minimum resolution"), ("Aucune", "None"), ("Orientation", "Orientation"), ("Paysage", "Landscape"), ("Portrait", "Portrait"),
        ("S'appliquent à Wallhaven, Pexels et Unsplash. Dans la galerie, le bouton « Couleur » filtre aussi par teinte dominante.",
         "Apply to Wallhaven, Pexels and Unsplash. In the gallery, the “Color” button also filters by dominant hue."),
        ("Fonds installés", "Installed wallpapers"),
        ("Ils apparaissent tous dans la galerie. Les vidéos sont lues par WallSwitch lui-même ; les scènes, pages web et applications sont affichées par Wallpaper Engine (lancé automatiquement). Choisir une image d'une autre source ferme Wallpaper Engine.",
         "They all appear in the gallery. Videos are played by WallSwitch itself; scenes, web pages and apps are shown by Wallpaper Engine (started automatically). Choosing an image from another source closes Wallpaper Engine."),
        ("Dossier de Wallpaper Engine", "Wallpaper Engine folder"), ("Détection automatique : le dossier n'est utile que si elle échoue.", "Automatic detection: the folder is only needed if it fails."),
        ("Ouvrir la boutique", "Open the store"), ("Clés API", "API keys"), ("Obtenir une clé", "Get a key"), ("Modifier", "Edit"), ("Modifier le thème", "Edit theme"), ("Thème personnalisé", "Custom theme"), ("Renommer", "Rename"), ("Arrondis", "Corners"), ("Gardés quand tu changes de thème.", "Kept when you switch themes."), ("Les modifications sont gardées automatiquement dans le thème. Le stylo de sa pastille le renomme.", "Changes are saved in the theme automatically. The pen on its tile renames it."), ("⚠ « {0} » existe déjà : choisis un autre nom.", "⚠ “{0}” already exists: choose another name."),
        ("Colle une clé API pour activer une source : elle apparaîtra ensuite dans le bouton « Source » de la galerie. Les clés sont chiffrées pour ton compte Windows.",
         "Paste an API key to turn on a source: it then appears in the gallery's “Source” button. Keys are encrypted for your Windows account."),
        ("Aucune clé requise : fonctionne déjà. Une clé est optionnelle.", "No key required: it already works. A key is optional."),
        ("Photos libres de droits. Clé API gratuite requise.", "Royalty-free photos. Free API key required."),
        ("Photos libres de droits. Access Key gratuite requise.", "Royalty-free photos. Free Access Key required."),
        ("Aucun fond trouvé. Installe des fonds via le Workshop Steam, ou indique le dossier de Wallpaper Engine (celui qui contient wallpaper64.exe).",
         "No wallpapers found. Install some from the Steam Workshop, or set the Wallpaper Engine folder (the one with wallpaper64.exe)."),
        ("Fonds du Workshop trouvés. Wallpaper Engine est absent : seuls les fonds vidéo seront lus.", "Workshop wallpapers found. Wallpaper Engine is missing: only video wallpapers will play."),
        ("auto : {0}", "auto: {0}"), ("Non détecté", "Not detected"),

        // Apparence
        ("Thème", "Theme"), ("Même thème pour la galerie et les paramètres", "Same theme for the gallery and settings"), ("Décoché : un thème pour chacune", "Unchecked: one theme for each"),
        ("Le thème choisi est gardé tout de suite ; la galerie l'utilise à sa prochaine ouverture.", "The chosen theme is kept right away; the gallery uses it next time it opens."),
        ("Fond actuel", "Current wallpaper"), ("Aucun fond trouvé", "No wallpaper found"), ("Couleurs du fond d'écran actuel", "Colors of the current wallpaper"),
        ("Couleurs du fond d'écran", "Wallpaper colors"), ("Thèmes fixes", "Fixed themes"), ("Sombre", "Dark"), ("Clair", "Light"), ("Encre", "Ink"), ("Papier", "Paper"), ("Lin", "Linen"),
        (" (perso)", " (custom)"), ("Créer un thème", "Create a theme"), ("Fermer l'éditeur", "Close the editor"),
        ("Thème modifié", "Theme being edited"), ("Thème des paramètres", "Settings theme"), ("Thème de la galerie", "Gallery theme"),
        ("Galerie", "Gallery"), ("Disposition des cartes", "Card layout"), ("Arc, Bandes ou Cartes. Dans la galerie, la touche Tab change aussi de disposition", "Arc, Strips or Cards. In the gallery, Tab also changes the layout"),
        ("Arc", "Arc"), ("Bandes", "Strips"), ("Cartes", "Cards"),
        ("Flou de l'arrière-plan", "Background blur"), ("Derrière la galerie, à son ouverture", "Behind the gallery, when it opens"),
        ("Désactivé", "Off"), ("Léger", "Light"), ("Moyen", "Medium"), ("Fort", "Strong"),
        ("Fenêtre des paramètres", "Settings window"), ("Affichage compact", "Compact view"), ("Réduit les espaces entre les réglages", "Reduces the space between settings"),
        ("Thème perso", "Custom theme"), ("Nom", "Name"), ("Pour enregistrer les réglages actuels comme thème perso", "To save the current settings as a custom theme"),
        ("Enregistrer comme thème perso", "Save as custom theme"), ("Dupliquer", "Duplicate"), ("Supprimer", "Delete"), ("Réinitialiser", "Reset"),
        ("Un thème perso est rattaché au style dans lequel il est créé.", "A custom theme belongs to the style it was created in."),
        ("Couleurs", "Colors"), ("Fond", "Background"), ("Fond de cette fenêtre", "Background of this window"), ("Panneaux", "Panels"),
        ("Barre et pied de page de la galerie, panneaux des paramètres", "Gallery bar and footer, settings panels"),
        ("Boutons et champs", "Buttons and fields"), ("Accepte la transparence : #AARRGGBB", "Accepts transparency: #AARRGGBB"),
        ("Texte", "Text"), ("Texte secondaire", "Secondary text"), ("Descriptions et aides", "Descriptions and hints"), ("Bordures", "Borders"), ("Accent", "Accent"),
        ("Vide = couleur d'accent de Windows", "Empty = Windows accent color"), ("Contour de la carte sélectionnée", "Selected card outline"), ("Galerie. Vide = couleur d'accent", "Gallery. Empty = accent color"),
        ("Formes et texte", "Shapes and text"), ("Arrondi des panneaux", "Panel corners"), ("Arrondi des boutons", "Button corners"), ("Police", "Font"), ("Taille du texte", "Text size"),
        ("Galerie : panneaux et cartes", "Gallery: panels and cards"), ("Opacité des panneaux", "Panel opacity"), ("Arrondi des cartes", "Card corners"), ("selon la disposition", "per layout"),
        ("Épaisseur du contour", "Outline width"), ("Autour de la carte sélectionnée", "Around the selected card"), ("Taille de la barre", "Bar size"),
        ("Nom du fond en bas de la galerie", "Wallpaper name at the bottom of the gallery"),
        ("⚠ Donne un nom au thème.", "⚠ Give the theme a name."),
        ("⚠ « {0} » est un thème prédéfini de ce style : choisis un autre nom.", "⚠ “{0}” is a built-in theme of this style: choose another name."),
        ("✓ Thème « {0} » enregistré dans le style {1}", "✓ Theme “{0}” saved in {1}"), ("✓ Thème dupliqué : « {0} »", "✓ Theme duplicated: “{0}”"),
        ("⚠ Les thèmes prédéfinis ne peuvent pas être supprimés.", "⚠ Built-in themes can't be deleted."), ("⚠ Ce thème n'est pas enregistré : rien à supprimer.", "⚠ This theme isn't saved: nothing to delete."),
        ("Supprimer le thème « {0} » ?", "Delete the theme “{0}”?"), ("✓ Thème « {0} » supprimé", "✓ Theme “{0}” deleted"),
        ("⚠ Ce thème n'est pas enregistré : rien à rétablir.", "⚠ This theme isn't saved: nothing to restore."), ("Réglages du thème « {0} » rétablis", "Theme “{0}” settings restored"),
        ("⚠ Couleur invalide : utilise le format #RRGGBB ou #AARRGGBB (elle n'est pas appliquée).", "⚠ Invalid color: use the #RRGGBB or #AARRGGBB format (it isn't applied)."),
        ("⚠ Texte peu lisible : contraste de {0}:1, il faut au moins 4,5:1. Change la couleur du texte ou des fonds.", "⚠ Hard-to-read text: contrast {0}:1, at least 4.5:1 is needed. Change the text or background color."),
        ("✓ Texte lisible (contraste minimal {0}:1)", "✓ Readable text (minimum contrast {0}:1)"),
        ("⚠ Enregistrement impossible : {0}", "⚠ Can't save: {0}"),

        // Galerie
        ("Fenêtre inactive : clique pour taper", "Window inactive: click to type"), ("Source des fonds d'écran (clic pour changer)", "Wallpaper source (click to change)"),
        ("Disposition des cartes (Tab)", "Card layout (Tab)"), ("Ouvrir la boutique Wallpaper Engine", "Open the Wallpaper Engine store"), ("Boutique", "Store"),
        ("Filtrer par couleur dominante", "Filter by dominant color"), ("Tous les écrans", "All screens"), ("Écran {0}", "Screen {0}"), ("Écran sur lequel appliquer l'image", "Screen to apply the image to"),
        ("Filtrer les fonds…", "Filter wallpapers…"), ("Rechercher sur {0}…", "Search {0}…"), ("Erreur : {0}", "Error: {0}"), ("Erreur", "Error"),
        ("Local", "Local"), ("Récents", "Recent"),
        ("Toutes", "All"), ("Rouge", "Red"), ("Orange", "Orange"), ("Jaune", "Yellow"), ("Vert", "Green"), ("Turquoise", "Teal"), ("Bleu", "Blue"), ("Violet", "Purple"), ("Rose", "Pink"), ("Blanc", "White"), ("Noir", "Black"),
        ("Retiré des favoris", "Removed from favorites"), ("Ajouté aux favoris", "Added to favorites"), ("Téléchargement…", "Downloading…"), ("Chargement…", "Loading…"), ("Application…", "Applying…"),
        ("Ce fond n'est pas encore sur le disque.", "This wallpaper isn't on disk yet."), ("Seules les images locales peuvent être supprimées.", "Only local images can be deleted."),
        ("Suppression impossible (fichier utilisé ?)", "Can't delete (file in use?)"), ("Mis à la corbeille", "Moved to the Recycle Bin"),
        ("Mettre cette image à la corbeille ?", "Move this image to the Recycle Bin?"),
        ("{0}\nTu pourras la récupérer depuis la corbeille de Windows. Échap pour annuler.", "{0}\nYou can restore it from the Windows Recycle Bin. Esc to cancel."),
        ("Ouvrir les paramètres", "Open settings"), ("Aucun dossier de fonds d'écran", "No wallpaper folder"), ("Ajoute un dossier dans les paramètres pour commencer.", "Add a folder in settings to get started."),
        ("Dossier introuvable", "Folder not found"), ("Aucun fond d'écran dans ce dossier", "No wallpapers in this folder"),
        ("{0}\nDépose tes images dedans (jpg, png, bmp, webp), puis rouvre la galerie.", "{0}\nPut your images in it (jpg, png, bmp, webp), then reopen the gallery."),
        ("Ouvrir le dossier", "Open the folder"), ("Aucun résultat", "No results"), ("Aucun fichier ne correspond à « {0} ».", "No file matches “{0}”."), ("Effacer la recherche", "Clear search"),
        ("Aucun résultat pour « {0} »", "No results for “{0}”"), ("Aucun favori", "No favorites"), ("Aucun fond récent", "No recent wallpapers"),
        ("Dans la galerie, Ctrl+D ajoute le fond sélectionné aux favoris.", "In the gallery, Ctrl+D adds the selected wallpaper to favorites."), ("Les fonds appliqués apparaîtront ici.", "Applied wallpapers will show up here."),
        ("Aucun fond Wallpaper Engine trouvé", "No Wallpaper Engine wallpapers found"),
        ("Ouvre la boutique pour t'abonner à des fonds, ou indique le dossier de Wallpaper Engine dans les paramètres.", "Open the store to subscribe to wallpapers, or set the Wallpaper Engine folder in settings."),
        ("Essaie un autre mot-clé ou un type : video, scene, web.", "Try another keyword or a type: video, scene, web."),
        ("Rien à afficher", "Nothing to show"), ("Essaie un autre mot-clé, une autre couleur ou une résolution minimale plus basse (paramètres).", "Try another keyword, another color or a lower minimum resolution (settings)."),
        ("Essaie un autre mot-clé.", "Try another keyword."), ("Impossible de charger {0}", "Can't load {0}"), ("Délai dépassé.", "Timed out."), ("Réessayer", "Retry"),
        ("Clé API invalide ou refusée : vérifie-la dans Paramètres › Sources en ligne.", "Invalid or rejected API key: check it in Settings › Online sources."),
        ("VIDÉO", "VIDEO"), ("SCÈNE", "SCENE"), ("FOND", "WALLPAPER"),
        ("Fond d'écran appliqué", "Wallpaper applied"), ("Fond d'écran appliqué (écran {0})", "Wallpaper applied (screen {0})"), ("Impossible d'appliquer ce fond", "Can't apply this wallpaper"),
        ("Pexels · photo de {0}", "Pexels · photo by {0}"), ("Unsplash · photo de {0}", "Unsplash · photo by {0}"),

        // Messages venant de Core, Walls, Rotation, Live
        ("Ce type de fond (scène, web, application) nécessite Wallpaper Engine, introuvable ici", "This wallpaper type (scene, web, app) needs Wallpaper Engine, which wasn't found"),
        ("clé API invalide ou refusée", "invalid or rejected API key"), ("trop de requêtes, réessaie dans un moment", "too many requests, try again later"),
        ("Windows a refusé ce fond d'écran (code {0}", "Windows refused this wallpaper (code {0}"),
        ("Format d'image non pris en charge par Windows ({0}). Installe l'extension « Images WebP » du Microsoft Store.", "Image format not supported by Windows ({0}). Install the “WebP Image Extensions” from the Microsoft Store."),
        ("Chargement de la vidéo…", "Loading the video…"), ("Démarrage de Wallpaper Engine…", "Starting Wallpaper Engine…"), ("Fichier introuvable : {0}", "File not found: {0}"),
        ("Aucun favori pour l'instant (Ctrl+D dans la galerie).", "No favorites yet (Ctrl+D in the gallery)."), ("Aucune image dans le dossier de fonds d'écran.", "No images in the wallpaper folder."),
        ("Impossible de changer de fond : {0}", "Can't change the wallpaper: {0}"), ("Pas de fond précédent dans l'historique.", "No previous wallpaper in the history."),
        ("Impossible d'intégrer le fond au bureau Windows.", "Can't attach the wallpaper to the Windows desktop."),
        ("Délai dépassé : la vidéo ne s'ouvre pas (codec non pris en charge ?)", "Timed out: the video won't open (unsupported codec?)"),
        ("Impossible de lire « {0} » (codec manquant ? Installe les extensions vidéo VP9, AV1 et HEVC du Microsoft Store.)", "Can't play “{0}” (missing codec? Install the VP9, AV1 and HEVC video extensions from the Microsoft Store.)"),

        // Menu de l'icône
        ("Ajouter le fond actuel aux favoris", "Add the current wallpaper to favorites"), ("Retirer le fond actuel des favoris", "Remove the current wallpaper from favorites"),
        ("Rotation automatique (chaque minute)", "Automatic rotation (every minute)"), ("Rotation automatique (toutes les {0} min)", "Automatic rotation (every {0} min)"), ("Quitter", "Quit"),

        // Collections GitHub
        ("Télécharger", "Download"), ("Plus tard", "Later"), ("Annuler", "Cancel"), ("Fermer", "Close"), ("WallSwitch – Fonds d'écran locaux", "WallSwitch – Local wallpapers"),
        ("Ajouter des fonds d'écran locaux ?", "Add local wallpapers?"),
        ("Ces collections GitHub peuvent être téléchargées dans ton dossier de fonds d'écran. Seules les images sont conservées, rangées dans un sous-dossier par collection.",
         "These GitHub collections can be downloaded into your wallpaper folder. Only the images are kept, in one subfolder per collection."),
        ("Destination : {0}", "Destination: {0}"),
        ("La taille n'est pas connue à l'avance et peut atteindre plusieurs centaines de Mo. Les images appartiennent à leurs auteurs : vérifie les conditions de chaque dépôt.",
         "The size isn't known in advance and can reach several hundred MB. The images belong to their authors: check each repository's terms."),
        ("Annulé.", "Cancelled."), ("{0} image(s) ajoutée(s). Ouvre la galerie pour les voir.", "{0} image(s) added. Open the gallery to see them."),
        ("Terminé avec des erreurs :\n{0}", "Finished with errors:\n{0}"), ("{0} : extraction des images…", "{0}: extracting images…"), ("{0} : téléchargement…", "{0}: downloading…"),
        ("{0} / {1} images", "{0} / {1} images"), ("Connexion à GitHub…", "Connecting to GitHub…"),
    };
}
