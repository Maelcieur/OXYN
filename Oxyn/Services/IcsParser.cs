using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Oxyn.Services;

/// <summary>
/// Un événement lu dans un fichier ICS, en heure locale. <see cref="Key"/> identifie l'événement ou l'occurrence (identifiant ICS, suivi de la date
/// d'origine pour une occurrence d'une série) : c'est la clé de mise à jour et de non-répétition des rappels.
/// </summary>
public sealed record IcsEvent(string Key, string Uid, string Title, DateTime Start, DateTime? End, bool AllDay, int? ReminderMinutes);

/// <summary>Résultat de l'analyse d'un texte ICS.</summary>
public sealed class IcsResult
{
    public List<IcsEvent> Events { get; } = new();

    /// <summary>Vrai si le texte contient bien un calendrier (BEGIN:VCALENDAR) : sinon ce n'est pas un fichier ICS.</summary>
    public bool IsCalendar { get; set; }

    /// <summary>Événements laissés de côté : annulés ou illisibles.</summary>
    public int Ignored { get; set; }
}

/// <summary>
/// Analyseur ICS (RFC 5545) sans dépendance : VEVENT, SUMMARY, DTSTART / DTEND / DURATION (date seule, UTC, TZID, heure flottante), lignes repliées,
/// échappements, RRULE courantes (DAILY, WEEKLY, MONTHLY, YEARLY ; INTERVAL, COUNT, UNTIL, BYDAY, BYMONTHDAY, BYMONTH) développées sur une fenêtre
/// donnée, EXDATE, RECURRENCE-ID, STATUS:CANCELLED ignoré, VALARM simple converti en rappel. Tout le reste est ignoré ; un texte mal formé ne lève jamais
/// d'exception (il donne moins d'événements, voire aucun).
/// </summary>
public static class IcsParser
{
    /// <summary>Plafond d'événements gardés pour un même fichier (protège contre une série sans fin).</summary>
    public const int MaxEvents = 5000;

    private const int MaxTitle = 200, MaxIterations = 100_000, MaxReminderMinutes = 60 * 24 * 28;

    public static IcsResult Parse(string? text, DateTime windowStart, DateTime windowEnd, TimeZoneInfo? local = null)
    {
        var result = new IcsResult();
        if (string.IsNullOrWhiteSpace(text)) return result;
        try
        {
            new Reader(result, windowStart, windowEnd, local ?? TimeZoneInfo.Local).Run(text);
        }
        catch (Exception)
        {
            // Texte pathologique : on garde ce qui a été lu, l'application continue.
        }
        return result;
    }

    // ---------- Lecture des lignes ----------

    private sealed class Prop
    {
        public string Name = "", Value = "";
        public Dictionary<string, string> Params = new(StringComparer.OrdinalIgnoreCase);
        public string Param(string key) => Params.TryGetValue(key, out var v) ? v : "";
    }

