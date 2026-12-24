using System.Collections.Concurrent;
using System.Globalization;

namespace Oxyn.Services;

/// <summary>Origine d'un événement : saisi dans OXYN, copié d'un fichier .ics ou issu d'un abonnement à un agenda en ligne.</summary>
public static class AgendaSources
{
    /// <summary>Événement créé dans OXYN.</summary>
    public const string Local = "local";

    /// <summary>Début de la source d'un fichier .ics importé (« ics-fichier:nom.ics ») : copie unique, modifiable, mise à jour par <see cref="AgendaEvent.Uid"/> à la réimportation.</summary>
    public const string IcsFilePrefix = "ics-fichier:";

    /// <summary>Début de la source d'un abonnement (« ics-url:identifiant ») : lecture seule, remplacé à chaque actualisation.</summary>
    public const string IcsUrlPrefix = "ics-url:";

    public static string ForFile(string fileName) => IcsFilePrefix + fileName;

    public static string ForSubscription(string id) => IcsUrlPrefix + id;

    public static bool IsFile(string? source) => source?.StartsWith(IcsFilePrefix, StringComparison.Ordinal) == true;

    /// <summary>Vrai pour un événement d'abonnement : il ne se modifie ni ne se supprime depuis OXYN.</summary>
    public static bool IsReadOnly(string? source) => source?.StartsWith(IcsUrlPrefix, StringComparison.Ordinal) == true;
}

/// <summary>Couleurs proposées pour un événement (ARGB, accent de OXYN en premier).</summary>
public static class AgendaColors
{
    public const string Default = "#FF5B8DEF";

    public static readonly IReadOnlyList<(string Hex, string Name)> Palette = new[]
    {
        ("#FF5B8DEF", "Bleu"), ("#FF58B77D", "Vert"), ("#FFF0A04B", "Orange"), ("#FFE5706B", "Rouge"),
        ("#FFA77BFF", "Violet"), ("#FF4CC9F0", "Cyan"), ("#FFF06FA8", "Rose"), ("#FF9AA3AF", "Gris"),
    };

    /// <summary>La couleur si elle est connue de la palette ou valide (#AARRGGBB ou #RRGGBB), sinon la couleur par défaut.</summary>
    public static string Normalize(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return Default;
        var h = hex.Trim();
        if (h.Length is 7 or 9 && h[0] == '#' && h.Skip(1).All(Uri.IsHexDigit)) return h.Length == 7 ? "#FF" + h[1..] : h;
        return Default;
    }
}

/// <summary>
/// Un événement ou rendez-vous de l'agenda. Date et heure locales ; une journée entière n'a pas d'heure (<see cref="Start"/> à minuit).
/// <see cref="End"/> est facultative (fin le même jour ou un jour suivant : l'événement s'affiche sur chaque jour couvert).
/// </summary>
public sealed class AgendaEvent
{
    /// <summary>Identifiant propre à OXYN (stable, jamais réutilisé).</summary>
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public DateTime Start { get; set; }
    /// <summary>Fin facultative. Pour une journée entière sur plusieurs jours, la fin est exclusive (minuit du lendemain du dernier jour), comme dans un fichier ICS.</summary>
    public DateTime? End { get; set; }

    public bool AllDay { get; set; }
    public string Color { get; set; } = AgendaColors.Default;

    /// <summary>Minutes avant le début pour prévenir : null = aucun rappel, 0 = à l'heure (voir <see cref="AgendaFormat.ReminderOptions"/>).</summary>
    public int? ReminderMinutes { get; set; }

    /// <summary>Le rappel a été affiché (ou jugé trop ancien) : il n'est plus jamais redonné, même après un redémarrage.</summary>
    public bool Notified { get; set; }

    /// <summary>Origine (voir <see cref="AgendaSources"/>).</summary>
    public string Source { get; set; } = AgendaSources.Local;

    /// <summary>Identifiant dans l'agenda d'origine (UID d'un fichier ICS, identifiant Google ou Outlook) ; null pour un événement local.</summary>
    public string? Uid { get; set; }

    /// <summary>Nom de l'agenda d'origine (abonnement ou fichier importé), affiché dans la fenêtre du jour ; null pour un événement local.</summary>
    public string? SourceName { get; set; }

    /// <summary>Événement d'abonnement : lecture seule.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsReadOnly => AgendaSources.IsReadOnly(Source);

    public AgendaEvent Clone() => (AgendaEvent)MemberwiseClone();

