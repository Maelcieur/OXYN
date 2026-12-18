using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Path = System.IO.Path;
using Oxyn.Controls;
using Oxyn.Controls.Editor;
using Oxyn.Infrastructure;
using Oxyn.Services;
using Oxyn.Services.Styling;
using Oxyn.Widgets;
using Xunit;

namespace Oxyn.Tests;

/// <summary>Étape 4C : module Calendrier devenu agenda (jours fériés, semaines ISO, grille, stockage, rappels, rendu, éditeur).</summary>
public class AgendaTests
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
        Assert.True(thread.Join(TimeSpan.FromSeconds(90)), "délai dépassé");
        if (error is not null) throw new Exception("Échec sur le thread STA", error);
    }

    private static string TempFile()
    {
        var folder = Path.Combine(Path.GetTempPath(), "oxyn-agenda-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return Path.Combine(folder, "agenda.json");
    }

    private static AgendaEvent Timed(string title, DateTime start, int? reminder = null, DateTime? end = null)
        => new() { Title = title, Start = start, End = end, ReminderMinutes = reminder };

    private static AgendaEvent AllDay(string title, DateTime day, int? reminder = null)
        => new() { Title = title, Start = day.Date, AllDay = true, ReminderMinutes = reminder };

    // ---------- Jours fériés ----------

    [Theory]
    [InlineData(1961, 4, 2)]
    [InlineData(2000, 4, 23)]
    [InlineData(2008, 3, 23)]
    [InlineData(2024, 3, 31)]
    [InlineData(2025, 4, 20)]
    [InlineData(2026, 4, 5)]
    [InlineData(2027, 3, 28)]
    [InlineData(2038, 4, 25)]
    public void Paques_EstCalculeePourPlusieursAnnees(int year, int month, int day)
        => Assert.Equal(new DateTime(year, month, day), AgendaFormat.Easter(year));

    [Fact]
    public void JoursFeries_2026_ToutesLesDatesMobilesEtFixes()
    {
        var h = AgendaFormat.Holidays(2026);
        Assert.Equal(13, h.Count);
        Assert.Equal("Jour de l'An", h[new DateTime(2026, 1, 1)]);
        Assert.Equal("Pâques", h[new DateTime(2026, 4, 5)]);
        Assert.Equal("Lundi de Pâques", h[new DateTime(2026, 4, 6)]);
        Assert.Equal("Fête du Travail", h[new DateTime(2026, 5, 1)]);
        Assert.Equal("Victoire 1945", h[new DateTime(2026, 5, 8)]);
        Assert.Equal("Ascension", h[new DateTime(2026, 5, 14)]);
        Assert.Equal("Pentecôte", h[new DateTime(2026, 5, 24)]);
        Assert.Equal("Lundi de Pentecôte", h[new DateTime(2026, 5, 25)]);
        Assert.Equal("Fête nationale", h[new DateTime(2026, 7, 14)]);
        Assert.Equal("Assomption", h[new DateTime(2026, 8, 15)]);
        Assert.Equal("Toussaint", h[new DateTime(2026, 11, 1)]);
        Assert.Equal("Armistice 1918", h[new DateTime(2026, 11, 11)]);
        Assert.Equal("Noël", h[new DateTime(2026, 12, 25)]);
    }

    [Fact]
    public void JoursFeries_AutresAnnees_AscensionEtPentecoteSuiventPaques()
    {
        foreach (var year in new[] { 2024, 2025, 2027, 2030 })
        {
            var easter = AgendaFormat.Easter(year);
            Assert.Equal("Ascension", AgendaFormat.HolidayName(easter.AddDays(39)));
            Assert.Equal(DayOfWeek.Thursday, easter.AddDays(39).DayOfWeek);
            Assert.Equal("Pentecôte", AgendaFormat.HolidayName(easter.AddDays(49)));
            Assert.Equal("Lundi de Pentecôte", AgendaFormat.HolidayName(easter.AddDays(50)));
        }
        Assert.Equal(new DateTime(2024, 5, 9), AgendaFormat.Easter(2024).AddDays(39));
        Assert.Equal(new DateTime(2025, 6, 9), AgendaFormat.Easter(2025).AddDays(50));
        Assert.Null(AgendaFormat.HolidayName(new DateTime(2026, 3, 3)));
        Assert.Equal("Noël", AgendaFormat.HolidayName(new DateTime(2026, 12, 25, 18, 30, 0)));
    }

    // ---------- Semaines ISO et grille ----------

    [Theory]
    [InlineData(2020, 12, 31, 53)]
    [InlineData(2021, 1, 1, 53)]
    [InlineData(2021, 1, 3, 53)]
    [InlineData(2021, 1, 4, 1)]
    [InlineData(2023, 1, 1, 52)]
    [InlineData(2024, 12, 29, 52)]
    [InlineData(2024, 12, 30, 1)]
    [InlineData(2026, 1, 1, 1)]
    [InlineData(2026, 12, 28, 53)]
    [InlineData(2027, 1, 1, 53)]
    [InlineData(2027, 1, 4, 1)]
    public void SemaineIso_FinEtDebutDAnnee(int y, int m, int d, int week)
        => Assert.Equal(week, AgendaFormat.IsoWeek(new DateTime(y, m, d)));

    [Fact]
    public void Grille_LundiEnPremier_Et_DimancheEnPremier()
    {
        // 1er décembre 2026 = mardi.
        var monday = AgendaFormat.MonthGrid(2026, 12, AgendaFirstDay.Monday);
        Assert.Equal(42, monday.Count);
        Assert.Equal(new DateTime(2026, 11, 30), monday[0]);
        Assert.Equal(DayOfWeek.Monday, monday[0].DayOfWeek);
        Assert.Equal(new DateTime(2027, 1, 10), monday[41]);

        var sunday = AgendaFormat.MonthGrid(2026, 12, AgendaFirstDay.Sunday);
        Assert.Equal(new DateTime(2026, 11, 29), sunday[0]);
        Assert.Equal(DayOfWeek.Sunday, sunday[0].DayOfWeek);
        for (var i = 1; i < 42; i++) Assert.Equal(sunday[i - 1].AddDays(1), sunday[i]);

        // Le 1er du mois est dimanche (février 2026) : en premier avec dimanche, en dernière colonne avec lundi.
        Assert.Equal(new DateTime(2026, 2, 1), AgendaFormat.MonthGrid(2026, 2, AgendaFirstDay.Sunday)[0]);
        Assert.Equal(new DateTime(2026, 1, 26), AgendaFormat.MonthGrid(2026, 2, AgendaFirstDay.Monday)[0]);
        // Valeur inconnue : lundi.
        Assert.Equal(monday[0], AgendaFormat.MonthGrid(2026, 12, "nimporte")[0]);

        Assert.Equal(new[] { "L", "M", "M", "J", "V", "S", "D" }, AgendaFormat.WeekdayLetters(AgendaFirstDay.Monday));
        Assert.Equal(new[] { "D", "L", "M", "M", "J", "V", "S" }, AgendaFormat.WeekdayLetters(AgendaFirstDay.Sunday));
    }

    [Fact]
    public void NumerosDeSemaine_DesLignes_SontCeuxDuJeudi_LundiOuDimanche()
    {
        Assert.Equal(49, AgendaFormat.RowWeek(new DateTime(2026, 11, 30)));
        Assert.Equal(49, AgendaFormat.RowWeek(new DateTime(2026, 11, 29)));
        // Janvier 2027 : première ligne du 28/12 (ou du 27/12) = semaine 53 de 2026, puis semaine 1.
        foreach (var first in new[] { AgendaFirstDay.Monday, AgendaFirstDay.Sunday })
        {
            var grid = AgendaFormat.MonthGrid(2027, 1, first);
            Assert.Equal(53, AgendaFormat.RowWeek(grid[0]));
            Assert.Equal(1, AgendaFormat.RowWeek(grid[7]));
            Assert.Equal(2, AgendaFormat.RowWeek(grid[14]));
        }
        Assert.Equal("Décembre 2026", AgendaFormat.MonthTitle(new DateTime(2026, 12, 1)));
    }

    // ---------- Événements ----------

    [Fact]
    public void Evenements_ParJour_PlusieursJours_EtJourneesEntieres()
    {
        var events = new[]
        {
            Timed("Dentiste", new DateTime(2026, 12, 14, 15, 0, 0)),
            AllDay("Anniversaire", new DateTime(2026, 12, 14)),
            Timed("Café", new DateTime(2026, 12, 14, 9, 0, 0)),
            Timed("Autre jour", new DateTime(2026, 12, 15, 9, 0, 0)),
            new AgendaEvent { Title = "Congés", Start = new DateTime(2026, 12, 20), AllDay = true, End = new DateTime(2026, 12, 24) },
        };
        var day = AgendaFormat.On(events, new DateTime(2026, 12, 14));
        Assert.Equal(new[] { "Anniversaire", "Café", "Dentiste" }, day.Select(e => e.Title));
        Assert.Single(AgendaFormat.On(events, new DateTime(2026, 12, 15)));
        Assert.Empty(AgendaFormat.On(events, new DateTime(2026, 12, 16)));
        Assert.Single(AgendaFormat.On(events, new DateTime(2026, 12, 22)));
        Assert.Equal(new DateTime(2026, 12, 23), events[4].LastDay);
        Assert.Single(AgendaFormat.On(events, new DateTime(2026, 12, 23))); // la fin d'une journée entière est exclusive (comme dans un fichier ICS)
        Assert.Empty(AgendaFormat.On(events, new DateTime(2026, 12, 24)));
        // Fin à minuit pile : ne déborde pas sur le jour suivant.
        var late = Timed("Soirée", new DateTime(2026, 12, 18, 22, 0, 0), end: new DateTime(2026, 12, 19));
        Assert.Equal(new DateTime(2026, 12, 18), late.LastDay);
    }

    [Fact]
    public void ProchainsRendezVous_Ordre_Nombre_EtEvenementsPasses()
    {
        var now = new DateTime(2026, 12, 13, 10, 0, 0);
        var events = new[]
        {
            Timed("Passé", new DateTime(2026, 12, 13, 8, 0, 0)),
            Timed("Midi", new DateTime(2026, 12, 13, 12, 0, 0)),
            AllDay("Aujourd'hui entier", new DateTime(2026, 12, 13)),
            AllDay("Hier", new DateTime(2026, 12, 12)),
            Timed("En cours", new DateTime(2026, 12, 13, 9, 0, 0), end: new DateTime(2026, 12, 13, 11, 0, 0)),
            Timed("Demain", new DateTime(2026, 12, 14, 9, 0, 0)),
            Timed("Dans dix jours", new DateTime(2026, 12, 23, 9, 0, 0)),
        };
        Assert.Equal(new[] { "Aujourd'hui entier", "En cours", "Midi", "Demain", "Dans dix jours" }, AgendaFormat.Upcoming(events, now, 10).Select(e => e.Title));
        Assert.Equal(2, AgendaFormat.Upcoming(events, now, 2).Count);
        Assert.Empty(AgendaFormat.Upcoming(events, now, 0));
    }

    [Fact]
    public void Pastilles_TroisCouleursDistinctesAuPlus()
    {
        var events = new[]
        {
            new AgendaEvent { Color = "#FF58B77D" }, new AgendaEvent { Color = "#FF58B77D" }, new AgendaEvent { Color = "#FFE5706B" },
            new AgendaEvent { Color = "#FFA77BFF" }, new AgendaEvent { Color = "#FF4CC9F0" }, new AgendaEvent { Color = "nimporte quoi" },
        };
        Assert.Equal(new[] { "#FF58B77D", "#FFE5706B", "#FFA77BFF" }, AgendaFormat.DotColors(events));
        Assert.Equal(AgendaColors.Default, AgendaColors.Normalize("n'importe quoi"));
        Assert.Equal("#FF112233", AgendaColors.Normalize("#112233"));
    }

    [Fact]
    public void Textes_JourQuand_EtLigneDeLaListe()
    {
        var now = new DateTime(2026, 12, 13, 10, 0, 0);
        Assert.Equal("Aujourd'hui", AgendaFormat.DayLabel(now, now));
        Assert.Equal("Demain", AgendaFormat.DayLabel(now.AddDays(1), now));
        Assert.Equal("lundi 21 décembre", AgendaFormat.DayLabel(new DateTime(2026, 12, 21), now));
        Assert.Equal("Auj. · 14:30", AgendaFormat.UpcomingWhen(Timed("x", new DateTime(2026, 12, 13, 14, 30, 0)), now));
        Assert.Equal("Dem. · journée", AgendaFormat.UpcomingWhen(AllDay("x", new DateTime(2026, 12, 14)), now));
        Assert.StartsWith("lun. 21 déc", AgendaFormat.UpcomingWhen(Timed("x", new DateTime(2026, 12, 21, 9, 0, 0)), now));
        Assert.Equal("14:30 - 15:45", AgendaFormat.TimeText(Timed("x", new DateTime(2026, 12, 13, 14, 30, 0), end: new DateTime(2026, 12, 13, 15, 45, 0))));
        Assert.Equal("Journée entière", AgendaFormat.TimeText(AllDay("x", now)));
        Assert.Equal("Aujourd'hui à 14:30", AgendaFormat.WhenText(Timed("x", new DateTime(2026, 12, 13, 14, 30, 0)), now));
        Assert.Equal("Demain, toute la journée", AgendaFormat.WhenText(AllDay("x", new DateTime(2026, 12, 14)), now));
    }

    // ---------- Saisie ----------

    [Theory]
    [InlineData("14:30", 14, 30)]
    [InlineData("14h30", 14, 30)]
    [InlineData("14h", 14, 0)]
    [InlineData(" 9 ", 9, 0)]
    [InlineData("0930", 9, 30)]
    [InlineData("930", 9, 30)]
    [InlineData("00:00", 0, 0)]
    [InlineData("23:59", 23, 59)]
    public void Heure_SaisieAcceptee(string text, int hour, int minute)
    {
        Assert.True(AgendaFormat.TryParseTime(text, out var t));
        Assert.Equal(new TimeSpan(hour, minute, 0), t);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("24:00")]
    [InlineData("12:60")]
    [InlineData("abc")]
    [InlineData("-3")]
    [InlineData("1:2:3")]
    [InlineData("12345")]
    public void Heure_SaisieRefusee(string text) => Assert.False(AgendaFormat.TryParseTime(text, out _));

    [Fact]
    public void Formulaire_Validation_Et_RappelRearmeSeulementSiLeDebutOuLeRappelChange()
    {
        var day = new DateTime(2026, 12, 14);
        Assert.False(AgendaFormat.TryBuild(day, "  ", false, "10:00", "", null, null, null, out _, out var error));
        Assert.Contains("titre", error);
        Assert.False(AgendaFormat.TryBuild(day, "x", false, "25:00", "", null, null, null, out _, out error));
        Assert.Contains("début", error);
        Assert.False(AgendaFormat.TryBuild(day, "x", false, "10:00", "9h", null, null, null, out _, out error));
        Assert.Contains("fin", error);
        Assert.False(AgendaFormat.TryBuild(day, "x", false, "10:00", "zz", null, null, null, out _, out error));

        Assert.True(AgendaFormat.TryBuild(day, " Dentiste ", false, "14h30", "15:15", "#FFE5706B", 15, null, out var built, out _));
        Assert.Equal("Dentiste", built.Title);
        Assert.Equal(new DateTime(2026, 12, 14, 14, 30, 0), built.Start);
        Assert.Equal(new DateTime(2026, 12, 14, 15, 15, 0), built.End);
        Assert.Equal(15, built.ReminderMinutes);
        Assert.Equal("#FFE5706B", built.Color);

        // Journée entière : pas d'heure, heures saisies ignorées.
        Assert.True(AgendaFormat.TryBuild(day, "Férié", true, "nimporte", "quoi", null, 1440, null, out var allDay, out _));
        Assert.True(allDay.AllDay);
        Assert.Equal(day, allDay.Start);
        Assert.Null(allDay.End);
        // Rappel hors liste : aucun.
        Assert.True(AgendaFormat.TryBuild(day, "x", true, "", "", null, 7, null, out var odd, out _));
        Assert.Null(odd.ReminderMinutes);

        // Modification : identité conservée ; le rappel déjà donné le reste tant que le début et le rappel ne changent pas.
        var stored = built.Clone();
        stored.Id = "abc"; stored.Notified = true; stored.Source = "ics"; stored.Uid = "uid-1";
        Assert.True(AgendaFormat.TryBuild(day, "Dentiste (renommé)", false, "14:30", "15:15", "#FFE5706B", 15, stored, out var renamed, out _));
        Assert.Equal(("abc", true, "ics", "uid-1"), (renamed.Id, renamed.Notified, renamed.Source, renamed.Uid));
        Assert.True(AgendaFormat.TryBuild(day, "Dentiste", false, "16:00", "", "#FFE5706B", 15, stored, out var moved, out _));
        Assert.False(moved.Notified);
        Assert.True(AgendaFormat.TryBuild(day, "Dentiste", false, "14:30", "", "#FFE5706B", 30, stored, out var other, out _));
        Assert.False(other.Notified);
        Assert.True(stored.Notified); // l'original n'est pas touché
    }

    // ---------- Rappels ----------

    [Fact]
    public void HeureDuRappel_ParEvenement_EtJourneeEntiere()
    {
        var start = new DateTime(2026, 12, 14, 14, 30, 0);
        Assert.Null(AgendaFormat.ReminderTime(Timed("x", start)));
        Assert.Equal(start, AgendaFormat.ReminderTime(Timed("x", start, 0)));
        Assert.Equal(start.AddMinutes(-5), AgendaFormat.ReminderTime(Timed("x", start, 5)));
        Assert.Equal(start.AddHours(-1), AgendaFormat.ReminderTime(Timed("x", start, 60)));
        Assert.Equal(start.AddDays(-1), AgendaFormat.ReminderTime(Timed("x", start, 1440)));
        // Journée entière : 9 h le jour même, 9 h la veille pour « 1 jour avant ».
        Assert.Equal(new DateTime(2026, 12, 14, 9, 0, 0), AgendaFormat.ReminderTime(AllDay("x", start, 0)));
        Assert.Equal(new DateTime(2026, 12, 13, 9, 0, 0), AgendaFormat.ReminderTime(AllDay("x", start, 1440)));
        Assert.Equal(new int?[] { null, 0, 5, 15, 30, 60, 1440 }, AgendaFormat.ReminderOptions.Select(o => o.Minutes));
    }

    [Fact]
    public void Rappels_Du_DejaNotifie_PasEncore_Manque_MoinsEtPlusDUneHeure()
    {
        var start = new DateTime(2026, 12, 14, 14, 30, 0);
        var due = Timed("Du", start, 15);                       // sonne à 14:15
        var future = Timed("Futur", start, 5);                   // sonne à 14:25
        var done = Timed("Déjà fait", start, 15); done.Notified = true;
        var none = Timed("Sans rappel", start);
        var events = new[] { due, future, done, none };

        var batch = AgendaFormat.DueReminders(events, new DateTime(2026, 12, 14, 14, 16, 0));
        Assert.Equal(new[] { "Du" }, batch.Show.Select(e => e.Title));
        Assert.Empty(batch.Expired);

        // Avant l'heure : rien.
        Assert.True(AgendaFormat.DueReminders(events, new DateTime(2026, 12, 14, 14, 14, 59)).IsEmpty);

        // Manqué depuis moins d'une heure : donné ; depuis une heure ou plus : classé sans rien montrer.
        var missed = AgendaFormat.DueReminders(new[] { Timed("A", start, 0) }, start.AddMinutes(59));
        Assert.Single(missed.Show);
        var tooOld = AgendaFormat.DueReminders(new[] { Timed("B", start, 0) }, start.AddMinutes(60));
        Assert.Empty(tooOld.Show);
        Assert.Single(tooOld.Expired);
        var muchLater = AgendaFormat.DueReminders(new[] { Timed("C", start, 0) }, start.AddDays(3));
        Assert.Empty(muchLater.Show);
        Assert.Single(muchLater.Expired);
    }

    [Fact]
    public void Alerte_UnSeulRappel_OuUneAlerteGroupee()
    {
        var now = new DateTime(2026, 12, 14, 14, 16, 0);
        var one = AgendaFormat.ReminderAlert(new[] { Timed("Dentiste", new DateTime(2026, 12, 14, 14, 30, 0), 15) }, now);
        Assert.Equal(AlertKind.Agenda, one.Kind);
        Assert.Equal("Dentiste", one.Title);
        Assert.Equal("Aujourd'hui à 14:30.", one.Message);
        Assert.Equal("14:30", one.Value);

        var many = AgendaFormat.ReminderAlert(Enumerable.Range(0, 5).Select(i => Timed("R" + i, new DateTime(2026, 12, 14, 15 + i, 0, 0), 0)).ToList(), now);
        Assert.Equal(AlertKind.Agenda, many.Kind);
        Assert.Equal("5 rendez-vous à venir", many.Title);
        Assert.Contains("et 2 autres", many.Message);
        Assert.Equal("5", many.Value);

        var sample = AlertMonitor.Sample(AlertKind.Agenda, new AlertSettings());
        Assert.Equal(AlertKind.Agenda, sample.Kind);
        Assert.True(new AlertSettings().AgendaEnabled);
    }

    // ---------- Service et agenda.json ----------

    [Fact]
    public void Fichier_EmplacementDuDossierDeDonnees()
    {
        Assert.Equal(Path.Combine(AppPaths.DataDir, "agenda.json"), AppPaths.AgendaFile);
        Assert.StartsWith(TestEnvironment.DataDir, AppPaths.AgendaFile);
    }

    [Fact]
    public void Service_AllerRetour_ConserveTousLesChamps_DontSourceEtUid()
    {
        var path = TempFile();
        var service = new AgendaService(path);
        var changes = 0;
        service.Changed += () => changes++;
        var a = service.Add(new AgendaEvent
        {
            Title = "Réunion", Start = new DateTime(2026, 12, 14, 10, 0, 0), End = new DateTime(2026, 12, 14, 11, 30, 0), Color = "#FFA77BFF",
            ReminderMinutes = 30, Source = "ics", Uid = "abc@exemple.org"
        });
        var b = service.Add(AllDay("Férié", new DateTime(2026, 12, 25)));
        Assert.Equal(2, changes);
        Assert.NotEqual(a.Id, b.Id);
        Assert.False(string.IsNullOrEmpty(a.Id));
        Assert.True(File.Exists(path));
        Assert.False(File.Exists(path + ".tmp"));

        var back = new AgendaService(path);
        Assert.Equal(2, back.Count);
        var r = back.Find(a.Id)!;
        Assert.Equal(("Réunion", new DateTime(2026, 12, 14, 10, 0, 0), new DateTime(2026, 12, 14, 11, 30, 0), "#FFA77BFF", 30, "ics", "abc@exemple.org"),
            (r.Title, r.Start, r.End!.Value, r.Color, r.ReminderMinutes!.Value, r.Source, r.Uid));
        Assert.True(back.Find(b.Id)!.AllDay);

        r.Title = "Réunion déplacée";
        Assert.True(service.Update(r));
        Assert.Equal("Réunion déplacée", new AgendaService(path).Find(a.Id)!.Title);
        Assert.False(service.Update(new AgendaEvent { Id = "inconnu", Start = DateTime.Now }));
        Assert.True(service.Remove(b.Id));
        Assert.False(service.Remove(b.Id));
        Assert.Single(new AgendaService(path).Events);
        Assert.Equal(4, changes);
    }

    [Fact]
    public void Service_FichierAbsent_Vide_SansCreerDeFichier()
    {
        var path = TempFile();
        var service = new AgendaService(path);
        Assert.Equal(0, service.Count);
        Assert.False(File.Exists(path));
        Assert.Empty(new AgendaService().Events); // en mémoire seulement
    }

    [Fact]
    public void Service_FichierCorrompu_RepartVide_GardeUneCopie_EtResteUtilisable()
    {
        var path = TempFile();
        File.WriteAllText(path, "{ ceci n'est pas du json ::: ");
        var service = new AgendaService(path);
        Assert.Equal(0, service.Count);
        var folder = Path.GetDirectoryName(path)!;
        Assert.Contains(Directory.GetFiles(folder), f => Path.GetFileName(f).StartsWith("agenda.corrupt-"));

        service.Add(Timed("Après la panne", new DateTime(2026, 12, 14, 9, 0, 0)));
        Assert.Single(new AgendaService(path).Events);

        // JSON valide mais d'une autre forme, ou liste nulle : vide sans plantage.
        File.WriteAllText(path, "null");
        Assert.Equal(0, new AgendaService(path).Count);
        File.WriteAllText(path, "{\"Version\":1,\"Events\":null}");
        Assert.Equal(0, new AgendaService(path).Count);
    }

    [Fact]
    public void Service_FichierIncomplet_RepareLesIdentifiantsEtLesValeurs()
    {
        var path = TempFile();
        File.WriteAllText(path, JsonSerializer.Serialize(new AgendaData
        {
            Events =
            {
                new AgendaEvent { Id = "x", Title = "A", Start = new DateTime(2026, 12, 14, 9, 0, 0), Color = "bizarre", ReminderMinutes = -5 },
                new AgendaEvent { Id = "x", Title = "B (même identifiant)", Start = new DateTime(2026, 12, 14, 10, 0, 0), End = new DateTime(2026, 12, 14, 9, 0, 0) },
                new AgendaEvent { Id = "", Title = "C (sans identifiant)", Start = new DateTime(2026, 12, 14, 11, 0, 0), Source = "" },
                new AgendaEvent { Id = "sans-date", Title = "D" },
                new AgendaEvent { Id = "j", Title = "E", Start = new DateTime(2026, 12, 15, 17, 0, 0), AllDay = true },
            }
        }));
        var service = new AgendaService(path);
        Assert.Equal(4, service.Count); // D (sans date) ignoré
        var events = service.Events;
        Assert.Equal(4, events.Select(e => e.Id).Distinct().Count());
        Assert.All(events, e => Assert.False(string.IsNullOrWhiteSpace(e.Id)));
        var a = events.First(e => e.Title == "A");
        Assert.Equal(AgendaColors.Default, a.Color);
        Assert.Null(a.ReminderMinutes);
        Assert.Null(events.First(e => e.Title.StartsWith("B")).End);
        Assert.Equal(AgendaSources.Local, events.First(e => e.Title.StartsWith("C")).Source);
        Assert.Equal(new DateTime(2026, 12, 15), events.First(e => e.Title == "E").Start);
    }

    [Fact]
    public void Service_Rappels_MarquesAvantAffichage_JamaisRedonnes_MemeApresRedemarrage()
    {
        var path = TempFile();
        var start = new DateTime(2026, 12, 14, 14, 30, 0);
        var service = new AgendaService(path);
        service.Add(Timed("Dentiste", start, 15));
        service.Add(Timed("Sans rappel", start));

        Assert.Empty(service.CheckReminders(start.AddMinutes(-16)));          // pas encore
        var shown = service.CheckReminders(start.AddMinutes(-14));            // 14:16 : dû
        Assert.Equal("Dentiste", Assert.Single(shown).Title);
        Assert.Empty(service.CheckReminders(start.AddMinutes(-13)));          // déjà donné

        var restarted = new AgendaService(path);                              // redémarrage
        Assert.True(restarted.Events.First(e => e.Title == "Dentiste").Notified);
        Assert.Empty(restarted.CheckReminders(start.AddMinutes(-10)));
    }

    [Fact]
    public void Service_RappelsManques_AuDemarrage_MoinsDUneHeureDonne_PlusAncienIgnore()
    {
        var path = TempFile();
        var start = new DateTime(2026, 12, 14, 14, 0, 0);
        var service = new AgendaService(path);
        service.Add(Timed("Récent", start, 0));                 // sonnait à 14:00
        service.Add(Timed("Ancien", start.AddDays(-1), 0));     // sonnait hier
        service.Add(Timed("Presque", start.AddMinutes(-70), 15)); // sonnait à 12:35 (plus d'une heure avant 14:00 + 30)

        var startup = new AgendaService(path);                  // le démarrage relit le fichier
        var now = start.AddMinutes(40);                         // 14:40
        var due = startup.CheckReminders(now);
        Assert.Equal(new[] { "Récent" }, due.Select(e => e.Title));
        // Les rappels trop anciens sont classés : ils ne reviendront jamais, même plus tard.
        Assert.Empty(startup.CheckReminders(now.AddMinutes(1)));
        Assert.Empty(new AgendaService(path).CheckReminders(now.AddHours(2)));
        Assert.All(new AgendaService(path).Events, e => Assert.True(e.Notified));
    }

    [Fact]
    public void Service_ModifierLeDebutRearmeLeRappel_ViaLeFormulaire()
    {
        var path = TempFile();
        var start = new DateTime(2026, 12, 14, 14, 30, 0);
        var service = new AgendaService(path);
        var e = service.Add(Timed("RDV", start, 0));
        Assert.Single(service.CheckReminders(start));
        Assert.Empty(service.CheckReminders(start.AddMinutes(1)));

        Assert.True(AgendaFormat.TryBuild(start.Date, "RDV", false, "18:00", "", null, 0, service.Find(e.Id), out var moved, out _));
        service.Update(moved);
        Assert.Empty(service.CheckReminders(start.AddHours(1)));
        Assert.Single(service.CheckReminders(start.AddHours(3.5)));
    }

    // ---------- Réglages et inspecteur ----------

    [Fact]
    public void Reglages_ParDefaut_Bornes_EtSerialises()
    {
        var s = new ExtraWidgetSettings();
        Assert.Equal(("monday", false, true, true, 3), (s.CalendarFirstDay, s.CalendarWeekNumbers, s.CalendarHolidays, s.CalendarEventDots, s.CalendarUpcoming));
        s.CalendarUpcoming = 99;
        Assert.Equal(10, s.CalendarUpcoming);
        s.CalendarUpcoming = -2;
        Assert.Equal(0, s.CalendarUpcoming);
        s.CalendarFirstDay = "n'importe quoi";
        Assert.Equal("monday", s.CalendarFirstDay);

        s.CalendarFirstDay = "sunday"; s.CalendarWeekNumbers = true; s.CalendarHolidays = false; s.CalendarEventDots = false; s.CalendarUpcoming = 5;
        var back = JsonSerializer.Deserialize<ExtraWidgetSettings>(JsonSerializer.Serialize(s))!;
        Assert.Equal(("sunday", true, false, false, 5), (back.CalendarFirstDay, back.CalendarWeekNumbers, back.CalendarHolidays, back.CalendarEventDots, back.CalendarUpcoming));
        // Une configuration d'avant l'agenda se relit avec les valeurs par défaut.
        var old = JsonSerializer.Deserialize<ExtraWidgetSettings>("{\"ClockHour12\":true}")!;
        Assert.Equal(("monday", 3), (old.CalendarFirstDay, old.CalendarUpcoming));
    }

    [Fact]
    public void Catalogue_ProprietesCalendrier_ExposeesParLInspecteur()
    {
        var keys = new[] { "calendar.firstDay", "calendar.weekNumbers", "calendar.holidays", "calendar.dots", "calendar.upcoming" };
        foreach (var key in keys) Assert.Equal("calendar", StyleCatalog.Get(key).Module);
        Assert.Equal(2, StyleCatalog.Get("calendar.firstDay").Choices.Count);
        Assert.Equal(10, StyleCatalog.Get("calendar.upcoming").Max);

        var sources = new InspectorSources
        {
            Theme = StyleAdapters.CreateDefault(), Module = new ModuleAppearance(), ModuleId = "calendar", Extra = new ExtraWidgetSettings(),
            SensorBars = new SensorBarsSettings(), Search = new SearchBarSettings()
        };
        var model = InspectorModel.ForModule(sources);
        foreach (var key in keys) Assert.NotNull(model.Find(key));
        model.Find("calendar.firstDay")!.Set("sunday");
        model.Find("calendar.weekNumbers")!.Set(true);
        model.Find("calendar.upcoming")!.Set(6.0);
        Assert.Equal(("sunday", true, 6), (sources.Extra!.CalendarFirstDay, sources.Extra.CalendarWeekNumbers, sources.Extra.CalendarUpcoming));
        Assert.True(model.Find("calendar.upcoming")!.IsModified);
    }

    // ---------- Rendu du module (thread STA) ----------

    private static BitmapSource Render(FrameworkElement element)
    {
        element.Measure(new Size(2000, 2000));
        element.Arrange(new Rect(element.DesiredSize));
        element.UpdateLayout();
        var bitmap = new RenderTargetBitmap(Math.Max(1, (int)element.DesiredSize.Width), Math.Max(1, (int)element.DesiredSize.Height), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);
        return bitmap;
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var deeper in Descendants<T>(child)) yield return deeper;
        }
    }

    private static List<TextBlock> Texts(DependencyObject root, string key)
        => Descendants<TextBlock>(root).Where(t => TextPart.GetKey(t) == key).ToList();

    private static readonly DateTime Today = new(2026, 12, 13, 10, 0, 0);

    private static AgendaService SampleAgenda()
    {
        var agenda = new AgendaService();
        agenda.Add(new AgendaEvent { Title = "Dentiste", Start = new DateTime(2026, 12, 14, 15, 0, 0), Color = "#FFE5706B" });
        agenda.Add(new AgendaEvent { Title = "Café", Start = new DateTime(2026, 12, 14, 9, 0, 0), Color = "#FF58B77D" });
        agenda.Add(new AgendaEvent { Title = "Anniversaire", Start = new DateTime(2026, 12, 20), AllDay = true, Color = "#FFA77BFF" });
        agenda.Add(new AgendaEvent { Title = "Réveillon", Start = new DateTime(2026, 12, 31, 20, 0, 0) });
        agenda.Add(new AgendaEvent { Title = "Hier", Start = new DateTime(2026, 12, 12, 9, 0, 0) });
        return agenda;
    }

    [Fact]
    public void Module_Rendu_GrilleDuMois_PastillesFeriesEtListe()
    {
        RunOnSta(() =>
        {
            var widget = new CalendarWidgetContent(new ExtraWidgetSettings(), SampleAgenda());
            widget.Tick(Today);
            var image = Render(widget);
            Assert.True(image.PixelWidth >= 250 && image.PixelHeight > 250);

            var keys = Movable.FindAll(widget).Select(Movable.GetKey).ToList();
            foreach (var key in new[] { "month", "nav", "weekdays", "grid", "upcoming" }) Assert.Contains(key, keys);

            Assert.Equal("Décembre 2026", Texts(widget, "month").Single().Text);
            Assert.Equal(new[] { "L", "M", "M", "J", "V", "S", "D" }, Texts(widget, "weekday").Select(t => t.Text));
            var days = Texts(widget, "day");
            Assert.Equal(42, days.Count);
            Assert.Equal("30", days[0].Text); // lundi 30 novembre
            Assert.Empty(Texts(widget, "weeknum"));

            // Pastilles : 14 déc. (2 couleurs), 20 déc. (1), 31 déc. (1, couleur par défaut) ; « Hier » est aussi sur la grille (12 déc.).
            var dots = Descendants<Ellipse>(widget).Count(e => e.Width == 4 && e.Height == 4);
            Assert.Equal(2 + 1 + 1 + 1, dots);

            // Noël en couleur de jour férié ; un jour ordinaire non.
            var noel = days.Single(t => t.Text == "25");
            Assert.Equal(Color.FromRgb(0xE8, 0xA0, 0x4C), Assert.IsType<SolidColorBrush>(noel.Foreground).Color);
            var tip = Descendants<Border>(widget).Select(b => b.ToolTip as string).Where(s => s is not null).ToList();
            Assert.Contains(tip, s => s!.Contains("Noël"));
            Assert.Contains(tip, s => s!.Contains("Dentiste") && s.Contains("Café"));

            // Prochains rendez-vous : 3 par défaut, dans l'ordre, sans l'événement passé.
            Assert.Equal(new[] { "Café", "Dentiste", "Anniversaire" }, Texts(widget, "event").Select(t => t.Text));
            Assert.Equal("Dem. · 09:00", Texts(widget, "eventTime").First().Text);

            // Cibles de clic portées par les éléments (DataContext) : jours, rendez-vous, flèches.
            var targets = Descendants<Border>(widget).Select(b => b.DataContext).OfType<CalendarTarget>().Distinct().ToList(); // les éléments internes héritent du DataContext
            Assert.Equal(42, targets.Count(t => t.Kind == CalendarTargetKind.Day));
            Assert.Equal(3, targets.Count(t => t.Kind == CalendarTargetKind.Event && t.EventId is not null));
            Assert.Equal(1, targets.Count(t => t.Kind == CalendarTargetKind.Previous));
            Assert.Equal(1, targets.Count(t => t.Kind == CalendarTargetKind.Next));
            Assert.Equal(1, targets.Count(t => t.Kind == CalendarTargetKind.Today));

            // Option fériés coupée.
            widget.Apply(new ExtraWidgetSettings { CalendarHolidays = false });
            Render(widget);
            Assert.NotEqual(Color.FromRgb(0xE8, 0xA0, 0x4C), (Texts(widget, "day").Single(t => t.Text == "25").Foreground as SolidColorBrush)?.Color);
            // Pastilles coupées.
            widget.Apply(new ExtraWidgetSettings { CalendarEventDots = false });
            Render(widget);
            Assert.Equal(0, Descendants<Ellipse>(widget).Count(e => e.Width == 4));
        });
    }

    [Fact]
    public void Module_Navigation_Mois_RetourAujourdhui_EtChangementDeJour()
    {
        RunOnSta(() =>
        {
            var widget = new CalendarWidgetContent(new ExtraWidgetSettings(), SampleAgenda());
            widget.Tick(Today);
            Render(widget);
            Assert.Equal(new DateTime(2026, 12, 1), widget.ShownMonth);

            Assert.True(widget.HandleClick(new CalendarTarget(CalendarTargetKind.Next, DateTime.MinValue)));
            Render(widget);
            Assert.Equal("Janvier 2027", Texts(widget, "month").Single().Text);
            Assert.Equal("28", Texts(widget, "day")[0].Text); // lundi 28 décembre
            // Pas de pastille sur janvier (aucun événement), la liste des prochains rendez-vous reste la même.
            Assert.Equal(0, Descendants<Ellipse>(widget).Count(e => e.Width == 4) - 1); // seul le 31 déc. visible (ligne de décembre)

            widget.Navigate(-3);
            Assert.Equal("Octobre 2026", Texts(widget, "month").Single().Text);
            widget.HandleClick(new CalendarTarget(CalendarTargetKind.Previous, DateTime.MinValue));
            Assert.Equal("Septembre 2026", Texts(widget, "month").Single().Text);
            widget.HandleClick(new CalendarTarget(CalendarTargetKind.Today, DateTime.MinValue));
            Assert.Equal(new DateTime(2026, 12, 1), widget.ShownMonth);
            Assert.False(widget.HandleClick(null));
            Assert.False(widget.HandleClick("autre chose"));

            // Le mois affiché suit la date quand on regarde le mois en cours ; il reste là où on l'a mis sinon.
            widget.Tick(new DateTime(2027, 1, 1, 0, 0, 5));
            Assert.Equal(new DateTime(2027, 1, 1), widget.ShownMonth);
            widget.Navigate(-3);
            widget.Tick(new DateTime(2027, 1, 2, 8, 0, 0));
            Assert.Equal(new DateTime(2026, 10, 1), widget.ShownMonth);
        });
    }

    [Fact]
    public void Module_ClicSurUnJour_OuvreLAjout_ClicSurUneFleche_ChangeLeMois()
    {
        RunOnSta(() =>
        {
            var agenda = SampleAgenda();
            var widget = new CalendarWidgetContent(new ExtraWidgetSettings(), agenda);
            widget.Tick(Today);
            var window = new Window { Content = widget, Left = 30000, Top = 30000, ShowInTaskbar = false, SizeToContent = SizeToContent.WidthAndHeight, WindowStyle = WindowStyle.None };
            try
            {
                window.Show();
                window.UpdateLayout();

                // Même chemin que WidgetWindow : élément touché sous le pointeur (le DataContext de la case, même si on touche son texte),
                // puis transmission au calendrier comme le fait WidgetManager.RunClickAction.
                void Click(UIElement target)
                {
                    var point = target.TransformToAncestor(window).Transform(new Point(((FrameworkElement)target).ActualWidth / 2, ((FrameworkElement)target).ActualHeight / 2));
                    var item = WidgetWindow.FindItemAt(window, point, window.DataContext);
                    Assert.IsType<CalendarTarget>(item);
                    Assert.True(WidgetManager.ClickRuns("calendar", item, settingsOpen: false));
                    Assert.True(widget.HandleClick(item));
                    window.UpdateLayout();
                }
                UIElement Arrow(CalendarTargetKind kind) => Descendants<Border>(widget).First(b => b.DataContext is CalendarTarget t && t.Kind == kind);

                Click(Arrow(CalendarTargetKind.Next));
                Assert.Equal(new DateTime(2027, 1, 1), widget.ShownMonth);
                Click(Arrow(CalendarTargetKind.Previous));
                Assert.Equal(new DateTime(2026, 12, 1), widget.ShownMonth);

                // Le numéro d'un jour (le texte, pas la case) ouvre l'ajout sur ce jour.
                Click(Texts(widget, "day").First(t => t.Text == "16"));
                var editor = AgendaEditorWindow.Current;
                Assert.NotNull(editor);
                Assert.Equal(new DateTime(2026, 12, 16), editor!.Day);
                editor.Close();
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Module_Clic_ParametresOuverts_SeulsLesElementsDuCalendrierAgissent()
    {
        var target = new CalendarTarget(CalendarTargetKind.Next, DateTime.MinValue);
        Assert.True(WidgetManager.ClickRuns("calendar", target, settingsOpen: true));
        Assert.False(WidgetManager.ClickRuns("calendar", null, settingsOpen: true));
        Assert.False(WidgetManager.ClickRuns("cpu", target, settingsOpen: true));
        Assert.True(WidgetManager.ClickRuns("cpu", null, settingsOpen: false));
    }

    [Fact]
    public void Module_PremierJour_NumerosDeSemaine_ListeMasquee()
    {
        RunOnSta(() =>
        {
            var settings = new ExtraWidgetSettings { CalendarFirstDay = "sunday", CalendarWeekNumbers = true };
            var widget = new CalendarWidgetContent(settings, SampleAgenda());
            widget.Tick(Today);
            Render(widget);
            Assert.Equal("D", Texts(widget, "weekday")[0].Text);
            Assert.Equal("29", Texts(widget, "day")[0].Text); // dimanche 29 novembre
            var weeks = Texts(widget, "weeknum").Select(t => t.Text).ToList();
            Assert.Equal("Sem.", weeks[0]);
            Assert.Equal(new[] { "49", "50", "51", "52", "53", "1" }, weeks.Skip(1));
            Assert.True(widget.Width >= 280);

            // Lundi en premier : mêmes numéros ; liste coupée.
            settings.CalendarFirstDay = "monday"; settings.CalendarUpcoming = 0;
            widget.Apply(settings);
            Render(widget);
            Assert.Equal("L", Texts(widget, "weekday")[0].Text);
            Assert.Equal("30", Texts(widget, "day")[0].Text);
            Assert.Equal(new[] { "49", "50", "51", "52", "53", "1" }, Texts(widget, "weeknum").Skip(1).Select(t => t.Text));
            Assert.Empty(Texts(widget, "event"));
            Assert.Equal(Visibility.Collapsed, Descendants<StackPanel>(widget).First(p => Movable.GetKey(p) == "upcoming").Visibility);

            // Sans numéros : plus de colonne.
            settings.CalendarWeekNumbers = false; settings.CalendarUpcoming = 2;
            widget.Apply(settings);
            Render(widget);
            Assert.Empty(Texts(widget, "weeknum"));
            Assert.Equal(2, Texts(widget, "event").Count);
        });
    }

    [Fact]
    public void Module_SuitLAgenda_AjoutSuppressionEtListeVide()
    {
        RunOnSta(() =>
        {
            var agenda = new AgendaService();
            var widget = new CalendarWidgetContent(new ExtraWidgetSettings(), agenda);
            widget.Tick(Today);
            Render(widget);
            Assert.Empty(Texts(widget, "event"));
            Assert.Contains("Aucun rendez-vous", Texts(widget, "eventTime").Single().Text);
            Assert.Equal(0, Descendants<Ellipse>(widget).Count(e => e.Width == 4));

            var added = agenda.Add(new AgendaEvent { Title = "Nouveau", Start = new DateTime(2026, 12, 16, 12, 0, 0), Color = "#FFF0A04B" });
            Render(widget);
            Assert.Equal("Nouveau", Texts(widget, "event").Single().Text);
            Assert.Equal(1, Descendants<Ellipse>(widget).Count(e => e.Width == 4));

            agenda.Remove(added.Id);
            Render(widget);
            Assert.Empty(Texts(widget, "event"));
            Assert.Equal(0, Descendants<Ellipse>(widget).Count(e => e.Width == 4));

            // Un rendez-vous qui se termine sort de la liste à la minute suivante.
            agenda.Add(new AgendaEvent { Title = "Bref", Start = new DateTime(2026, 12, 13, 10, 30, 0) });
            Assert.Single(Texts(widget, "event"));
            widget.Tick(new DateTime(2026, 12, 13, 10, 31, 0));
            Assert.Empty(Texts(widget, "event"));
        });
    }

    [Fact]
    public void Module_SansFenetre_NeRetientPasLAgenda_Et_AfficheSeulementSurLaSwitch()
    {
        RunOnSta(() =>
        {
            var agenda = new AgendaService();
            WeakReference Make()
            {
                var w = new CalendarWidgetContent(new ExtraWidgetSettings(), agenda);
                w.Tick(Today);
                Render(w);
                return new WeakReference(w);
            }
            var weak = Make();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Assert.False(weak.IsAlive); // l'abonnement à l'agenda ne retient pas le module
            agenda.Add(new AgendaEvent { Title = "Sans module", Start = Today.AddDays(1) }); // ne plante pas
        });
    }

    // ---------- Fenêtre de l'éditeur ----------

    [Fact]
    public void Editeur_AjouterModifierSupprimer_PlusieursEvenementsParJour()
    {
        RunOnSta(() =>
        {
            var agenda = new AgendaService();
            var day = new DateTime(2026, 12, 14);
            var window = AgendaEditorWindow.Open(agenda, day);
            Assert.NotNull(window);
            try
            {
                Assert.Equal(day, window!.Day);
                Assert.Null(window.EditingId);
                Assert.False(window.DeleteVisible);

                // Titre vide refusé.
                Assert.False(window.SaveCurrent());
                Assert.Contains("titre", window.ErrorMessage);

                window.TitleText = "Dentiste";
                window.StartText = "14h30";
                window.EndText = "15:15";
                window.ColorHex = "#FFE5706B";
                window.ReminderIndex = 3; // 15 minutes avant
                Assert.True(window.SaveCurrent());
                Assert.Equal("", window.ErrorMessage);
                var first = Assert.Single(agenda.Events);
                Assert.Equal(("Dentiste", new DateTime(2026, 12, 14, 14, 30, 0), 15, "#FFE5706B"), (first.Title, first.Start, first.ReminderMinutes!.Value, first.Color));
                Assert.Equal(new DateTime(2026, 12, 14, 15, 15, 0), first.End);

                // Formulaire remis à vide : un second événement le même jour.
                Assert.Null(window.EditingId);
                window.TitleText = "Anniversaire";
                window.AllDayChecked = true;
                Assert.True(window.SaveCurrent());
                Assert.Equal(2, agenda.On(day).Count);
                Assert.Equal(2, window.ListedEvents);

                // Réouverture sur le premier événement : le formulaire est rempli, la modification l'écrase.
                var reopened = AgendaEditorWindow.Open(agenda, day, first.Id);
                Assert.Same(window, reopened); // une seule fenêtre
                Assert.Equal(first.Id, window.EditingId);
                Assert.Equal(("Dentiste", "14:30", "15:15", 3), (window.TitleText, window.StartText, window.EndText, window.ReminderIndex));
                Assert.True(window.DeleteVisible);
                window.TitleText = "Dentiste (annulé)";
                window.ReminderIndex = 0;
                Assert.True(window.SaveCurrent());
                Assert.Equal(2, agenda.Count);
                var changed = agenda.Find(first.Id)!;
                Assert.Equal("Dentiste (annulé)", changed.Title);
                Assert.Null(changed.ReminderMinutes);

                // Suppression.
                var other = agenda.Events.First(e => e.AllDay);
                AgendaEditorWindow.Open(agenda, day, other.Id);
                Assert.True(window.AllDayChecked);
                Assert.True(window.DeleteCurrent());
                Assert.Equal(1, agenda.Count);
                Assert.Null(window.EditingId);

                // Heure de fin avant le début : refusée.
                window.TitleText = "Mal saisi";
                window.AllDayChecked = false;
                window.StartText = "10:00";
                window.EndText = "09:00";
                Assert.False(window.SaveCurrent());
                Assert.Contains("fin", window.ErrorMessage);
                Assert.Equal(1, agenda.Count);
            }
            finally
            {
                window?.Close();
            }
        });
    }

    [Fact]
    public void Editeur_EvenementD_UnAutreJour_OuInconnu_OuvreUnFormulaireVide()
    {
        RunOnSta(() =>
        {
            var agenda = new AgendaService();
            var e = agenda.Add(new AgendaEvent { Title = "Lundi", Start = new DateTime(2026, 12, 14, 9, 0, 0) });
            var window = AgendaEditorWindow.Open(agenda, new DateTime(2026, 12, 15), e.Id);
            try
            {
                Assert.Null(window!.EditingId); // l'événement n'est pas de ce jour
                window.ShowDay(new DateTime(2026, 12, 14), "inconnu");
                Assert.Null(window.EditingId);
                window.ShowDay(new DateTime(2026, 12, 14), e.Id);
                Assert.Equal(e.Id, window.EditingId);
                Assert.Equal("09:00", window.StartText);
            }
            finally
            {
                window?.Close();
            }
        });
    }
}
