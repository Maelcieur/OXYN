using Oxyn.Controls;
using Oxyn.Deck;
using Oxyn.Models;
using Xunit;

namespace Oxyn.Tests;

/// <summary>Audit Switch : confirmation imposée, mémoire des cases, pile d'annulation, recalibrage, veille, migration.</summary>
public class DeckSwitchAuditTests
{
    private static List<ShortcutItem> Items(int n) => Enumerable.Range(0, n).Select(i => new ShortcutItem { Name = "T" + i, Path = "p" + i }).ToList();

    // ---------- D8 : confirmation ----------

    [Theory]
    [InlineData(TileKind.Command, true, false, true, true)]    // commande en administrateur : imposée
    [InlineData(TileKind.Command, false, false, false, false)] // commande simple sans réglage : libre
    [InlineData(TileKind.Command, false, true, false, true)]   // réglage coché : exigée mais pas imposée
    [InlineData(TileKind.SwitchAction, false, false, true, true)]
    [InlineData(TileKind.App, true, false, false, false)]      // RunAsAdmin ne concerne que les commandes
    public void Confirmation_regle_centralisee(TileKind kind, bool admin, bool confirmTap, bool forced, bool required)
    {
        var tile = new ShortcutItem { Kind = kind, RunAsAdmin = admin, ConfirmTap = confirmTap };
        Assert.Equal(forced, tile.ConfirmForced);
        Assert.Equal(required, tile.RequiresConfirmation);
    }

