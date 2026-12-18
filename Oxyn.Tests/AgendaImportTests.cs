using System.IO;
using System.Net.Http;
using System.Text.Json;
using Oxyn.Infrastructure;
using Oxyn.Services;
using Xunit;

namespace Oxyn.Tests;

/// <summary>Import d'agendas externes : analyseur ICS, fichier .ics, abonnements en ligne (sans réseau), secrets et rappels.</summary>
public class AgendaImportTests
{
    private static readonly TimeZoneInfo Paris = TimeZoneInfo.FindSystemTimeZoneById("Romance Standard Time");
    private static readonly DateTime From = new(2026, 1, 1), To = new(2027, 12, 31);

    private static IcsResult Parse(string body, DateTime? from = null, DateTime? to = null)
        => IcsParser.Parse("BEGIN:VCALENDAR\r\nVERSION:2.0\r\n" + body + "END:VCALENDAR\r\n", from ?? From, to ?? To, Paris);

    private static string Event(string lines) => "BEGIN:VEVENT\r\n" + lines + "END:VEVENT\r\n";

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

    // ---------- Analyse : lignes, textes ----------

    [Fact]
    public void Parse_UnfoldsLinesAndUnescapesText()
    {
        var r = Parse(Event("UID:a1\r\nSUMMARY:Réunion\\, équipe\\; point\\nsu\r\n ite \\\\ ok\r\nDTSTART:20260401T090000\r\n"));
        var e = Assert.Single(r.Events);
        Assert.Equal("Réunion, équipe; point suite \\ ok", e.Title);
        Assert.True(r.IsCalendar);
    }

    [Fact]
    public void Parse_AllDayEvents()
    {
        var r = Parse(Event("UID:j1\r\nSUMMARY:Congés\r\nDTSTART;VALUE=DATE:20260320\r\nDTEND;VALUE=DATE:20260323\r\n")
                    + Event("UID:j2\r\nSUMMARY:Un jour\r\nDTSTART;VALUE=DATE:20260325\r\nDTEND;VALUE=DATE:20260326\r\n")
                    + Event("UID:j3\r\nSUMMARY:Sans fin\r\nDTSTART:20260327\r\n"));
        var multi = r.Events.Single(e => e.Uid == "j1");
        Assert.True(multi.AllDay);
        Assert.Equal(new DateTime(2026, 3, 20), multi.Start);
        Assert.Equal(new DateTime(2026, 3, 23), multi.End);   // fin exclusive, comme dans AgendaEvent
        Assert.Null(r.Events.Single(e => e.Uid == "j2").End);
        Assert.True(r.Events.Single(e => e.Uid == "j3").AllDay);
    }

    [Theory]
    [InlineData("DTSTART:20260615T120000Z", 2026, 6, 15, 14)]                                  // UTC, été : +2
    [InlineData("DTSTART:20261215T120000Z", 2026, 12, 15, 13)]                                 // UTC, hiver : +1
    [InlineData("DTSTART;TZID=Romance Standard Time:20260401T090000", 2026, 4, 1, 9)]          // nom Windows
    [InlineData("DTSTART;TZID=Europe/Paris:20260401T090000", 2026, 4, 1, 9)]                   // IANA
    [InlineData("DTSTART;TZID=America/New_York:20260115T090000", 2026, 1, 15, 15)]             // IANA, autre fuseau
    [InlineData("DTSTART;TZID=Eastern Standard Time:20260115T090000", 2026, 1, 15, 15)]        // nom Windows, autre fuseau
    [InlineData("DTSTART;TZID=\"(UTC+09:00) Tokyo\":20260115T090000", 2026, 1, 15, 1)]          // nom à décalage
    [InlineData("DTSTART:20260401T090000", 2026, 4, 1, 9)]                                     // heure flottante : horloge locale
    public void Parse_TimeZones(string dtstart, int y, int mo, int d, int hour)
    {
        var e = Assert.Single(Parse(Event($"UID:z\r\nSUMMARY:t\r\n{dtstart}\r\n")).Events);
        Assert.Equal(new DateTime(y, mo, d, hour, 0, 0), e.Start);
        Assert.False(e.AllDay);
    }

    [Fact]
    public void Parse_EndAndDuration()
    {
        var r = Parse(Event("UID:d1\r\nSUMMARY:a\r\nDTSTART:20260401T090000\r\nDTEND:20260401T103000\r\n")
                    + Event("UID:d2\r\nSUMMARY:b\r\nDTSTART:20260402T090000\r\nDURATION:PT1H30M\r\n")
                    + Event("UID:d3\r\nSUMMARY:c\r\nDTSTART:20260403T090000\r\nDTEND:20260403T080000\r\n")
                    + Event("UID:d4\r\nSUMMARY:d\r\nDTSTART;VALUE=DATE:20260404\r\nDURATION:P2D\r\n"));
        Assert.Equal(new DateTime(2026, 4, 1, 10, 30, 0), r.Events.Single(e => e.Uid == "d1").End);
        Assert.Equal(new DateTime(2026, 4, 2, 10, 30, 0), r.Events.Single(e => e.Uid == "d2").End);
        Assert.Null(r.Events.Single(e => e.Uid == "d3").End);   // fin avant le début : ignorée
        Assert.Equal(new DateTime(2026, 4, 6), r.Events.Single(e => e.Uid == "d4").End);
    }

