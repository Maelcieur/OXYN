using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Interop;
using Oxyn.Controls;
using Oxyn.Infrastructure;
using Oxyn.Interop;
using Oxyn.Models;
using Oxyn.Services;
using Oxyn.Widgets;
using HorizontalAlignment = System.Windows.HorizontalAlignment;

namespace Oxyn;

// Apparence des widgets propre à l'île : indépendante du bureau et de la Switch dès la première modification ; aperçu pour Personnaliser.
public sealed partial class WidgetManager
{
    /// <summary>Widgets qui ont des réglages dans <see cref="ExtraWidgetSettings"/>.</summary>
    private static readonly HashSet<string> WidgetsWithExtras = new() { "clock", "calendar", "weather", "airquality", "moon", "sun", "network", "temperatures" };

    /// <summary>Module de chaque contenu construit pour l'île (ou son aperçu).</summary>
    private readonly ConditionalWeakTable<UIElement, string> _islandContents = new();

    /// <summary>Copie du bureau montrée dans Personnaliser ; enregistrée seulement si elle est modifiée.</summary>
    private (string Id, IslandLook Look)? _islandDraft;
    private Window? _islandPreviewWindow;
    private ModuleCard? _islandPreviewCard;

    /// <summary>L'aperçu d'un widget de l'île vient de s'afficher ou de changer de taille.</summary>
    public event Action? IslandPreviewChanged;

    private Dictionary<string, IslandLook> IslandLooks => _config.DynamicIsland.Looks;

    public bool HasIslandLook(string id) => IslandLooks.ContainsKey(id);

    /// <summary>Apparence du widget dans l'île, prête à être modifiée : la sienne, sinon une copie de celle du bureau.</summary>
    public IslandLook EditIslandLook(string id)
    {
        if (IslandLooks.TryGetValue(id, out var own))
        {
            TakePlayerLayout(id, own);
            return own;
        }
        if (_islandDraft is { } draft && draft.Id == id) return draft.Look;
        var look = new IslandLook
        {
            Appearance = GetAppearance(id).Clone(),
            Extra = WidgetsWithExtras.Contains(id) ? SettingsCopier.Clone(_config.WidgetExtras) : null,
            Bars = id == "sensorbars" ? SettingsCopier.Clone(_config.SensorBars) : null
        };
        look.Appearance.FollowDesktop = false;
        look.Appearance.AutoSize = true; // l'île a sa propre taille pour chaque widget
        look.Appearance.ContentScale = 1;
        if (id == "media" && _config.DynamicIsland.PlayerLayout is var layout && layout != IslandSettings.SameAsWidget) look.Appearance.MediaLayout = layout;
        _islandDraft = (id, look);
        return look;
    }

    /// <summary>Première modification : le widget de l'île se détache de celui du bureau.</summary>
    public void KeepIslandLook(string id, IslandLook look)
    {
        if (IslandLooks.ContainsKey(id)) return;
        IslandLooks[id] = look;
        _islandDraft = null;
        if (id == "media") _config.DynamicIsland.PlayerLayout = IslandSettings.SameAsWidget; // déjà reprise dans la copie, peut-être modifiée depuis
    }

    /// <summary>Le lecteur a son apparence : sa disposition s'y règle, « Lecteur de musique » ne la remplace plus.</summary>
    private void TakePlayerLayout(string id, IslandLook look)
    {
        var settings = _config.DynamicIsland;
        if (id != "media" || settings.PlayerLayout == IslandSettings.SameAsWidget) return;
        look.Appearance.MediaLayout = settings.PlayerLayout;
        settings.PlayerLayout = IslandSettings.SameAsWidget;
    }

    /// <summary>Le widget de l'île redevient identique à celui du bureau.</summary>
    public void ResetIslandLook(string id)
    {
        IslandLooks.Remove(id);
        ForgetIslandDraft();
        _configStore.RequestSave();
        RefreshIslandLooks();
    }

    /// <summary>Oublie la copie non modifiée : la prochaine repart du bureau tel qu'il est.</summary>
    public void ForgetIslandDraft() => _islandDraft = null;

    /// <summary>Applique en direct l'apparence d'un widget, dans l'île et dans l'aperçu, sans reconstruire les pages.</summary>
    public void ApplyIslandLook(string id)
    {
        var cards = (_island?.BuiltCards ?? Enumerable.Empty<ModuleCard>()).Append(_islandPreviewCard).OfType<ModuleCard>().Where(c => c.ModuleId == id).ToList();
        foreach (var card in cards) StyleIslandCard(card);
        RefreshExtraWidgets();
        OnDesignsChanged();
    }

    private IslandLook? IslandLookOf(string id, bool preview) => preview ? EditIslandLook(id) : IslandLooks.GetValueOrDefault(id);

    private bool IsIslandPreview(UIElement content) => _islandPreviewCard is { } card && ReferenceEquals(card.ModuleContent, content);

