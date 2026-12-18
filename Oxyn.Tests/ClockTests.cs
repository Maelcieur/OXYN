using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Oxyn.Controls;
using Oxyn.Deck;
using Oxyn.Services;
using Oxyn.Widgets;
using Xunit;

namespace Oxyn.Tests;

/// <summary>Étape 4A : module Horloge unique (styles, fuseau, 12/24 h), migration des anciens modules et rendu de chaque style.</summary>
public class ClockTests
{
    private static void RunOnSta(Action action) { lock (StaGate.Lock) RunOnStaUnlocked(action); }

    private static void RunOnStaUnlocked(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(60)), "délai dépassé");
        if (error is not null) throw new Exception("Échec sur le thread STA", error);
    }

    // ---------- Calculs purs ----------

    [Fact]
    public void ZoneTime_AutreFuseau_DecaleDepuisUtc()
    {
        var utc = new DateTime(2025, 1, 15, 12, 0, 0, DateTimeKind.Utc);
        Assert.Equal(new DateTime(2025, 1, 15, 21, 0, 0), ClockFormat.ZoneTime(utc, "Tokyo Standard Time"));
        Assert.Equal(new DateTime(2025, 1, 15, 4, 0, 0), ClockFormat.ZoneTime(utc, "Pacific Standard Time"));
        // Passage de minuit : la date change aussi.
        Assert.Equal(new DateTime(2025, 1, 16, 3, 30, 0), ClockFormat.ZoneTime(new DateTime(2025, 1, 15, 22, 0, 0, DateTimeKind.Utc), "India Standard Time"));
    }

    [Fact]
    public void ZoneTime_SansFuseauOuInconnu_RendLHeureLocale()
    {
        var local = new DateTime(2025, 6, 1, 8, 15, 0, DateTimeKind.Local);
        Assert.Equal(new DateTime(2025, 6, 1, 8, 15, 0), ClockFormat.ZoneTime(local, ""));
        Assert.Equal(new DateTime(2025, 6, 1, 8, 15, 0), ClockFormat.ZoneTime(local, "Fuseau inexistant"));
        Assert.Null(ClockFormat.FindZone("Fuseau inexistant"));
        Assert.Contains(ClockFormat.SystemZones(), z => z.Id == "Tokyo Standard Time");
    }

    [Fact]
    public void ZoneTime_LocalVersAutreFuseau_UtiliseLeFuseauDeLOrdinateur()
    {
        var local = new DateTime(2025, 1, 15, 12, 0, 0, DateTimeKind.Local);
        var expected = TimeZoneInfo.ConvertTime(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), TimeZoneInfo.Local, TimeZoneInfo.FindSystemTimeZoneById("Tokyo Standard Time"));
        Assert.Equal(expected, ClockFormat.ZoneTime(local, "Tokyo Standard Time"));
    }

    [Theory]
    [InlineData(0, 0, "12:00", "00:00", "AM")]
    [InlineData(9, 5, "9:05", "09:05", "AM")]
    [InlineData(12, 30, "12:30", "12:30", "PM")]
    [InlineData(15, 4, "3:04", "15:04", "PM")]
    [InlineData(23, 59, "11:59", "23:59", "PM")]
    public void Format_12h_Et_24h(int hour, int minute, string h12, string h24, string period)
    {
        var t = new DateTime(2025, 3, 3, hour, minute, 7);
        Assert.Equal(h12, ClockFormat.HoursAndMinutes(t, true));
        Assert.Equal(h24, ClockFormat.HoursAndMinutes(t, false));
        Assert.Equal(period, ClockFormat.Period(t));
        Assert.Equal(ClockFormat.Full(t, true, true), $"{h12}:07 {period}");
        Assert.Equal(ClockFormat.Full(t, false, false), h24);
    }

    [Fact]
    public void Date_FormatsEtMajuscule()
    {
        var t = new DateTime(2025, 3, 3);
        Assert.Equal("Lundi 3 mars", ClockFormat.Date(t, "long"));
        Assert.Equal("03/03/2025", ClockFormat.Date(t, "short"));
        Assert.Equal("Lundi", ClockFormat.Date(t, "weekday"));
        Assert.Equal("Lundi 3 mars", ClockFormat.Date(t, "inconnu"));
    }

    [Fact]
    public void Angles_Aiguilles_TrotteuseSaccadeeOuFluide()
    {
        var t = new DateTime(2025, 1, 1, 15, 30, 10, 500);
        var (hour, minute, second) = ClockFormat.Angles(t, smooth: false);
        Assert.Equal(90 + 15 + 10 / 120.0, hour, 6);
        Assert.Equal(180 + 1, minute, 6);
        Assert.Equal(60, second, 6);
        Assert.Equal(63, ClockFormat.Angles(t, smooth: true).Second, 6);
    }

    [Fact]
    public void Styles_NormalisationEtAncienIdentifiants()
    {
        Assert.Equal("tiles", ClockStyles.Normalize("n'importe quoi"));
        Assert.Equal("round", ClockStyles.Normalize("round"));
        Assert.Equal("round", ClockStyles.FromLegacyModule("analogclock"));
        Assert.Null(ClockStyles.FromLegacyModule("cpu"));
        Assert.Equal(4, ClockStyles.All.Count);
        Assert.Equal("flip", ClockStyles.Normalize("flip"));
        Assert.Contains(ClockStyles.All, s => s is { Id: "flip", Label: "À volets" });
    }

    [Fact]
    public void Styles_ListeDeChoixDeLInspecteur_VientDeClockStyles()
    {
        var property = Oxyn.Services.Styling.StyleCatalog.All.Single(p => p.Key == "clock.style");
        var ids = property.Choices.Select(c => c.Value).ToList();
        Assert.Equal(ClockStyles.All.Select(s => s.Id), ids);
    }

    // ---------- Migration ----------

    private static AppConfig OldConfig()
    {
        var c = new AppConfig();
        c.WidgetExtras.TileClockColor = "#FF112233";
        c.WidgetExtras.TileClockSeconds = false;
        return c;
    }

    [Fact]
    public void Migration_HorlogeACases_ConserveStylePositionApparenceEtReglages()
    {
        var c = OldConfig();
        c.Layout.Add(new WidgetPosition { Id = "tileclock", X = 123, Y = 45, Visible = true });
        c.Modules["tileclock"] = new ModuleAppearance { FontScale = 1.4 };
        c.Modules["analogclock"] = new ModuleAppearance { FontScale = 0.7 };
        c.FamilyParts["clock"] = new() { "tileclock" };

        Assert.True(c.MigrateLegacySettings());

        Assert.Equal("tiles", c.WidgetExtras.ClockStyle);
        Assert.False(c.WidgetExtras.ClockSeconds);
        Assert.Equal("#FF112233", c.WidgetExtras.TileClockColor);
        var pos = Assert.Single(c.Layout, w => w.Id == "clock");
        Assert.Equal((123.0, 45.0, true), (pos.X, pos.Y, pos.Visible));
        Assert.DoesNotContain(c.Layout, w => w.Id is "tileclock" or "analogclock" or "digitalclock");
        Assert.Equal(1.4, c.Modules["clock"].FontScale);
        Assert.DoesNotContain(c.Modules.Keys, k => k is "tileclock" or "analogclock" or "digitalclock");
        Assert.False(c.FamilyParts.ContainsKey("clock"));
        Assert.Equal(1, c.WidgetExtras.ClockVersion);
        Assert.False(c.MigrateLegacySettings() && c.Layout.Count(w => w.Id == "clock") != 1); // idempotente
    }

    [Theory]
    [InlineData("analogclock", "round")]
    [InlineData("digitalclock", "digital")]
    public void Migration_AutresAnciensModules_DonnentLeBonStyle(string legacy, string style)
    {
        var c = OldConfig();
        c.Layout.Add(new WidgetPosition { Id = "tileclock", X = 1, Y = 1, Visible = false });
        c.Layout.Add(new WidgetPosition { Id = legacy, X = 300, Y = 80, Visible = true });
        c.Modules[legacy] = new ModuleAppearance { FontScale = 1.25 };

        c.MigrateLegacySettings();

        Assert.Equal(style, c.WidgetExtras.ClockStyle);
        Assert.True(c.WidgetExtras.ClockSeconds);
        Assert.True(c.WidgetExtras.ClockShowDate);
        var pos = Assert.Single(c.Layout, w => w.Id == "clock");
        Assert.Equal((300.0, 80.0), (pos.X, pos.Y));
        Assert.Equal(1.25, c.Modules["clock"].FontScale);
    }

    [Fact]
    public void Migration_Switch_ModuleAncienDevientClock_EtHorlogeSwitchSeule()
    {
        var c = OldConfig();
        c.Deck.Pages.Add(new DeckPage
        {
            Elements = { new DeckElement { Id = "analogclock", X = 10, Y = 20, Width = 200, Height = 200 }, new DeckElement { Id = "cpu" } }
        });
        c.Deck.Pages.Add(new DeckPage
        {
            ClockOpacity = 0.5,
            Elements = { new DeckElement { Id = "clock", X = 5, Y = 6, Width = 400, Height = 200 } }
        });
        c.Deck.Modules["analogclock"] = new ModuleAppearance { FollowDesktop = false, FontScale = 1.1 };

        c.MigrateLegacySettings();

        Assert.Equal("round", c.WidgetExtras.ClockStyle);
        var first = c.Deck.Pages[0].Elements.Single(e => e.Id == "clock");
        Assert.Equal((10.0, 20.0), (first.X, first.Y));
        Assert.DoesNotContain(c.Deck.Pages[0].Elements, e => e.Id == "analogclock");
        Assert.Single(c.Deck.Pages[1].Elements, e => e.Id == "clock");
        Assert.Equal(1.1, c.Deck.Modules["clock"].FontScale);
    }

    [Fact]
    public void Migration_HorlogeDeLaSwitchSeule_DonneLeStyleNumerique_EtGardeLOpacite()
    {
        var c = new AppConfig();
        c.Deck.Pages.Add(new DeckPage { OwnLook = true, ClockOpacity = 0.4, Elements = { new DeckElement { Id = "clock", X = 20, Y = 20, Width = 400, Height = 200 } } });

        c.MigrateLegacySettings();

        Assert.Equal("digital", c.WidgetExtras.ClockStyle);
        Assert.False(c.WidgetExtras.ClockSeconds);
        Assert.Single(c.Deck.Pages[0].Elements, e => e.Id == "clock");
        var look = c.Deck.Modules["clock"];
        Assert.False(look.FollowDesktop);
        Assert.Equal(Math.Round(c.Theme.PanelOpacity * 0.4, 3), look.Style.GetNumber("card.opacity"));
    }

    [Fact]
    public void Migration_Profil_RenommeLesAnciensModules()
    {
        var p = new Profile();
        p.Layout.Add(new WidgetPosition { Id = "digitalclock", X = 9, Y = 8, Visible = true });
        p.Modules["digitalclock"] = new ModuleAppearance { FontScale = 1.3 };
        p.Normalize();
        Assert.Equal(1.3, p.Modules["clock"].FontScale);
        Assert.Equal(9, p.Layout.Single(w => w.Id == "clock").X);
        Assert.DoesNotContain("digitalclock", p.Modules.Keys);
    }

    [Fact]
    public void Catalogue_Widgets_UneSeuleHorloge()
    {
        var ids = WidgetManager.AllWidgets.Select(w => w.Id).ToList();
        Assert.Contains("clock", ids);
        Assert.DoesNotContain(ids, id => id is "tileclock" or "analogclock" or "digitalclock");
        Assert.DoesNotContain(DeckController.ExtraElements, e => e.Id == "clock");
        Assert.Single(DeckController.AllElements, e => e.Id == "clock");
    }

    // ---------- Rendu ----------

    private static BitmapSource Render(FrameworkElement element)
    {
        element.Measure(new Size(2000, 2000));
        element.Arrange(new Rect(element.DesiredSize));
        element.UpdateLayout();
        var bitmap = new RenderTargetBitmap(Math.Max(1, (int)element.DesiredSize.Width), Math.Max(1, (int)element.DesiredSize.Height), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);
        return bitmap;
    }

    [Theory]
    [InlineData("tiles")]
    [InlineData("round")]
    [InlineData("digital")]
    [InlineData("flip")]
    public void Rendu_DeChaqueStyle_SansException_EtAvecDesElementsDeplacables(string style)
    {
        RunOnSta(() =>
        {
            var settings = new ExtraWidgetSettings { ClockStyle = style, ClockLabel = "Tokyo", ClockTimeZone = "Tokyo Standard Time", ClockHour12 = true, ClockSmooth = true };
            var clock = new ClockWidgetContent(settings);
            clock.Tick(new DateTime(2025, 1, 15, 14, 3, 9));
            var image = Render(clock);
            Assert.True(image.PixelWidth > 20 && image.PixelHeight > 20);
            Assert.Equal(style, clock.StyleId);
            var keys = Movable.FindAll(clock).Select(Movable.GetKey).ToList();
            Assert.Contains("label", keys);
            Assert.Contains("date", keys);
            Assert.Equal(style == "digital", clock.TimeText is not null);
            // Options : sans secondes, sans date, 24 h.
            settings.ClockSeconds = false; settings.ClockShowDate = false; settings.ClockHour12 = false; settings.ClockSmooth = false;
            clock.Apply(settings);
            Render(clock);
        });
    }

    [Fact]
    public void Rendu_ChangementDeStyle_ReconstruitLeContenu_EtAfficheLHeureDuFuseau()
    {
        RunOnSta(() =>
        {
            var settings = new ExtraWidgetSettings { ClockStyle = "digital", ClockTimeZone = "Tokyo Standard Time", ClockSeconds = false };
            var clock = new ClockWidgetContent(settings);
            var utc = new DateTime(2025, 1, 15, 12, 0, 0, DateTimeKind.Utc);
            // L'heure de l'ordinateur correspondant à 12:00 UTC.
            clock.Tick(TimeZoneInfo.ConvertTimeFromUtc(utc, TimeZoneInfo.Local));
            Assert.Equal("21:00", clock.TimeText!.Text);

            settings.ClockStyle = "round";
            clock.Apply(settings);
            Assert.Equal("round", clock.StyleId);
            Assert.Null(clock.TimeText);
            Render(clock);
            settings.ClockStyle = "tiles";
            clock.Apply(settings);
            Render(clock);
        });
    }

    // ---------- Style « À volets » ----------

    private const string Scratch = @"C:\Users\Fenix\AppData\Local\Temp\claude\s\778322500671\scratchpad";

    /// <summary>Fenêtre réellement affichée (hors écran, sans prendre le focus) pour que les volets soient « chargés » et visibles.</summary>
    private static Window Host(ClockWidgetContent clock, bool animations = true)
    {
        var window = new Window
        {
            Width = 420, Height = 260, WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false,
            Left = -4000, Top = 0, Background = new SolidColorBrush(Color.FromRgb(0x1B, 0x1E, 0x27)), Content = clock
        };
        ThemeService.ApplyTheme(window.Resources, new ThemeSettings { AnimationsEnabled = animations });
        window.Show();
        Pump(0);
        return window;
    }

    private static void Pump(int milliseconds)
    {
        var end = DateTime.UtcNow.AddMilliseconds(milliseconds);
        do
        {
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(() => { }));
            if (milliseconds > 0) Thread.Sleep(10);
        } while (DateTime.UtcNow < end);
    }

    private static void SavePng(BitmapSource image, string name)
    {
        Directory.CreateDirectory(Scratch);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = File.Create(Path.Combine(Scratch, name));
        encoder.Save(stream);
    }

    private static ExtraWidgetSettings FlipSettings(bool seconds = true, bool hour12 = false)
        => new() { ClockStyle = "flip", ClockSeconds = seconds, ClockHour12 = hour12, ClockShowDate = true, ClockLabel = "Paris" };

    [Fact]
    public void Volets_SeulsLesVoletsQuiChangent_DemarrentUneAnimation()
    {
        RunOnSta(() =>
        {
            var clock = new ClockWidgetContent(FlipSettings());
            var window = Host(clock);
            try
            {
                clock.Tick(new DateTime(2025, 1, 15, 14, 3, 9));
                Pump(900);
                var cards = clock.FlipCards;
                Assert.Equal(3, cards.Count);
                Assert.Equal(new[] { "14", "03", "09" }, cards.Select(c => c.Text));
                var before = cards.Select(c => c.FlipsStarted).ToArray();

                clock.Tick(new DateTime(2025, 1, 15, 14, 3, 10)); // seules les secondes changent
                Assert.Equal(before[0], cards[0].FlipsStarted);
                Assert.Equal(before[1], cards[1].FlipsStarted);
                Assert.Equal(before[2] + 1, cards[2].FlipsStarted);
                Assert.True(cards[2].IsFlipping);
                Pump(900);
                Assert.False(cards[2].IsFlipping);
                Assert.Equal("10", cards[2].Text);

                clock.Tick(new DateTime(2025, 1, 15, 14, 3, 10)); // même heure : rien ne bouge
                Assert.DoesNotContain(cards, c => c.IsFlipping);

                clock.Tick(new DateTime(2025, 1, 15, 15, 0, 0)); // les trois changent
                Assert.All(cards, c => Assert.True(c.IsFlipping));
                Pump(900);
                Assert.All(cards, c => Assert.False(c.IsFlipping));
                Assert.Equal(new[] { "15", "00", "00" }, cards.Select(c => c.Text));
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public void Volets_SansAnimation_ChangementInstantane()
    {
        RunOnSta(() =>
        {
            var clock = new ClockWidgetContent(FlipSettings());
            var window = Host(clock, animations: false);
            try
            {
                Assert.Equal(0.0, clock.FlipCards[2].AnimationScale);
                clock.Tick(new DateTime(2025, 1, 15, 14, 3, 9));
                clock.Tick(new DateTime(2025, 1, 15, 14, 4, 10));
                Assert.All(clock.FlipCards, c => { Assert.Equal(0, c.FlipsStarted); Assert.False(c.IsFlipping); });
                Assert.Equal(new[] { "14", "04", "10" }, clock.FlipCards.Select(c => c.Text));
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public void Volets_NonAffiche_OuAnimationsCoupeesEnCours_PasDAnimation()
    {
        RunOnSta(() =>
        {
            // Jamais affiché dans une fenêtre : pas chargé, donc instantané.
            var clock = new ClockWidgetContent(FlipSettings());
            clock.Tick(new DateTime(2025, 1, 15, 14, 3, 9));
            clock.Tick(new DateTime(2025, 1, 15, 14, 3, 10));
            Assert.All(clock.FlipCards, c => Assert.Equal(0, c.FlipsStarted));

            // Animations coupées pendant une bascule : elle se termine tout de suite sur le nouveau chiffre.
            var live = new ClockWidgetContent(FlipSettings());
            var window = Host(live);
            try
            {
                live.Tick(new DateTime(2025, 1, 15, 14, 3, 9));
                live.Tick(new DateTime(2025, 1, 15, 14, 3, 10));
                Assert.True(live.FlipCards[2].IsFlipping);
                window.Resources["AnimationScale"] = 0.0;
                Pump(0);
                Assert.False(live.FlipCards[2].IsFlipping);
                Assert.Equal("10", live.FlipCards[2].Text);
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public void Volets_ChangementDeStyleAChaud_VersEtDepuisLesVolets()
    {
        RunOnSta(() =>
        {
            var settings = FlipSettings();
            settings.ClockStyle = "digital";
            var clock = new ClockWidgetContent(settings);
            var window = Host(clock);
            try
            {
                Assert.Empty(clock.FlipCards);
                settings.ClockStyle = "flip";
                clock.Apply(settings);
                Pump(0);
                Assert.Equal("flip", clock.StyleId);
                Assert.Equal(3, clock.FlipCards.Count);
                Assert.Null(clock.TimeText);
                Assert.All(clock.FlipCards, c => Assert.Equal(0, c.FlipsStarted)); // pas d'animation à l'apparition
                Assert.Contains("digits", Movable.FindAll(clock).Select(Movable.GetKey));

                clock.Tick(new DateTime(2025, 1, 15, 9, 59, 59));
                clock.Tick(new DateTime(2025, 1, 15, 10, 0, 0));
                Assert.True(clock.FlipCards[0].IsFlipping);
                settings.ClockStyle = "round"; // en pleine bascule
                clock.Apply(settings);
                Pump(0);
                Assert.Empty(clock.FlipCards);
                settings.ClockStyle = "flip";
                clock.Apply(settings);
                Pump(300);
                Render(clock);
            }
            finally { window.Close(); }
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Volets_Rendu_12h_24h_AvecOuSansSecondes(bool seconds, bool hour12)
    {
        RunOnSta(() =>
        {
            var settings = FlipSettings(seconds, hour12);
            var clock = new ClockWidgetContent(settings);
            clock.Tick(new DateTime(2025, 1, 15, 15, 4, 5));
            Render(clock);
            Assert.Equal(hour12 ? "03" : "15", clock.FlipCards[0].Text);
            Assert.Equal(seconds, clock.FlipCards[2].Visibility == Visibility.Visible);
            clock.HideTexts(true);
            Render(clock);
            clock.HideTexts(false);
        });
    }

    [Fact]
    public void Volets_Captures()
    {
        RunOnSta(() =>
        {
            var settings = FlipSettings(hour12: true);
            var clock = new ClockWidgetContent(settings);
            var window = Host(clock);
            try
            {
                clock.Tick(new DateTime(2025, 1, 15, 14, 3, 58));
                Pump(900);
                var still = RenderWindow(window);
                SavePng(still, "horloge-volets.png");

                clock.Tick(new DateTime(2025, 1, 15, 14, 4, 0)); // minutes et secondes basculent
                Pump(125);
                SavePng(RenderWindow(window), "horloge-volets-bascule.png");
                Pump(900);
                Assert.True(still.PixelWidth > 100);
            }
            finally { window.Close(); }
        });
    }

    private static BitmapSource RenderWindow(Window window)
    {
        var bitmap = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(window);
        return bitmap;
    }

    [Fact]
    public void Chiffres_CentresSurLeurDessin_PasSurLaHauteurDeLigne()
    {
        RunOnSta(() =>
        {
            foreach (var family in new[] { "Bahnschrift SemiBold", "Segoe UI", "Consolas" })
            {
                var text = new TextBlock { Text = "12", FontSize = 60, FontFamily = new FontFamily(family) };
                var offset = GlyphCentering.Offset(text, "0123456789");
                var typeface = new Typeface(text.FontFamily, text.FontStyle, text.FontWeight, text.FontStretch);
                var formatted = new FormattedText("0123456789", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    typeface, 60, Brushes.White, 1.0);
                var ink = formatted.BuildGeometry(new Point(0, offset)).Bounds;
                Assert.InRange((ink.Top + ink.Bottom) / 2 - formatted.Height / 2, -0.6, 0.6);
            }
            // Les volets appliquent le centrage à leur texte.
            var card = new FlipCard(84, 104, 60);
            card.SetText("12");
            Assert.Contains(FindTexts(card), t => t.RenderTransform is TranslateTransform);
        });
    }

    private static IEnumerable<TextBlock> FindTexts(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is TextBlock t) yield return t;
            foreach (var nested in FindTexts(child)) yield return nested;
        }
    }
}
