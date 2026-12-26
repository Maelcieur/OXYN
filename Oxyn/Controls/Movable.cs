using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Oxyn.Services;
using Oxyn.Services.Styling;

namespace Oxyn.Controls;

/// <summary>
/// Marque un élément d'un module comme déplaçable (Movable.Key="title", "ring"…). Sa position, sa taille
/// et sa visibilité personnalisées sont appliquées par-dessus la mise en page d'origine, sous forme de
/// transformation de rendu : la mise en page de base reste intacte et « Réinitialiser » la retrouve.
/// </summary>
public static class Movable
{
    public static readonly DependencyProperty KeyProperty = DependencyProperty.RegisterAttached(
        "Key", typeof(string), typeof(Movable), new PropertyMetadata(null));

    public static string? GetKey(DependencyObject d) => (string?)d.GetValue(KeyProperty);
    public static void SetKey(DependencyObject d, string? value) => d.SetValue(KeyProperty, value);

    private static readonly Dictionary<string, string> Labels = new()
    {
        ["title"] = "Titre",
        ["name"] = "Nom du matériel",
        ["ring"] = "Cercle",
        ["value"] = "Pourcentage",
        ["temp"] = "Température",
        ["tiles"] = "Statistiques",
        ["total"] = "Total",
        ["list"] = "Liste",
        ["graph"] = "Graphe",
        ["rates"] = "Débits",
        ["status"] = "État",
        ["disc"] = "Pochette",
        ["track"] = "Morceau",
        ["controls"] = "Boutons",
        ["progress"] = "Barre de temps",
        ["session"] = "Coût depuis l'allumage",
        ["usageToday"] = "Heures du jour",
        ["lifetime"] = "Depuis la mise en service",
        ["projection"] = "Estimation mensuelle",
        ["details"] = "Détail des puissances",
        ["spectrum"] = "Barres",
        ["clock"] = "Fréquence",
        ["fps"] = "Images par seconde (FPS)",
        ["gpuClock"] = "Fréquence GPU",
        ["memClock"] = "Fréquence mémoire",
        ["vram"] = "Mémoire vidéo utilisée",
        ["digits"] = "Cases de l'heure",
        ["time"] = "Heure",
        ["seconds"] = "Secondes",
        ["period"] = "AM / PM",
        ["date"] = "Date",
        ["label"] = "Libellé (ville)",
        ["dial"] = "Cadran",
        ["hands"] = "Aiguilles",
        ["secondHand"] = "Trotteuse",
        ["icon"] = "Icône du ciel",
        ["desc"] = "État du ciel",
        ["info"] = "Informations",
        ["hours"] = "Heure par heure",
        ["forecast"] = "Jours suivants",
        ["updated"] = "Mise à jour",
        ["month"] = "Mois",
        ["nav"] = "Flèches du mois",
        ["weekdays"] = "Jours de la semaine",
        ["grid"] = "Grille du mois",
        ["upcoming"] = "Prochains rendez-vous",
        ["moon"] = "Disque de la Lune",
        ["phase"] = "Phase",
        ["illum"] = "Éclairement et âge",
        ["next"] = "Prochaines phases",
        ["riseset"] = "Lever et coucher de la Lune",
        ["distance"] = "Distance à la Terre",
        ["arc"] = "Course du soleil",
        ["rise"] = "Lever",
        ["set"] = "Coucher",
        ["noon"] = "Midi solaire",
        ["twilight"] = "Crépuscules",
        ["golden"] = "Heure dorée",
        ["sundetails"] = "Durée du jour",
        ["zone"] = "Fuseau des heures",
        ["indicator"] = "Indicateur de l'indice",
        ["level"] = "Niveau",
        ["scale"] = "Nom de l'indice",
        ["pollutants"] = "Polluants",
        ["curve"] = "Courbe d'évolution",
        ["legend"] = "Légende",
        ["bars"] = "Barres",
        ["ping"] = "Ping",
        ["link"] = "Liaison",
        ["ip"] = "Adresses IP",
        ["week"] = "Semaine",
    };

    public static string LabelFor(string key)
        => key.StartsWith("drive:") ? $"Disque {key[6..]}"
            : key.StartsWith("block:") ? "Élément ajouté"
            : Labels.GetValueOrDefault(key, key);

    /// <summary>Nom d'un élément dans un module donné, quand la même clé y désigne autre chose.</summary>
    public static string LabelFor(string key, string? moduleId) => (moduleId, key) switch
    {
        ("claude", "session") => "Session de 5 h",
        ("claude" or "visualizer", "title") => "En-tête",
        ("cpu" or "gpu", "temp") => "Jauge de température",
        ("cpu" or "gpu" or "ram", "ring") => "Jauge d'utilisation",
        ("mouse", "ring") => "Jauge de la batterie",
        ("power", "ring") => "Jauge de puissance",
        ("power", "session") => "Depuis l'allumage",
        ("network", "ping") => "Ligne du ping",
        ("weather", "title") or ("airquality", "title") => "Ville",
        _ => LabelFor(key)
    };

