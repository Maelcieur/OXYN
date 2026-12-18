using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Oxyn.Infrastructure;
using WpfImage = System.Windows.Controls.Image;

namespace Oxyn.ConsoleMode;

// Interface TV : étagère (onglets, jaquettes, disposition), détail du jeu sélectionné, zones de focus, aide, fiche complète.
public partial class ConsoleWindow
{
    private string PlatformLabel(ConsoleGame g)
    {
        var p = _library.PlatformOf(g);
        return string.IsNullOrWhiteSpace(p) ? "PC" : p;
    }

    private void BuildTabs()
    {
        var platforms = _all.Select(PlatformLabel).Distinct(StringComparer.CurrentCultureIgnoreCase)
            .OrderBy(p => p == "PC" ? "" : p, StringComparer.CurrentCultureIgnoreCase).ToList();
        var old = _tab < _tabs.Count ? _tabs[_tab] : null;
        _tabs.Clear();
        if (platforms.Count <= 1) _tabs.Add("Jeux");
        else { _tabs.Add("Tous"); _tabs.AddRange(platforms); }
        _tab = Math.Max(0, _tabs.IndexOf(old ?? ""));
    }

    private void RenderTabs()
    {
        TabsPanel.Children.Clear();
        var focused = _zone == Zone.Tabs;
        for (var i = 0; i < _tabs.Count; i++)
        {
            var idx = i;
            var on = i == _tab;
            var text = new TextBlock
            {
                Text = _tabs[i], FontSize = 36, FontWeight = FontWeights.SemiBold,
                Foreground = on ? TextBrush : SubBrush,
            };
            var line = new Border { Height = 4, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 8, 0, 0), Background = on ? new SolidColorBrush(Accent) : Brushes.Transparent };
            var inner = new StackPanel();
            inner.Children.Add(text);
            inner.Children.Add(line);
            var host = new Border
            {
                Child = inner, Padding = new Thickness(18, 6, 18, 6), Margin = new Thickness(0, 0, 18, 0), CornerRadius = new CornerRadius(10),
                Cursor = System.Windows.Input.Cursors.Hand,
                Background = focused && on ? new SolidColorBrush(_theme.WithAlpha(Accent, 0x40)) : Brushes.Transparent,
                BorderBrush = focused && on ? new SolidColorBrush(Accent) : Brushes.Transparent, BorderThickness = new Thickness(2),
            };
            host.MouseLeftButtonUp += (_, _) => SetTab(idx);
            TabsPanel.Children.Add(host);
        }
    }

    private void SetTab(int index)
    {
        if (_tabs.Count == 0) return;
        _tab = ((index % _tabs.Count) + _tabs.Count) % _tabs.Count;
        Feedback(UiSound.Tab);
        BuildView(null);
    }

    private void BuildView(string? keepId)
    {
        var label = _tabs.Count > _tab ? _tabs[_tab] : "Jeux";
        _view = _tabs.Count <= 1 || label == "Tous" ? _all.ToList() : _all.Where(g => PlatformLabel(g) == label).ToList();
        if (_covers3D)
        {
            // Rangement façon bibliothèque : du plus grand boîtier au plus petit, groupés par plateforme, puis par titre.
            _view = _view
                .Select(g => (Game: g, Case: CaseStyle.For(_library.PlatformOf(g))))
                .OrderByDescending(x => x.Case.HeightMm).ThenByDescending(x => x.Case.WidthMm).ThenByDescending(x => x.Case.DepthMm)
                .ThenBy(x => x.Case.Label, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(x => x.Game.Title, StringComparer.CurrentCultureIgnoreCase)
                .Select(x => x.Game).ToList();
        }
        _sel = keepId == null ? 0 : Math.Max(0, _view.FindIndex(g => g.Id == keepId));
        RenderTabs();
        BuildTiles();
        EmptyText.Visibility = _all.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Layout(false);
        UpdateSelection(false);
        UpdateFocus();
    }

    // Tuiles « virtualisées » : toutes les tuiles existent (position, taille, clic), mais leur CONTENU (jaquette, boîtier 3D)
    // n'est créé que pour celles qui sont à l'écran, dans l'ordre de leur distance à la sélection, et rendu quand elles
    // s'éloignent. Les images sont décodées en tâche de fond (cache LRU de ConsoleImages).
    private int _tilesGen;
    private bool _realizeRunning, _realizeAgain;
    private readonly List<CaseStyle?> _styles = new();     // boîtier de chaque tuile (3D) ; null pour les tuiles plates
    private readonly List<bool> _realized = new();
    private double[] _slotLeft = Array.Empty<double>(), _slotRight = Array.Empty<double>();   // emprise visible finale de chaque tuile

    private void BuildTiles()
    {
        Shelf.Children.Clear();
        _tiles.Clear();
        _boxes.Clear();
        _styles.Clear();
        _realized.Clear();
        _tilesGen++;
        _realizeRunning = false;
        _layoutDone = false;
        for (var i = 0; i <= _view.Count; i++)
        {
            var idx = i;
            _realized.Add(false);
            if (_covers3D && i < _view.Count)
            {
                // Étagère 3D : boîtier rangé (tranche) ou sorti (jaquette), dans une vue de taille fixe, créé à l'approche.
                var holder = new Border { Width = GameBox.ViewW, Height = GameBox.ViewH, Cursor = System.Windows.Input.Cursors.Hand, Background = Brushes.Transparent };
                holder.MouseLeftButtonUp += (_, _) =>
                {
                    if (_playing) return;
                    SetZone(Zone.Shelf);
                    if (idx == _sel) Activate_(); else Select(idx);
                };
                Canvas.SetLeft(holder, 2000);
                Shelf.Children.Add(holder);
                _tiles.Add(holder);
                _boxes.Add(null);
                _styles.Add(CaseStyle.For(_library.PlatformOf(_view[i])));
                continue;
            }
            _boxes.Add(null);
            _styles.Add(null);
            var tile = new Border
            {
                Width = NormW, Height = NormH, CornerRadius = new CornerRadius(_theme.Corner), ClipToBounds = true,
                Background = _theme.Brush(_theme.Panel),
                BorderThickness = new Thickness(3), BorderBrush = Brushes.Transparent, Cursor = System.Windows.Input.Cursors.Hand,
            };
            if (i >= _view.Count)
            {
                var sp = new StackPanel { VerticalAlignment = System.Windows.VerticalAlignment.Center };
                sp.Children.Add(new TextBlock { Text = "\uE7E8", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 64, Foreground = new SolidColorBrush(Accent), HorizontalAlignment = System.Windows.HorizontalAlignment.Center });
                sp.Children.Add(new TextBlock { Text = "Retour au PC", Foreground = TextBrush, FontSize = 26, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 16, 0, 0), HorizontalAlignment = System.Windows.HorizontalAlignment.Center });
                tile.Child = new Grid { Children = { sp } };
                _realized[i] = true;
            }
            tile.MouseLeftButtonUp += (_, _) =>
            {
                if (_playing) return;
                SetZone(Zone.Shelf);
                if (idx == _sel) Activate_(); else Select(idx);
            };
            Canvas.SetLeft(tile, 2000);
            Shelf.Children.Add(tile);
            _tiles.Add(tile);
        }
        _slotLeft = new double[_tiles.Count];
        _slotRight = new double[_tiles.Count];
    }

    /// <summary>Contenu d'une tuile plate : jaquette (ou titre à défaut) et badge de plateforme.</summary>
    private Grid BuildFlatContent(ConsoleGame g, BitmapImage? bmp)
    {
        var grid = new Grid();
        if (bmp != null) grid.Children.Add(new WpfImage { Source = bmp, Stretch = Stretch.UniformToFill });
        else grid.Children.Add(new TextBlock
        {
            Text = g.Title, Foreground = TextBrush, FontSize = 26, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(16), VerticalAlignment = System.Windows.VerticalAlignment.Center, TextAlignment = TextAlignment.Center,
        });
        var plat = _library.PlatformOf(g);
        if (!string.IsNullOrWhiteSpace(plat))
            grid.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0xD0, 0x07, 0x09, 0x0E)), CornerRadius = new CornerRadius(5),
                Padding = new Thickness(9, 2, 9, 2), Margin = new Thickness(10), HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
                VerticalAlignment = System.Windows.VerticalAlignment.Bottom,
                Child = new TextBlock { Text = plat, Foreground = Brushes.White, FontSize = 17, FontWeight = FontWeights.SemiBold },
            });
        return grid;
    }

    /// <summary>Tuiles à l'écran (marge comprise), les plus proches de la sélection d'abord.</summary>
    private List<int> VisibleTiles(double margin)
    {
        var list = new List<int>();
        for (var i = 0; i < _tiles.Count && i < _slotLeft.Length; i++)
            if (_slotRight[i] > -margin && _slotLeft[i] < 1920 + margin) list.Add(i);
        list.Sort((a, b) => Math.Abs(a - _sel).CompareTo(Math.Abs(b - _sel)));
        return list;
    }

    /// <summary>Crée le contenu des tuiles visibles et libère celui des tuiles lointaines (appelé après chaque disposition).</summary>
    private void RealizeVisible()
    {
        if (_tiles.Count == 0) return;
        // Libération : bien hors de l'écran (grande marge, pour ne pas recréer en va-et-vient).
        var keep = new HashSet<int>(VisibleTiles(1400));
        for (var i = 0; i < _view.Count && i < _tiles.Count; i++)
        {
            if (!_realized[i] || keep.Contains(i)) continue;
            if (_tiles[i] is Border b) b.Child = null;
            _boxes[i] = null;
            _realized[i] = false;
        }
        if (_realizeRunning) { _realizeAgain = true; return; }
        RealizeLoopAsync(_tilesGen).Forget("affichage des jaquettes");
    }

    private async Task RealizeLoopAsync(int gen)
    {
        _realizeRunning = true;
        try
        {
            do
            {
                _realizeAgain = false;
                var made = 0;
                foreach (var i in VisibleTiles(300))
                {
                    if (gen != _tilesGen || _closed) return;
                    if (i >= _view.Count || _realized[i]) continue;
                    await RealizeOneAsync(i, gen);
                    // Les boîtiers 3D sont lourds : l'interface respire entre deux créations.
                    if (++made % 3 == 0) await Dispatcher.Yield(DispatcherPriority.Background);
                }
            } while (_realizeAgain && gen == _tilesGen && !_closed);
        }
        catch (Exception ex)
        {
            Log.WarnOnce("console-realize", "Mode console : création des jaquettes", ex);
        }
        finally
        {
            if (gen == _tilesGen) _realizeRunning = false;
        }
    }

    private async Task RealizeOneAsync(int i, int gen)
    {
        var g = _view[i];
        var width = _covers3D ? 900 : 400;
        var bmp = ConsoleImages.TryGet(g.CoverPath, width) ?? await ConsoleImages.LoadAsync(g.CoverPath, width);
        if (gen != _tilesGen || i >= _tiles.Count || _realized[i]) return;
        if (_covers3D)
        {
            var box = new GameBox(g, _library.PlatformOf(g), bmp);
            if (_tiles[i] is Border holder) holder.Child = box.View;
            _boxes[i] = box;
            box.SetPicked(i == _sel, false);
        }
        else if (_tiles[i] is Border tile) tile.Child = BuildFlatContent(g, bmp);
        _realized[i] = true;
        UpdateTileFocus();
    }

    private static double TileLeft(int i, int sel) =>
        i < sel ? ShelfLeft - (sel - i) * Step : i == sel ? ShelfLeft : ShelfLeft + SelW + 30 + (i - sel - 1) * Step;

    private void Layout(bool animate)
    {
        var anim = animate && _layoutDone;
        if (_covers3D)
        {
            Layout3D(anim);
            _layoutDone = true;
            UpdateTileFocus();
            RealizeVisible();
            return;
        }
        for (var i = 0; i < _tiles.Count; i++)
        {
            var t = _tiles[i];
            var on = i == _sel;
            double w = on ? SelW : NormW, h = on ? SelH : NormH;
            Set(t, Canvas.LeftProperty, TileLeft(i, _sel), anim);
            Set(t, Canvas.TopProperty, (ShelfH - h) / 2, anim);
            Set(t, WidthProperty, w, anim);
            Set(t, HeightProperty, h, anim);
            Set(t, OpacityProperty, on ? 1 : 0.72, anim);
            Panel.SetZIndex(t, on ? 10 : 0);
            _slotLeft[i] = TileLeft(i, _sel);
            _slotRight[i] = _slotLeft[i] + w;
        }
        _layoutDone = true;
        UpdateTileFocus();
        RealizeVisible();
    }

    /// <summary>
    /// Étagère 3D : le jeu choisi est sorti (jaquette visible) à gauche, les autres sont rangés tranche contre tranche
    /// de part et d'autre, posés sur la même ligne, comme dans une bibliothèque.
    /// </summary>
    private void Layout3D(bool anim)
    {
        const double gapPicked = 46, gapSpine = 3;
        double Slot(int i) => _styles[i] is { } style
            ? (i == _sel ? GameBox.PickedWidthOf(style) : GameBox.SpineWidthOf(style))
            : (i == _sel ? SelW : NormW);
        var centers = new double[_tiles.Count];
        centers[_sel] = ShelfLeft + Slot(_sel) / 2;
        var x = ShelfLeft + Slot(_sel) + gapPicked;
        for (var i = _sel + 1; i < _tiles.Count; i++) { centers[i] = x + Slot(i) / 2; x += Slot(i) + gapSpine; }
        x = ShelfLeft - gapPicked;
        for (var i = _sel - 1; i >= 0; i--) { centers[i] = x - Slot(i) / 2; x -= Slot(i) + gapSpine; }
        for (var i = 0; i < _tiles.Count; i++)
        {
            var t = _tiles[i];
            var on = i == _sel;
            _slotLeft[i] = centers[i] - Slot(i) / 2;
            _slotRight[i] = centers[i] + Slot(i) / 2;
            if (_styles[i] != null)
            {
                Set(t, Canvas.LeftProperty, centers[i] - GameBox.ViewW / 2, anim);
                Set(t, Canvas.TopProperty, (ShelfH - GameBox.ViewH) / 2, anim);
                _boxes[i]?.SetPicked(on, anim);
                Panel.SetZIndex(t, on ? 10 : 1);
            }
            else
            {
                // « Retour au PC » reste une carte plate, posée sur la même ligne que les boîtiers.
                double w = on ? SelW : NormW, h = on ? SelH : NormH;
                Set(t, Canvas.LeftProperty, centers[i] - w / 2, anim);
                Set(t, Canvas.TopProperty, (ShelfH - h) / 2 + (on ? -30 : 0), anim);
                Set(t, WidthProperty, w, anim);
                Set(t, HeightProperty, h, anim);
                Set(t, OpacityProperty, on ? 1 : 0.72, anim);
                Panel.SetZIndex(t, on ? 10 : 0);
            }
        }
    }

    /// <summary>Contour lumineux de la jaquette sélectionnée : fort si la zone des jaquettes a le focus, discret sinon.</summary>
    private void UpdateTileFocus()
    {
        for (var i = 0; i < _tiles.Count; i++)
        {
            var t = _tiles[i];
            var on = i == _sel;
            var strong = on && _zone == Zone.Shelf;
            if (i < _styles.Count && _styles[i] != null)
            {
                // Boîtier 3D : halo autour de sa silhouette seulement (aucun effet sur une tuile encore vide).
                t.Effect = on && _boxes[i] != null ? new DropShadowEffect { Color = Accent, BlurRadius = strong ? 50 : 26, ShadowDepth = 0, Opacity = strong ? 0.9 : 0.45 } : null;
                continue;
            }
            t.BorderBrush = strong ? new SolidColorBrush(Accent) : on ? new SolidColorBrush(Soft(0x80)) : Brushes.Transparent;
            t.Effect = strong ? new DropShadowEffect { Color = Accent, BlurRadius = 45, ShadowDepth = 0, Opacity = 0.85 } : null;
        }
    }

    private static void Set(UIElement el, DependencyProperty p, double to, bool animate)
    {
        if (animate)
            el.BeginAnimation(p, new DoubleAnimation(to, TimeSpan.FromMilliseconds(320)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        else
        {
            el.BeginAnimation(p, null);
            el.SetValue(p, to);
        }
    }

    // ---------- Sélection et détail ----------

    private bool IsReturnSelected => _sel >= _view.Count;

    private void Select(int index)
    {
        if (_choice != null || _import != null) return;
        index = Math.Clamp(index, 0, _view.Count);
        if (index == _sel) return;
        if (_exitArmed) DisarmExit();
        _sel = index;
        Feedback(_theme.Glitch ? UiSound.Glitch : UiSound.Move);
        Layout(true);
        UpdateSelection(true);
        UpdateFocus();
    }

    private void Move(int delta) => Select(_sel + delta);

    private void UpdateSelection(bool animate)
    {
        var empty = _all.Count == 0;
        Detail.Visibility = empty && IsReturnSelected ? Visibility.Collapsed : Visibility.Visible;
        if (IsReturnSelected)
        {
            SetHero(null);
            LogoImage.Visibility = Visibility.Collapsed;
            TitleText.Visibility = Visibility.Visible;
            TitleText.Text = "Retour au PC";
            PlatformBadge.Visibility = Visibility.Collapsed;
            DescriptionText.Text = _exitArmed
                ? "Appuie encore sur Ⓐ pour confirmer le retour au PC (Ⓑ pour annuler)."
                : "Quitte le Mode console : la TV s'éteint et les écrans du PC reviennent exactement comme avant.";
            InfoText.Text = "";
            PlayText.Text = _exitArmed ? "Confirmer ?" : "Retour au PC";
            PlayGlyph.Text = "";
            InfoButton.Visibility = Visibility.Collapsed;
            QuitButton.Visibility = Visibility.Collapsed;
        }
        else
        {
            var g = _view[_sel];
            SetHero(g.HeroPath);
            var logo = ConsoleImages.TryGet(g.LogoPath, 800);
            if (logo == null && !string.IsNullOrWhiteSpace(g.LogoPath)) LoadLogoAsync(g).Forget("chargement du logo");
            LogoImage.Source = logo;
            LogoImage.Visibility = logo != null ? Visibility.Visible : Visibility.Collapsed;
            TitleText.Visibility = logo != null ? Visibility.Collapsed : Visibility.Visible;
            TitleText.Text = g.Title;
            var plat = _library.PlatformOf(g);
            PlatformBadge.Visibility = string.IsNullOrWhiteSpace(plat) ? Visibility.Collapsed : Visibility.Visible;
            PlatformText.Text = plat;
            DescriptionText.Text = g.Description;
            InfoText.Text = $"Temps de jeu : {ConsoleFormat.PlayTime(g.ShownPlayTime)}      Dernière session : {ConsoleFormat.LastPlayed(g.LastPlayed, DateTime.Now)}";
            PlayText.Text = IsRunning(g) ? "Reprendre" : "Jouer";
            PlayGlyph.Text = "";
            InfoButton.Visibility = Visibility.Visible;
            QuitButton.Visibility = IsRunning(g) ? Visibility.Visible : Visibility.Collapsed;
            if (!_quitArmed) QuitText.Text = "Quitter";
        }
        if (animate)
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            Detail.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(320)) { EasingFunction = ease });
            DetailShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(16, 0, TimeSpan.FromMilliseconds(320)) { EasingFunction = ease });
            if (_theme.Glitch) GlitchBurst();
        }
    }

    private async Task LoadLogoAsync(ConsoleGame g)
    {
        var logo = await ConsoleImages.LoadAsync(g.LogoPath, 800);
        if (_closed || logo == null || IsReturnSelected || _sel >= _view.Count || _view[_sel].Id != g.Id) return;
        LogoImage.Source = logo;
        LogoImage.Visibility = Visibility.Visible;
        TitleText.Visibility = Visibility.Collapsed;
    }

    private void SetHero(string? path)
    {
        if (path == _heroPath) return;
        _heroPath = path;
        var cached = ConsoleImages.TryGet(path, 1920);
        if (cached != null || string.IsNullOrWhiteSpace(path)) { ApplyHero(cached); return; }
        ApplyHeroAsync(path).Forget("image de fond");
    }

    /// <summary>Fond décodé en tâche de fond : appliqué à l'arrivée si la sélection n'a pas changé entre-temps.</summary>
    private async Task ApplyHeroAsync(string path)
    {
        var bmp = await ConsoleImages.LoadAsync(path, 1920);
        if (_closed || _heroPath != path) return;
        ApplyHero(bmp);
    }

    private void ApplyHero(BitmapImage? bmp)
    {
        var incoming = _heroFlip ? HeroB : HeroA;
        var outgoing = _heroFlip ? HeroA : HeroB;
        var d = TimeSpan.FromMilliseconds(650);
        if (bmp != null)
        {
            incoming.Source = bmp;
            incoming.BeginAnimation(OpacityProperty, new DoubleAnimation(1, d));
            _heroFlip = !_heroFlip;
        }
        outgoing.BeginAnimation(OpacityProperty, new DoubleAnimation(0, d));
    }

    /// <summary>Image du cache (ou décodée tout de suite) : réservé aux écrans affichés d'un coup (chargement, fiche).</summary>
    private static BitmapImage? LoadBitmap(string? path, int decodeWidth) => ConsoleImages.Load(path, decodeWidth);

    // ---------- Focus (zones) ----------

    private void SetZone(Zone zone)
    {
        if (zone == Zone.Tabs && _tabs.Count <= 1 && _all.Count == 0) zone = Zone.Shelf;
        if (zone == Zone.Actions && Detail.Visibility != Visibility.Visible) zone = Zone.Shelf;
        if (_zone != zone) Feedback(UiSound.Move);
        _zone = zone;
        if (zone == Zone.Actions && !VisibleActions().Contains(_action)) _action = 0;
        UpdateFocus();
    }

    private void UpdateFocus()
    {
        RenderTabs();
        UpdateTileFocus();
        StyleButton(PlayButton, PlayScale, _zone == Zone.Actions && _action == 0, primary: true);
        StyleButton(QuitButton, QuitScale, _zone == Zone.Actions && _action == 1, primary: false);
        StyleButton(InfoButton, InfoScale, _zone == Zone.Actions && _action == 2, primary: false);
        RenderHints();
    }

    private void StyleButton(Border b, ScaleTransform scale, bool focused, bool primary)
    {
        b.Background = primary
            ? new SolidColorBrush(focused ? Accent : _theme.WithAlpha(Accent, 0xB0))
            : new SolidColorBrush(focused ? Soft(0x60) : Soft(0x30));
        b.BorderBrush = focused ? TextBrush : Brushes.Transparent;
        b.Effect = focused ? new DropShadowEffect { Color = primary ? Accent : Colors.White, BlurRadius = 40, ShadowDepth = 0, Opacity = 0.6 } : null;
        var to = focused ? 1.06 : 1.0;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
    }

    // ---------- Aide (boutons de la manette) ----------

    private void RenderHints()
    {
        HintsPanel.Children.Clear();
        if (_choice != null)
        {
            AddHint("↕", "Choisir", dpad: true);
            AddHint("A", "Valider");
            AddHint("B", "Annuler");
            return;
        }
        if (_import != null)
        {
            AddHint("↕", "Choisir", dpad: true);
            AddHint("A", "Cocher");
            AddHint("Y", "Tout / rien");
            AddHint("X", "Importer");
            AddHint("B", "Fermer");
            return;
        }
        if (_themeOpen)
        {
            AddHint("↔", "Aperçu", dpad: true);
            AddHint("Y", _covers3D ? "Jaquettes : 3D" : "Jaquettes : plates");
            AddHint("A", "Garder");
            AddHint("B", "Annuler");
            return;
        }
        if (_infoOpen)
        {
            AddHint("A", "Jouer");
            AddHint("B", "Fermer");
            return;
        }
        switch (_zone)
        {
            case Zone.Tabs:
                AddHint("↔", "Plateforme", dpad: true);
                AddHint("A", "Valider");
                AddHint("B", "Retour");
                break;
            case Zone.Shelf:
                AddHint("A", IsReturnSelected ? (_exitArmed ? "Confirmer" : "Retour au PC") : SelectedRunning ? "Reprendre" : "Jouer");
                if (SelectedRunning) AddHint("X", _quitArmed ? "Confirmer" : "Quitter le jeu");
                if (_all.Count == 0) AddHint("Y", "Détecter mes jeux");
                else if (!IsReturnSelected) AddHint("Y", "Infos");
                if (_exitArmed) AddHint("B", "Annuler");
                if (_tabs.Count > 1) AddHint("LB RB", "Plateformes", shoulder: true);
                AddHint("⧉+LT RT", "Volume", shoulder: true);
                AddHint("☰", "Thèmes", dpad: true);
                break;
            case Zone.Actions:
                AddHint("A", _action switch { 1 => _quitArmed ? "Confirmer" : "Quitter le jeu", 2 => "Infos", _ => IsReturnSelected ? (_exitArmed ? "Confirmer" : "Retour au PC") : SelectedRunning ? "Reprendre" : "Jouer" });
                AddHint("B", "Retour");
                break;
        }
    }

    private void AddHint(string button, string label, bool shoulder = false, bool dpad = false)
    {
        var color = button switch
        {
            "A" => Color.FromRgb(0x5C, 0xB8, 0x4A),
            "B" => Color.FromRgb(0xE0, 0x4E, 0x45),
            "X" => Color.FromRgb(0x3A, 0x8E, 0xE6),
            "Y" => Color.FromRgb(0xE8, 0xB9, 0x2E),
            _ => Color.FromRgb(0x5A, 0x63, 0x76),
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(36, 0, 0, 0), VerticalAlignment = System.Windows.VerticalAlignment.Center };
        if (shoulder)
        {
            foreach (var part in button.Split(' '))
                row.Children.Add(new Border
                {
                    Width = 56, Height = 34, CornerRadius = new CornerRadius(9, 9, 6, 6), Margin = new Thickness(0, 0, 6, 0),
                    Background = new SolidColorBrush(Soft(0x30)),
                    BorderBrush = new SolidColorBrush(Soft(0x90)), BorderThickness = new Thickness(2),
                    Child = new TextBlock { Text = part, Foreground = TextBrush, FontSize = 17, FontWeight = FontWeights.Bold, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = System.Windows.VerticalAlignment.Center },
                });
        }
        else
        {
            var g = new Grid { Width = 42, Height = 42 };
            g.Children.Add(new Ellipse
            {
                Fill = dpad ? new SolidColorBrush(Soft(0x30)) : new SolidColorBrush(color),
                Stroke = dpad ? new SolidColorBrush(Soft(0x90)) : null, StrokeThickness = 2,
            });
            g.Children.Add(new TextBlock
            {
                Text = button, Foreground = dpad ? TextBrush : Brushes.White, FontSize = 21, FontWeight = FontWeights.Bold,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = System.Windows.VerticalAlignment.Center,
            });
            row.Children.Add(g);
        }
        row.Children.Add(new TextBlock
        {
            Text = label, Foreground = _theme.Brush(_theme.WithAlpha(_theme.Text, 0xD0)), FontSize = 24,
            Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = System.Windows.VerticalAlignment.Center,
        });
        HintsPanel.Children.Add(row);
    }

    /// <summary>Le jeu sélectionné est-il celui qui tourne (boutons « Reprendre » / « Quitter ») ?</summary>
    private bool SelectedRunning => !IsReturnSelected && _view.Count > _sel && IsRunning(_view[_sel]);

    /// <summary>Boutons visibles sous le jeu : 0 Jouer/Reprendre, 1 Quitter (jeu en cours), 2 Infos.</summary>
    private int[] VisibleActions() => IsReturnSelected ? new[] { 0 } : SelectedRunning ? new[] { 0, 1, 2 } : new[] { 0, 2 };

    private void MoveAction(int delta)
    {
        var list = VisibleActions();
        var i = Math.Max(0, Array.IndexOf(list, _action));
        var before = _action;
        _action = list[Math.Clamp(i + delta, 0, list.Length - 1)];
        if (_action != before) Feedback(UiSound.Move);
        UpdateFocus();
    }

    // ---------- Fiche complète ----------

    private void OpenInfo()
    {
        if (IsReturnSelected || _playing) return;
        var g = _view[_sel];
        InfoCover.Source = LoadBitmap(g.CoverPath, 600);
        InfoTitle.Text = g.Title;
        var plat = PlatformLabel(g);
        InfoMeta.Text = $"{plat}      Temps de jeu : {ConsoleFormat.PlayTime(g.ShownPlayTime)}      Dernière session : {ConsoleFormat.LastPlayed(g.LastPlayed, DateTime.Now)}";
        InfoDescription.Text = string.IsNullOrWhiteSpace(g.Description) ? "Aucune description." : g.Description;
        InfoScroll.ScrollToTop();
        _infoOpen = true;
        Feedback(UiSound.Open);
        InfoPanel.Visibility = Visibility.Visible;
        InfoPanel.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));
        RenderHints();
    }

    private void CloseInfo()
    {
        if (_infoOpen) Feedback(UiSound.Back);
        _infoOpen = false;
        InfoPanel.Visibility = Visibility.Collapsed;
        RenderHints();
    }
}
