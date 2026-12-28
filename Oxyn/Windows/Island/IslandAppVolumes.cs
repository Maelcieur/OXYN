using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Oxyn.Controls;
using Oxyn.Services;
using VerticalAlignment = System.Windows.VerticalAlignment;

namespace Oxyn;

/// <summary>
/// Volume par application propre à l'île : une réglette par application, comme le volume général, avec l'icône de l'application à gauche
/// (clic : couper ou rétablir). Le module « Volume par application » du bureau n'est pas concerné.
/// </summary>
internal sealed class IslandAppVolumes : StackPanel
{
    /// <summary>Une application affichée ; ses valeurs changent sans recréer la réglette (un glissé en cours continue).</summary>
    private sealed class Row
    {
        public required AudioSessionInfo Info;
        public required FrameworkElement Card;
        public required Action Refresh;
        public DateTime TouchedAt;
    }

    private readonly IIslandHost _host;
    private readonly List<Row> _rows = new();
    private readonly TextBlock _empty = IslandUi.Label("Aucune application n'utilise le son.", 12, sub: true);

    public IslandAppVolumes(IIslandHost host)
    {
        _host = host;
        _empty.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
        _empty.Margin = new Thickness(0, 11, 0, 11);
        Update(host.AudioApps);
    }

    public void Update(IReadOnlyList<AudioSessionInfo> apps)
    {
        var rows = apps.Select(app =>
        {
            // Même application, même icône : la réglette est gardée.
            if (_rows.FirstOrDefault(r => r.Info.ProcessId == app.ProcessId) is not { } row || Look(row.Info) != Look(app)) return Build(app);
            // Lecture commencée avant le dernier réglage : elle ramènerait la réglette en arrière un instant.
            if (DateTime.UtcNow - row.TouchedAt > TimeSpan.FromSeconds(1)) row.Info = app;
            row.Refresh();
            return row;
        }).ToList();
        if (Children.Count > 0 && rows.SequenceEqual(_rows)) return;
        _rows.Clear();
        _rows.AddRange(rows);
        Children.Clear();
        foreach (var row in rows)
        {
            row.Card.Margin = new Thickness(0, Children.Count == 0 ? 0 : IslandBoard.Gap, 0, 0);
            Children.Add(row.Card);
        }
        if (rows.Count == 0) Children.Add(_empty);
    }

    private static (string, ImageSource?, string?, string?) Look(AudioSessionInfo app) => (app.DisplayName, app.Icon, app.CustomIcon, app.CustomIconColor);

    private Row Build(AudioSessionInfo app)
    {
        Row row = null!;
        var icon = Icon(app);
        var refreshers = new List<Action>();
        var card = IslandWindow.Bar(icon, $"{app.DisplayName} : couper ou rétablir le son", () => Change(row.Info with { Muted = !row.Info.Muted }, i => _host.SetAppMuted(i.ProcessId, i.Muted)),
            v => Change(row.Info with { VolumePercent = v }, i => _host.SetAppVolume(i.ProcessId, i.VolumePercent)),
            () => row?.Info.VolumePercent ?? app.VolumePercent, () => icon.Opacity = (row?.Info ?? app).Muted ? 0.35 : 1, refreshers, app.DisplayName, _host.Config.DynamicIsland.BarStyle);
        return row = new Row { Info = app, Card = card, Refresh = () => { foreach (var refresh in refreshers) refresh(); } };

        void Change(AudioSessionInfo info, Action<AudioSessionInfo> apply)
        {
            (row.Info, row.TouchedAt) = (info, DateTime.UtcNow);
            apply(info);
            row.Refresh();
        }
    }

    /// <summary>Icône choisie par l'utilisateur, sinon le logo de l'application, sinon une icône générique.</summary>
    private static FrameworkElement Icon(AudioSessionInfo app)
    {
        const double size = 20;
        if (app.HasCustomIcon)
            return new CustomIconView { Icon = app.CustomIcon, IconColor = app.CustomIconColor, Size = size, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        if (app.Icon is null) return IslandUi.Glyph("\uE71D", 16);
        var image = new System.Windows.Controls.Image { Source = app.Icon, Width = size, Height = size, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        return image;
    }
}