    /// <summary>
    /// Levé par un module quand ses éléments déplaçables changent (ex : un disque branché ou retiré),
    /// pour que la fenêtre les recherche à nouveau.
    /// </summary>
    public static readonly RoutedEvent ElementsChangedEvent = EventManager.RegisterRoutedEvent(
        "ElementsChanged", RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(Movable));

    /// <summary>
    /// Vrai si l'élément est réellement affiché : visible lui-même et via ses parents (module à l'écran,
    /// texte ou bloc non désactivé par une option) et d'une taille non nulle. Un élément désactivé n'a pas de cadre d'édition.
    /// </summary>
    /// <summary>
    /// Ligne déplacée ou agrandie par l'utilisateur : sa position réelle (transformée) compte dans le contour de
    /// l'élément et la taille de la carte (contrairement aux animations, comptées à leur emplacement).
    /// </summary>
    public static readonly DependencyProperty PlacedProperty = DependencyProperty.RegisterAttached(
        "Placed", typeof(bool), typeof(Movable), new PropertyMetadata(false));

    private static bool HasPlaced(DependencyObject node)
    {
        if (node.GetValue(PlacedProperty) is true) return true;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            if (HasPlaced(VisualTreeHelper.GetChild(node, i))) return true;
        return false;
    }

    /// <summary>Ligne de la liste des sorties audio (module Son · sortie audio).</summary>
    public static bool IsAudioOutputRow(FrameworkElement row)
        => ItemsControl.ItemsControlFromItemContainer(row) is { Name: "DevicesList" };

    /// <summary>Clé stable d'une ligne de liste (sortie audio, application) : « clé de l'élément#identifiant ».</summary>
    public static string ItemKey(string elementKey, object item) => elementKey + "#" + item switch
    {
        Services.AudioDeviceInfo d => d.Id,
        Services.AudioSessionInfo s => s.AppKey,
        _ => item.ToString() ?? ""
    };

