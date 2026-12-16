using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Controls;

namespace WallSwitch;

/// <summary>
/// Langue de l'interface. Le texte du code est en français ; en anglais, T() le remplace par sa traduction.
/// Une clé avec {0}, {1}… est un modèle : « Thème « {0} » supprimé » traduit aussi « Thème « Lin » supprimé ».
/// Un texte absent de la table reste en français.
/// </summary>
static class L
{
    public static bool En { get; private set; }

    /// <summary>"" = langue de Windows, "fr" ou "en".</summary>
    public static void Set(string lang)
    {
        En = lang == "en" || lang == "" && CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "fr";
        Build();
    }

    public static string T(string fr)
    {
        if (string.IsNullOrEmpty(fr) || Map.Count == 0 && Templates.Count == 0) return fr;
        if (Map.TryGetValue(fr, out var en)) return en;
        foreach (var (re, tpl) in Templates)
        {
            var m = re.Match(fr);
            if (m.Success) return string.Format(tpl, m.Groups.Values.Skip(1).Select(g => (object)T(g.Value)).ToArray());
        }
        return fr;
    }

    /// <summary>Traduit le texte d'un TextBlock à chaque fois qu'il change (messages, état, légendes).</summary>
    // shortcut: deux textes perso qui se renvoient l'un à l'autre (A→B puis B→A) bouclent ; à traiter si ça arrive
    public static void Hook(TextBlock tb) => Watch(tb, () => { if (Map.Count > 0 || Templates.Count > 0) { var t = T(tb.Text); if (t != tb.Text) tb.Text = t; } });