    /// <summary>Premier jour couvert.</summary>
    public DateTime FirstDay => Start.Date;

    /// <summary>Dernier jour couvert (celui de la fin, sans jamais précéder le début ; une fin à minuit pile ne déborde pas sur le jour suivant).</summary>
    public DateTime LastDay
    {
        get
        {
            if (End is not { } end || end <= Start) return Start.Date;
            var last = end.TimeOfDay == TimeSpan.Zero && end.Date > Start.Date ? end.Date.AddDays(-1) : end.Date;
            return last < Start.Date ? Start.Date : last;
        }
    }

    public bool CoversDay(DateTime day) => day.Date >= FirstDay && day.Date <= LastDay;
}

/// <summary>Contenu de agenda.json.</summary>
public sealed class AgendaData
{
    public int Version { get; set; } = 1;
    public List<AgendaEvent> Events { get; set; } = new();
}

/// <summary>Un choix de rappel : minutes avant le début (null = aucun) et libellé.</summary>
public sealed record ReminderOption(int? Minutes, string Label);

/// <summary>Résultat d'un contrôle des rappels : à afficher, et trop anciens pour l'être (à marquer comme faits sans rien montrer).</summary>
public sealed record ReminderBatch(IReadOnlyList<AgendaEvent> Show, IReadOnlyList<AgendaEvent> Expired)
{
    public static readonly ReminderBatch None = new(Array.Empty<AgendaEvent>(), Array.Empty<AgendaEvent>());
    public bool IsEmpty => Show.Count == 0 && Expired.Count == 0;
}

/// <summary>Premier jour de la semaine du calendrier.</summary>
public static class AgendaFirstDay
{
    public const string Monday = "monday", Sunday = "sunday";

    public static string Normalize(string? id) => id == Sunday ? Sunday : Monday;
}

/// <summary>Calculs et textes purs de l'agenda (aucune dépendance à WPF) : jours fériés, semaines ISO, grille du mois, rappels.</summary>
public static class AgendaFormat
{
    public static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    /// <summary>Heure à laquelle sonne le rappel d'une journée entière (« à l'heure » = 9 h ce jour-là).</summary>
    public const int AllDayReminderHour = 9;

    /// <summary>Un rappel manqué (application fermée, PC en veille) n'est donné que s'il date de moins d'une heure.</summary>
    public static readonly TimeSpan MissedWindow = TimeSpan.FromHours(1);

    public static readonly IReadOnlyList<ReminderOption> ReminderOptions = new ReminderOption[]
    {
        new(null, "Aucun rappel"), new(0, "À l'heure"), new(5, "5 minutes avant"), new(15, "15 minutes avant"),
        new(30, "30 minutes avant"), new(60, "1 heure avant"), new(1440, "1 jour avant"),
    };

    // ---------- Jours fériés (France métropolitaine) ----------

    /// <summary>Dimanche de Pâques (calendrier grégorien, algorithme de Meeus / Jones / Butcher).</summary>
    public static DateTime Easter(int year)
    {
        var a = year % 19;
        var b = year / 100;
        var c = year % 100;
        var d = b / 4;
        var e = b % 4;
        var f = (b + 8) / 25;
        var g = (b - f + 1) / 3;
        var h = (19 * a + b - d - g + 15) % 30;
        var i = c / 4;
        var k = c % 4;
        var l = (32 + 2 * e + 2 * i - h - k) % 7;
        var m = (a + 11 * h + 22 * l) / 451;
        var month = (h + l - 7 * m + 114) / 31;
        var day = (h + l - 7 * m + 114) % 31 + 1;
        return new DateTime(year, month, day);
    }

    private static readonly ConcurrentDictionary<int, IReadOnlyDictionary<DateTime, string>> HolidayCache = new();

    /// <summary>Jours fériés légaux de l'année (dont Pâques, l'Ascension et la Pentecôte, calculés), par date.</summary>
    public static IReadOnlyDictionary<DateTime, string> Holidays(int year)
        => HolidayCache.GetOrAdd(year, y =>
        {
            var easter = Easter(y);
            return new Dictionary<DateTime, string>
            {
                [new DateTime(y, 1, 1)] = "Jour de l'An",
                [easter] = "Pâques",
                [easter.AddDays(1)] = "Lundi de Pâques",
                [new DateTime(y, 5, 1)] = "Fête du Travail",
                [new DateTime(y, 5, 8)] = "Victoire 1945",
                [easter.AddDays(39)] = "Ascension",
                [easter.AddDays(49)] = "Pentecôte",
                [easter.AddDays(50)] = "Lundi de Pentecôte",
                [new DateTime(y, 7, 14)] = "Fête nationale",
                [new DateTime(y, 8, 15)] = "Assomption",
                [new DateTime(y, 11, 1)] = "Toussaint",
                [new DateTime(y, 11, 11)] = "Armistice 1918",
                [new DateTime(y, 12, 25)] = "Noël",
            };
        });