    [Fact]
    public void Confirmation_imposee_non_enregistree_dans_le_fichier()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(new ShortcutItem { Kind = TileKind.Command, RunAsAdmin = true });
        Assert.DoesNotContain("ConfirmForced", json);
        Assert.DoesNotContain("RequiresConfirmation", json);
    }

    // ---------- D10 : colonnes ----------

    [Fact]
    public void Reduire_puis_agrandir_les_colonnes_garde_l_ordre()
    {
        var items = Items(6);
        TileGrid.Commit(items, 6, 1);
        TileGrid.Commit(items, 3, 1); // grille réduite puis enregistrée : les trois dernières sont hors grille
        Assert.Equal(3, TileGrid.Arrange(items, 3, 1).Hidden.Count);
        var back = TileGrid.Arrange(items, 6, 1);
        for (var i = 0; i < 6; i++) Assert.Equal((i, 0), back.Cells[items[i]]);
    }

    // ---------- D11 : annulation ----------

    [Fact]
    public void Pile_annuler_retablir()
    {
        var history = new UndoHistory<string>();
        history.Push("A");   // état avant la modification A -> B
        history.Push("B");   // avant B -> C
        Assert.Equal("B", history.Undo("C"));
        Assert.Equal("A", history.Undo("B"));
        Assert.Null(history.Undo("A"));
        Assert.Equal("B", history.Redo("A"));
        Assert.Equal("C", history.Redo("B"));
        Assert.Null(history.Redo("C"));
    }

    [Fact]
    public void Nouvelle_modification_vide_le_retablissement_et_la_pile_est_bornee()
    {
        var history = new UndoHistory<string>(3);
        history.Push("a");
        history.Undo("b");
        Assert.True(history.CanRedo);
        history.Push("c");
        Assert.False(history.CanRedo);
        foreach (var s in new[] { "1", "2", "3", "4" }) history.Push(s);
        Assert.Equal("4", history.Undo("x"));
        Assert.Equal("3", history.Undo("4"));
        Assert.Equal("2", history.Undo("3"));
        Assert.Null(history.Undo("2")); // le plus ancien a été oublié
    }

    [Fact]
    public void Instantane_restaure_elements_ordre_et_cases()
    {
        var page = new DeckPage();
        page.Elements.AddRange(new[]
        {
            new DeckElement { Id = "a", X = 10, Y = 20, Width = 100, Height = 50 },
            new DeckElement { Id = "b", X = 200, Y = 5, Visible = true }
        });
        var tiles = Items(2);
        tiles[0].GridCol = 0; tiles[0].GridRow = 0;
        tiles[1].GridCol = 1; tiles[1].GridRow = 0;
        page.Apps.AddRange(tiles);

        var snapshot = DeckLayoutSnapshot.Capture(page);
        page.Elements[0].X = 999;
        page.Elements[1].Visible = false;
        page.Elements.Reverse();
        tiles[0].GridCol = 1; tiles[1].GridCol = 0;

        snapshot.Restore();
        Assert.Equal(new[] { "a", "b" }, page.Elements.Select(e => e.Id));
        Assert.Equal(10, page.Elements[0].X);
        Assert.True(page.Elements[1].Visible);
        Assert.Equal(0, tiles[0].GridCol);
        Assert.Equal(1, tiles[1].GridCol);
    }

    // ---------- D20 : sticks, batterie, veille ----------

    [Fact]
    public void Stick_recentre_au_repos_apres_derive()
    {
        var stick = new JoyConStick();
        stick.Read(2048, 2048, false, 0);          // centre pris à 2048
        // Dérive de 300 (dans la zone morte), stick immobile pendant plus de 2,5 s : nouveau centre.
        for (long t = 100; t <= 3000; t += 100) stick.Read(2348, 2048, false, t);
        Assert.Equal((2348, 2048), stick.Center);
        Assert.Equal((0, 0), stick.Read(2348, 2048, false, 3100));
    }

    [Fact]
    public void Stick_tenu_penche_n_est_pas_pris_pour_le_repos()
    {
        var stick = new JoyConStick();
        stick.Read(2048, 2048, false, 0);
        for (long t = 100; t <= 6000; t += 100) stick.Read(3400, 2048, false, t);
        Assert.Equal((2048, 2048), stick.Center);
    }

    [Fact]
    public void Stick_recalibrer_reprend_le_centre_au_prochain_releve()
    {
        var stick = new JoyConStick();
        stick.Read(2048, 2048, false, 0);
        stick.Reset();
        stick.Read(2100, 2000, false, 10);
        Assert.Equal((2100, 2000), stick.Center);
    }

    [Fact]
    public void Alerte_batterie_une_seule_fois_apres_confirmation()
    {
        var alert = new JoyConBatteryAlert();
        Assert.False(alert.Update(25, false, 0));
        Assert.False(alert.Update(25, false, 3000));   // pas encore confirmée
        Assert.True(alert.Update(25, false, 6000));
        Assert.False(alert.Update(0, false, 9000));    // déjà annoncée
        Assert.False(alert.Update(50, false, 10000));  // remontée : réarmée
        Assert.False(alert.Update(25, false, 11000));
        Assert.True(alert.Update(25, false, 17000));
    }

    [Fact]
    public void Alerte_batterie_pas_en_charge_ni_absent()
    {
        var alert = new JoyConBatteryAlert();
        Assert.False(alert.Update(0, true, 0));
        Assert.False(alert.Update(0, true, 60000));
        Assert.False(alert.Update(-1, false, 120000));
    }

    [Theory]
    [InlineData(0, 0, false)]            // désactivé
    [InlineData(299_999, 5, false)]
    [InlineData(300_000, 5, true)]
    [InlineData(10, -1, false)]
    public void Veille_apres_inactivite(long idleMs, int minutes, bool expected)
        => Assert.Equal(expected, DeckController.IsIdleLongEnough(idleMs, minutes));

    // ---------- A16 : Migrate renvoie « modifié » ----------

    [Fact]
    public void Migrate_renvoie_vrai_si_corrige_et_faux_si_propre()
    {
        var deck = new DeckSettings { Brightness = 500 };
        Assert.True(deck.Migrate());
        Assert.Equal(100, deck.Brightness);
        Assert.False(deck.Migrate()); // déjà propre : plus rien à corriger
    }

    [Fact]
    public void Migrate_ecran_eteint_borne()
    {
        var deck = new DeckSettings { ScreenOffMinutes = 9999 };
        deck.Migrate();
        Assert.Equal(DeckSettings.MaxScreenOffMinutes, deck.ScreenOffMinutes);
    }
}