    [Fact]
    public void Parse_IgnoresCancelledAndUnknownComponents()
    {
        var r = Parse("BEGIN:VTODO\r\nSUMMARY:tâche\r\nDTSTART:20260401T090000\r\nEND:VTODO\r\nBEGIN:VTIMEZONE\r\nTZID:X\r\nBEGIN:STANDARD\r\nDTSTART:19701025T030000\r\nEND:STANDARD\r\nEND:VTIMEZONE\r\n"
                    + Event("UID:c1\r\nSUMMARY:annulé\r\nSTATUS:CANCELLED\r\nDTSTART:20260401T090000\r\n")
                    + Event("UID:c2\r\nSUMMARY:ok\r\nSTATUS:CONFIRMED\r\nX-INCONNU;FOO=bar:valeur\r\nDTSTART:20260402T090000\r\n"));
        var e = Assert.Single(r.Events);
        Assert.Equal("c2", e.Uid);
        Assert.Equal(1, r.Ignored);
    }

    [Fact]
    public void Parse_EventWithoutUidGetsAStableOne()
    {
        var body = Event("SUMMARY:sans id\r\nDTSTART:20260401T090000\r\n");
        var a = Assert.Single(Parse(body).Events);
        var b = Assert.Single(Parse(body).Events);
        Assert.False(string.IsNullOrEmpty(a.Uid));
        Assert.Equal(a.Uid, b.Uid);
    }

    // ---------- Analyse : séries ----------

    private static List<DateTime> Starts(string rrule, string dtstart = "DTSTART:20260105T090000", string extra = "", DateTime? from = null, DateTime? to = null)
        => Parse(Event($"UID:s\r\nSUMMARY:série\r\n{dtstart}\r\nRRULE:{rrule}\r\n{extra}"), from, to).Events.Select(e => e.Start).OrderBy(d => d).ToList();

    [Fact]
    public void Rrule_DailyWithCountAndInterval()
    {
        Assert.Equal(new[] { new DateTime(2026, 1, 5, 9, 0, 0), new DateTime(2026, 1, 6, 9, 0, 0), new DateTime(2026, 1, 7, 9, 0, 0) }, Starts("FREQ=DAILY;COUNT=3"));
        Assert.Equal(new[] { new DateTime(2026, 1, 5, 9, 0, 0), new DateTime(2026, 1, 8, 9, 0, 0) }, Starts("FREQ=DAILY;INTERVAL=3;COUNT=2"));
    }

    [Fact]
    public void Rrule_WeeklyByDayWithUntil()
    {
        // Lundis et mercredis, jusqu'au 14 janvier inclus (UNTIL en UTC).
        var starts = Starts("FREQ=WEEKLY;BYDAY=MO,WE;UNTIL=20260114T235959Z");
        Assert.Equal(new[] { 5, 7, 12, 14 }, starts.Select(d => d.Day));
        Assert.Equal(new[] { 5, 12 }, Starts("FREQ=WEEKLY;INTERVAL=1;UNTIL=20260113").Select(d => d.Day));
        Assert.Equal(new[] { 5, 19 }, Starts("FREQ=WEEKLY;INTERVAL=2;COUNT=2").Select(d => d.Day));
    }

    [Fact]
    public void Rrule_MonthlyByDayOrdinalAndMonthDay()
    {
        // 2e mardi : 13 janvier, 10 février ; dernier vendredi : 30 janvier, 27 février ; le 31 : seulement les mois qui en ont un.
        Assert.Equal(new[] { new DateTime(2026, 1, 13, 9, 0, 0), new DateTime(2026, 2, 10, 9, 0, 0) }, Starts("FREQ=MONTHLY;BYDAY=2TU;COUNT=2"));
        Assert.Equal(new[] { 30, 27 }, Starts("FREQ=MONTHLY;BYDAY=-1FR;COUNT=2").Select(d => d.Day));
        Assert.Equal(new[] { 1, 3 }, Starts("FREQ=MONTHLY;BYMONTHDAY=31;COUNT=2", "DTSTART:20260131T090000").Select(d => d.Month));
        var last = Starts("FREQ=MONTHLY;BYMONTHDAY=-1;COUNT=2", "DTSTART:20260131T090000");
        Assert.Equal(new[] { new DateTime(2026, 1, 31, 9, 0, 0), new DateTime(2026, 2, 28, 9, 0, 0) }, last);
    }

    [Fact]
    public void Rrule_YearlyAndLeapDay()
    {
        var starts = Starts("FREQ=YEARLY;INTERVAL=1;COUNT=2", "DTSTART;VALUE=DATE:20260307");
        Assert.Equal(new[] { new DateTime(2026, 3, 7), new DateTime(2027, 3, 7) }, starts);
        Assert.Equal(new[] { 2028 }, Starts("FREQ=YEARLY;COUNT=2", "DTSTART:20240229T090000", from: new DateTime(2026, 1, 1), to: new DateTime(2030, 1, 1)).Select(d => d.Year));
    }

    [Fact]
    public void Rrule_ExdateRemovesOccurrenceButCountStillCountsIt()
    {
        var starts = Starts("FREQ=DAILY;COUNT=4", extra: "EXDATE:20260106T090000\r\n");
        Assert.Equal(new[] { 5, 7, 8 }, starts.Select(d => d.Day));
        var dateOnly = Starts("FREQ=DAILY;COUNT=3", extra: "EXDATE;VALUE=DATE:20260107\r\n");
        Assert.Equal(new[] { 5, 6 }, dateOnly.Select(d => d.Day));
        var several = Starts("FREQ=DAILY;COUNT=5", extra: "EXDATE:20260106T090000,20260107T090000\r\n");
        Assert.Equal(new[] { 5, 8, 9 }, several.Select(d => d.Day));
    }

