using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Oxyn.Controls;
using Oxyn.Services;
using ComboBox = System.Windows.Controls.ComboBox;
using TextBox = System.Windows.Controls.TextBox;

namespace Oxyn;

// Agendas importés dans le calendrier : fichier .ics (Personnaliser › Calendrier › Contenu) et agendas en ligne par adresse ICS (Comptes › Agendas).
public partial class SettingsWindow
{
    /// <summary>Phrase qui dit où trouver l'adresse ICS (pas de connexion à un compte Google ou Microsoft : OAuth n'est pas pris en charge).</summary>
    internal const string IcsWhereToFind =
        "Google Agenda : Paramètres de l'agenda › Intégrer l'agenda › « Adresse secrète au format iCal ». "
        + "Outlook ou Microsoft 365 : Paramètres › Calendrier › Calendriers partagés › Publier un calendrier, puis le lien ICS. "
        + "iCloud : Partager le calendrier › Calendrier public, puis l'adresse webcal://.";

    private readonly Dictionary<string, TextBlock> _agendaStatus = new();
    private bool _agendaHooked;
    private TextBlock? _fileImportMessage;

    // ---------- Personnaliser › Calendrier › Contenu ----------

    private void BuildCalendarEditor()
    {
        var host = CalendarImportHost;
        host.Children.Clear();
        var agenda = _widgetManager.Agenda;

        _fileImportMessage = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxWidth = 360, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        _fileImportMessage.SetResourceReference(TextBlock.ForegroundProperty, "SubTextBrush");
        var import = new Button { Content = "Importer un fichier .ics…" };
        import.Click += (_, _) => ImportIcsFile();
        host.Children.Add(new SettingRow
        {
            Label = "Fichier .ics",
            Description = "Copie unique des événements dans ton agenda (un an avant, deux ans après aujourd'hui). Réimporter le même fichier met les événements à jour au lieu de les dupliquer.",
            Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { _fileImportMessage, import } }
        });

