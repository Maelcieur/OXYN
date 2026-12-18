using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Oxyn.ConsoleMode;
using Oxyn.Infrastructure;
using Oxyn.Interop;
using Oxyn.Services;
using Oxyn.Services.ConsoleMode;

namespace Oxyn;

// Page Mode console, en sous-sections : Apparence, Jeux, Émulateurs, Triches, TV et son, Manette et lancement (les clés SteamGridDB et CheatSlips et
// l'appairage Google TV sont dans la page Comptes).
public partial class SettingsWindow
{
    private const string SteamGridDbKeyPage = "https://www.steamgriddb.com/profile/preferences/api";

    private sealed record TvChoice(string Id, string Label)
    {
        public override string ToString() => Label;
    }

    private sealed record AudioChoice(string Id, string Label)
    {
        public override string ToString() => Label;
    }

    private readonly ConsoleLibrary _consoleLibrary = new();
    private bool _consoleLoading;
    private bool _consoleBusyRefreshing;

    private ConsoleSettings ConsoleConfig => _widgetManager.Config.Console;

    private void InitConsolePage()
    {
        _consoleLoading = true;
        ConsoleDisableTvCheck.IsChecked = ConsoleConfig.DisableTvWhenIdle;
        ConsoleGridKeyBox.Password = ConsoleConfig.SteamGridDbKey;
        ConsoleCheatSlipsBox.Password = ConsoleConfig.CheatSlipsToken;
        ConsoleHotkeyBox.Display(HotkeyGesture.Parse(ConsoleConfig.EmergencyHotkey));
        InitConsoleAppearance();
        InitConsoleTv();
        InstallConsoleExtras();
        ConsoleHotkeyStatus.Text = _widgetManager.IsConsoleHotkeyActive
            ? "Actif : ce raccourci quitte le mode console, même si l'interface TV ne répond plus."
            : "Ce raccourci est déjà utilisé par une autre application : choisis-en un autre.";
        _consoleLoading = false;
        _widgetManager.ConsoleModeChanged += UpdateConsoleLaunch;
        UpdateConsoleLaunch();
        RefreshConsoleLists();
    }

    private bool _consoleExtrasInstalled;