    [Fact]
    public void Rrule_IsLimitedToTheWindowAndNeverRunsAway()
    {
        // Série quotidienne sans fin commencée il y a longtemps : seule la fenêtre est développée.
        var from = new DateTime(2026, 6, 1);
        var to = new DateTime(2026, 6, 30, 23, 59, 59);
        var starts = Starts("FREQ=DAILY", "DTSTART:20200101T080000", from: from, to: to);
        Assert.Equal(30, starts.Count);
        Assert.All(starts, d => Assert.InRange(d, from, to.AddDays(1)));
        // COUNT compte aussi les occurrences d'avant la fenêtre.
        Assert.Empty(Starts("FREQ=DAILY;COUNT=10", "DTSTART:20200101T080000", from: from, to: to));
        // Règle absurde ou inconnue : une occurrence au pire, jamais de blocage.
        Assert.Single(Starts("FREQ=SECONDLY", "DTSTART:20260601T080000", from: from, to: to));
        Assert.True(Starts("FREQ=DAILY;BYMONTH=2;BYMONTHDAY=30", "DTSTART:20260601T080000", from: from, to: new DateTime(2030, 1, 1)).Count == 0);
    }

    [Fact]
    public void Rrule_KeepsLocalTimeAcrossDaylightSavingOfItsOwnZone()
    {
        // 9 h à New York chaque lundi : à Paris 15 h, puis 14 h quand les États-Unis passent à l'heure d'été (8 mars), puis 15 h (29 mars, Europe).
        var starts = Starts("FREQ=WEEKLY;COUNT=5", "DTSTART;TZID=America/New_York:20260302T090000");
        Assert.Equal(new[] { 15, 14, 14, 14, 15 }, starts.Select(d => d.Hour));
        Assert.Equal(new DateTime(2026, 3, 2, 15, 0, 0), starts[0]);
        Assert.Equal(new DateTime(2026, 3, 30, 15, 0, 0), starts[4]);
    }

    [Fact]
    public void Recurrence_OverrideMovesOrCancelsAnOccurrence()
    {
        var body = Event("UID:serie\r\nSUMMARY:Point\r\nDTSTART:20260105T090000\r\nRRULE:FREQ=DAILY;COUNT=4\r\n")
                 + Event("UID:serie\r\nSUMMARY:Point déplacé\r\nRECURRENCE-ID:20260106T090000\r\nDTSTART:20260106T150000\r\n")
                 + Event("UID:serie\r\nSUMMARY:Point\r\nSTATUS:CANCELLED\r\nRECURRENCE-ID:20260107T090000\r\nDTSTART:20260107T090000\r\n");
        var events = Parse(body).Events.OrderBy(e => e.Start).ToList();
        Assert.Equal(new[] { 5, 6, 8 }, events.Select(e => e.Start.Day));
        Assert.Equal(new DateTime(2026, 1, 6, 15, 0, 0), events[1].Start);
        Assert.Equal("Point déplacé", events[1].Title);
        Assert.Equal(events.Count, events.Select(e => e.Key).Distinct().Count());
    }

    // ---------- Analyse : rappels ----------

    [Fact]
    public void Valarm_SimpleBecomesAReminderOtherwiseIgnored()
    {
        string Alarm(string trigger, string action = "DISPLAY") => $"BEGIN:VALARM\r\nACTION:{action}\r\nTRIGGER{trigger}\r\nDESCRIPTION:x\r\nEND:VALARM\r\n";
        int? Minutes(string alarms, string start = "DTSTART:20260401T090000")
            => Assert.Single(Parse(Event($"UID:r\r\nSUMMARY:r\r\n{start}\r\n{alarms}")).Events).ReminderMinutes;

        Assert.Equal(15, Minutes(Alarm(":-PT15M")));
        Assert.Equal(1440, Minutes(Alarm(":-P1D")));
        Assert.Equal(0, Minutes(Alarm(":PT0S")));
        Assert.Null(Minutes(Alarm(":-PT15M") + Alarm(":-PT1H")));                       // plusieurs rappels : ignorés
        Assert.Null(Minutes(Alarm(";RELATED=END:-PT15M")));                             // relatif à la fin : ignoré
        Assert.Null(Minutes(Alarm(";VALUE=DATE-TIME:20260401T080000Z")));               // date absolue : ignorée
        Assert.Null(Minutes(Alarm(":PT10M")));                                          // après le début : ignoré
        Assert.Null(Minutes(""));
        // Journée entière : OXYN sonne à 9 h. Un rappel ICS « 9 h avant minuit » (la veille à 15 h) vaut donc 9 h + 9 h = 18 h avant 9 h.
        Assert.Equal(540 + 540, Minutes(Alarm(":-PT9H"), "DTSTART;VALUE=DATE:20260401"));
    }

    // ---------- Analyse : exports typiques ----------