        var online = _widgetManager.Config.AgendaSubscriptions;
        var refresh = new Button { Content = "Actualiser", IsEnabled = online.Any(s => s.Enabled), Margin = new Thickness(0, 0, 8, 0) };
        refresh.Click += (_, _) => _widgetManager.RefreshSubscriptions(force: true);
        var manage = new Button { Content = "Gérer dans Comptes" };
        manage.Click += (_, _) => NavigateTo(NavAccounts);
        host.Children.Add(new SettingRow
        {
            Label = "Agendas en ligne",
            Description = online.Count == 0
                ? "Aucun agenda en ligne. Abonne-toi à Google Agenda, Outlook ou iCloud avec leur adresse ICS, dans Comptes › Agendas."
                : $"{online.Count} agenda{(online.Count > 1 ? "s" : "")} en ligne, actualisé{(online.Count > 1 ? "s" : "")} toutes les 30 minutes. Leurs événements sont en lecture seule.",
            Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { refresh, manage } }
        });
        _ = agenda;
    }

    private void ImportIcsFile()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Importer un fichier .ics",
            Filter = "Agenda iCalendar (*.ics)|*.ics|Tous les fichiers (*.*)|*.*",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) != true) return;
        var outcome = AgendaFileImport.Import(_widgetManager.Agenda, dialog.FileName, DateTime.Now);
        if (_fileImportMessage is not null) _fileImportMessage.Text = outcome.Message;
    }

    // ---------- Comptes › Agendas ----------

    private void BuildAgendaAccounts()
    {
        var host = AgendaAccountsHost;
        host.Children.Clear();
        _agendaStatus.Clear();
        if (!_agendaHooked)
        {
            _agendaHooked = true;
            _widgetManager.Subscriptions.StatusChanged += OnAgendaStatusChanged;
            Closed += (_, _) => _widgetManager.Subscriptions.StatusChanged -= OnAgendaStatusChanged;
        }

        host.Children.Add(new SettingRow
        {
            Label = "Agendas en ligne",
            Description = "Affiche dans le calendrier un agenda Google, Outlook, iCloud ou tout autre agenda publié, grâce à son adresse ICS (aucune connexion à ton compte). "
                          + IcsWhereToFind
                          + " Cette adresse est un secret : OXYN la garde chiffrée pour ton compte Windows, ne l'écrit jamais dans le journal et ne l'inclut pas dans les profils. "
                          + "Les événements sont en lecture seule et actualisés toutes les 30 minutes."
        });

        foreach (var sub in _widgetManager.Config.AgendaSubscriptions.ToList()) host.Children.Add(BuildSubscriptionCard(sub));

        var add = new Button { Content = "Ajouter un agenda en ligne", HorizontalAlignment = System.Windows.HorizontalAlignment.Left };
        add.Click += (_, _) =>
        {
            var subs = _widgetManager.Config.AgendaSubscriptions;
            var palette = AgendaColors.Palette;
            subs.Add(new AgendaSubscription { Name = $"Agenda {subs.Count + 1}", Color = palette[subs.Count % palette.Count].Hex });
            ScheduleSave();
            BuildAgendaAccounts();
        };
        var refreshAll = new Button { Content = "Tout actualiser", Margin = new Thickness(8, 0, 0, 0), IsEnabled = _widgetManager.Config.AgendaSubscriptions.Count > 0 };
        refreshAll.Click += (_, _) => _widgetManager.RefreshSubscriptions(force: true);
        var footer = new Border { Padding = new Thickness(0, 12, 0, 12), BorderThickness = new Thickness(0) };
        footer.Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { add, refreshAll } };
        host.Children.Add(footer);
    }

    private UIElement BuildSubscriptionCard(AgendaSubscription sub)
    {
        var service = _widgetManager.Subscriptions;
        var panel = new StackPanel();

        // Nom et suppression.
        var name = new TextBox { Text = sub.Name, Width = 220, MaxLength = 60 };
        var remove = new Button { Content = "Retirer" };
        remove.SetResourceReference(StyleProperty, "DangerButton");
        remove.Click += (_, _) =>
        {
            if (MessageBox.Show(this, $"Retirer l'agenda « {sub.Name} » ?\nSes événements disparaissent du calendrier (l'agenda d'origine n'est pas touché).", "OXYN",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            _widgetManager.Config.AgendaSubscriptions.Remove(sub);
            service.Forget(sub);
            ScheduleSave();
            BuildAgendaAccounts();
        };
        panel.Children.Add(new SettingRow { Label = "Nom", Content = name });

        // Adresse (secret : champ masqué).
        var address = new PasswordBox { Width = 300, Password = sub.Url, ToolTip = "Adresse ICS (https:// ou webcal://). Chiffrée sur ce PC, jamais écrite dans le journal." };
        panel.Children.Add(new SettingRow { Label = "Adresse ICS", Content = address });

        // Couleur.
        var swatch = new System.Windows.Shapes.Ellipse { Width = 14, Height = 14, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        void ShowColor() => swatch.Fill = new SolidColorBrush(ThemeService.Parse(sub.Color, Colors.CornflowerBlue));
        ShowColor();
        var colors = new ComboBox { Width = 130, ItemsSource = AgendaColors.Palette.Select(c => c.Name).ToList() };
        var current = AgendaColors.Palette.ToList().FindIndex(c => string.Equals(c.Hex, AgendaColors.Normalize(sub.Color), StringComparison.OrdinalIgnoreCase));
        colors.SelectedIndex = Math.Max(0, current);
        colors.SelectionChanged += (_, _) =>
        {
            if (colors.SelectedIndex < 0) return;
            sub.Color = AgendaColors.Palette[colors.SelectedIndex].Hex;
            ShowColor();
            ScheduleSave();
            if (sub.Enabled) _widgetManager.SafeRefreshSubscription(sub);
        };
        panel.Children.Add(new SettingRow { Label = "Couleur", Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { swatch, colors } } });

        panel.Children.Add(new SettingRow { Label = "Actif", Description = "Désactivé : l'agenda n'est plus actualisé et ses événements quittent le calendrier.",
            Content = Toggle(sub.Enabled, v =>
            {
                sub.Enabled = v;
                ScheduleSave();
                _widgetManager.SafeRefreshSubscription(sub);
            }) });
        panel.Children.Add(new SettingRow { Label = "Rappels", Description = "Les rappels intégrés à l'agenda déclenchent une alerte OXYN (page Notifications, entrée « Agenda »). Désactivé par défaut.",
            Content = Toggle(sub.Reminders, v =>
            {
                sub.Reminders = v;
                ScheduleSave();
                if (sub.Enabled) _widgetManager.SafeRefreshSubscription(sub);
            }) });

        // État de la dernière actualisation.
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = System.Windows.HorizontalAlignment.Left, MaxWidth = 700 };
        status.SetResourceReference(TextBlock.ForegroundProperty, "SubTextBrush");
        _agendaStatus[sub.Id] = status;
        status.Text = service.StatusOf(sub.Id).Text(sub.LastSuccessUtc);
        var refresh = new Button { Content = "Actualiser", Margin = new Thickness(10, 0, 8, 0) };
        refresh.Click += (_, _) => _widgetManager.SafeRefreshSubscription(sub);
        var statusRow = new DockPanel { Margin = new Thickness(0, 8, 0, 16) };
        DockPanel.SetDock(remove, Dock.Right);
        DockPanel.SetDock(refresh, Dock.Right);
        statusRow.Children.Add(remove);
        statusRow.Children.Add(refresh);
        statusRow.Children.Add(status);
        panel.Children.Add(statusRow);

        void CommitAddress()
        {
            var typed = address.Password.Trim();
            if (typed.Length == 0)
            {
                if (sub.Url.Length != 0) { sub.Url = ""; ScheduleSave(); }
                status.Text = "Colle l'adresse ICS de l'agenda.";
                return;
            }
            if (!AgendaUrl.TryNormalize(typed, out var url, out var error))
            {
                status.Text = error;
                return;
            }
            if (url == sub.Url) return;
            sub.Url = url;
            ScheduleSave();
            if (sub.Enabled) _widgetManager.SafeRefreshSubscription(sub);
        }
        address.LostFocus += (_, _) => CommitAddress();
        name.LostFocus += (_, _) =>
        {
            var text = name.Text.Trim();
            if (text.Length == 0 || text == sub.Name) { name.Text = sub.Name; return; }
            sub.Name = text;
            ScheduleSave();
            if (sub.Enabled && sub.Url.Length > 0) _widgetManager.SafeRefreshSubscription(sub);
        };

        var card = new Border { Padding = new Thickness(0), Child = panel };
        card.SetResourceReference(StyleProperty, "RowBorder");
        return card;
    }

    private static CheckBox Toggle(bool value, Action<bool> set)
    {
        var toggle = new CheckBox { IsChecked = value, Margin = new Thickness(0) };
        toggle.SetResourceReference(StyleProperty, "ToggleSwitch");
        toggle.Checked += (_, _) => set(true);
        toggle.Unchecked += (_, _) => set(false);
        return toggle;
    }

    private void OnAgendaStatusChanged()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(OnAgendaStatusChanged);
            return;
        }
        var subs = _widgetManager.Config.AgendaSubscriptions;
        foreach (var (id, text) in _agendaStatus)
            if (subs.FirstOrDefault(s => s.Id == id) is { } sub) text.Text = _widgetManager.Subscriptions.StatusOf(id).Text(sub.LastSuccessUtc);
    }
}