    /// <summary>
    /// Contrôles ajoutés en code dans des conteneurs existants (le XAML de la page n'est pas touché) : option « Forcer la
    /// sortie audio TV » sous « Désactiver la TV », et bouton « Détecter mes jeux installés » sous « + Ajouter un jeu ».
    /// </summary>
    private void InstallConsoleExtras()
    {
        if (_consoleExtrasInstalled) return;
        _consoleExtrasInstalled = true;
        try
        {
            if (ConsoleDisableTvCheck.Parent is Oxyn.Controls.SettingRow row && row.Parent is Panel rows)
            {
                var check = new CheckBox { IsChecked = ConsoleConfig.KeepTvAudioForced, Margin = new Thickness(0) };
                if (TryFindResource("ToggleSwitch") is Style toggle) check.Style = toggle;
                check.Click += (_, _) =>
                {
                    ConsoleConfig.KeepTvAudioForced = check.IsChecked == true;
                    ScheduleSave();
                };
                var forced = new Oxyn.Controls.SettingRow
                {
                    Label = "Forcer la sortie audio de la TV",
                    Description = "Désactivé : la sortie TV est posée une fois à l'entrée du mode, tu peux passer sur un casque. Activé : elle est remise toutes les 1,5 s. La sortie « communications » (Discord, Teams) n'est jamais modifiée.",
                    Content = check,
                };
                rows.Children.Insert(rows.Children.IndexOf(row) + 1, forced);
            }
            if (ConsoleGamesList.Parent is Panel gamesPanel)
            {
                var detect = new Button { Content = "Détecter mes jeux installés", HorizontalAlignment = System.Windows.HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 8) };
                detect.Click += ConsoleDetectGames_Click;
                gamesPanel.Children.Insert(Math.Min(1, gamesPanel.Children.Count), detect);
            }
        }
        catch (Exception ex)
        {
            Log.Warn("Page Mode console : contrôles ajoutés en code", ex);
        }
    }

    /// <summary>Cherche les jeux Steam, Epic, GOG et Game Pass installés et propose de les ajouter (liste à cocher).</summary>
    private void ConsoleDetectGames_Click(object sender, RoutedEventArgs e) => SafeAsync.Run(() => ConsoleDetectGames_ClickAsync(sender, e), "Paramètres : ConsoleDetectGames_Click");

    private async Task ConsoleDetectGames_ClickAsync(object sender, RoutedEventArgs e)
    {
        var button = sender as Button;
        if (button != null) { button.IsEnabled = false; button.Content = "Recherche en cours…"; }
        try
        {
            var found = await GameDetector.ScanAsync();
            _consoleLibrary.Load();
            var fresh = GameDetector.NewOnly(found, _consoleLibrary.Games);
            if (fresh.Count == 0)
            {
                MessageBox.Show(this, "Aucun nouveau jeu trouvé (Steam, Epic, GOG, Game Pass).", "OXYN", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var chosen = AskGamesToImport(fresh);
            if (chosen.Count == 0) return;
            var added = GameImporter.Import(_consoleLibrary, chosen);
            RefreshConsoleLists();
            if (button != null) button.Content = "Téléchargement des jaquettes…";
            var results = await GameImporter.FetchArtworkAsync(added, ConsoleConfig.SteamGridDbKey);
            GameImporter.ApplyArtwork(_consoleLibrary, results);
            RefreshConsoleLists();
        }
        catch (Exception ex)
        {
            Log.Warn("Détection des jeux installés", ex);
            MessageBox.Show(this, "La détection des jeux a échoué :\n" + ex.Message, "OXYN", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            if (button != null) { button.IsEnabled = true; button.Content = "Détecter mes jeux installés"; }
        }
    }

    /// <summary>Liste à cocher des jeux trouvés (tous cochés au départ) ; renvoie ceux que l'utilisateur garde.</summary>
    private List<DetectedGame> AskGamesToImport(List<DetectedGame> games)
    {
        var boxes = new List<(CheckBox Box, DetectedGame Game)>();
        var list = new StackPanel();
        foreach (var g in games)
        {
            var box = new CheckBox { IsChecked = true, Margin = new Thickness(0, 3, 0, 3), Content = $"{g.Title}   ({(g.Source == "Xbox" ? "Game Pass" : g.Source)})" };
            boxes.Add((box, g));
            list.Children.Add(box);
        }
        var all = new Button { Content = "Tout cocher / décocher", Margin = new Thickness(0, 0, 8, 0) };
        all.Click += (_, _) =>
        {
            var check = boxes.Any(b => b.Box.IsChecked != true);
            foreach (var (box, _) in boxes) box.IsChecked = check;
        };
        var ok = new Button { Content = "Ajouter", IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Annuler", IsCancel = true };
        var panel = new DockPanel { Margin = new Thickness(20) };
        var head = new TextBlock { Text = $"{games.Count} jeu(x) trouvé(s)", FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) };
        DockPanel.SetDock(head, Dock.Top);
        panel.Children.Add(head);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0), Children = { all, ok, cancel } };
        DockPanel.SetDock(buttons, Dock.Bottom);
        panel.Children.Add(buttons);
        panel.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list });
        var dlg = new Window
        {
            Title = "OXYN — Jeux installés", Width = 520, Height = 560, MinHeight = 320,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Owner = this, ShowInTaskbar = false, Content = panel,
            Background = Background, Foreground = Foreground, FontFamily = FontFamily,
        };
        dlg.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Oxyn;component/Themes/SettingsStyles.xaml") });
        ok.Click += (_, _) => dlg.DialogResult = true;
        return dlg.ShowDialog() == true ? boxes.Where(b => b.Box.IsChecked == true).Select(b => b.Game).ToList() : new List<DetectedGame>();
    }

    private void CloseConsolePage() => _widgetManager.ConsoleModeChanged -= UpdateConsoleLaunch;

    /// <summary>Page affichée : relit la bibliothèque (le mode console enregistre les temps de jeu), les écrans et les sorties audio.</summary>
    private void RefreshConsolePage()
    {
        _consoleLibrary.Load();
        RefreshConsoleLists();
        SafeAsync.Run(RefreshConsoleDevicesAsync, "Paramètres : écrans et sorties audio");
    }

    // ---------- Sous-sections ----------

    /// <summary>Onglets de la page Mode console : un seul volet affiché à la fois.</summary>
    private void ConsoleTab_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized || ConsolePaneLaunch is null) return;
        foreach (var (tab, pane, _) in ConsoleTabPanes())
            pane.Visibility = tab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private IEnumerable<(RadioButton Tab, FrameworkElement Pane, string Label)> ConsoleTabPanes() => new (RadioButton, FrameworkElement, string)[]
    {
        (ConsoleTabAppearance, ConsolePaneAppearance, "Apparence"), (ConsoleTabGames, ConsolePaneGames, "Jeux"),
        (ConsoleTabEmulators, ConsolePaneEmulators, "Émulateurs"), (ConsoleTabCheats, ConsolePaneCheats, "Triches"),
        (ConsoleTabTv, ConsolePaneTv, "TV et son"), (ConsoleTabLaunch, ConsolePaneLaunch, "Manette et lancement"),
    }.Select(x => (x.Item1, x.Item2, x.Item3));

    /// <summary>Contexte de recherche d'une carte selon le volet de la page Mode console qui la contient (null : ce n'est pas un volet).</summary>
    private SearchContext? ConsoleTabOf(DependencyObject node)
    {
        foreach (var (tab, pane, label) in ConsoleTabPanes())
            if (ReferenceEquals(node, pane))
                return new SearchContext(NavConsole, $"Mode console › {label}", After: () => tab.IsChecked = true);
        return null;
    }

    private void UpdateConsoleLaunch()
    {
        var active = _widgetManager.IsConsoleModeActive;
        ConsoleLaunchButton.Content = active ? "Quitter le mode console" : "Lancer le mode console";
    }

    // ---------- Écrans et audio ----------

    private void ConsoleTvRefresh_Click(object sender, RoutedEventArgs e) => SafeAsync.Run(RefreshConsoleDevicesAsync, "Paramètres : écrans et sorties audio");

    private async Task RefreshConsoleDevicesAsync()
    {
        if (_consoleBusyRefreshing) return;
        _consoleBusyRefreshing = true;
        ConsoleTvRefreshButton.IsEnabled = false;
        ConsoleTvStatus.Text = "Lecture des écrans…";
        try
        {
            var (targets, audio) = await Task.Run(() =>
            {
                var tvs = new List<DisplayTarget>();
                var outputs = new List<AudioDeviceInfo>();
                try { tvs = _widgetManager.ConsoleService.Display.ListTargets(); }
                catch (Exception ex) { Log.Warn("Mode console : liste des écrans impossible", ex); }
                try { outputs = new AudioService().GetPlaybackDevices(); }
                catch (Exception ex) { Log.Warn("Mode console : liste des sorties audio impossible", ex); }
                return (tvs, outputs);
            });

            _consoleLoading = true;
            var savedTv = ConsoleConfig.TvTargetId;
            var tvItems = new List<TvChoice> { new("", "(aucune)") };
            tvItems.AddRange(targets.Select(t => new TvChoice(t.Id,
                $"{(string.IsNullOrWhiteSpace(t.Name) ? "Écran sans nom" : t.Name)} — {(t.IsActive ? "actif" : "inactif")}")));
            var selected = targets.FirstOrDefault(t => DisplayTargetId.Matches(savedTv, t.AdapterLuid, t.TargetId, t.DevicePath));
            if (!string.IsNullOrWhiteSpace(savedTv) && selected is null)
                tvItems.Add(new TvChoice(savedTv, "TV enregistrée (non branchée)"));
            ConsoleTvCombo.ItemsSource = tvItems;
            ConsoleTvCombo.SelectedItem = selected is not null ? tvItems.First(i => i.Id == selected.Id)
                : string.IsNullOrWhiteSpace(savedTv) ? tvItems[0] : tvItems[^1];

            var savedAudio = ConsoleConfig.TvAudioDeviceId;
            var audioItems = new List<AudioChoice> { new("", "(ne pas changer le son)") };
            audioItems.AddRange(audio.Select(d => new AudioChoice(d.Id, d.DisplayName)));
            if (!string.IsNullOrWhiteSpace(savedAudio) && audioItems.All(a => a.Id != savedAudio))
                audioItems.Add(new AudioChoice(savedAudio, "Sortie enregistrée (introuvable)"));
            ConsoleAudioCombo.ItemsSource = audioItems;
            ConsoleAudioCombo.SelectedItem = audioItems.FirstOrDefault(a => a.Id == savedAudio) ?? audioItems[0];
            _consoleLoading = false;

            ConsoleTvStatus.Text = targets.Count == 0
                ? "Aucun écran détecté. Vérifie que la TV est allumée et branchée, puis clique sur Actualiser."
                : selected is null && string.IsNullOrWhiteSpace(savedTv)
                    ? $"{targets.Count} écran(s) détecté(s). Choisis ta TV."
                    : selected is null
                        ? "La TV enregistrée n'est pas branchée ou pas allumée."
                        : selected.IsActive
                            ? "TV détectée et active dans Windows."
                            : "TV détectée mais inactive : le mode console l'activera.";
        }
        catch (Exception ex)
        {
            _consoleLoading = false;
            Log.Warn("Mode console : actualisation des écrans en échec", ex);
            ConsoleTvStatus.Text = "Lecture des écrans impossible : " + ex.Message;
        }
        finally
        {
            ConsoleTvRefreshButton.IsEnabled = true;
            _consoleBusyRefreshing = false;
        }
    }

    private void ConsoleTv_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_consoleLoading || ConsoleTvCombo.SelectedItem is not TvChoice choice) return;
        ConsoleConfig.TvTargetId = choice.Id;
        ScheduleSave();
    }

    private void ConsoleAudio_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_consoleLoading || ConsoleAudioCombo.SelectedItem is not AudioChoice choice) return;
        ConsoleConfig.TvAudioDeviceId = choice.Id;
        ScheduleSave();
    }

    private void ConsoleDisableTv_Changed(object sender, RoutedEventArgs e)
    {
        if (_consoleLoading) return;
        var enabled = ConsoleDisableTvCheck.IsChecked == true;
        if (enabled)
        {
            if (string.IsNullOrWhiteSpace(ConsoleConfig.TvTargetId))
            {
                MessageBox.Show(this, "Choisis d'abord l'écran de ta TV.", "OXYN", MessageBoxButton.OK, MessageBoxImage.Information);
                SetConsoleDisableCheck(false);
                return;
            }
            var answer = MessageBox.Show(this,
                "La TV sera désactivée dans Windows maintenant, et à chaque démarrage d'OXYN quand le mode console n'est pas actif.\n\n" +
                "Vérifie que l'écran choisi est bien la TV (et pas ton écran principal). Continuer ?",
                "OXYN", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes)
            {
                SetConsoleDisableCheck(false);
                return;
            }
        }

        ConsoleConfig.DisableTvWhenIdle = enabled;
        ScheduleSave();
        if (enabled)
        {
            _widgetManager.EnsureTvDisabledIfConfigured();
            // La désactivation se fait en arrière-plan : la liste est relue un peu après.
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                if (IsLoaded) SafeAsync.Run(RefreshConsoleDevicesAsync, "Paramètres : écrans et sorties audio");
            };
            timer.Start();
        }
    }

    private void SetConsoleDisableCheck(bool value)
    {
        _consoleLoading = true;
        ConsoleDisableTvCheck.IsChecked = value;
        _consoleLoading = false;
    }

    // ---------- Lancement, raccourci, clé ----------

    private void ConsoleLaunch_Click(object sender, RoutedEventArgs e)
    {
        _widgetManager.SaveConfig(); // les choix de TV et de son tout juste faits
        _ = _widgetManager.ToggleConsoleModeAsync();
    }

    private void ConsoleHotkeyBox_GestureCaptured(HotkeyGesture gesture)
    {
        if (_widgetManager.SetConsoleEmergencyHotkey(gesture))
        {
            ConsoleHotkeyBox.Display(gesture);
            ConsoleHotkeyStatus.Text = $"Actif : appuie sur {gesture} pour quitter le mode console.";
        }
        else
        {
            ConsoleHotkeyBox.Display(HotkeyGesture.Parse(ConsoleConfig.EmergencyHotkey));
            ConsoleHotkeyStatus.Text = $"{gesture} est déjà utilisé par Windows ou une autre application : choisis une autre combinaison.";
        }
    }

    private void ConsoleHotkeyBox_CaptureStateChanged(bool capturing) => _widgetManager.SuspendHotkeys(capturing);

    private void ConsoleHotkeyReset_Click(object sender, RoutedEventArgs e)
    {
        var gesture = HotkeyGesture.Parse(ConsoleSettings.DefaultEmergencyHotkey);
        if (gesture is not null) ConsoleHotkeyBox_GestureCaptured(gesture);
    }

    private void ConsoleGridKey_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_consoleLoading) return;
        var key = ConsoleGridKeyBox.Password.Trim();
        if (key == ConsoleConfig.SteamGridDbKey) return;
        ConsoleConfig.SteamGridDbKey = key;
        ScheduleSave();
    }

    private void ConsoleCheatSlips_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_consoleLoading) return;
        var token = ConsoleCheatSlipsBox.Password.Trim();
        if (token == ConsoleConfig.CheatSlipsToken) return;
        ConsoleConfig.CheatSlipsToken = token;
        ConsoleCheatsTokenText.Text = string.IsNullOrWhiteSpace(token) ? "non renseigné" : "enregistré";
        ScheduleSave();
    }

    /// <summary>Petite fenêtre e-mail + mot de passe CheatSlips : récupère le jeton API (le mot de passe n'est pas gardé).</summary>
    private void ConsoleCheatSlipsLogin_Click(object sender, RoutedEventArgs e)
    {
        var email = new System.Windows.Controls.TextBox { Margin = new Thickness(0, 0, 0, 12) };
        var password = new PasswordBox { Margin = new Thickness(0, 0, 0, 12) };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = ConsoleBrush("Muted", Brushes.Gray), Margin = new Thickness(0, 0, 0, 12) };
        var ok = new Button { Content = "Obtenir le jeton", IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Annuler", IsCancel = true };
        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = "Compte CheatSlips", FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) });
        panel.Children.Add(new TextBlock { Text = "E-mail" });
        panel.Children.Add(email);
        panel.Children.Add(new TextBlock { Text = "Mot de passe (envoyé seulement à cheatslips.com, jamais enregistré)" });
        panel.Children.Add(password);
        panel.Children.Add(status);
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Right, Children = { ok, cancel } });
        var dlg = new Window
        {
            Title = "OXYN — CheatSlips", Width = 420, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Owner = this, ShowInTaskbar = false, Content = panel,
            Background = Background, Foreground = Foreground, FontFamily = FontFamily,
        };
        dlg.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Oxyn;component/Themes/SettingsStyles.xaml") });
        ok.Click += async (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(email.Text) || password.Password.Length == 0) { status.Text = "Remplis l'e-mail et le mot de passe."; return; }
            ok.IsEnabled = false;
            status.Text = "Connexion à CheatSlips…";
            try
            {
                var token = await Oxyn.ConsoleMode.Cheats.CheatCodes.GetCheatSlipsTokenAsync(email.Text, password.Password);
                if (string.IsNullOrWhiteSpace(token)) { status.Text = "CheatSlips refuse ce compte : vérifie l'e-mail et le mot de passe (et que le compte est validé)."; return; }
                ConsoleConfig.CheatSlipsToken = token;
        ConsoleCheatsTokenText.Text = string.IsNullOrWhiteSpace(token) ? "non renseigné" : "enregistré";
                ConsoleCheatSlipsBox.Password = token;
                ScheduleSave();
                dlg.DialogResult = true;
            }
            catch (Exception ex)
            {
                Log.Warn("Jeton CheatSlips", ex);
                status.Text = "Connexion impossible (pas d'Internet ou site indisponible).";
            }
            finally { ok.IsEnabled = true; }
        };
        email.Focus();
        dlg.ShowDialog();
    }

    private void ConsoleCheatSlipsLink_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("https://www.cheatslips.com/register") { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) { Log.Warn("Ouverture de la page CheatSlips impossible", ex); }
    }

    private void ConsoleGridKeyLink_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(SteamGridDbKeyPage) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) { Log.Warn("Ouverture de la page SteamGridDB impossible", ex); }
    }

    // ---------- Listes ----------

    private Brush ConsoleBrush(string key, Brush fallback) => TryFindResource(key) as Brush ?? fallback;

    private void RefreshConsoleLists()
    {
        BuildConsoleGameRows();
        BuildConsoleEmulatorRows();
        BuildConsoleCheatRows();
    }

    /// <summary>Volet Triches : un jeu d'émulateur par ligne, avec le même bouton « Codes de triche… » que la liste des jeux.</summary>
    private void BuildConsoleCheatRows()
    {
        ConsoleCheatsList.Children.Clear();
        ConsoleCheatsTokenText.Text = string.IsNullOrWhiteSpace(ConsoleConfig.CheatSlipsToken) ? "non renseigné" : "enregistré";
        var games = _consoleLibrary.Games.Where(g => g.UsesEmulator).OrderBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
        ConsoleCheatsEmpty.Visibility = games.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var game in games)
        {
            var g = game;
            var open = new Button { Content = "Codes de triche…", VerticalAlignment = VerticalAlignment.Center };
            open.Click += (_, _) => new CheatCodesWindow(g, ConsoleConfig.CheatSlipsToken) { Owner = this }.ShowDialog();
            var platform = _consoleLibrary.PlatformOf(game);
            var texts = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    ConsoleLine(game.Title, 14, ConsoleBrush("UiText", Brushes.White), FontWeights.SemiBold),
                    ConsoleLine(string.IsNullOrWhiteSpace(platform) ? "Émulateur" : platform, 11.5, ConsoleBrush("Muted", Brushes.Gray))
                }
            };
            DockPanel.SetDock(open, Dock.Right);
            var dock = new DockPanel { LastChildFill = true, Children = { open, texts } };
            ConsoleCheatsList.Children.Add(new Border { Style = (Style)FindResource("RowBorder"), Child = dock });
        }
    }

    private static TextBlock ConsoleLine(string text, double size, Brush brush, FontWeight? weight = null) => new()
    {
        Text = text,
        FontSize = size,
        Foreground = brush,
        FontWeight = weight ?? FontWeights.Normal,
        TextTrimming = TextTrimming.CharacterEllipsis
    };

    private Border ConsoleRow(UIElement leading, string title, string subtitle, Action edit, Action remove, Action? cheats = null)
    {
        var text = new Brush[] { ConsoleBrush("UiText", Brushes.White), ConsoleBrush("Muted", Brushes.Gray) };
        var edit_ = new Button { Content = "Modifier", Margin = new Thickness(0, 0, 8, 0) };
        edit_.Click += (_, _) => edit();
        var remove_ = new Button { Content = "Supprimer", Style = (Style)FindResource("DangerButton") };
        remove_.Click += (_, _) => remove();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (cheats != null)
        {
            // Codes de triche (jeux d'émulateur) : fichiers .txt et base en ligne.
            var cheats_ = new Button { Content = "Triches", Margin = new Thickness(0, 0, 8, 0) };
            cheats_.Click += (_, _) => cheats();
            buttons.Children.Add(cheats_);
        }
        buttons.Children.Add(edit_);
        buttons.Children.Add(remove_);
        DockPanel.SetDock(buttons, Dock.Right);

        var texts = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 12, 0),
            Children = { ConsoleLine(title, 14, text[0], FontWeights.SemiBold), ConsoleLine(subtitle, 11.5, text[1]) }
        };
        var dock = new DockPanel { LastChildFill = true };
        dock.Children.Add(buttons);
        if (leading is FrameworkElement lead)
        {
            DockPanel.SetDock(lead, Dock.Left);
            dock.Children.Add(lead);
        }
        dock.Children.Add(texts);
        return new Border { Style = (Style)FindResource("RowBorder"), Child = dock };
    }

    private void BuildConsoleGameRows()
    {
        ConsoleGamesList.Children.Clear();
        var games = _consoleLibrary.Games.OrderBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
        ConsoleGamesEmpty.Visibility = games.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var game in games)
        {
            var platform = _consoleLibrary.PlatformOf(game);
            var cover = new Border
            {
                Width = 40,
                Height = 60,
                CornerRadius = new CornerRadius(4),
                Background = new SolidColorBrush(Color.FromArgb(0xFF, 0x26, 0x28, 0x31)),
                ClipToBounds = true,
                Child = new System.Windows.Controls.Image { Source = ConsoleImages.Load(game.CoverPath, 80), Stretch = Stretch.UniformToFill }
            };
            var id = game.Id;
            var g = game;
            ConsoleGamesList.Children.Add(ConsoleRow(cover, game.Title, string.IsNullOrWhiteSpace(platform) ? "PC" : platform,
                () => EditConsoleGame(id), () => RemoveConsoleGame(id),
                game.UsesEmulator ? () => new CheatCodesWindow(g, ConsoleConfig.CheatSlipsToken) { Owner = this }.ShowDialog() : null));
        }
    }

    private void BuildConsoleEmulatorRows()
    {
        ConsoleEmulatorsList.Children.Clear();
        var emulators = _consoleLibrary.Emulators.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        ConsoleEmulatorsEmpty.Visibility = emulators.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var emulator in emulators)
        {
            var icon = new TextBlock
            {
                Text = "",
                FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize = 22,
                Width = 40,
                TextAlignment = TextAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = ConsoleBrush("Muted", Brushes.Gray)
            };
            var subtitle = string.Join(" · ", new[] { emulator.Platform, emulator.ExePath }.Where(s => !string.IsNullOrWhiteSpace(s)));
            var id = emulator.Id;
            ConsoleEmulatorsList.Children.Add(ConsoleRow(icon, emulator.Name, subtitle, () => EditConsoleEmulator(id), () => RemoveConsoleEmulator(id)));
        }
    }

    // ---------- Jeux ----------

    private void ConsoleGameAdd_Click(object sender, RoutedEventArgs e) => EditConsoleGame(null);

    /// <summary>Ajoute (id null) ou modifie un jeu. La bibliothèque est relue juste avant : l'interface TV y enregistre les temps de jeu.</summary>
    private void EditConsoleGame(string? id)
    {
        _consoleLibrary.Load();
        var game = id is null ? null : _consoleLibrary.Games.FirstOrDefault(g => g.Id == id);
        if (id is not null && game is null) { RefreshConsoleLists(); return; }

        var editor = new ConsoleGameEditorWindow(this, _consoleLibrary, game, ConsoleConfig.SteamGridDbKey);
        if (editor.ShowDialog() != true)
        {
            _consoleLibrary.Load(); // annule les modifications faites sur place
            RefreshConsoleLists();
            return;
        }
        if (editor.IsNew) _consoleLibrary.Add(editor.Game);
        _consoleLibrary.Save();
        RefreshConsoleLists();
    }

    private void RemoveConsoleGame(string id)
    {
        _consoleLibrary.Load();
        var game = _consoleLibrary.Games.FirstOrDefault(g => g.Id == id);
        if (game is null) { RefreshConsoleLists(); return; }
        if (MessageBox.Show(this, $"Retirer « {game.Title} » de la bibliothèque ?\n\nLe jeu lui-même n'est pas supprimé.", "OXYN",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

        var images = new[] { game.CoverPath, game.HeroPath, game.LogoPath };
        _consoleLibrary.Remove(id);
        _consoleLibrary.Save();
        foreach (var path in images)
        {
            // Seulement les copies gérées par OXYN : jamais un fichier en dehors du cache.
            try
            {
                if (!string.IsNullOrWhiteSpace(path) && File.Exists(path)
                    && string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), Path.GetFullPath(ConsoleLibrary.ArtDir), StringComparison.OrdinalIgnoreCase))
                    File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn("Suppression d'une image du mode console impossible", ex);
            }
        }
        RefreshConsoleLists();
    }

    // ---------- Émulateurs ----------

    /// <summary>Menu des préréglages ; le choix ouvre la sélection du programme puis crée l'émulateur.</summary>
    private void ConsoleEmulatorAdd_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button) return;
        var menu = new ContextMenu { PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var preset in EmulatorPresets.All)
        {
            var item = new MenuItem { Header = string.IsNullOrWhiteSpace(preset.Platform) ? preset.Name : $"{preset.Name}  ({preset.Platform})" };
            item.Click += (_, _) => AddConsoleEmulator(preset);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private void AddConsoleEmulator(EmulatorPreset preset)
    {
        var dialog = new OpenFileDialog
        {
            Title = $"Choisir le programme de {preset.Name}",
            Filter = "Programmes (*.exe;*.bat;*.cmd)|*.exe;*.bat;*.cmd|Tous les fichiers (*.*)|*.*"
        };
        if (dialog.ShowDialog(this) != true) return;

        _consoleLibrary.Load();
        var emulator = EmulatorPresets.Create(preset, dialog.FileName);
        _consoleLibrary.AddEmulator(emulator);
        _consoleLibrary.Save();
        RefreshConsoleLists();
        // RetroArch : le cœur doit être choisi ; les autres préréglages sont prêts.
        if (preset.NeedsCore || preset.Name == "Personnalisé") EditConsoleEmulator(emulator.Id);
        else if (!string.IsNullOrWhiteSpace(preset.Hint))
            MessageBox.Show(this, preset.Hint, "OXYN", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void EditConsoleEmulator(string id)
    {
        _consoleLibrary.Load();
        var emulator = _consoleLibrary.FindEmulator(id);
        if (emulator is null) { RefreshConsoleLists(); return; }
        var editor = new ConsoleEmulatorEditorWindow(this, emulator);
        if (editor.ShowDialog() == true) _consoleLibrary.Save();
        else _consoleLibrary.Load();
        RefreshConsoleLists();
    }

    private void RemoveConsoleEmulator(string id)
    {
        _consoleLibrary.Load();
        var emulator = _consoleLibrary.FindEmulator(id);
        if (emulator is null) { RefreshConsoleLists(); return; }

        var users = _consoleLibrary.Games.Count(g => g.EmulatorId == id);
        if (users > 0)
        {
            MessageBox.Show(this,
                $"« {emulator.Name} » est utilisé par {users} jeu(x). Modifie ou retire ces jeux avant de supprimer l'émulateur.",
                "OXYN", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (MessageBox.Show(this, $"Supprimer l'émulateur « {emulator.Name} » ?", "OXYN",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        _consoleLibrary.RemoveEmulator(id);
        _consoleLibrary.Save();
        RefreshConsoleLists();
    }
}
