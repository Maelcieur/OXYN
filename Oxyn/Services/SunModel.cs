using System.Globalization;

namespace Oxyn.Services;

/// <summary>Réglages du module Soleil tels que les lit le module au moment d'afficher.</summary>
public sealed record SunOptions(bool Civil, bool Nautical, bool Astronomical, bool Golden, bool Noon, bool DayLength, bool Next,
    bool Arc, bool Animate, bool PcTime)
{
    public static SunOptions From(ExtraWidgetSettings s) => new(
        s.SunCivil, s.SunNautical, s.SunAstronomical, s.SunGolden, s.SunNoon, s.SunDayLength, s.SunNext, s.SunArc, s.SunAnimate, s.SunPcTime);
}

/// <summary>Calculs et textes purs du module Soleil. Les événements sont gardés en UTC ; le fuseau d'affichage est choisi à la fin (ville ou PC).</summary>
public static class SunModel
{
    public static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    /// <summary>Convertit un instant UTC à l'heure d'affichage : celle de la ville, ou celle du PC si demandé.</summary>
    public static DateTime Display(DateTime utc, AstroPlace place, bool pcTime)
        => pcTime ? TimeZoneInfo.ConvertTimeFromUtc(AstroTime.AsUtc(utc), TimeZoneInfo.Local) : place.ToLocal(utc);

    /// <summary>« 07:45 », ou « -- » quand l'événement n'a pas lieu.</summary>
    public static string Time(DateTime? utc, AstroPlace place, bool pcTime)
        => utc is { } u ? Display(u, place, pcTime).ToString("HH:mm", Fr) : "--";

    /// <summary>Avancement de la journée : 0 au lever, 1 au coucher ; hors de [0 ; 1], c'est la nuit.</summary>
    public static double Progress(SunDay day, DateTime utc)
    {
        if (day.Sunrise is not { } rise || day.Sunset is not { } set)
            return day.PolarDay ? 0.5 : -1;
        return (AstroTime.AsUtc(utc) - rise).TotalMinutes / Math.Max(1, (set - rise).TotalMinutes);
    }

    /// <summary>« 3 h 10 » ou « 25 min ».</summary>
    public static string Duration(TimeSpan t)
        => t.TotalHours >= 1 ? $"{(int)t.TotalHours} h {t.Minutes:00}" : $"{Math.Max(1, (int)t.TotalMinutes)} min";

    /// <summary>« Durée du jour 9 h 25 », « Lever dans 25 min », « Lever demain à 08:31 » : les deux lignes d'origine, au choix.</summary>
    public static string? DetailsLine(SunDay today, SunDay tomorrow, DateTime utc, AstroPlace place, SunOptions o)
    {
        var parts = new List<string>();
        if (o.DayLength)
        {
            var length = today.Length;
            parts.Add($"Durée du jour {(int)length.TotalHours} h {length.Minutes:00}");
        }
        if (o.Next && NextEvent(today, tomorrow, utc, place, o.PcTime) is { } next) parts.Add(next);
        return parts.Count == 0 ? null : string.Join("  ·  ", parts);
    }

    /// <summary>Prochain événement du jour : lever, coucher, ou lever du lendemain. Les durées sont indépendantes du fuseau ; seule l'heure affichée en dépend.</summary>
    public static string? NextEvent(SunDay today, SunDay tomorrow, DateTime utc, AstroPlace place, bool pcTime)
    {
        var u = AstroTime.AsUtc(utc);
        if (today.PolarDay) return "Jour polaire";
        if (today.Sunrise is not { } rise || today.Sunset is not { } set) return today.PolarNight ? "Nuit polaire" : null;
        if (u < rise) return $"Lever dans {Duration(rise - u)}";
        if (u < set) return $"Coucher dans {Duration(set - u)}";
        return tomorrow.Sunrise is { } next ? $"Lever demain à {Time(next, place, pcTime)}" : "Bonne nuit";
    }

    /// <summary>« Midi solaire 13:52 ».</summary>
    public static string NoonLine(SunDay day, AstroPlace place, bool pcTime) => "Midi solaire " + Time(day.SolarNoon, place, pcTime);

    /// <summary>Lignes des crépuscules choisis : « Crépuscule civil : 07:58 · 17:40 » (début de l'aube, fin du soir).</summary>
    public static IReadOnlyList<string> TwilightLines(SunDay day, AstroPlace place, SunOptions o)
    {
        var lines = new List<string>();
        string Line(string name, DateTime? dawn, DateTime? dusk)
            => dawn is null && dusk is null ? $"{name} : aucun" : $"{name} : {Time(dawn, place, o.PcTime)}  ·  {Time(dusk, place, o.PcTime)}";
        if (o.Civil) lines.Add(Line("Crépuscule civil", day.CivilDawn, day.CivilDusk));
        if (o.Nautical) lines.Add(Line("Crépuscule nautique", day.NauticalDawn, day.NauticalDusk));
        if (o.Astronomical) lines.Add(Line("Crépuscule astronomique", day.AstronomicalDawn, day.AstronomicalDusk));
        return lines;
    }

    /// <summary>« Heure dorée : 07:12 - 08:03  ·  16:10 - 17:05 » (matin puis soir).</summary>
    public static string GoldenLine(SunDay day, AstroPlace place, bool pcTime)
    {
        string Span(DateTime? a, DateTime? b) => a is null && b is null ? "--" : $"{Time(a, place, pcTime)} - {Time(b, place, pcTime)}";
        return $"Heure dorée : {Span(day.GoldenMorningStart, day.GoldenMorningEnd)}  ·  {Span(day.GoldenEveningStart, day.GoldenEveningEnd)}";
    }

    /// <summary>
    /// Mention du fuseau des heures : « Heures de Tokyo (UTC+9) » quand la ville n'est pas dans le fuseau du PC, « Heures du PC (UTC+1) » quand
    /// l'option est cochée, « Position estimée d'après le fuseau du PC » sans ville. Null quand ville et PC sont dans le même fuseau.
    /// </summary>
    public static string? ZoneNote(AstroPlace place, DateTime utc, bool pcTime)
    {
        var pcOffset = (int)TimeZoneInfo.Local.GetUtcOffset(AstroTime.AsUtc(utc)).TotalSeconds;
        if (place.IsPc) return "Position estimée d'après le fuseau du PC";
        var placeOffset = place.OffsetSeconds(utc);
        if (pcTime) return placeOffset == pcOffset ? null : $"Heures du PC ({AstroTime.OffsetLabel(pcOffset)})";
        return placeOffset == pcOffset ? null : $"Heures de la ville ({AstroTime.OffsetLabel(placeOffset)})";
    }
}
