using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using Oxyn.Services;

namespace Oxyn;

// Personnaliser, cible « Île » : apparence et options du widget dans l'île seule. Tant que rien n'est modifié, le widget suit le bureau.
public partial class SettingsWindow
{
    /// <summary>Vrai : la page Personnaliser modifie le widget de l'île.</summary>
    private bool _customizeIsland;

    /// <summary>Apparence suivie en ce moment (une seule : celle du widget affiché).</summary>
    private (string Id, IslandLook Look, PropertyChangedEventHandler Handler)? _islandWatch;
    private readonly HashSet<string> _islandPending = new();

    private void InitIslandLook()
    {
        _widgetManager.IslandPreviewChanged += QueuePreviewRefresh;
        // Aperçu fermé dès que la page n'est plus montrée : rien n'est lu pour lui.
        PageCustomize.IsVisibleChanged += (_, _) =>
        {
            if (!_customizeIsland) return;
            if (PageCustomize.IsVisible) ModuleSelector_SelectionChanged(ModuleSelector, null);
            else CloseIslandLook();
        };
        Closed += (_, _) =>
        {
            _widgetManager.IslandPreviewChanged -= QueuePreviewRefresh;
            FlushApply();
            CloseIslandLook();
        };
    }

    /// <summary>Apparence du widget dans l'île, suivie pour appliquer chaque changement en direct.</summary>
    private IslandLook IslandLookOf(string id)
    {
        var look = _widgetManager.EditIslandLook(id);
        if (_islandWatch is { } watch)
        {
            if (watch.Id == id && ReferenceEquals(watch.Look, look)) return look;
            StopIslandWatch();
        }
        PropertyChangedEventHandler handler = (_, _) => OnIslandLookChanged(id, look);
        look.Appearance.PropertyChanged += handler;
        if (look.Extra is { } extra) extra.PropertyChanged += handler;
        if (look.Bars is { } bars) bars.PropertyChanged += handler;
        _islandWatch = (id, look, handler);
        return look;
    }

    private void StopIslandWatch()
    {
        if (_islandWatch is not { } watch) return;
        watch.Look.Appearance.PropertyChanged -= watch.Handler;
        if (watch.Look.Extra is { } extra) extra.PropertyChanged -= watch.Handler;
        if (watch.Look.Bars is { } bars) bars.PropertyChanged -= watch.Handler;
        _islandWatch = null;
    }

    private void CloseIslandLook()
    {
        StopIslandWatch();
        _widgetManager.ShowIslandPreview(null);
        _widgetManager.ForgetIslandDraft();
    }

    private void OnIslandLookChanged(string id, IslandLook look)
    {
        if (!_widgetManager.HasIslandLook(id))
        {
            _widgetManager.KeepIslandLook(id, look);
            UpdateIslandLookControls();
        }
        _islandPending.Add(id);
        QueueApply();
        ScheduleSave();
    }

    /// <summary>Réglages propres au module à modifier : ceux de l'île pour cette cible, sinon ceux du bureau et de la Switch.</summary>
    private ExtraWidgetSettings EditedExtras
        => _customizeIsland && SelectedModule is { } module && IslandLookOf(module.Id).Extra is { } own ? own : _widgetManager.Config.WidgetExtras;

    private SensorBarsSettings EditedBars
        => _customizeIsland && SelectedModule is { } module && IslandLookOf(module.Id).Bars is { } own ? own : _widgetManager.Config.SensorBars;

    /// <summary>Prépare la cible avant de relier l'éditeur : aperçu de l'île ouvert ou fermé, cible retirée pour les widgets que l'île n'accepte pas.</summary>
    private void PrepareIslandTarget()
    {
        var id = SelectedModule?.Id;
        TargetIsland.IsEnabled = id is not null && IslandCatalog.AcceptsWidget(id);
        if (_customizeIsland && !TargetIsland.IsEnabled)
        {
            _customizeIsland = false;
            TargetDesktop.IsChecked = true;
        }
        if (!_customizeIsland) CloseIslandLook();
        else
        {
            if (_islandWatch?.Id != id) CloseIslandLook();
            IslandLookOf(id!);
            if (PageCustomize.IsVisible) _widgetManager.ShowIslandPreview(id);
        }
        TemperatureCard.DataContext = EditedExtras;
        SensorBarsCard.DataContext = EditedBars;
        UpdateIslandLookControls();
    }

    private void UpdateIslandLookControls()
    {
        IslandLookPanel.Visibility = _customizeIsland ? Visibility.Visible : Visibility.Collapsed;
        if (!_customizeIsland || SelectedModule is not { } module) return;
        var own = _widgetManager.HasIslandLook(module.Id);
        IslandFrameCheck.IsChecked = IslandLookOf(module.Id).Frame ?? IslandConfig.WidgetFrames;
        IslandLookText.Text = own ? "Personnalisé pour l'île" : "Identique au bureau : la première modification l'en détache";
        IslandFollowButton.Visibility = own ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Fond, contour, image ou ombre modifiés : ils ne se verraient pas sans le cadre, il est donc affiché.</summary>
    private void ShowIslandFrameFor(string key)
    {
        if (!_customizeIsland || SelectedModule is not { } module) return;
        if (!(key.StartsWith("card.", StringComparison.Ordinal) && !key.StartsWith("card.zones", StringComparison.Ordinal) || key.StartsWith("effect.shadow", StringComparison.Ordinal))) return;
        var look = IslandLookOf(module.Id);
        if (look.Frame ?? IslandConfig.WidgetFrames) return;
        look.Frame = true;
        OnIslandLookChanged(module.Id, look);
        UpdateIslandLookControls();
    }

    private void IslandFrame_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedModule is not { } module) return;
        var look = IslandLookOf(module.Id);
        look.Frame = IslandFrameCheck.IsChecked == true;
        OnIslandLookChanged(module.Id, look);
    }

    private void IslandFollow_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedModule is not { } module) return;
        if (MessageBox.Show(this, "La personnalisation de ce widget pour l'île sera perdue : il redeviendra identique à celui du bureau.\n\nContinuer ?", "OXYN",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        FollowDesktopOnIsland(module.Id);
    }

    private void FollowDesktopOnIsland(string id)
    {
        var image = IslandLookOf(id).Appearance.BackgroundImage;
        _islandPending.Remove(id);
        CloseIslandLook();
        _widgetManager.ResetIslandLook(id);
        if (!string.IsNullOrEmpty(image)) SaveThenDelete(image);
        ModuleSelector_SelectionChanged(ModuleSelector, null); // nouvelle copie du bureau : l'éditeur est relié de nouveau
    }

    /// <summary>Ouvre Personnaliser sur ce widget, cible « Île » (page Île, crayon de l'île).</summary>
    public void ShowIslandModule(string id)
    {
        ShowModule(id);
        if (SelectedModule?.Id == id && TargetIsland.IsEnabled) TargetIsland.IsChecked = true;
    }
}