    /// <summary>Nom du jour férié, ou null.</summary>
    public static string? HolidayName(DateTime day) => Holidays(day.Year).GetValueOrDefault(day.Date);

    // ---------- Semaines et grille ----------

    /// <summary>Numéro de semaine ISO 8601 (la semaine 1 contient le premier jeudi de l'année : le 1er janvier peut être en semaine 52 ou 53).</summary>
    public static int IsoWeek(DateTime day) => ISOWeek.GetWeekOfYear(day);

    /// <summary>Premier jour de la grille du mois : le premier jour de la semaine (lundi ou dimanche) sur ou avant le 1er du mois.</summary>
    public static DateTime GridStart(int year, int month, string? firstDay)
    {
        var first = new DateTime(year, month, 1);
        var offset = AgendaFirstDay.Normalize(firstDay) == AgendaFirstDay.Sunday ? (int)first.DayOfWeek : ((int)first.DayOfWeek + 6) % 7;
        return first.AddDays(-offset);
    }

    /// <summary>Les 42 jours (6 semaines) affichés pour un mois, dans l'ordre.</summary>
    public static IReadOnlyList<DateTime> MonthGrid(int year, int month, string? firstDay)
    {
        var start = GridStart(year, month, firstDay);
        return Enumerable.Range(0, 42).Select(i => start.AddDays(i)).ToList();
    }

    /// <summary>Initiales des 7 jours dans l'ordre de la grille.</summary>
    public static IReadOnlyList<string> WeekdayLetters(string? firstDay)
        => AgendaFirstDay.Normalize(firstDay) == AgendaFirstDay.Sunday
            ? new[] { "D", "L", "M", "M", "J", "V", "S" }
            : new[] { "L", "M", "M", "J", "V", "S", "D" };

    /// <summary>Numéro ISO de la ligne qui commence à <paramref name="rowStart"/> : celui du jeudi de la ligne (valable lundi ou dimanche en premier).</summary>
    public static int RowWeek(DateTime rowStart)
    {
        var thursday = rowStart.AddDays(((int)DayOfWeek.Thursday - (int)rowStart.DayOfWeek + 7) % 7);
        return IsoWeek(thursday);
    }

    /// <summary>« Décembre 2026 ».</summary>
    public static string MonthTitle(DateTime month)
    {
        var text = month.ToString("MMMM yyyy", Fr);
        return char.ToUpper(text[0], Fr) + text[1..];
    }

    // ---------- Événements ----------