    /// <summary>Réglages propres d'un contenu : ceux de l'île s'il y est et qu'il en a, sinon ceux du bureau et de la Switch.</summary>
    private ExtraWidgetSettings ExtrasOf(UIElement content)
        => _islandContents.TryGetValue(content, out var id) && IslandLookOf(id, IsIslandPreview(content))?.Extra is { } own ? own : _config.WidgetExtras;

    private SensorBarsSettings BarsOf(UIElement content)
        => _islandContents.TryGetValue(content, out var id) && IslandLookOf(id, IsIslandPreview(content))?.Bars is { } own ? own : _config.SensorBars;

    private ModuleCard? BuildIslandCard(string id)
    {
        if (!IslandCatalog.AcceptsWidget(id) || !_registry.TryGetValue(id, out var entry)) return null;
        try
        {
            var content = entry.Build();
            _islandContents.Add(content, id);
            var card = new ModuleCard(id, content, _config);
            return card;
        }
        catch (Exception ex)
        {
            Log.Error($"Création du module « {id} » pour l'île impossible", ex);
            return null;
        }
    }

    private void StyleIslandCard(ModuleCard card)
    {
        var (id, settings) = (card.ModuleId, _config.DynamicIsland);
        var own = IslandLookOf(id, ReferenceEquals(card, _islandPreviewCard));
        var look = own?.Appearance;
        if (look is null)
        {
            // Copie de l'apparence du bureau : l'île l'adapte (taille naturelle) sans toucher au module d'origine.
            look = GetAppearance(id).Clone();
            look.AutoSize = true;
            look.ContentScale = 1;
        }
        if (id == "media" && settings.PlayerLayout != IslandSettings.SameAsWidget && look.MediaLayout != settings.PlayerLayout)
        {
            if (own is not null) look = look.Clone();
            look.MediaLayout = settings.PlayerLayout;
        }
        ApplyModuleSettings(card.ModuleContent, look);
        card.ApplyAppearance(look);
        if (!(own?.Frame ?? settings.WidgetFrames)) card.RemoveFrame();
        else if (id == "media") card.SetMediaArtwork(_lastArtwork);
    }

    // ---------- Aperçu (page Personnaliser) ----------

    /// <summary>Carte de l'aperçu, construite à part : elle existe même si le widget n'est dans aucune page ou si l'île est désactivée.</summary>
    public ModuleCard? IslandPreviewCard(string id) => _islandPreviewCard is { } card && card.ModuleId == id ? card : null;

    /// <summary>Prépare l'aperçu d'un widget de l'île ; null le ferme.</summary>
    public void ShowIslandPreview(string? id)
    {
        if (id is not null && _islandPreviewCard?.ModuleId == id)
        {
            ApplyIslandLook(id);
            return;
        }
        var had = _islandPreviewWindow is not null;
        _islandPreviewWindow?.Close();
        (_islandPreviewWindow, _islandPreviewCard) = (null, null);
        if (id is null || BuildIslandCard(id) is not { } card)
        {
            if (had && !_disposed) UpdateSensorDemand();
            return;
        }
        _islandPreviewCard = card;
        StyleIslandCard(card);
        // Fenêtre hors de l'écran : la carte est réellement mise en page et animée, et Personnaliser en montre l'image.
        var host = new System.Windows.Controls.Grid { Children = { card } };
        IslandWindow.FillColors(host.Resources, _config.DynamicIsland);
        card.HorizontalAlignment = HorizontalAlignment.Left;
        card.VerticalAlignment = VerticalAlignment.Top;
        var window = _islandPreviewWindow = new Window
        {
            Title = "OXYN", Content = host, WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = System.Windows.Media.Brushes.Transparent, ShowInTaskbar = false,
            ShowActivated = false, Focusable = false, IsHitTestVisible = false, ResizeMode = ResizeMode.NoResize, SizeToContent = SizeToContent.WidthAndHeight,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -30000, Top = -30000
        };
        window.SourceInitialized += (_, _) =>
        {
            const int exStyle = -20;
            const long toolWindow = 0x80, noActivate = 0x08000000;
            var handle = new WindowInteropHelper(window).Handle;
            NativeMethods.SetWindowLongPtr(handle, exStyle, NativeMethods.GetWindowLongPtr(handle, exStyle) | (nint)(toolWindow | noActivate)); // absente d'Alt+Tab
        };
        card.Loaded += (_, _) => IslandPreviewChanged?.Invoke();
        card.SizeChanged += (_, _) => IslandPreviewChanged?.Invoke();
        window.Show();
        FeedIslandCards(new[] { card.ModuleContent });
    }

    /// <summary>Dernières valeurs connues envoyées aux widgets qui viennent d'apparaître.</summary>
    private void FeedIslandCards(IEnumerable<UIElement> contents)
    {
        UpdateSensorDemand();
        foreach (var media in contents.OfType<MediaWidgetContent>())
        {
            if (_media.Current is { } current) media.Update(current);
            media.SetTimeline(_media.Timeline);
        }
        PrefillIslandLists(contents);
        RefreshAll();
        PushDesigns();
    }
}
