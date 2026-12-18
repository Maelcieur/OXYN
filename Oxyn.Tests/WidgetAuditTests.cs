using System.Windows;
using Oxyn.Services;
using Oxyn.Widgets;
using Xunit;

namespace Oxyn.Tests;

/// <summary>Audit des modules du bureau (W1, W3, W4, W8, W10, W19) : logique pure, sans fenêtre.</summary>
public class WidgetAuditTests
{
    // Écran principal 1920x1080 et un écran à GAUCHE (coordonnées négatives) et un autre AU-DESSUS.
    private static readonly Rect Main = new(0, 0, 1920, 1080);
    private static readonly Rect Left = new(-1280, 0, 1280, 1024);
    private static readonly Rect Above = new(0, -900, 1600, 900);

    [Fact]
    public void IsOnScreen_ModuleEntirelyOnScreenToTheLeft_IsAccepted()
    {
        var screens = new[] { Main, Left };
        Assert.True(WidgetPlacement.IsOnScreen(new Rect(-1000, 100, 300, 200), screens));
    }

    [Fact]
    public void IsOnScreen_NegativeCoordinatesWithoutThatScreen_IsRejected()
    {
        Assert.False(WidgetPlacement.IsOnScreen(new Rect(-1000, 100, 300, 200), new[] { Main }));
    }

    [Fact]
    public void IsOnScreen_TopLeftInsideButRectangleSticksOut_IsRejected()
    {
        // L'ancienne formule ne regardait que le coin haut gauche : ici le module déborde largement à droite.
        Assert.False(WidgetPlacement.IsOnScreen(new Rect(1800, 100, 400, 200), new[] { Main }));
    }

    [Fact]
    public void IsOnScreen_ScreenAboveMain_IsAccepted()
    {
        Assert.True(WidgetPlacement.IsOnScreen(new Rect(100, -500, 300, 200), new[] { Main, Above }));
    }

    [Fact]
    public void IsOnScreen_StraddlingTwoScreens_IsAccepted()
    {
        Assert.True(WidgetPlacement.IsOnScreen(new Rect(-100, 100, 300, 200), new[] { Main, Left }));
    }

    [Fact]
    public void ClampDelta_OffscreenModule_ComesBackInsideNearestScreen()
    {
        var rect = new Rect(2500, 300, 300, 200);
        var delta = WidgetPlacement.ClampDelta(rect, new[] { Main });
        var moved = new Rect(rect.X + delta.X, rect.Y + delta.Y, rect.Width, rect.Height);
        Assert.True(WidgetPlacement.IsOnScreen(moved, new[] { Main }));
        Assert.Equal(0, delta.Y);
    }

    [Fact]
    public void ClampDelta_ModuleOnUnpluggedLeftScreen_GoesToRemainingScreen()
    {
        var rect = new Rect(-900, 100, 300, 200);
        var delta = WidgetPlacement.ClampDelta(rect, new[] { Main });
        Assert.Equal(900, delta.X);
    }

    [Fact]
    public void SnapDelta_AlignsWithNeighbourEdge()
    {
        var other = new Rect(400, 100, 300, 200);
        var delta = WidgetPlacement.SnapDelta(new Rect(706, 500, 200, 100), new[] { other }, Main, 10);
        Assert.Equal(-6, delta.X);   // bord gauche collé au bord droit de l'autre (700)
    }

    [Fact]
    public void SnapDelta_FarFromEverything_DoesNotMove()
    {
        var delta = WidgetPlacement.SnapDelta(new Rect(333, 517, 200, 100), Array.Empty<Rect>(), Main, 10);
        Assert.Equal(0, delta.X);
        Assert.Equal(0, delta.Y);
    }

    [Fact]
    public void SnapDelta_StopsAtScreenEdge()
    {
        var delta = WidgetPlacement.SnapDelta(new Rect(5, 300, 200, 100), Array.Empty<Rect>(), Main, 10);
        Assert.Equal(-5, delta.X);
    }

    // ---------- W19 : fuseau du soleil ----------

    [Fact]
    public void ParseForecast_ReadsUtcOffsetSeconds()
    {
        const string json = """
        {"utc_offset_seconds":32400,"current":{"temperature_2m":20,"apparent_temperature":19,"relative_humidity_2m":50,"wind_speed_10m":5,"weather_code":0,"is_day":1},
         "daily":{"time":["2026-06-01"],"weather_code":[0],"temperature_2m_max":[25],"temperature_2m_min":[15],"sunrise":["2026-06-01T04:30"],"sunset":["2026-06-01T18:50"]}}
        """;
        var snapshot = WeatherService.ParseForecast(json, "Tokyo");
        Assert.Equal(32400, snapshot!.UtcOffsetSeconds);
    }

    // ---------- W4 : fraîcheur ----------

    [Fact]
    public void Badge_RecentOnlineData_ShowsNothing()
    {
        var now = DateTime.Now;
        Assert.Null(DataFreshness.Badge(now.AddMinutes(-5), offline: false, now));
    }

    [Fact]
    public void Badge_OfflineWithOldData_SaysOfflineAndAge()
    {
        var now = DateTime.Now;
        Assert.Equal("Hors ligne · mis à jour il y a 12 min", DataFreshness.Badge(now.AddMinutes(-12), offline: true, now));
    }

    [Fact]
    public void Badge_OldDataWithoutError_SaysUpdatedAgo()
    {
        var now = DateTime.Now;
        Assert.Equal("Mis à jour il y a 1 h 05", DataFreshness.Badge(now.AddMinutes(-65), offline: false, now));
    }

    // ---------- W1 : pause ----------

    [Fact]
    public void SessionActivity_LockThenUnlock_RaisesPauseOnceEach()
    {
        using var isolatedSession = SessionActivity.IsolateForThread(); // la pause simulée reste propre à ce fil
        var events = new List<bool>();
        void Handler(bool p) => events.Add(p);
        SessionActivity.PausedChanged += Handler;
        try
        {
            SessionActivity.Apply(locked: true, suspended: null);
            SessionActivity.Apply(locked: null, suspended: true);   // déjà en pause : pas de nouvel événement
            SessionActivity.Apply(locked: false, suspended: null);  // encore en veille
            SessionActivity.Apply(locked: null, suspended: false);
        }
        finally
        {
            SessionActivity.PausedChanged -= Handler;
        }
        Assert.Equal(new[] { true, false }, events);
        Assert.False(SessionActivity.IsPaused);
    }

    // ---------- W10 : consommation ----------

    [Fact]
    public void PowerReading_WithoutAnyRealSensor_IsAnEstimate()
    {
        Assert.False(new PowerReading(200, 80, CpuEstimated: true, GpuWatts: null, 50).HasMeasurement);
        Assert.True(new PowerReading(200, 80, CpuEstimated: false, GpuWatts: null, 50).HasMeasurement);
        Assert.True(new PowerReading(200, 80, CpuEstimated: true, GpuWatts: 90, 50).HasMeasurement);
    }

    [Fact]
    public async Task PowerUsage_Estimate_DoesNotAccumulateKwh_ButMeasureDoes()
    {
        var service = new PowerUsageService(new PowerSettings());
        var estimate = new PowerReading(300, 100, true, null, 50);
        var first = service.AddSample(estimate);
        await Task.Delay(1200);
        var second = service.AddSample(estimate);
        Assert.Equal(first.TodayKwh, second.TodayKwh);

        var measured = new PowerReading(300, 100, false, null, 50);
        var third = service.AddSample(measured);
        await Task.Delay(1200);
        var fourth = service.AddSample(measured);
        Assert.True(fourth.TodayKwh > third.TodayKwh);
    }
}