    private static IEnumerable<string> Unfold(string text)
    {
        if (text.Length > 0 && text[0] == '\uFEFF') text = text[1..];
        var sb = new StringBuilder();
        var any = false;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length > 0 && (line[0] == ' ' || line[0] == '\t') && any)
            {
                sb.Append(line, 1, line.Length - 1);
                continue;
            }
            if (any) yield return sb.ToString();
            sb.Clear().Append(line);
            any = true;
        }
        if (any) yield return sb.ToString();
    }

    private static Prop? ParseLine(string line)
    {
        var colon = -1;
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] == '"') quoted = !quoted;
            else if (!quoted && line[i] == ':') { colon = i; break; }
        }
        if (colon <= 0) return null;
        var head = line[..colon];
        var prop = new Prop { Value = line[(colon + 1)..] };
        var parts = new List<string>();
        var start = 0;
        quoted = false;
        for (var i = 0; i < head.Length; i++)
        {
            if (head[i] == '"') quoted = !quoted;
            else if (!quoted && head[i] == ';') { parts.Add(head[start..i]); start = i + 1; }
        }
        parts.Add(head[start..]);
        prop.Name = parts[0].Trim().ToUpperInvariant();
        if (prop.Name.Length == 0) return null;
        foreach (var p in parts.Skip(1))
        {
            var eq = p.IndexOf('=');
            if (eq <= 0) continue;
            prop.Params[p[..eq].Trim()] = p[(eq + 1)..].Trim().Trim('"');
        }
        return prop;
    }

    /// <summary>Retire les échappements ICS (\n, \, \; \\).</summary>
    internal static string Unescape(string value)
    {
        if (value.IndexOf('\\') < 0) return value;
        var sb = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (c == '\\' && i + 1 < value.Length)
            {
                var n = value[++i];
                sb.Append(n is 'n' or 'N' ? '\n' : n);
            }
            else sb.Append(c);
        }
        return sb.ToString();
    }

    // ---------- Dates et fuseaux ----------

    private static readonly string[] DateTimeFormats = { "yyyyMMdd'T'HHmmss", "yyyyMMdd'T'HHmm" };

    /// <summary>Date ou date-heure ICS : valeur « murale » (sans fuseau), date seule ?, UTC (suffixe Z) ?</summary>
    private static bool TryParseDate(string value, out DateTime wall, out bool dateOnly, out bool utc)
    {
        wall = default;
        dateOnly = false;
        utc = false;
        var v = value.Trim();
        if (v.EndsWith('Z') || v.EndsWith('z'))
        {
            utc = true;
            v = v[..^1];
        }
        if (v.Length == 8 && DateTime.TryParseExact(v, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out wall))
        {
            dateOnly = true;
            return true;
        }
        return DateTime.TryParseExact(v, DateTimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out wall);
    }

    private static readonly Regex OffsetName = new(@"UTC\s*([+-])(\d{1,2}):?(\d{2})?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Fuseau d'un TZID : nom Windows, identifiant IANA, ancien chemin « /mozilla.org/.../Europe/Paris » ou « (UTC+01:00) ... ». Nul si inconnu.</summary>
    internal static TimeZoneInfo? ResolveZone(string? tzid)
    {
        if (string.IsNullOrWhiteSpace(tzid)) return null;
        var id = tzid.Trim().Trim('"');
        if (id.Equals("UTC", StringComparison.OrdinalIgnoreCase) || id.Equals("GMT", StringComparison.OrdinalIgnoreCase) || id.Equals("Z", StringComparison.OrdinalIgnoreCase)
            || id.Contains("Microsoft/Utc", StringComparison.OrdinalIgnoreCase))
            return TimeZoneInfo.Utc;

        var tries = new List<string> { id };
        var segments = id.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (id.StartsWith('/') && segments.Length >= 2) tries.Add(segments[^2] + "/" + segments[^1]);
        foreach (var candidate in tries)
        {
            if (TryFind(candidate) is { } zone) return zone;
            if (TimeZoneInfo.TryConvertIanaIdToWindowsId(candidate, out var windowsId) && TryFind(windowsId) is { } viaIana) return viaIana;
            if (TimeZoneInfo.TryConvertWindowsIdToIanaId(candidate, out var ianaId) && TryFind(ianaId) is { } viaWindows) return viaWindows;
        }

        var m = OffsetName.Match(id);
        if (m.Success && int.TryParse(m.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var hours))
        {
            _ = int.TryParse(m.Groups[3].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var minutes);
            var offset = new TimeSpan(hours, minutes, 0);
            if (m.Groups[1].Value == "-") offset = -offset;
            if (offset > TimeSpan.FromHours(-14) && offset < TimeSpan.FromHours(15))
                return TimeZoneInfo.CreateCustomTimeZone("ics-" + id, offset, id, id);
        }
        return null;

        static TimeZoneInfo? TryFind(string name)
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(name); }
            catch (Exception) { return null; }
        }
    }

    /// <summary>Durée ISO 8601 (« -PT15M », « P1DT2H », « P1W ») en minutes signées (négatif = avant) ; faux si illisible.</summary>
    internal static bool TryParseDuration(string value, out TimeSpan duration)
    {
        duration = default;
        var m = Regex.Match(value.Trim(), @"^([+-])?P(?:(\d+)W)?(?:(\d+)D)?(?:T(?:(\d+)H)?(?:(\d+)M)?(?:(\d+)S)?)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!m.Success || value.Trim().Length < 2) return false;
        double G(int i) => m.Groups[i].Success ? double.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture) : 0;
        var total = G(2) * 7 * 24 * 3600 + G(3) * 24 * 3600 + G(4) * 3600 + G(5) * 60 + G(6);
        if (total > 3650d * 24 * 3600) return false;
        duration = TimeSpan.FromSeconds(m.Groups[1].Value == "-" ? -total : total);
        return true;
    }

    // ---------- Série (RRULE) ----------

    private sealed class Rule
    {
        public string Freq = "";
        public int Interval = 1;
        public int? Count;
        public string? Until;
        public List<(int Ordinal, DayOfWeek Day)> ByDay = new();
        public List<int> ByMonthDay = new();
        public List<int> ByMonth = new();
        public DayOfWeek WeekStart = DayOfWeek.Monday;
    }

    private static readonly Dictionary<string, DayOfWeek> Days = new(StringComparer.OrdinalIgnoreCase)
    {
        ["MO"] = DayOfWeek.Monday, ["TU"] = DayOfWeek.Tuesday, ["WE"] = DayOfWeek.Wednesday, ["TH"] = DayOfWeek.Thursday,
        ["FR"] = DayOfWeek.Friday, ["SA"] = DayOfWeek.Saturday, ["SU"] = DayOfWeek.Sunday
    };

    private static Rule? ParseRule(string value)
    {
        var rule = new Rule();
        foreach (var part in value.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = part.IndexOf('=');
            if (eq <= 0) continue;
            var key = part[..eq].Trim().ToUpperInvariant();
            var v = part[(eq + 1)..].Trim();
            switch (key)
            {
                case "FREQ": rule.Freq = v.ToUpperInvariant(); break;
                case "INTERVAL": if (int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var iv) && iv >= 1) rule.Interval = Math.Min(iv, 1000); break;
                case "COUNT": if (int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var c) && c >= 1) rule.Count = c; break;
                case "UNTIL": rule.Until = v; break;
                case "WKST": if (Days.TryGetValue(v, out var wk)) rule.WeekStart = wk; break;
                case "BYDAY":
                    foreach (var token in v.Split(',', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var t = token.Trim();
                        if (t.Length < 2 || !Days.TryGetValue(t[^2..], out var day)) continue;
                        var ordinalText = t[..^2];
                        var ordinal = 0;
                        if (ordinalText.Length > 0 && !int.TryParse(ordinalText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out ordinal)) continue;
                        rule.ByDay.Add((ordinal, day));
                    }
                    break;
                case "BYMONTHDAY":
                    foreach (var token in v.Split(',', StringSplitOptions.RemoveEmptyEntries))
                        if (int.TryParse(token, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var md) && md != 0 && Math.Abs(md) <= 31) rule.ByMonthDay.Add(md);
                    break;
                case "BYMONTH":
                    foreach (var token in v.Split(',', StringSplitOptions.RemoveEmptyEntries))
                        if (int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out var mo) && mo is >= 1 and <= 12) rule.ByMonth.Add(mo);
                    break;
            }
        }
        return rule.Freq is "DAILY" or "WEEKLY" or "MONTHLY" or "YEARLY" ? rule : null;
    }

    /// <summary>Dates candidates d'une série, dans l'ordre, jusqu'à <paramref name="limit"/> (jamais avant le début).</summary>
    private static IEnumerable<DateTime> Candidates(Rule r, DateTime first, DateTime limit)
    {
        var inMonths = r.ByMonth.Count == 0 ? null : new HashSet<int>(r.ByMonth);
        var weekdays = r.ByDay.Count == 0 ? null : new HashSet<DayOfWeek>(r.ByDay.Select(d => d.Day));
        for (long k = 0; k < MaxIterations; k++)
        {
            switch (r.Freq)
            {
                case "DAILY":
                {
                    var d = first.AddDays(k * r.Interval);
                    if (d > limit) yield break;
                    if (inMonths is not null && !inMonths.Contains(d.Month)) break;
                    if (weekdays is not null && !weekdays.Contains(d.DayOfWeek)) break;
                    if (r.ByMonthDay.Count > 0 && !r.ByMonthDay.Any(n => Resolve(d.Year, d.Month, n) == d.Day)) break;
                    yield return d;
                    break;
                }
                case "WEEKLY":
                {
                    var weekStart = first.AddDays(-((7 + (int)first.DayOfWeek - (int)r.WeekStart) % 7)).AddDays(7L * r.Interval * k);
                    if (weekStart > limit) yield break;
                    for (var i = 0; i < 7; i++)
                    {
                        var d = weekStart.AddDays(i);
                        if (d < first) continue;
                        if (weekdays is null ? d.DayOfWeek != first.DayOfWeek : !weekdays.Contains(d.DayOfWeek)) continue;
                        if (inMonths is not null && !inMonths.Contains(d.Month)) continue;
                        yield return d;
                    }
                    break;
                }
                case "MONTHLY":
                {
                    var month = new DateTime(first.Year, first.Month, 1).AddMonths(checked((int)(k * r.Interval)));
                    if (month > limit) yield break;
                    if (inMonths is not null && !inMonths.Contains(month.Month)) break;
                    foreach (var d in MonthDates(r, month.Year, month.Month, first))
                        if (d >= first) yield return d;
                    break;
                }
                default: // YEARLY
                {
                    var year = first.Year + (int)(k * r.Interval);
                    if (year > 9000 || new DateTime(year, 1, 1) > limit) yield break;
                    var months = r.ByMonth.Count > 0 ? r.ByMonth.Distinct().OrderBy(x => x).ToList() : new List<int> { first.Month };
                    foreach (var mo in months)
                        foreach (var d in MonthDates(r, year, mo, first))
                            if (d >= first) yield return d;
                    break;
                }
            }
        }
    }

    private static int Resolve(int year, int month, int n)
    {
        var days = DateTime.DaysInMonth(year, month);
        return n > 0 ? n : days + 1 + n;
    }

    private static IEnumerable<DateTime> MonthDates(Rule r, int year, int month, DateTime first)
    {
        var days = DateTime.DaysInMonth(year, month);
        IEnumerable<int> numbers;
        if (r.ByMonthDay.Count > 0) numbers = r.ByMonthDay.Select(n => Resolve(year, month, n));
        else if (r.ByDay.Count > 0) numbers = Enumerable.Range(1, days);
        else numbers = new[] { first.Day };

        var result = new List<DateTime>();
        foreach (var n in numbers.Distinct())
        {
            if (n < 1 || n > days) continue;
            var date = new DateTime(year, month, n);
            if (r.ByDay.Count > 0 && !MatchesByDay(r.ByDay, date, days)) continue;
            result.Add(date);
        }
        result.Sort();
        return result;
    }

    private static bool MatchesByDay(List<(int Ordinal, DayOfWeek Day)> byDay, DateTime date, int daysInMonth)
    {
        foreach (var (ordinal, day) in byDay)
        {
            if (day != date.DayOfWeek) continue;
            if (ordinal == 0) return true;
            var nth = (date.Day - 1) / 7 + 1;
            var fromEnd = (daysInMonth - date.Day) / 7 + 1;
            if (ordinal > 0 ? nth == ordinal : fromEnd == -ordinal) return true;
        }
        return false;
    }

    // ---------- Lecture du calendrier ----------

    private sealed class RawEvent
    {
        public Dictionary<string, Prop> Props = new();
        public List<Prop> ExDates = new();
        public List<double?> Alarms = new();   // minutes avant le début (signées), nul si le rappel est trop complexe
    }

    private sealed class Reader
    {
        private readonly IcsResult _result;
        private readonly DateTime _from, _to;
        private readonly TimeZoneInfo _local;
        private readonly Dictionary<string, TimeZoneInfo?> _zones = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, IcsEvent> _events = new();
        private readonly Dictionary<string, IcsEvent?> _overrides = new();

        public Reader(IcsResult result, DateTime from, DateTime to, TimeZoneInfo local)
        {
            _result = result;
            _from = from;
            _to = to;
            _local = local;
        }

        public void Run(string text)
        {
            var stack = new List<string>();
            RawEvent? current = null;
            Prop? trigger = null;
            var alarmOpen = false;
            foreach (var line in Unfold(text))
            {
                Prop? p;
                try { p = ParseLine(line); }
                catch (Exception) { continue; }
                if (p is null) continue;

                if (p.Name == "BEGIN")
                {
                    var kind = p.Value.Trim().ToUpperInvariant();
                    stack.Add(kind);
                    if (kind == "VCALENDAR") _result.IsCalendar = true;
                    else if (kind == "VEVENT" && stack.Count >= 1 && current is null) current = new RawEvent();
                    else if (kind == "VALARM" && current is not null) { alarmOpen = true; trigger = null; }
                    continue;
                }
                if (p.Name == "END")
                {
                    var kind = p.Value.Trim().ToUpperInvariant();
                    var at = stack.LastIndexOf(kind);
                    if (at < 0) continue;
                    stack.RemoveRange(at, stack.Count - at);
                    if (kind == "VALARM" && current is not null && alarmOpen)
                    {
                        current.Alarms.Add(trigger is null ? null : AlarmMinutes(trigger));
                        alarmOpen = false;
                    }
                    else if (kind == "VEVENT" && current is not null)
                    {
                        Finish(current);
                        current = null;
                        alarmOpen = false;
                    }
                    continue;
                }

                if (current is null || stack.Count == 0) continue;
                var top = stack[^1];
                if (top == "VALARM")
                {
                    if (p.Name == "TRIGGER") trigger = p;
                }
                else if (top == "VEVENT")
                {
                    if (p.Name == "EXDATE") current.ExDates.Add(p);
                    else current.Props[p.Name] = p;
                }
            }
            if (current is not null) Finish(current);

            foreach (var (key, replacement) in _overrides)
            {
                if (replacement is null) _events.Remove(key);
                else _events[key] = replacement;
            }
            _result.Events.AddRange(_events.Values.OrderBy(e => e.Start).ThenBy(e => e.Key, StringComparer.Ordinal).Take(MaxEvents));
        }

        private static double? AlarmMinutes(Prop trigger)
        {
            if (trigger.Param("VALUE").Equals("DATE-TIME", StringComparison.OrdinalIgnoreCase)) return null;
            if (trigger.Param("RELATED").Equals("END", StringComparison.OrdinalIgnoreCase)) return null;
            if (!TryParseDuration(trigger.Value, out var d)) return null;
            return -d.TotalMinutes;
        }

        private TimeZoneInfo? Zone(string tzid)
        {
            if (!_zones.TryGetValue(tzid, out var zone)) _zones[tzid] = zone = ResolveZone(tzid);
            return zone;
        }

        /// <summary>Lit une date de l'événement : valeur murale, journée entière, fuseau (nul = heure flottante, locale).</summary>
        private bool TryRead(Prop? p, out DateTime wall, out bool dateOnly, out TimeZoneInfo? zone)
        {
            wall = default;
            dateOnly = false;
            zone = null;
            if (p is null || !TryParseDate(p.Value, out wall, out dateOnly, out var utc)) return false;
            if (p.Param("VALUE").Equals("DATE", StringComparison.OrdinalIgnoreCase)) dateOnly = true;
            if (dateOnly) wall = wall.Date;
            else if (utc) zone = TimeZoneInfo.Utc;
            else if (p.Param("TZID") is { Length: > 0 } tzid) zone = Zone(tzid);
            return true;
        }

        private DateTime ToLocal(DateTime wall, TimeZoneInfo? zone, bool dateOnly)
        {
            if (dateOnly || zone is null) return DateTime.SpecifyKind(wall, DateTimeKind.Unspecified);
            if (ReferenceEquals(zone, TimeZoneInfo.Utc) || zone.Id == "UTC")
                return TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(wall, DateTimeKind.Utc), _local);
            var unspecified = DateTime.SpecifyKind(wall, DateTimeKind.Unspecified);
            if (zone.IsInvalidTime(unspecified)) unspecified = unspecified.AddHours(1);
            return TimeZoneInfo.ConvertTime(unspecified, zone, _local);
        }

        private bool InWindow(DateTime start, DateTime end) => end >= _from && start <= _to;

        private static string Title(RawEvent raw)
        {
            var title = raw.Props.TryGetValue("SUMMARY", out var s) ? Unescape(s.Value) : "";
            title = Regex.Replace(title, @"\s+", " ").Trim();
            return title.Length > MaxTitle ? title[..MaxTitle] : title;
        }

        private static string FormatKey(DateTime local, bool allDay) => local.ToString(allDay ? "yyyyMMdd" : "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture);

        private void Finish(RawEvent raw)
        {
            try
            {
                Process(raw);
            }
            catch (Exception)
            {
                _result.Ignored++;
            }
        }

        private void Process(RawEvent raw)
        {
            var cancelled = raw.Props.TryGetValue("STATUS", out var status) && status.Value.Trim().Equals("CANCELLED", StringComparison.OrdinalIgnoreCase);
            raw.Props.TryGetValue("RECURRENCE-ID", out var recurrenceId);
            if (!TryRead(raw.Props.GetValueOrDefault("DTSTART"), out var wall, out var dateOnly, out var zone))
            {
                if (recurrenceId is null || !cancelled) _result.Ignored++;
                if (recurrenceId is null) return;
            }

            var title = Title(raw);
            var uid = raw.Props.TryGetValue("UID", out var u) && u.Value.Trim().Length > 0 ? u.Value.Trim() : Synthetic(title, wall, dateOnly);
            if (uid.Length > 300) uid = uid[..300];

            // Exception d'une série : remplace (ou supprime, si annulée) l'occurrence d'origine.
            if (recurrenceId is not null)
            {
                if (!TryRead(recurrenceId, out var originalWall, out var originalDateOnly, out var originalZone)) { _result.Ignored++; return; }
                var originalLocal = ToLocal(originalWall, originalZone, originalDateOnly);
                var overrideKey = uid + "#" + FormatKey(originalLocal, originalDateOnly);
                if (cancelled) { _overrides[overrideKey] = null; _result.Ignored++; return; }
                if (wall == default) return;
                var one = Single(raw, uid, overrideKey, title, wall, dateOnly, zone);
                if (one is not null) _overrides[overrideKey] = one;
                return;
            }

            if (cancelled) { _result.Ignored++; return; }
            var rule = raw.Props.TryGetValue("RRULE", out var rr) ? ParseRule(rr.Value) : null;
            if (rule is null)
            {
                var single = Single(raw, uid, uid, title, wall, dateOnly, zone);
                if (single is not null) _events[uid] = single;
                return;
            }
            Expand(raw, rule, uid, title, wall, dateOnly, zone);
        }

        private static string Synthetic(string title, DateTime wall, bool dateOnly)
        {
            var hash = SHA1.HashData(Encoding.UTF8.GetBytes(title + "|" + wall.ToString("O", CultureInfo.InvariantCulture) + dateOnly));
            return "sans-uid-" + Convert.ToHexString(hash, 0, 8).ToLowerInvariant();
        }

        /// <summary>Durée de l'événement (nulle si aucune fin n'est donnée ou si elle est incohérente).</summary>
        private TimeSpan? Length(RawEvent raw, DateTime startLocal, bool dateOnly)
        {
            if (TryRead(raw.Props.GetValueOrDefault("DTEND"), out var endWall, out var endDateOnly, out var endZone))
            {
                var endLocal = ToLocal(endWall, endZone, endDateOnly || dateOnly);
                if (dateOnly && !endDateOnly) endLocal = endLocal.Date;
                return endLocal > startLocal ? endLocal - startLocal : null;
            }
            if (raw.Props.TryGetValue("DURATION", out var d) && TryParseDuration(d.Value, out var duration) && duration > TimeSpan.Zero) return duration;
            return null;
        }

        private int? Reminder(RawEvent raw, bool allDay)
        {
            if (raw.Alarms.Count != 1 || raw.Alarms[0] is not { } before) return null;
            var minutes = (int)Math.Round(before);
            if (allDay) minutes += AgendaFormat.AllDayReminderHour * 60;
            return minutes is >= 0 and <= MaxReminderMinutes ? minutes : null;
        }

        private IcsEvent? Single(RawEvent raw, string uid, string key, string title, DateTime wall, bool dateOnly, TimeZoneInfo? zone)
        {
            var start = ToLocal(wall, zone, dateOnly);
            var length = Length(raw, start, dateOnly);
            return Build(raw, uid, key, title, start, length, dateOnly);
        }

        private IcsEvent? Build(RawEvent raw, string uid, string key, string title, DateTime start, TimeSpan? length, bool allDay)
        {
            DateTime? end = length is { } l && !(allDay && l <= TimeSpan.FromDays(1)) ? start + l : null;
            if (!InWindow(start, end ?? (allDay ? start.AddDays(1) : start))) return null;
            return new IcsEvent(key, uid, title, start, end, allDay, Reminder(raw, allDay));
        }

        private void Expand(RawEvent raw, Rule rule, string uid, string title, DateTime wall, bool dateOnly, TimeZoneInfo? zone)
        {
            var firstLocal = ToLocal(wall, zone, dateOnly);
            var length = Length(raw, firstLocal, dateOnly);

            DateTime? until = null;
            if (rule.Until is { } untilText && TryParseDate(untilText, out var untilWall, out var untilDateOnly, out var untilUtc))
            {
                if (untilDateOnly) until = untilWall.Date.AddDays(1).AddTicks(-1);
                else if (untilUtc && zone is not null && !ReferenceEquals(zone, TimeZoneInfo.Utc)) until = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(untilWall, DateTimeKind.Utc), zone);
                else until = untilWall;
            }

            var excluded = new List<(DateTime Local, bool DateOnly)>();
            foreach (var ex in raw.ExDates)
                foreach (var part in ex.Value.Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    var copy = new Prop { Name = ex.Name, Value = part };
                    foreach (var (k, v) in ex.Params) copy.Params[k] = v;
                    if (TryRead(copy, out var exWall, out var exDateOnly, out var exZone)) excluded.Add((ToLocal(exWall, exZone, exDateOnly), exDateOnly));
                }

            var limit = until is { } un && un.Date < _to.Date.AddDays(2) ? un.Date : _to.Date.AddDays(2);
            var timeOfDay = dateOnly ? TimeSpan.Zero : wall.TimeOfDay;
            var n = 0;
            foreach (var date in Candidates(rule, wall.Date, limit))
            {
                var occurrenceWall = date + timeOfDay;
                if (until is { } u && occurrenceWall > u) break;
                if (++n > MaxIterations || (rule.Count is { } count && n > count)) break;

                var start = ToLocal(occurrenceWall, zone, dateOnly);
                if (excluded.Any(e => e.DateOnly ? e.Local.Date == start.Date : e.Local == start)) continue;
                var key = uid + "#" + FormatKey(start, dateOnly);
                var built = Build(raw, uid, key, title, start, length, dateOnly);
                if (built is not null) _events[key] = built;
                if (_events.Count >= MaxEvents * 2) return;
            }
        }
    }
}