    private const string GoogleExport = """
        BEGIN:VCALENDAR
        PRODID:-//Google Inc//Google Calendar 70.9054//EN
        VERSION:2.0
        CALSCALE:GREGORIAN
        METHOD:PUBLISH
        X-WR-CALNAME:Famille
        X-WR-TIMEZONE:Europe/Paris
        BEGIN:VTIMEZONE
        TZID:Europe/Paris
        X-LIC-LOCATION:Europe/Paris
        BEGIN:DAYLIGHT
        TZOFFSETFROM:+0100
        TZOFFSETTO:+0200
        TZNAME:CEST
        DTSTART:19700329T020000
        RRULE:FREQ=YEARLY;BYMONTH=3;BYDAY=-1SU
        END:DAYLIGHT
        BEGIN:STANDARD
        TZOFFSETFROM:+0200
        TZOFFSETTO:+0100
        TZNAME:CET
        DTSTART:19701025T030000
        RRULE:FREQ=YEARLY;BYMONTH=10;BYDAY=-1SU
        END:STANDARD
        END:VTIMEZONE
        BEGIN:VEVENT
        DTSTART;TZID=Europe/Paris:20260506T183000
        DTEND;TZID=Europe/Paris:20260506T200000
        RRULE:FREQ=WEEKLY;BYDAY=WE;COUNT=3
        DTSTAMP:20260301T101500Z
        UID:7k2l9fa0e1b3c4d5@google.com
        CREATED:20260101T090000Z
        DESCRIPTION:Cours de natation\nApporter le sac
        LAST-MODIFIED:20260102T090000Z
        LOCATION:Piscine\, rue des Lilas
        SEQUENCE:0
        STATUS:CONFIRMED
        SUMMARY:Natation
        TRANSP:OPAQUE
        BEGIN:VALARM
        ACTION:DISPLAY
        DESCRIPTION:This is an event reminder
        TRIGGER:-P0DT0H30M0S
        END:VALARM
        END:VEVENT
        BEGIN:VEVENT
        DTSTART;VALUE=DATE:20260714
        DTEND;VALUE=DATE:20260715
        DTSTAMP:20260301T101500Z
        UID:fete-nationale@google.com
        SUMMARY:Fête nationale
        TRANSP:TRANSPARENT
        END:VEVENT
        BEGIN:VEVENT
        DTSTART:20260610T130000Z
        DTEND:20260610T140000Z
        DTSTAMP:20260301T101500Z
        UID:annule@google.com
        STATUS:CANCELLED
        SUMMARY:Rendez-vous annulé
        END:VEVENT
        END:VCALENDAR
        """;

    private const string OutlookExport = """
        BEGIN:VCALENDAR
        PRODID:Microsoft Exchange Server 2010
        VERSION:2.0
        METHOD:PUBLISH
        X-WR-CALNAME:Calendrier
        BEGIN:VTIMEZONE
        TZID:Romance Standard Time
        BEGIN:STANDARD
        DTSTART:16010101T030000
        TZOFFSETFROM:+0200
        TZOFFSETTO:+0100
        RRULE:FREQ=YEARLY;INTERVAL=1;BYDAY=-1SU;BYMONTH=10
        END:STANDARD
        BEGIN:DAYLIGHT
        DTSTART:16010101T020000
        TZOFFSETFROM:+0100
        TZOFFSETTO:+0200
        RRULE:FREQ=YEARLY;INTERVAL=1;BYDAY=-1SU;BYMONTH=3
        END:DAYLIGHT
        END:VTIMEZONE
        BEGIN:VEVENT
        UID:040000008200E00074C5B7101A82E00800000000A1B2C3D4E5F6
        SUMMARY;LANGUAGE=fr:Comité de pilotage
        DTSTART;TZID=Romance Standard Time:20260914T140000
        DTEND;TZID=Romance Standard Time:20260914T153000
        RRULE:FREQ=MONTHLY;COUNT=3;BYDAY=2MO
        EXDATE;TZID=Romance Standard Time:20261012T140000
        CLASS:PUBLIC
        PRIORITY:5
        DTSTAMP:20260901T080000Z
        TRANSP:OPAQUE
        STATUS:CONFIRMED
        SEQUENCE:0
        LOCATION;LANGUAGE=fr:Salle 3
        X-MICROSOFT-CDO-APPT-SEQUENCE:0
        X-MICROSOFT-CDO-BUSYSTATUS:BUSY
        X-MICROSOFT-CDO-ALLDAYEVENT:FALSE
        BEGIN:VALARM
        ACTION:DISPLAY
        DESCRIPTION:REMINDER
        TRIGGER;RELATED=START:-PT15M
        END:VALARM
        END:VEVENT
        BEGIN:VEVENT
        UID:040000008200E00074C5B7101A82E0080000000011223344
        SUMMARY:Anniversaire (journée entière)
        DTSTART;VALUE=DATE:20261105
        DTEND;VALUE=DATE:20261106
        DTSTAMP:20260901T080000Z
        X-MICROSOFT-CDO-ALLDAYEVENT:TRUE
        END:VEVENT
        BEGIN:VEVENT
        UID:long-title@outlook
        SUMMARY:Un titre très long qui a été replié par le serveur après soixante-quinze caractères
          comme le veut le format
        DTSTART:20261120T090000Z
        DTEND:20261120T093000Z
        END:VEVENT
        END:VCALENDAR
        """;

    private static string Crlf(string text) => text.Replace("\r\n", "\n").Replace("\n", "\r\n") + "\r\n";

    [Fact]
    public void GoogleExport_IsReadCompletely()
    {
        var r = IcsParser.Parse(Crlf(GoogleExport), From, To, Paris);
        Assert.True(r.IsCalendar);
        var swim = r.Events.Where(e => e.Uid.StartsWith("7k2l")).OrderBy(e => e.Start).ToList();
        Assert.Equal(new[] { new DateTime(2026, 5, 6, 18, 30, 0), new DateTime(2026, 5, 13, 18, 30, 0), new DateTime(2026, 5, 20, 18, 30, 0) }, swim.Select(e => e.Start));
        Assert.All(swim, e => { Assert.Equal("Natation", e.Title); Assert.Equal(30, e.ReminderMinutes); Assert.Equal(e.Start.AddMinutes(90), e.End); });
        var holiday = r.Events.Single(e => e.Uid.StartsWith("fete"));
        Assert.True(holiday.AllDay);
        Assert.Equal(new DateTime(2026, 7, 14), holiday.Start);
        Assert.DoesNotContain(r.Events, e => e.Uid.StartsWith("annule"));
        Assert.Equal(1, r.Ignored);
        Assert.Equal(4, r.Events.Count);
    }