    /// <summary>Appelle « a » quand le texte change, seulement tant que le TextBlock est affiché :
    /// AddValueChanged seul garde le TextBlock, donc toute sa fenêtre fermée, en mémoire pour toujours.</summary>
    public static void Watch(TextBlock tb, Action a)
    {
        var d = DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock));
        EventHandler h = (_, _) => a();
        tb.Loaded += (_, _) => { d.RemoveValueChanged(tb, h); d.AddValueChanged(tb, h); a(); };
        tb.Unloaded += (_, _) => d.RemoveValueChanged(tb, h);
    }

    static readonly List<(Regex, string)> Templates = new();
    static readonly Dictionary<string, string> Map = new();

    /// <summary>Textes perso : %APPDATA%\WallSwitch\textes.json = { "fr": { texte d'origine: texte voulu }, "en": { … } }.
    /// Créé à la demande avec tous les textes connus ; relu au démarrage et à chaque changement de langue.</summary>
    public static string TextsPath => Path.Combine(Core.AppDir, "textes.json");

    public static void WriteTexts()
    {
        if (File.Exists(TextsPath)) return;
        var all = new Dictionary<string, Dictionary<string, string>> { ["fr"] = new(), ["en"] = new() };
        foreach (var (fr, en) in Pairs) { all["fr"][fr] = fr; all["en"][fr] = en; }
        Directory.CreateDirectory(Core.AppDir);
        File.WriteAllText(TextsPath, JsonSerializer.Serialize(all, new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
    }

    static void Build()
    {
        Map.Clear(); Templates.Clear();
        Dictionary<string, string>? mine = null;
        try
        {
            if (File.Exists(TextsPath))
                JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(File.ReadAllText(TextsPath))?.TryGetValue(En ? "en" : "fr", out mine);
        }
        catch (Exception ex) { Log.Ex("Textes", ex); }
        var table = new Dictionary<string, string>();
        if (En) foreach (var (fr, en) in Pairs) table[fr] = en;
        if (mine != null) foreach (var (k, v) in mine) if (!string.IsNullOrEmpty(v)) table[k] = v;
        foreach (var (fr, to) in table)
        {
            if (fr == to) continue; // texte inchangé : rien à remplacer
            if (!fr.Contains("{0}")) { Map[fr] = to; continue; }
            var pattern = "^" + Regex.Replace(Regex.Escape(fr), @"\\\{\d}", "(.*?)") + "$";
            Templates.Add((new Regex(pattern, RegexOptions.Singleline), to));
        }
    }

    static readonly (string, string)[] Pairs =
    {
        // Navigation et pages
        ("Général", "General"), ("Raccourcis", "Shortcuts"), ("Fonds d'écran", "Wallpapers"), ("Rotation", "Rotation"),
        ("Sources en ligne", "Online sources"), ("Apparence", "Appearance"), ("Paramètres", "Settings"),

        // Général
        ("Système", "System"), ("Langue", "Language"), ("Échelle de l'interface", "Interface scale"), ("Automatique (langue de Windows)", "Automatic (Windows language)"),
        ("Lancer Jirynum au démarrage de Windows", "Start Jirynum with Windows"),
        ("Adapter au thème Windows", "Match the Windows theme"),
        ("Stockage", "Storage"), ("Taille maximale du cache", "Maximum cache size"), ("Miniatures, images téléchargées, conversions", "Thumbnails, downloaded images, conversions"),
        ("Vider le cache", "Clear the cache"), ("Taille actuelle : {0}", "Current size: {0}"),
        ("Journal de diagnostic", "Diagnostic log"), ("Erreurs et événements notés par Jirynum", "Errors and events recorded by Jirynum"),
        ("Ouvrir le journal", "Open the log"), ("Aucun journal pour l'instant.", "No log yet."),
        ("Cache vidé : {0} fichier(s), {1} libérés (favoris et derniers fonds gardés)", "Cache cleared: {0} file(s), {1} freed (favorites and recent wallpapers kept)"),

        // Raccourcis
        ("Partout dans Windows", "Anywhere in Windows"), ("Dans la galerie", "In the gallery"),
        ("Ouvrir la galerie", "Open the gallery"), ("Fond suivant", "Next wallpaper"), ("Sans ouvrir la galerie", "Without opening the gallery"),
        ("Fond précédent", "Previous wallpaper"), ("Remonte l'historique", "Goes back through the history"),
        ("Clique dans un champ puis appuie sur la combinaison. Échap annule, Suppr désactive.", "Click a field, then press the shortcut. Esc cancels, Delete disables."),
        ("Clique dans un champ puis appuie sur la touche. Échap ferme toujours la galerie.", "Click a field, then press the key. Esc always closes the gallery."),
        ("Appliquer le fond", "Apply the wallpaper"), ("Ajouter aux favoris / retirer", "Add to / remove from favorites"), ("Fond au hasard", "Random wallpaper"),
        ("Montrer dans l'Explorateur", "Show in File Explorer"), ("Mettre à la corbeille", "Move to the Recycle Bin"), ("Changer de disposition", "Change layout"),
        ("Aller à la recherche", "Go to search"), ("Page précédente", "Previous page"), ("Page suivante", "Next page"),
        ("Rétablir", "Restore"), ("Touches par défaut", "Default keys"), ("Remet toutes les touches de la galerie comme au départ", "Puts every gallery key back as it was"), ("Appuie sur une touche…", "Press a key…"), ("Appuie sur la combinaison…", "Press the combination…"),
        ("(désactivé)", "(off)"), ("⚠ Ajoute Ctrl, Alt, Maj ou Win à la touche.", "⚠ Add Ctrl, Alt, Shift or Win to the key."),
        ("⚠ {0} est déjà utilisé par un autre raccourci de Jirynum.", "⚠ {0} is already used by another Jirynum shortcut."),
        ("⚠ {0} est invalide ou déjà utilisé par une autre application.", "⚠ {0} is invalid or already used by another app."),
        ("⚠ {0} sert déjà à « {1} ».", "⚠ {0} is already used for “{1}”."),
        ("Entrée", "Enter"), ("Suppr", "Delete"), ("Échap", "Esc"), ("Page préc.", "Page Up"), ("Page suiv.", "Page Down"), ("Retour arrière", "Backspace"), ("Espace", "Space"), ("Maj", "Shift"),
        ("Raccourci invalide ou déjà utilisé : {0}", "Invalid or already used shortcut: {0}"),

        // Fonds d'écran
        ("Dossier local", "Local folder"), ("Dossier de fonds d'écran", "Wallpaper folder"), ("Collections GitHub", "GitHub collections"),
        ("Télécharge des packs de fonds d'écran dans ce dossier", "Downloads wallpaper packs into this folder"), ("Parcourir les collections…", "Browse collections…"),
        ("Dossier par défaut : {0}. Images jpg, png, bmp ou webp", "Default folder: {0}. jpg, png, bmp or webp images"),
        ("Ajustement de l'image à l'écran", "Fit to screen"),
        ("Remplir recadre, Ajuster montre tout, Étendre couvre tous les écrans", "Fill crops, Fit shows everything, Span covers all screens"),
        ("Remplir", "Fill"), ("Ajuster", "Fit"), ("Étirer", "Stretch"), ("Mosaïque", "Tile"), ("Centrer", "Center"), ("Étendre sur tous les écrans", "Span across all screens"),
        ("Affichage", "Display"), ("Nettoyage", "Cleanup"), ("Doublons", "Duplicates"), ("Images identiques, même renommées. Une copie est gardée", "Identical images, even renamed. One copy is kept"),
        ("Mettre les doublons à la corbeille", "Move duplicates to the Recycle Bin"), ("Analyse… {0} / {1}", "Scanning… {0} / {1}"), ("Aucun doublon.", "No duplicates."),
        ("{0} doublon(s) dans {1} groupe(s), {2}.\nExemple : {3} = {4}", "{0} duplicate(s) in {1} group(s), {2}.\nExample: {3} = {4}"),
        ("Mettre {0} doublon(s) à la corbeille ?\nUn exemplaire de chaque image est gardé.", "Move {0} duplicate(s) to the Recycle Bin?\nOne copy of each image is kept."),
        ("{0} doublon(s) mis à la corbeille.", "{0} duplicate(s) moved to the Recycle Bin."),
        ("⚠ Certains fichiers n'ont pas pu être supprimés (utilisés par une autre application ?).", "⚠ Some files could not be deleted (in use by another app?)."),
        ("Analyse du dossier…", "Scanning the folder…"), ("Aucun dossier choisi. Clique sur « Parcourir… » pour en ajouter un.", "No folder chosen. Click “Browse…” to add one."),
        ("Ce dossier est introuvable.", "This folder can't be found."), ("Ce dossier ne contient aucune image (jpg, png, bmp, webp).", "This folder has no images (jpg, png, bmp, webp)."),
        ("{0} fond(s) d'écran trouvé(s).", "{0} wallpaper(s) found."),
        ("Ouvrir", "Open"), ("Parcourir…", "Browse…"), ("Rechercher", "Search"),

        // Rotation
        ("Rotation automatique", "Automatic rotation"), ("Changer de fond d'écran automatiquement", "Change the wallpaper automatically"), ("Fréquence", "Frequency"),
        ("Toutes les {0} minutes", "Every {0} minutes"), ("Toutes les heures", "Every hour"), ("Toutes les {0} heures", "Every {0} hours"), ("Une fois par jour", "Once a day"),
        ("Images utilisées", "Images used"), ("Favoris", "Favorites"), ("Favoris : Ctrl+D dans la galerie", "Favorites: Ctrl+D in the gallery"),
        ("Ordre aléatoire", "Shuffle"), ("Chaque image passe une fois avant de revenir", "Each image shows once before repeating"),
        ("Une image différente sur chaque écran", "A different image on each screen"), ("Un seul écran détecté", "Only one screen detected"),
        ("Changer de fond maintenant", "Change wallpaper now"),
        ("Aussi depuis le menu de l'icône de notification", "Also from the notification icon menu"),
        ("Jour et nuit", "Day and night"), ("Fonds différents le jour et la nuit", "Different wallpapers by day and night"),
        ("Un dossier pour le jour, un pour la nuit ; le fond change tout seul", "One folder for day, one for night; the wallpaper switches by itself"),
        ("Dossier du jour", "Day folder"), ("Dossier de la nuit", "Night folder"), ("Vide = dossier de fonds principal", "Empty = main wallpaper folder"),
        ("Horaires", "Times"), ("Jour", "Day"), ("Nuit", "Night"), ("Format HH:MM, par exemple 07:00 et 20:30", "HH:MM format, for example 07:00 and 20:30"),
        ("⚠ Heures jour / nuit invalides : utilise le format HH:MM (ex. 07:00).", "⚠ Invalid day / night times: use the HH:MM format (e.g. 07:00)."),

        // Sources en ligne
        ("Filtres", "Filters"), ("Résolution minimale", "Minimum resolution"), ("Aucune", "None"), ("Orientation", "Orientation"), ("Paysage", "Landscape"), ("Portrait", "Portrait"),
        ("Pour Wallhaven et Pexels.", "For Wallhaven and Pexels."),
        ("Fonds installés", "Installed wallpapers"),
        ("Ils apparaissent dans la galerie", "They appear in the gallery"),
        ("Dossier de Wallpaper Engine", "Wallpaper Engine folder"), ("Seulement si la détection automatique échoue.", "Only if automatic detection fails."),
        ("Ouvrir la boutique", "Open the store"), ("Clés API", "API keys"), ("Obtenir une clé", "Get a key"), ("Modifier", "Edit"), ("Modifier le thème", "Edit theme"),
        ("Clé {0}", "{0} key"), ("Désinstaller", "Uninstall"), ("Mettre à jour", "Update"), ("Gérer les favoris", "Manage favorites"), ("Aperçu en grand", "Large preview"), ("Fonds favoris", "Favorite wallpapers"), ("Aucun favori pour l'instant", "No favorites yet"), ("{0} favori(s)", "{0} favorite(s)"), ("Jirynum – Favoris", "Jirynum – Favorites"), ("Choisir les favoris", "Choose favorites"), ("Page {0} / {1}", "Page {0} / {1}"), ("Page {0}", "Page {0}"), ("Rétablir les paramètres par défaut", "Restore default settings"), ("Rétablir tous les paramètres par défaut ? Tes favoris, ton historique, tes images, tes clés API et ton dossier de fonds sont gardés.", "Restore all default settings? Your favorites, history, images, API keys and wallpaper folder are kept."), ("Réinitialisation", "Reset"), ("Paramètres par défaut", "Default settings"), ("Favoris, images et clés API sont gardés", "Favorites, images and API keys are kept"), ("Fond d'écran actuel", "Current wallpaper"), ("Accès rapide", "Quick access"), ("Raccourci sur le Bureau", "Desktop shortcut"), ("Ajouter au menu Démarrer", "Add to Start menu"), ("Ajouter", "Add"), ("Retirer", "Remove"), ("Intense", "Vivid"), ("Duo sombre", "Dark duo"), ("Pastel", "Pastel"), ("Duo clair", "Light duo"), ("Enregistrer les favoris retirés ?", "Save the removed favorites?"), ("Aucun fond ici.", "No wallpapers here."), ("Clique sur un fond pour l'ajouter aux favoris ou l'en retirer.", "Click a wallpaper to add it to or remove it from favorites."), ("Analyse des couleurs… {0} / {1}", "Analyzing colors… {0} / {1}"), ("Aucune image {0} dans ce dossier.", "No {0} images in this folder."), ("Toutes les couleurs", "All colors"), ("Déjà à jour : aucune nouvelle image.", "Already up to date: no new images."), ("Couleurs de Windows", "Windows colors"), ("Exclure de la rotation / remettre", "Exclude from rotation / restore"), ("Exclu de la rotation", "Excluded from rotation"), ("Remis dans la rotation", "Back in rotation"), ("Seules les images locales passent dans la rotation.", "Only local images are used by the rotation."), ("Démarrer en arrière-plan", "Start in the background"), ("Mode sombre ou clair et accent suivent le thème des paramètres", "Dark or light mode and accent follow the settings theme"), ("Forêt", "Forest"), ("Océan", "Ocean"), ("Prune", "Plum"), ("Braise", "Ember"), ("Minuit", "Midnight"), ("Café", "Coffee"), ("Ardoise", "Slate"), ("Cerise", "Cherry"), ("Sable", "Sand"), ("Menthe", "Mint"), ("Ciel", "Sky"), ("Rose poudré", "Powder pink"), ("Lavande", "Lavender"), ("Espace nécessaire : {0}", "Space needed: {0}"), ("Installé · {0} images", "Installed · {0} images"), ("Mettre le dossier « {0} » à la corbeille ?", "Move the folder “{0}” to the Recycle Bin?"), ("{0} désinstallé.", "{0} uninstalled."), ("Dossier de Wallpaper Engine (contient wallpaper64.exe)", "Wallpaper Engine folder (contains wallpaper64.exe)"), ("Nom du thème", "Theme name"), (" (choisi)", " (selected)"), (" (hexadécimal)", " (hex)"), (" (copie)", " (copy)"), ("Analyse…", "Scanning…"),
        ("Fonds d'écran du jour", "Day wallpapers"), ("Fonds d'écran de la nuit", "Night wallpapers"), (" · Personnes", " · People"), (" · Général", " · General"), ("Changer le fond…", "Change wallpaper…"), ("Au hasard", "Random"), ("Changer", "Change"), ("Images", "Images"), ("⚠ Aucune image dans le dossier de fonds d'écran.", "⚠ No image in the wallpaper folder."), ("⚠ Windows réserve les raccourcis Win + lettre : utilise Ctrl + Alt + une lettre", "⚠ Windows reserves Win + letter shortcuts: use Ctrl + Alt + a letter"), ("{0} n'est pas initialisé", "{0} is not set up"), ("Il faut une clé API gratuite : crée-la sur le site, puis colle-la dans Paramètres › Sources en ligne.", "A free API key is needed: create it on the website, then paste it in Settings › Online sources."), ("Créer une clé", "Create a key"), ("Fondus et transitions", "Fades and transitions"), ("Enregistrer", "Save"), ("Thème personnalisé", "Custom theme"), ("Renommer", "Rename"), ("Arrondis", "Corners"), ("Gardés quand tu changes de thème.", "Kept when you switch themes."), ("Gardé automatiquement. Le stylo de la pastille le renomme.", "Saved automatically. The pen on the tile renames it."), ("⚠ « {0} » existe déjà : choisis un autre nom.", "⚠ “{0}” already exists: choose another name."),
        ("Une clé active une source dans la galerie. Les clés sont chiffrées.", "A key enables a source in the gallery. Keys are encrypted."),
        ("Aucune clé requise : fonctionne déjà. Une clé est optionnelle.", "No key required: it already works. A key is optional."),
        ("Photos libres de droits. Clé API gratuite requise.", "Royalty-free photos. Free API key required."),
        ("Photos libres de droits. Access Key gratuite requise.", "Royalty-free photos. Free Access Key required."),
        ("Aucun fond trouvé. Installe-en via le Workshop Steam ou indique le dossier.", "No wallpaper found. Install some from the Steam Workshop or set the folder."),
        ("Wallpaper Engine absent : seuls les fonds vidéo seront lus.", "Wallpaper Engine missing: only video wallpapers will play."),
        ("auto : {0}", "auto: {0}"), ("Non détecté", "Not detected"),

        // Apparence
        ("Thème", "Theme"), ("Même thème pour la galerie et les paramètres", "Same theme for the gallery and settings"), ("Décoché : un thème pour chacune", "Unchecked: one theme for each"),
        ("La galerie l'utilise à sa prochaine ouverture.", "The gallery uses it the next time it opens."),
        ("Fond actuel", "Current wallpaper"), ("Aucun fond trouvé", "No wallpaper found"), ("Couleurs du fond d'écran actuel", "Colors of the current wallpaper"),
        ("Couleurs du fond d'écran", "Wallpaper colors"), ("Thèmes fixes", "Fixed themes"), ("Thèmes", "Themes"), ("Sombre", "Dark"), ("Clair", "Light"), ("Encre", "Ink"), ("Papier", "Paper"), ("Lin", "Linen"),
        (" (perso)", " (custom)"), ("Créer un thème", "Create a theme"), ("Fermer l'éditeur", "Close the editor"),
        ("Thème modifié", "Theme being edited"), ("Thème des paramètres", "Settings theme"), ("Thème de la galerie", "Gallery theme"),
        ("Galerie", "Gallery"), ("Disposition des cartes", "Card layout"), ("Tab dans la galerie change aussi la disposition", "Tab in the gallery also switches the layout"),
        ("Arc", "Arc"), ("Pellicule", "Film strip"), ("Vitrine", "Showcase"), ("Cascade", "Cascade"), ("Inclinées", "Tilted"), ("Bandes", "Strips"), ("Cartes", "Cards"),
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
        ("Thème « {0} » enregistré dans le style {1}", "Theme “{0}” saved in {1}"),
        ("⚠ Les thèmes prédéfinis ne peuvent pas être supprimés.", "⚠ Built-in themes can't be deleted."), ("⚠ Ce thème n'est pas enregistré : rien à supprimer.", "⚠ This theme isn't saved: nothing to delete."),
        ("Supprimer le thème « {0} » ?", "Delete the theme “{0}”?"),
        ("⚠ Ce thème n'est pas enregistré : rien à rétablir.", "⚠ This theme isn't saved: nothing to restore."), ("Réglages du thème « {0} » rétablis", "Theme “{0}” settings restored"),
        ("⚠ Couleur invalide : utilise le format #RRGGBB ou #AARRGGBB (elle n'est pas appliquée).", "⚠ Invalid color: use the #RRGGBB or #AARRGGBB format (it isn't applied)."),
        ("⚠ Texte peu lisible : contraste {0}:1, il faut 4,5:1", "⚠ Hard-to-read text: contrast {0}:1, 4.5:1 needed"),
        ("Texte lisible (contraste minimal {0}:1)", "Readable text (minimum contrast {0}:1)"),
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
        ("Pexels · photo de {0}", "Pexels · photo by {0}"),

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

        // Installation
        ("Installation de Jirynum", "Jirynum setup"), ("Précédent", "Previous"), ("Suivant", "Next"), ("Passer", "Skip"), ("Installer", "Install"), ("Terminer", "Finish"),
        ("Bienvenue", "Welcome"), ("Jirynum change ton fond d'écran : images, vidéos, fonds en ligne et Wallpaper Engine, depuis une galerie qui s'ouvre d'un raccourci.", "Jirynum changes your wallpaper: images, videos, online wallpapers and Wallpaper Engine, from a gallery that opens with a shortcut."),
        ("Emplacement", "Location"), ("Emplacement de Jirynum", "Jirynum location"), ("Dossier où Jirynum sera installé. Aucun droit administrateur n'est demandé.", "Folder where Jirynum will be installed. No administrator rights needed."),
        ("Où retrouver Jirynum.", "Where to find Jirynum."), ("Menu Démarrer", "Start menu"), ("Lancer au démarrage de Windows", "Start with Windows"),
        ("Laisse vide pour créer {0}.", "Leave empty to create {0}."), ("Installer des collections ?", "Install collections?"), ("Des fonds d'écran gratuits venant de GitHub, téléchargés dans ton dossier de fonds.", "Free wallpapers from GitHub, downloaded into your wallpaper folder."),
        ("Facultatives : Wallhaven marche sans clé, Pexels en demande une gratuite.", "Optional: Wallhaven works without a key, Pexels needs a free one."), ("Obtenir une clé {0}", "Get a {0} key"),
        ("Prêt à installer", "Ready to install"), ("Vérifie, puis clique sur Installer.", "Check, then click Install."), ("Emplacement : {0}", "Location: {0}"), ("Fonds d'écran : {0}", "Wallpapers: {0}"), ("Collections : {0}", "Collections: {0}"), ("Clés API : {0}", "API keys: {0}"),
        ("Choisis un dossier complet, par exemple C:\\Programmes\\Jirynum.", "Choose a full folder path, for example C:\\Programs\\Jirynum."),
        ("Copie de Jirynum…", "Copying Jirynum…"), ("Réglages…", "Settings…"), ("Jirynum est installé", "Jirynum is installed"), ("Lancer Jirynum", "Launch Jirynum"),
        ("Collections non téléchargées : {0}. Réessaie depuis Paramètres › Fonds d'écran.", "Collections not downloaded: {0}. Try again from Settings › Wallpapers."), ("Installation impossible : {0}", "Installation failed: {0}"), ("Mise à jour", "Update"), ("Sons de l'interface", "Interface sounds"), ("Animations et sons", "Animations and sounds"), ("Vitesse des animations", "Animation speed"), ("Lente", "Slow"), ("Normale", "Normal"), ("Rapide", "Fast"), ("Les blocs et les cartes arrivent l'un après l'autre", "Blocks and cards come in one after another"), ("Boutons qui s'enfoncent", "Buttons that press in"), ("Quand on appuie sur un bouton", "When a button is pressed"), ("Recul de la galerie", "Gallery steps back"), ("Quand un fond est appliqué, la galerie s'efface pour montrer le bureau", "When a wallpaper is applied, the gallery fades out to show the desktop"), ("Fondu du fond d'écran", "Wallpaper crossfade"), ("L'ancien fond s'efface doucement sous le nouveau", "The old wallpaper fades gently into the new one"), ("Volume des sons", "Sound volume"), ("Aller à un numéro, ou « p 3 » pour une page", "Go to a number, or « p 3 » for a page"), ("Écran de verrouillage", "Lock screen"), ("Choisir dans la galerie", "Choose in the gallery"), ("Image actuelle", "Current image"), ("Aperçu indisponible", "Preview unavailable"), ("Seules les images peuvent aller sur l'écran de verrouillage.", "Only images can go on the lock screen."), ("Impossible de changer l'écran de verrouillage", "Couldn't change the lock screen"), ("Albums", "Albums"), ("Dans la galerie, Ctrl+K range l'image sélectionnée dans un album. Un album peut servir à la rotation", "In the gallery, Ctrl+K puts the selected image in an album. An album can feed the rotation"), ("Ajustement d'une seule image", "Fit for a single image"), ("Dans la galerie, Ctrl+J change l'ajustement de l'image sélectionnée, sans toucher aux autres", "In the gallery, Ctrl+J changes the fit of the selected image without touching the others"), ("Pause pendant le plein écran", "Pause during full screen"), ("Jeu, vidéo ou présentation en plein écran : le fond attend la fin", "Full-screen game, video or presentation: the wallpaper waits until it ends"), ("Pause sur batterie", "Pause on battery"), ("Ordinateur portable débranché : pas de changement automatique", "Laptop unplugged: no automatic change"), ("Album : ", "Album: "), ("Aucun album pour l'instant", "No albums yet"), ("Supprimer l'album « {0} » ? Les images restent sur le disque.", "Delete the album « {0} »? The images stay on the disk."), ("{0} image(s)", "{0} image(s)"), ("Album vide ou introuvable : choisis une autre source dans Paramètres › Rotation.", "Album empty or missing: pick another source in Settings › Rotation."), ("Ranger dans un album", "Put in an album"), ("Ajustement de cette image", "Fit for this image"), ("Seules les images sur le disque vont dans un album (Ctrl+D les garde d'abord en favori).", "Only images on the disk go in an album (Ctrl+D keeps them as a favorite first)."), ("Seules les images sur le disque ont leur propre ajustement.", "Only images on the disk have their own fit."), ("Ajustement de cette image : ", "Fit for this image: "), ("Ajustement par défaut pour cette image", "Default fit for this image"), ("Album vide", "Empty album"), ("Dans la galerie, Ctrl+K range l'image sélectionnée dans un album.", "In the gallery, Ctrl+K puts the selected image in an album."), ("Jirynum – Albums", "Jirynum – Albums"), ("Nouvel album", "New album"), ("Créer", "Create"), ("Mes albums", "My albums"), ("Créer, renommer, ajouter ou retirer des images", "Create, rename, add or remove images"), ("Gérer les albums", "Manage albums"), ("Renommer l'album", "Rename the album"), ("Un album porte déjà ce nom.", "An album already has this name."), ("Ajouter des fichiers…", "Add files…"), ("{0} image(s) ajoutée(s)", "{0} image(s) added"), ("Images de l'album", "Album images"), ("Afficher", "Show"), ("Aucun album", "No album"), ("Crée un album avec « Nouvel album », en bas à gauche.", "Create an album with « New album », bottom left."), ("Aucune image ici.", "No images here."), ("Dans l'album", "In the album"), ("Pas dans l'album", "Not in the album"), ("Nom de l'album", "Album name"), ("Valider", "OK"), ("Jirynum est à jour", "Jirynum is up to date"), ("Nouveautés", "What's new"), ("Un gros bouton « Mettre à jour » dans les paramètres, au-dessus de « Galerie »", "A big « Update » button in the settings, above « Gallery »"), ("Une notification quand une nouvelle version sort : un clic l'installe", "A notification when a new version comes out: one click installs it"), ("Menu de l'icône : la ligne de mise à jour a retrouvé son texte", "Tray icon menu: the update line has its text back"), ("Version {0} disponible : clique ici pour mettre à jour.", "Version {0} is available: click here to update."), ("Aller à un numéro", "Go to a number"), ("Mélanger à nouveau", "Shuffle again"), ("Tous", "All"), ("Choisis des fonds dans ton dossier : un clic sur une image l'ajoute aux favoris.", "Pick wallpapers from your folder: click an image to add it to favorites."), ("Cet album est vide", "This album is empty"), ("Ajouter des images", "Add images"), ("Vide pour l'instant", "Empty for now"), ("{0} fond(s) d'écran", "{0} wallpaper(s)"), ("Choisis des fonds dans ton dossier ou tes favoris : un clic sur une image la range ici.", "Pick wallpapers from your folder or your favorites: one click on an image puts it here."), ("Créer un nouvel album", "Create a new album"), ("Agrandir la barre latérale", "Expand the sidebar"), ("Réduire la barre latérale", "Collapse the sidebar"), ("Mon dossier", "My folder"), ("Mes favoris", "My favorites"), ("Hors de l'album", "Not in the album"), ("Plus récentes", "Newest"), ("Plus anciennes", "Oldest"), ("Album vide : choisis « Mon dossier » ou « Mes favoris » dans la première liste, puis clique sur des images.", "Empty album: pick « My folder » or « My favorites » in the first list, then click images."), ("Vide pour l'instant : clique sur des images pour les ajouter", "Empty for now: click images to add them"), ("Toutes les images", "All images"), ("Déjà dans l'album", "Already in the album"), ("Trier par nom", "Sort by name"), ("Images dans l'album", "Images in the album"), ("Couleur", "Color"), ("Ordre", "Order"), ("Un album regroupe les fonds que tu choisis : par thème, par humeur… Il peut ensuite servir à la rotation.", "An album groups the wallpapers you pick: by theme, by mood… It can then feed the rotation."), ("Créer un album", "Create an album"), ("Version {0} disponible", "Version {0} available"), ("Mettre à jour vers {0}", "Update to {0}"), ("Mise à jour impossible : {0}", "Update failed: {0}"), ("Collection {0} : extraction des images…", "Collection {0}: extracting images…"), ("Collection {0} : téléchargement…", "Collection {0}: downloading…"),
        ("Arrêter l'installation ?", "Stop the installation?"), ("Quitter l'installation ?", "Quit the installation?"),
        ("Désinstaller Jirynum ?", "Uninstall Jirynum?"), ("Effacer aussi les réglages, les favoris et l'historique ?\nTes images ne sont pas touchées.", "Also delete settings, favorites and history?\nYour images are not touched."), ("Jirynum a été désinstallé.", "Jirynum has been uninstalled."),
        // Collections GitHub
        ("Télécharger", "Download"), ("Plus tard", "Later"), ("Annuler", "Cancel"), ("Fermer", "Close"), ("Trier par", "Sort by"), ("Plus récents", "Newest"), ("Plus anciens", "Oldest"), ("Aléatoire", "Random"), ("Populaires", "Popular"), ("Plus vus", "Most viewed"), ("Plus aimés", "Most liked"), ("Tendances", "Trending"), ("Réduire", "Minimize"), ("Agrandir", "Maximize"), ("Jirynum – Fonds d'écran locaux", "Jirynum – Local wallpapers"),
        ("Ajouter des fonds d'écran locaux ?", "Add local wallpapers?"),
        ("Télécharge des collections dans ton dossier de fonds. Seules les images sont gardées.", "Download collections into your wallpaper folder. Only images are kept."),
        ("Destination : {0}", "Destination: {0}"),
        ("Annulé.", "Cancelled."), ("{0} image(s) ajoutée(s). Ouvre la galerie pour les voir.", "{0} image(s) added. Open the gallery to see them."),
        ("Terminé avec des erreurs :\n{0}", "Finished with errors:\n{0}"), ("{0} : extraction des images…", "{0}: extracting images…"), ("{0} : téléchargement…", "{0}: downloading…"),
        ("{0} / {1} images", "{0} / {1} images"), ("Connexion à GitHub…", "Connecting to GitHub…"),
        ("Widgets", "Widgets"),
        ("Widgets du bureau", "Desktop widgets"),
        ("Remplacer les icônes du bureau par des widgets", "Replace desktop icons with widgets"),
        ("Les icônes reviennent quand tu coupes les widgets ou que tu quittes Jirynum", "Icons come back when you turn widgets off or quit Jirynum"),
        ("Horloge, barres musicales, date, processeur et mémoire, aux couleurs du thème. Ils restent sous les fenêtres et se reposent quand le bureau est caché", "Clock, music bars, date, processor and memory, in the theme colors. They stay below windows and rest when the desktop is hidden"),
        ("Widgets présents", "Current widgets"), ("Ceux du préréglage en cours. Modifier permet d'en ajouter, d'en retirer et de les déplacer", "Those of the preset in use. Edit lets you add, remove and move them"),
        ("Préréglages", "Presets"),
        ("Préréglage", "Preset"),
        ("Nouveau préréglage", "New preset"),
        ("Choisis les widgets et place-les où tu veux", "Pick widgets and place them anywhere"),
        ("Renommer le préréglage", "Rename preset"),
        ("Supprimer le préréglage", "Delete preset"),
        ("Supprimer le préréglage « {0} » ?", "Delete preset “{0}”?"),
        ("Un préréglage porte déjà ce nom.", "A preset already has this name."),
        ("Utiliser", "Use"),
        ("en cours", "in use"),
        ("Aucun widget pour l'instant", "No widgets yet"),
        ("Essentiel", "Essentials"),
        ("Placer des widgets sur le bureau", "Place widgets on the desktop"),
        ("Jirynum – Widgets", "Jirynum – Widgets"),
        ("Horloge", "Clock"),
        ("Barres musicales", "Music bars"),
        ("Date", "Date"),
        ("Processeur et mémoire", "Processor and memory"),
        ("Processeur", "Processor"),
        ("Mémoire", "Memory"),
        ("Grille", "Grid"),
        ("Terminé", "Done"),
        ("Chiffres", "Digits"),
        ("Fleur", "Flower"),
        ("Style de l'horloge", "Clock style"),
        ("Placement automatique", "Automatic placement"),
        ("L'horloge va toute seule dans la zone la plus calme du fond d'écran", "The clock moves to the calmest area of the wallpaper by itself"),
        ("Activé", "On"),
        ("Retirer ce widget", "Remove this widget"),
        ("Ajouter ce widget", "Add this widget"),
        ("Changer la taille", "Resize"),
        ("Choisis un widget ci-dessous pour l'ajouter", "Pick a widget below to add it"),
        ("Glisse un widget pour le déplacer, tire son coin pour l'agrandir", "Drag a widget to move it, pull its corner to resize it"),
        ("Jirynum – Galerie", "Jirynum – Gallery"), ("Textes de l'interface", "Interface texts"), ("Change un texte dans textes.json, puis relance Jirynum", "Change a text in textes.json, then restart Jirynum"),
    };
}