    /// <summary>Listes contenues dans l'élément (ou l'élément lui-même s'il est une liste).</summary>
    public static IEnumerable<ItemsControl> ListsOf(FrameworkElement element)
    {
        if (element is ItemsControl self) yield return self;
        foreach (var list in Descendants<ItemsControl>(element)) yield return list;
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found) yield return found;
            foreach (var deeper in Descendants<T>(child)) yield return deeper;
        }
    }

    /// <summary>
    /// Place chaque ligne des listes de l'élément selon son réglage propre (déplacée, agrandie, masquée dans l'aperçu).
    /// Renvoie les listes trouvées, pour que la carte réapplique les placements quand les lignes sont recréées.
    /// </summary>
    public static IReadOnlyList<ItemsControl> ApplyItems(FrameworkElement element, string key, IReadOnlyDictionary<string, ElementLayout> layouts, ModuleAppearance? module = null, ThemeSettings? moduleTheme = null)
    {
        var lists = ListsOf(element).ToList();
        foreach (var list in lists)
            for (var i = 0; i < list.Items.Count; i++)
                if (list.ItemContainerGenerator.ContainerFromIndex(i) is FrameworkElement row)
                {
                    var rowKey = ItemKey(key, list.Items[i]);
                    layouts.TryGetValue(rowKey, out var layout);
                    var look = module is null ? LookOf(layout) : StyleAdapters.ElementLookOf(module, rowKey, moduleTheme);
                    var customized = layout is not null || !look.Equals(StyleAdapters.ElementLook.None);
                    if (customized || row.RenderTransform is not MatrixTransform { Matrix.IsIdentity: true })
                        Apply(row, layout, look);
                    row.SetValue(PlacedProperty, customized && !IsDefault(layout, look));
                }
        return lists;
    }

    /// <summary>Rendu voulu d'après un <see cref="ElementLayout"/> seul (sans module : taille, masquage, accent et forme de jauge de la position elle-même).</summary>
    private static StyleAdapters.ElementLook LookOf(ElementLayout? layout)
        => layout is null ? StyleAdapters.ElementLook.None
            : new StyleAdapters.ElementLook(layout.Scale, layout.Hidden, layout.AccentStart, layout.AccentEnd, layout.GaugeSweep);

    private static bool IsDefault(ElementLayout? layout, StyleAdapters.ElementLook look)
        => (layout?.X ?? 0) == 0 && (layout?.Y ?? 0) == 0 && Math.Abs(look.Scale - 1) < 0.001;

    public static bool IsDisplayed(FrameworkElement element)
        // Masqué par l'utilisateur = rendu transparent (Apply) : plus de cadre, d'accroche ni de place dans la carte.
        => element.IsVisible && element.Opacity > 0.01 && element.ActualWidth > 0 && element.ActualHeight > 0;

    /// <summary>
    /// Contour de ce qui est réellement dessiné (texte, jauge, image…), dans le repère de l'élément.
    /// L'emplacement réservé (souvent étiré sur toute la largeur) donnait des cadres d'édition trop grands.
    /// Les fonds transparents des panneaux sont ignorés ; sans contenu visible, on garde l'emplacement entier.
    /// </summary>
    public static Rect ContentBounds(FrameworkElement element)
    {
        var bounds = Rect.Empty;
        AddContent(element, element, ref bounds);
        if (bounds.IsEmpty || bounds.Width < 1 || bounds.Height < 1)
            return new Rect(element.RenderSize);
        // Lignes placées par l'utilisateur : tout leur contour compte, sans limite.
        if (HasPlaced(element)) return bounds;
        // Un débordement éventuel reste encadré, mais pas plus loin que l'emplacement élargi de moitié.
        var limit = new Rect(element.RenderSize);
        limit.Inflate(element.ActualWidth / 2, element.ActualHeight / 2);
        bounds.Intersect(limit);
        return bounds.IsEmpty ? new Rect(element.RenderSize) : bounds;
    }

    /// <summary>
    /// Ajoute à <paramref name="bounds"/> (repère de <paramref name="root"/>) ce que <paramref name="node"/> affiche.
    /// Seul le texte compte pour son tracé réel ; tout ce qui est dessiné ou animé (jauge, graphe, barres, image,
    /// pochette qui tourne…) compte pour sa boîte fixe : la taille ne varie pas avec les valeurs ni les animations.
    /// </summary>
    internal static void AddContent(Visual root, Visual node, ref Rect bounds)
    {
        if (node is UIElement { Visibility: not Visibility.Visible } or UIElement { Opacity: <= 0.01 }) return;
        // Ligne des sorties audio : un bouton qui réagit au survol sur toute sa largeur ; elle compte donc pour toute
        // sa place, bulles visibles ou non (et la carte ne bouge pas sous la souris). Les autres listes suivent la règle
        // générale (ce qui est dessiné).
        if (!ReferenceEquals(node, root) && node is FrameworkElement row && IsAudioOutputRow(row))
        {
            Add(root, node, new Rect(row.RenderSize), ref bounds); // position réelle, déplacement compris
            return;
        }
        // Élément transformé à l'intérieur (pochette qui tourne, barres animées…) : on compte son emplacement,
        // pas sa forme tournée, sinon le cadre et la carte changeraient de taille à chaque image.
        if (!ReferenceEquals(node, root) && node is UIElement { RenderTransform: { } transform } ui
            && !transform.Value.IsIdentity && node.GetValue(PlacedProperty) is not true
            && VisualTreeHelper.GetParent(node) is Visual parent)
        {
            var slot = new Rect((Point)VisualTreeHelper.GetOffset(node), ui.RenderSize);
            bounds.Union(ReferenceEquals(parent, root) ? slot : parent.TransformToAncestor(root).TransformBounds(slot));
            return;
        }
        if (node is TextBlock)
        {
            Add(root, node, VisualTreeHelper.GetContentBounds(node), ref bounds);
            return;
        }
        if (node is UIElement drawn && !IsContainer(node))
        {
            // Boîte fixe + tracé (graduations, halo qui débordent) : ce qui change avec la valeur reste dans la boîte.
            var box = new Rect(drawn.RenderSize);
            var ink = VisualTreeHelper.GetContentBounds(node);
            if (!ink.IsEmpty) box.Union(ink);
            Add(root, node, box, ref bounds);
            return;
        }
        if (!IsInvisibleBackground(node))
            Add(root, node, VisualTreeHelper.GetContentBounds(node), ref bounds);
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            if (VisualTreeHelper.GetChild(node, i) is Visual child)
                AddContent(root, child, ref bounds);
    }

    private static void Add(Visual root, Visual node, Rect local, ref Rect bounds)
    {
        if (local.IsEmpty || local.Width <= 0 || local.Height <= 0) return;
        bounds.Union(ReferenceEquals(node, root) ? local : node.TransformToAncestor(root).TransformBounds(local));
    }

    /// <summary>Élément qui ne fait que contenir d'autres éléments (son contenu est examiné à part).</summary>
    internal static bool IsContainer(Visual node)
        => node is Panel or Decorator or ContentPresenter or ItemsPresenter
            // Contrôle avec modèle (bouton, liste…) ; sans enfant, il dessine lui-même (jauge) : c'est un dessin.
            || node is System.Windows.Controls.Control && VisualTreeHelper.GetChildrenCount(node) > 0
            || node is not UIElement; // visuels internes (Viewbox…)

    /// <summary>Panneau ou bordure qui ne dessine qu'un fond transparent (posé pour capter la souris).</summary>
    private static bool IsInvisibleBackground(Visual node) => node switch
    {
        Panel p => IsClear(p.Background),
        Border b => IsClear(b.Background) && (IsClear(b.BorderBrush) || b.BorderThickness == default),
        System.Windows.Controls.Control c => IsClear(c.Background) && (IsClear(c.BorderBrush) || c.BorderThickness == default),
        _ => false
    };

    /// <summary>Fond invisible ou presque (bulles désactivées ou à 0-1 %) : il ne compte pas dans le cadre de l'élément.</summary>
    private static bool IsClear(Brush? brush)
        => brush is null || brush.Opacity <= 0.01 || brush is SolidColorBrush { Color.A: <= 3 };

    /// <summary>Tous les éléments déplaçables sous <paramref name="root"/> (arbre visuel, sans entrer dans un élément déplaçable).</summary>
    public static List<FrameworkElement> FindAll(DependencyObject root)
    {
        var found = new List<FrameworkElement>();
        Walk(root, found);
        return found;
    }

    private static void Walk(DependencyObject node, List<FrameworkElement> found)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            if (child is FrameworkElement fe && GetKey(fe) is not null)
                found.Add(fe);
            Walk(child, found);
        }
    }

    /// <summary>
    /// Ajoute au menu un sous-menu « Éléments masqués » : un item par clé masquée, cliquer le réaffiche.
    /// Mis à jour à chaque ouverture du menu, grisé quand il n'y en a aucun.
    /// </summary>
    public static void AddHiddenMenu(ContextMenu menu, Func<IEnumerable<string>> hiddenKeys, Action<string> show)
    {
        var root = new MenuItem { Header = "Éléments masqués", IsEnabled = false };
        menu.Opened += (_, _) =>
        {
            root.Items.Clear();
            foreach (var key in hiddenKeys())
            {
                var item = new MenuItem { Header = LabelFor(key) };
                var k = key;
                item.Click += (_, _) => show(k);
                root.Items.Add(item);
            }
            root.IsEnabled = root.Items.Count > 0;
        };
        menu.Items.Add(root);
    }

    /// <summary>
    /// Applique la position (<paramref name="layout"/>) et le style de l'élément (<paramref name="look"/> : taille, masquage, dégradé d'accent,
    /// forme de jauge, lus dans <c>ElementStyles</c> par <see cref="StyleAdapters.ElementLookOf"/>).
    /// </summary>
    public static void Apply(FrameworkElement element, ElementLayout? layout, StyleAdapters.ElementLook look)
    {
        var x = layout?.X ?? 0;
        var y = layout?.Y ?? 0;
        element.RenderTransformOrigin = new Point(0.5, 0.5);
        element.RenderTransform = IsDefault(layout, look)
            ? Transform.Identity
            : new TransformGroup
            {
                Children =
                {
                    new ScaleTransform(look.Scale, look.Scale),
                    new TranslateTransform(x, y)
                }
            };
        element.Opacity = look.Hidden ? 0 : 1;
        element.IsHitTestVisible = !look.Hidden;
        ThemeService.ApplyAccent(element.Resources, look.AccentStart, look.AccentEnd);
        // Style propre à l'élément (jauge, courbe, polices, couleurs, zones, animations) : ressources locales lues par ce qu'il contient.
        ThemeService.ApplyElementStyle(element.Resources, look.Theme, look.Own);
        ApplyGaugeSweep(element, look.GaugeSweep);
    }

    /// <summary>Valeur d'origine de SweepAngle d'une jauge (locale ou absente), gardée pour revenir à la forme d'origine.</summary>
    private static readonly DependencyProperty OriginalSweepProperty = DependencyProperty.RegisterAttached(
        "OriginalSweep", typeof(object), typeof(Movable), new PropertyMetadata(null));

    /// <summary>Forme choisie pour les jauges circulaires de l'élément ; null = forme d'origine (XAML ou style).</summary>
    private static void ApplyGaugeSweep(DependencyObject node, double? sweep)
    {
        if (node is RadialGauge gauge)
        {
            if (gauge.GetValue(OriginalSweepProperty) is null)
                gauge.SetValue(OriginalSweepProperty, gauge.ReadLocalValue(RadialGauge.SweepAngleProperty));
            if (sweep is { } s) gauge.SweepAngle = s;
            else if (gauge.GetValue(OriginalSweepProperty) is double original) gauge.SweepAngle = original;
            else gauge.ClearValue(RadialGauge.SweepAngleProperty);
        }
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            ApplyGaugeSweep(VisualTreeHelper.GetChild(node, i), sweep);
    }
}