    [Fact]
    public void OutlookExport_IsReadCompletely()
    {
        var r = IcsParser.Parse(Crlf(OutlookExport), From, To, Paris);
        var committee = r.Events.Where(e => e.Title == "Comité de pilotage").OrderBy(e => e.Start).ToList();
        // 2e lundi : 14 septembre, 12 octobre (exclu), 9 novembre.
        Assert.Equal(new[] { new DateTime(2026, 9, 14, 14, 0, 0), new DateTime(2026, 11, 9, 14, 0, 0) }, committee.Select(e => e.Start));
        Assert.All(committee, e => { Assert.Equal(15, e.ReminderMinutes); Assert.Equal(e.Start.AddMinutes(90), e.End); });
        var birthday = r.Events.Single(e => e.Title.StartsWith("Anniversaire"));
        Assert.True(birthday.AllDay);
        var longTitle = r.Events.Single(e => e.Uid == "long-title@outlook");
        Assert.Equal("Un titre très long qui a été replié par le serveur après soixante-quinze caractères comme le veut le format", longTitle.Title);
        Assert.Equal(new DateTime(2026, 11, 20, 10, 0, 0), longTitle.Start);   // 09:00 UTC en hiver = 10:00 à Paris
    }

    // ---------- Analyse : fichiers abîmés ----------

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \r\n  ")]
    [InlineData("pas un agenda du tout")]
    [InlineData("BEGIN:VCALENDAR")]
    [InlineData("BEGIN:VCALENDAR\r\nBEGIN:VEVENT\r\nDTSTART:pasunedate\r\nSUMMARY:x\r\nEND:VEVENT\r\nEND:VCALENDAR")]
    [InlineData("BEGIN:VCALENDAR\r\nBEGIN:VEVENT\r\nDTSTART:20260401T090000\r\nRRULE:FREQ=WEEKLY;INTERVAL=abc;BYDAY=XX,;COUNT=-3\r\nEND:VEVENT")]
    [InlineData("BEGIN:VEVENT\r\nEND:VCALENDAR\r\nEND:VEVENT\r\nBEGIN:VALARM\r\nTRIGGER:\r\nEND:VALARM")]
    [InlineData("BEGIN:VCALENDAR\r\nBEGIN:VEVENT\r\nDTSTART;TZID=\"\":20260401T090000\r\nDTEND:99999999T999999\r\nDURATION:PXYZ\r\nEXDATE:,,,\r\nEND:VEVENT\r\nEND:VCALENDAR")]
    [InlineData("\uFEFF\0\0\u0001\u0002BEGIN:VCALENDAR\r\n:::\r\n;;;:x\r\n\"\"\":\r\nEND:VCALENDAR")]
    public void Parse_NeverThrows(string? text)
    {
        var r = IcsParser.Parse(text, From, To, Paris);
        Assert.NotNull(r);
    }

    [Fact]
    public void Parse_EveryTruncationOfARealFileIsHarmless()
    {
        var text = Crlf(GoogleExport) + OutlookExport;
        for (var length = 0; length < text.Length; length += 7)
            Assert.NotNull(IcsParser.Parse(text[..length], From, To, Paris));
    }

    [Fact]
    public void Parse_CapsTheNumberOfEvents()
    {
        var r = Parse(Event("UID:x\r\nSUMMARY:x\r\nDTSTART:20200101T090000\r\nRRULE:FREQ=DAILY\r\n"), new DateTime(2020, 1, 1), new DateTime(2060, 1, 1));
        Assert.True(r.Events.Count <= IcsParser.MaxEvents);
    }

    // ---------- Import d'un fichier .ics ----------

    private static readonly DateTime Now = new(2026, 5, 1, 12, 0, 0);

    private const string TwoEvents =
        "BEGIN:VCALENDAR\r\nVERSION:2.0\r\n"
        + "BEGIN:VEVENT\r\nUID:aaa\r\nSUMMARY:Dentiste\r\nDTSTART:20260610T143000\r\nEND:VEVENT\r\n"
        + "BEGIN:VEVENT\r\nUID:bbb\r\nSUMMARY:Marché\r\nDTSTART;VALUE=DATE:20260612\r\nEND:VEVENT\r\n"
        + "END:VCALENDAR\r\n";

    [Fact]
    public void FileImport_AddsThenUpdatesByUidWithoutDuplicating()
    {
        var agenda = new AgendaService();
        var first = AgendaFileImport.ImportText(agenda, TwoEvents, "perso.ics", Now);
        Assert.True(first.Ok);
        Assert.Equal((2, 0), (first.Added, first.Updated));
        Assert.All(agenda.Events, e => Assert.Equal("ics-fichier:perso.ics", e.Source));
        Assert.False(agenda.Events[0].IsReadOnly);   // copie unique : modifiable

        // Modification locale (couleur), puis réimportation d'un fichier dont un titre et une heure ont changé.
        var dentist = agenda.Events.Single(e => e.Uid == "aaa");
        dentist.Color = "#FFE5706B";
        agenda.Update(dentist);
        var changed = TwoEvents.Replace("Dentiste", "Dentiste (déplacé)").Replace("20260610T143000", "20260610T160000");
        var second = AgendaFileImport.ImportText(agenda, changed, "perso.ics", Now);
        Assert.Equal((0, 2), (second.Added, second.Updated));
        Assert.Equal(2, agenda.Count);
        var updated = agenda.Events.Single(e => e.Uid == "aaa");
        Assert.Equal(dentist.Id, updated.Id);
        Assert.Equal("Dentiste (déplacé)", updated.Title);
        Assert.Equal(new DateTime(2026, 6, 10, 16, 0, 0), updated.Start);
        Assert.Equal("#FFE5706B", updated.Color);   // le choix de l'utilisateur est gardé
    }