    /// <summary>Événements qui couvrent un jour, dans l'ordre (journées entières d'abord, puis par heure).</summary>
    public static IReadOnlyList<AgendaEvent> On(IEnumerable<AgendaEvent> events, DateTime day)
        => events.Where(e => e.CoversDay(day)).OrderBy(e => e.AllDay ? 0 : 1).ThenBy(e => e.Start).ThenBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>
    /// Prochains rendez-vous : ceux d'aujourd'hui pas encore terminés (une journée entière d'aujourd'hui compte), puis les jours suivants, au plus
    /// <paramref name="count"/>, dans l'ordre chronologique.
    /// </summary>
    public static IReadOnlyList<AgendaEvent> Upcoming(IEnumerable<AgendaEvent> events, DateTime now, int count)
    {
        if (count <= 0) return Array.Empty<AgendaEvent>();
        return events
            .Where(e => IsUpcoming(e, now))
            .OrderBy(e => e.Start.Date).ThenBy(e => e.AllDay ? 0 : 1).ThenBy(e => e.Start).ThenBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase)
            .Take(count).ToList();
    }

    private static bool IsUpcoming(AgendaEvent e, DateTime now)
    {
        if (e.AllDay) return e.LastDay >= now.Date;
        // Un événement avec fin reste « à venir » jusqu'à sa fin ; sans fin, jusqu'à son début.
        return (e.End is { } end && end > e.Start ? end : e.Start) >= now;
    }

    /// <summary>Jusqu'à trois couleurs distinctes pour les pastilles d'un jour.</summary>
    public static IReadOnlyList<string> DotColors(IEnumerable<AgendaEvent> dayEvents)
        => dayEvents.Select(e => AgendaColors.Normalize(e.Color)).Distinct().Take(3).ToList();

    // ---------- Textes ----------

    private static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpper(s[0], Fr) + s[1..];

    /// <summary>« Aujourd'hui », « Demain », « Hier » ou « lundi 14 décembre » (avec l'année si ce n'est pas l'année en cours).</summary>
    public static string DayLabel(DateTime day, DateTime today)
    {
        var diff = (day.Date - today.Date).Days;
        if (diff == 0) return "Aujourd'hui";
        if (diff == 1) return "Demain";
        if (diff == -1) return "Hier";
        return day.ToString(day.Year == today.Year ? "dddd d MMMM" : "dddd d MMMM yyyy", Fr);
    }

    /// <summary>« 14:30 », « 14:30 - 15:45 » ou « Journée entière ».</summary>
    public static string TimeText(AgendaEvent e)
    {
        if (e.AllDay) return "Journée entière";
        var start = e.Start.ToString("HH:mm", Fr);
        return e.End is { } end && end > e.Start && end.Date == e.Start.Date ? $"{start} - {end.ToString("HH:mm", Fr)}" : start;
    }

    /// <summary>Ligne d'un rendez-vous de la liste : « Auj. · 14:30 », « Dem. · journée », « sam. 19 déc. · 09:00 ».</summary>
    public static string UpcomingWhen(AgendaEvent e, DateTime today)
    {
        var shown = e.FirstDay < today.Date && e.LastDay >= today.Date ? today.Date : e.FirstDay; // événement en cours sur plusieurs jours : aujourd'hui
        var diff = (shown - today.Date).Days;
        var day = diff == 0 ? "Auj." : diff == 1 ? "Dem." : shown.ToString(shown.Year == today.Year ? "ddd d MMM" : "ddd d MMM yyyy", Fr);
        return day + " · " + (e.AllDay ? "journée" : e.Start.ToString("HH:mm", Fr));
    }

    /// <summary>« Aujourd'hui à 14:30 », « Demain, toute la journée ».</summary>
    public static string WhenText(AgendaEvent e, DateTime now)
    {
        var day = DayLabel(e.Start, now);
        return e.AllDay ? $"{day}, toute la journée" : $"{day} à {e.Start.ToString("HH:mm", Fr)}";
    }

    // ---------- Saisie ----------

    /// <summary>Lit une heure saisie : « 14:30 », « 14h30 », « 14h », « 9 », « 0930 ». Faux si ce n'est pas une heure valide.</summary>
    public static bool TryParseTime(string? text, out TimeSpan time)
    {
        time = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var t = text.Trim().ToLowerInvariant().Replace('h', ':').Replace('.', ':');
        if (t.EndsWith(':')) t += "00";
        int hour, minute = 0;
        if (t.Contains(':'))
        {
            var parts = t.Split(':');
            if (parts.Length != 2 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out hour)
                || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out minute)) return false;
        }
        else if (t.Length is 3 or 4 && t.All(char.IsDigit))
        {
            hour = int.Parse(t[..^2], CultureInfo.InvariantCulture);
            minute = int.Parse(t[^2..], CultureInfo.InvariantCulture);
        }
        else if (!int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out hour)) return false;
        if (hour is < 0 or > 23 || minute is < 0 or > 59) return false;
        time = new TimeSpan(hour, minute, 0);
        return true;
    }

    /// <summary>
    /// Construit l'événement à partir de la saisie du formulaire. Le rappel redevient actif si le début ou le rappel change ;
    /// l'identifiant, l'origine et l'UID d'un événement modifié sont conservés. <paramref name="error"/> dit pourquoi la saisie est refusée.
    /// </summary>
    public static bool TryBuild(DateTime day, string? title, bool allDay, string? startText, string? endText, string? color, int? reminderMinutes,
        AgendaEvent? existing, out AgendaEvent built, out string error)
    {
        built = existing?.Clone() ?? new AgendaEvent { Id = "" };
        error = "";
        var name = (title ?? "").Trim();
        if (name.Length == 0) { error = "Saisis un titre."; return false; }
        if (name.Length > 200) name = name[..200];

        var start = day.Date;
        DateTime? end = null;
        if (!allDay)
        {
            if (!TryParseTime(startText, out var startTime)) { error = "Heure de début invalide (exemple : 14:30)."; return false; }
            start = day.Date + startTime;
            if (!string.IsNullOrWhiteSpace(endText))
            {
                if (!TryParseTime(endText, out var endTime)) { error = "Heure de fin invalide (exemple : 15:30)."; return false; }
                end = day.Date + endTime;
                if (end <= start) { error = "La fin doit être après le début."; return false; }
            }
        }

        // Journée entière sur plusieurs jours (importée plus tard) : sa fin n'est pas saisissable ici, elle est conservée.
        if (allDay && existing is { AllDay: true, End: { } keptEnd } && existing.Start == start) end = keptEnd;

        var changed = existing is null || existing.Start != start || existing.AllDay != allDay || existing.ReminderMinutes != reminderMinutes;
        built.Title = name;
        built.AllDay = allDay;
        built.Start = start;
        built.End = end;
        built.Color = AgendaColors.Normalize(color);
        built.ReminderMinutes = reminderMinutes is { } m && ReminderOptions.Any(o => o.Minutes == m) ? m : null;
        if (changed) built.Notified = false;
        return true;
    }

    // ---------- Rappels ----------

    /// <summary>Heure à laquelle le rappel sonne, ou null s'il n'y en a pas.</summary>
    public static DateTime? ReminderTime(AgendaEvent e)
    {
        if (e.ReminderMinutes is not { } minutes) return null;
        var at = e.AllDay ? e.Start.Date.AddHours(AllDayReminderHour) : e.Start;
        return at.AddMinutes(-minutes);
    }

    /// <summary>
    /// Rappels à traiter à l'instant <paramref name="now"/> : ceux dont l'heure est passée depuis moins d'une heure (à afficher) et ceux plus anciens
    /// (à classer sans rien montrer : un rappel manqué de plus d'une heure n'est jamais donné). Un rappel déjà affiché n'est jamais repris.
    /// </summary>
    public static ReminderBatch DueReminders(IEnumerable<AgendaEvent> events, DateTime now)
    {
        List<AgendaEvent>? show = null, expired = null;
        foreach (var e in events)
        {
            if (e.Notified || ReminderTime(e) is not { } at || at > now) continue;
            if (now - at < MissedWindow) (show ??= new()).Add(e);
            else (expired ??= new()).Add(e);
        }
        if (show is null && expired is null) return ReminderBatch.None;
        return new ReminderBatch(show?.OrderBy(e => ReminderTime(e)).ToList() ?? new List<AgendaEvent>(), expired ?? new List<AgendaEvent>());
    }

    /// <summary>L'alerte d'un ou plusieurs rappels : un seul événement est détaillé, plusieurs sont regroupés en une seule alerte.</summary>
    public static Alert ReminderAlert(IReadOnlyList<AgendaEvent> events, DateTime now)
    {
        if (events.Count == 1)
        {
            var e = events[0];
            var title = string.IsNullOrWhiteSpace(e.Title) ? "Rendez-vous" : e.Title;
            return new Alert(AlertKind.Agenda, title, Capitalize(WhenText(e, now)) + ".", e.AllDay ? "Journée" : e.Start.ToString("HH:mm", Fr), false);
        }
        var lines = events.Take(3).Select(e => $"{(e.AllDay ? "Journée" : e.Start.ToString("HH:mm", Fr))}  {e.Title}").ToList();
        if (events.Count > 3) lines.Add($"et {events.Count - 3} autre{(events.Count - 3 > 1 ? "s" : "")}");
        return new Alert(AlertKind.Agenda, $"{events.Count} rendez-vous à venir", string.Join("\n", lines), events.Count.ToString(Fr), false);
    }
}

/// <summary>Réglages du module Calendrier tels que les lit le module au moment d'afficher.</summary>
public sealed record CalendarOptions(string FirstDay, bool WeekNumbers, bool Holidays, bool Dots, int Upcoming, bool Side, bool Square, bool Filled)
{
    public static CalendarOptions From(ExtraWidgetSettings s)
        => new(AgendaFirstDay.Normalize(s.CalendarFirstDay), s.CalendarWeekNumbers, s.CalendarHolidays, s.CalendarEventDots, Math.Clamp(s.CalendarUpcoming, 0, ExtraWidgetSettings.MaxCalendarUpcoming),
            s.CalendarSideEvents, s.CalendarSquareDays, s.CalendarFilledDays);
}
