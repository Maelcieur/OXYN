using Xunit;

namespace Oxyn.Tests;

/// <summary>Menu des Paramètres : liste en lecture seule des raccourcis clavier de la page Système.</summary>
public class SettingsMenuTests
{
    [Fact]
    public void RaccourcisClavier_ChaqueLigneEstComplete_EtLeRaccourciDeSecoursEstAffiche()
    {
        var shortcuts = SettingsWindow.KeyboardShortcuts("Ctrl+Alt+End");

        Assert.NotEmpty(shortcuts);
        Assert.All(shortcuts, s =>
        {
            Assert.False(string.IsNullOrWhiteSpace(s.Scope));
            Assert.False(string.IsNullOrWhiteSpace(s.Keys));
            Assert.False(string.IsNullOrWhiteSpace(s.Action));
        });
        Assert.Contains(shortcuts, s => s.Scope == "Mode console" && s.Keys == "Ctrl+Alt+End");
        Assert.Contains(shortcuts, s => s.Keys == "Ctrl + F" && s.Scope == "Paramètres");
    }

    [Fact]
    public void RaccourcisClavier_RegroupesParPortee_SansDoublon()
    {
        var shortcuts = SettingsWindow.KeyboardShortcuts("Aucun raccourci");

        // Une portée forme un bloc continu (l'affichage pose un titre à chaque changement de portée).
        var scopes = shortcuts.Select(s => s.Scope).ToList();
        var blocks = scopes.Where((scope, i) => i == 0 || scopes[i - 1] != scope).ToList();
        Assert.Equal(blocks.Count, blocks.Distinct().Count());
        Assert.Equal(shortcuts.Count, shortcuts.Select(s => (s.Scope, s.Keys, s.Action)).Distinct().Count());
    }

    [Fact]
    public void Catalogue_Widgets_ChaqueModuleALeSienPropreLibelle_SansFamille()
    {
        var labels = WidgetManager.AllWidgets.ToDictionary(w => w.Id, w => w.Label);
        Assert.Equal("Météo", labels["weather"]);
        Assert.Equal("Lune", labels["moon"]);
        Assert.Equal("Soleil", labels["sun"]);
        Assert.Equal("Qualité de l'air", labels["airquality"]);
        Assert.Equal("Sortie audio", labels["audio"]);
        Assert.DoesNotContain(labels.Values, l => l.Contains(" · "));
        Assert.Equal(labels.Count, labels.Values.Distinct().Count());
    }
}