    [Fact]
    public void FileImport_PersistsAndRefusesNonIcsFiles()
    {
        var folder = Path.Combine(Path.GetTempPath(), "oxyn-ics-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "vacances.ics");
        File.WriteAllText(file, TwoEvents);
        var store = Path.Combine(folder, "agenda.json");

        var agenda = new AgendaService(store);
        Assert.True(AgendaFileImport.Import(agenda, file, Now).Ok);
        Assert.True(AgendaFileImport.Import(agenda, file, Now).Ok);
        Assert.Equal(2, new AgendaService(store).Count);   // relu depuis le disque, sans doublon

        var bad = Path.Combine(folder, "note.txt");
        File.WriteAllText(bad, "bonjour");
        Assert.False(AgendaFileImport.Import(agenda, bad, Now).Ok);
        Assert.False(AgendaFileImport.Import(agenda, Path.Combine(folder, "absent.ics"), Now).Ok);
        Assert.Equal(2, agenda.Count);
    }

    // ---------- Abonnements en ligne ----------

    private const string Secret = "SECRET-TOKEN-7f3a9c2e1b";
    private static readonly string SecretUrl = $"https://calendar.google.com/calendar/ical/famille%40gmail.com/private-{Secret}/basic.ics";

    private sealed class Feed
    {
        public string Text = "";
        public Exception? Fail;
        public readonly List<string> Requested = new();

        public Task<string> Fetch(string url, CancellationToken ct)
        {
            Requested.Add(url);
            return Fail is not null ? Task.FromException<string>(Fail) : Task.FromResult(Text);
        }
    }

    private static string Calendar(params (string Uid, string Title, string Start, string Alarm)[] events)
        => "BEGIN:VCALENDAR\r\nVERSION:2.0\r\n" + string.Concat(events.Select(e =>
            $"BEGIN:VEVENT\r\nUID:{e.Uid}\r\nSUMMARY:{e.Title}\r\nDTSTART:{e.Start}\r\n"
            + (e.Alarm.Length > 0 ? $"BEGIN:VALARM\r\nACTION:DISPLAY\r\nTRIGGER:{e.Alarm}\r\nEND:VALARM\r\n" : "")
            + "END:VEVENT\r\n")) + "END:VCALENDAR\r\n";

    private static (AgendaService Agenda, AgendaSubscription Sub, AgendaSubscriptionService Service, Feed Feed, Func<DateTime> Clock, Action<DateTime> SetClock) Setup(bool reminders = false, string? url = null)
    {
        var agenda = new AgendaService();
        var sub = new AgendaSubscription { Name = "Famille", Color = "#FF58B77D", Reminders = reminders };
        sub.Url = url ?? SecretUrl;
        var feed = new Feed();
        var now = Now;
        var service = new AgendaSubscriptionService(agenda, () => new[] { sub }, feed.Fetch, () => now);
        return (agenda, sub, service, feed, () => now, t => now = t);
    }

    [Fact]
    public async Task Subscription_ReplacesItsEventsAtEachRefresh()
    {
        var (agenda, sub, service, feed, _, _) = Setup();
        agenda.Add(new AgendaEvent { Title = "Mien", Start = new DateTime(2026, 6, 1, 10, 0, 0) });

        feed.Text = Calendar(("e1", "Cinéma", "20260610T200000", ""), ("e2", "Brocante", "20260612T080000", ""));
        Assert.True(await service.RefreshAsync(sub));
        var copied = agenda.Events.Where(e => e.Source == "ics-url:" + sub.Id).ToList();
        Assert.Equal(2, copied.Count);
        Assert.All(copied, e => { Assert.Equal("Famille", e.SourceName); Assert.Equal("#FF58B77D", e.Color); });
        var cinema = copied.Single(e => e.Uid == "e1");

        // L'agenda d'origine a changé : e2 supprimé, e1 déplacé, e3 ajouté. Les événements locaux ne bougent pas.
        feed.Text = Calendar(("e1", "Cinéma (déplacé)", "20260611T200000", ""), ("e3", "Concert", "20260620T210000", ""));
        Assert.True(await service.RefreshAsync(sub));
        var now = agenda.Events.Where(e => e.Source == "ics-url:" + sub.Id).OrderBy(e => e.Start).ToList();
        Assert.Equal(new[] { "Cinéma (déplacé)", "Concert" }, now.Select(e => e.Title));
        Assert.Equal(cinema.Id, now[0].Id);   // même identifiant : la fenêtre du jour ne perd pas la sélection
        Assert.Contains(agenda.Events, e => e.Title == "Mien" && e.Source == AgendaSources.Local);
        Assert.Equal(3, agenda.Count);
        Assert.Equal(2, service.StatusOf(sub.Id).Count);
        Assert.NotNull(sub.LastSuccessUtc);
    }

    [Fact]
    public async Task Subscription_EventsAreReadOnly()
    {
        var (agenda, sub, service, feed, _, _) = Setup();
        feed.Text = Calendar(("e1", "Cinéma", "20260610T200000", ""));
        await service.RefreshAsync(sub);
        var e = Assert.Single(agenda.Events);
        Assert.True(e.IsReadOnly);

        var edited = e.Clone();
        edited.Title = "Piraté";
        Assert.False(agenda.Update(edited));
        Assert.False(agenda.Remove(e.Id));
        Assert.Equal("Cinéma", Assert.Single(agenda.Events).Title);

        // Désactiver ou retirer l'abonnement retire ses événements.
        sub.Enabled = false;
        await service.RefreshAsync(sub);
        Assert.Equal(0, agenda.Count);
    }

    [Fact]
    public async Task Subscription_NetworkErrorKeepsTheLastCopyAndRemembersLastSuccess()
    {
        var (agenda, sub, service, feed, _, _) = Setup();
        feed.Text = Calendar(("e1", "Cinéma", "20260610T200000", ""));
        Assert.True(await service.RefreshAsync(sub));
        var success = service.StatusOf(sub.Id).LastSuccessUtc;
        Assert.NotNull(success);

        feed.Fail = new HttpRequestException("Connexion perdue", null, System.Net.HttpStatusCode.ServiceUnavailable);
        Assert.False(await service.RefreshAsync(sub));
        Assert.Single(agenda.Events);
        var status = service.StatusOf(sub.Id);
        Assert.Equal(success, status.LastSuccessUtc);
        Assert.Contains("503", status.Error);
        Assert.Contains("Copie gardée", status.Text());
        Assert.Contains(success!.Value.ToLocalTime().ToString("HH:mm"), status.Text());

        // Réponse qui n'est pas de l'ICS (page de connexion) : copie gardée aussi.
        feed.Fail = null;
        feed.Text = "<html><body>Connectez-vous</body></html>";
        Assert.False(await service.RefreshAsync(sub));
        Assert.Single(agenda.Events);
        Assert.NotNull(service.StatusOf(sub.Id).Error);

        // Retour du réseau.
        feed.Text = Calendar(("e1", "Cinéma", "20260610T200000", ""), ("e2", "Brocante", "20260612T080000", ""));
        Assert.True(await service.RefreshAsync(sub));
        Assert.Equal(2, agenda.Count);
        Assert.Null(service.StatusOf(sub.Id).Error);
    }

    [Theory]
    [InlineData("webcal://p01-caldav.icloud.com/published/2/ABC", "https://p01-caldav.icloud.com/published/2/ABC")]
    [InlineData("WEBCAL://example.org/cal.ics", "https://example.org/cal.ics")]
    [InlineData("webcals://example.org/cal.ics", "https://example.org/cal.ics")]
    [InlineData("  https://example.org/cal.ics  ", "https://example.org/cal.ics")]
    public void Url_WebcalIsConvertedToHttps(string input, string expected)
    {
        Assert.True(AgendaUrl.TryNormalize(input, out var url, out _));
        Assert.Equal(expected, url);
    }

    [Theory]
    [InlineData("")]
    [InlineData("http://example.org/cal.ics")]
    [InlineData("ftp://example.org/cal.ics")]
    [InlineData("pas une adresse")]
    [InlineData("file:///C:/agenda.ics")]
    public void Url_RefusesAnythingButHttps(string input)
    {
        Assert.False(AgendaUrl.TryNormalize(input, out _, out var error));
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public async Task Subscription_WebcalAddressIsFetchedOverHttps()
    {
        var (_, sub, service, feed, _, _) = Setup(url: "webcal://example.org/prive/abc.ics");
        feed.Text = Calendar(("e1", "x", "20260610T200000", ""));
        await service.RefreshAsync(sub);
        Assert.Equal("https://example.org/prive/abc.ics", Assert.Single(feed.Requested));
    }

    [Fact]
    public async Task Subscription_AddressIsNeverWrittenToTheLog()
    {
        var (_, sub, service, feed, _, _) = Setup();
        // Une exception dont le texte contient l'adresse complète (cas réel de certaines bibliothèques HTTP).
        feed.Fail = new InvalidOperationException($"Échec pour {SecretUrl} (webcal://calendar.google.com/ical/{Secret}/basic.ics)");
        Assert.False(await service.RefreshAsync(sub));
        feed.Fail = new HttpRequestException($"Erreur {SecretUrl}");
        Assert.False(await service.RefreshAsync(sub));
        feed.Fail = null;
        feed.Text = "pas de l'ics";
        Assert.False(await service.RefreshAsync(sub));
        Log.Flush();

        string log;
        using (var stream = new FileStream(Path.Combine(AppPaths.LogDir, "oxyn.log"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var reader = new StreamReader(stream))
            log = reader.ReadToEnd();
        Assert.Contains("calendar.google.com/…", log);   // l'adresse est bien signalée, masquée
        Assert.DoesNotContain(Secret, log);
        Assert.DoesNotContain("famille%40gmail.com", log);
        Assert.DoesNotContain(Secret, service.StatusOf(sub.Id).Text());

        Assert.Equal("https://calendar.google.com/…", AgendaUrl.Mask(SecretUrl));
        Assert.DoesNotContain(Secret, AgendaUrl.Redact($"échec sur {SecretUrl} puis webcal://x.org/{Secret}"));
    }

    [Fact]
    public void Subscription_AddressIsEncryptedAndExcludedFromProfilesAndSerializedConfig()
    {
        var config = new AppConfig();
        var sub = new AgendaSubscription { Name = "Famille" };
        sub.Url = SecretUrl;
        config.AgendaSubscriptions.Add(sub);

        Assert.Equal(SecretUrl, sub.Url);
        Assert.DoesNotContain(Secret, sub.UrlProtected);
        var json = JsonSerializer.Serialize(config);
        Assert.DoesNotContain(Secret, json);                  // chiffrée DPAPI même dans config.json
        Assert.DoesNotContain("calendar.google.com", json);
        var back = JsonSerializer.Deserialize<AppConfig>(json)!;
        Assert.Equal(SecretUrl, back.AgendaSubscriptions.Single().Url);

        // Profil exporté : jamais d'abonnement (ni adresse, ni nom).
        var extras = JsonSerializer.Serialize(ProfileExtras.Capture(config));
        Assert.DoesNotContain(Secret, extras);
        Assert.DoesNotContain("Famille", extras);
        Assert.DoesNotContain("AgendaSubscriptions", extras);
        Assert.DoesNotContain(nameof(AgendaSubscription.UrlProtected), extras);
    }

    // ---------- Rappels ----------

    [Fact]
    public async Task Reminders_AreOffByDefaultAndNeverRepeatedAfterARefresh()
    {
        var feed = Calendar(("r1", "Visite", "20260501T140000", "-PT30M"));

        // Désactivés par défaut : l'agenda importé ne sonne pas.
        var off = Setup(reminders: false);
        off.Feed.Text = feed;
        await off.Service.RefreshAsync(off.Sub);
        Assert.Null(Assert.Single(off.Agenda.Events).ReminderMinutes);
        Assert.Empty(off.Agenda.CheckReminders(new DateTime(2026, 5, 1, 13, 45, 0)));

        // Activés : sonne une fois (13 h 30), puis plus jamais malgré les actualisations (même clé Uid + date d'occurrence).
        var on = Setup(reminders: true);
        on.Feed.Text = feed;
        await on.Service.RefreshAsync(on.Sub);
        Assert.Equal(30, Assert.Single(on.Agenda.Events).ReminderMinutes);
        Assert.Empty(on.Agenda.CheckReminders(new DateTime(2026, 5, 1, 13, 0, 0)));
        Assert.Single(on.Agenda.CheckReminders(new DateTime(2026, 5, 1, 13, 31, 0)));
        await on.Service.RefreshAsync(on.Sub);
        await on.Service.RefreshAsync(on.Sub);
        Assert.Empty(on.Agenda.CheckReminders(new DateTime(2026, 5, 1, 13, 40, 0)));
        Assert.True(Assert.Single(on.Agenda.Events).Notified);

        // L'événement est déplacé dans l'agenda d'origine : un nouveau rappel est donné.
        on.Feed.Text = Calendar(("r1", "Visite", "20260501T170000", "-PT30M"));
        await on.Service.RefreshAsync(on.Sub);
        Assert.Single(on.Agenda.CheckReminders(new DateTime(2026, 5, 1, 16, 35, 0)));
    }

    [Fact]
    public async Task Reminders_FirstLoadDoesNotFloodWithAlreadyPastOnes()
    {
        var s = Setup(reminders: true);
        // Rappel dont l'heure (13 h 30) est déjà passée à 13 h 45 : classé sans sonner à la première lecture.
        s.SetClock(new DateTime(2026, 5, 1, 13, 45, 0));
        s.Feed.Text = Calendar(("p1", "Déjà commencé", "20260501T140000", "-PT30M"), ("p2", "Plus tard", "20260501T180000", "-PT30M"));
        await s.Service.RefreshAsync(s.Sub);
        Assert.Empty(s.Agenda.CheckReminders(new DateTime(2026, 5, 1, 13, 46, 0)));
        Assert.Equal("Plus tard", Assert.Single(s.Agenda.CheckReminders(new DateTime(2026, 5, 1, 17, 31, 0))).Title);
    }

    // ---------- Fenêtre du jour ----------

    [Fact]
    public async Task DayWindow_ShowsImportedEventReadOnly()
    {
        var s = Setup();
        s.Feed.Text = Calendar(("e1", "Cinéma", "20260610T200000", ""));
        await s.Service.RefreshAsync(s.Sub);
        s.Agenda.Add(new AgendaEvent { Title = "Local", Start = new DateTime(2026, 6, 10, 9, 0, 0) });
        var imported = s.Agenda.Events.Single(e => e.IsReadOnly);

        RunOnSta(() =>
        {
            var window = AgendaEditorWindow.Open(s.Agenda, new DateTime(2026, 6, 10), imported.Id);
            Assert.NotNull(window);
            try
            {
                Assert.Equal(2, window!.ListedEvents);
                Assert.Equal(imported.Id, window.EditingId);
                Assert.Equal("Cinéma", window.TitleText);
                Assert.False(window.FormEnabled);
                Assert.False(window.SaveVisible);
                Assert.False(window.DeleteVisible);
                Assert.Contains("Famille", window.NoteText);
                Assert.Contains("lecture seule", window.NoteText);
                window.TitleText = "Piraté";
                Assert.False(window.SaveCurrent());
                Assert.False(window.DeleteCurrent());
                Assert.Equal("Cinéma", s.Agenda.Find(imported.Id)!.Title);

                // Un événement local reste modifiable dans la même fenêtre.
                window.ShowDay(new DateTime(2026, 6, 10), s.Agenda.Events.Single(e => !e.IsReadOnly).Id);
                Assert.True(window.FormEnabled);
                Assert.True(window.SaveVisible);
                Assert.True(window.DeleteVisible);
                Assert.Equal("", window.NoteText);
            }
            finally
            {
                window!.Close();
            }
        });
    }
}
