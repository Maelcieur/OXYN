using System.Text.Json;
using Oxyn.Deck;
using Oxyn.Models;
using Xunit;

namespace Oxyn.Tests;

/// <summary>Tests de caractérisation de DeckSettings.Migrate, DeckPage.CopyLookFrom / ClampLook et de TileGrid (compléments de TileGridTests).</summary>
public class DeckSettingsCharacterizationTests
{
    private static DeckSettings Read(string json) => JsonSerializer.Deserialize<DeckSettings>(json)!;

    // ---------- Migrate ----------

    [Fact]
    public void Migrate_PremierLancement_CreeUnePageVide_EtIsNew()
    {
        var deck = new DeckSettings();
        Assert.Empty(deck.Pages);
        deck.Migrate();

        Assert.True(deck.IsNew);
        var page = Assert.Single(deck.Pages);
        Assert.Equal("Page 1", page.Name);
        Assert.Empty(page.Elements);
        Assert.True(page.OwnLook);
        Assert.False(string.IsNullOrWhiteSpace(page.Id));
        Assert.Equal(0, deck.CurrentPage);
    }

    [Fact]
    public void Migrate_AncienneDispositionAUnePage_DevientLaPremierePage_EtNEstPlusEcrite()
    {
        var deck = Read("""{"Elements":[{"Id":"cpu","X":10,"Y":20},{"Id":"shortcuts"},{"Id":"searchbar"},{"Id":"clock"}]}""");
        Assert.NotNull(deck.LegacyElements);
        deck.Migrate();

        Assert.False(deck.IsNew);
        Assert.Null(deck.LegacyElements);
        // « shortcuts » et « searchbar » ne sont plus affichés sur la Switch : retirés.
        Assert.Equal(new[] { "cpu", "clock" }, deck.Pages[0].Elements.Select(e => e.Id).ToArray());
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(deck));
        Assert.False(doc.RootElement.TryGetProperty("Elements", out _));   // l'ancien champ n'est jamais réécrit
    }

    [Fact]
    public void Migrate_ElementsDeToutesLesPages_RetireLaBarreEtLaRecherche()
    {
        var deck = new DeckSettings { Pages = { new DeckPage { Elements = { new DeckElement { Id = "shortcuts" }, new DeckElement { Id = "gpu" } } } } };
        deck.Migrate();
        Assert.Equal("gpu", Assert.Single(deck.Pages[0].Elements).Id);
        Assert.False(deck.IsNew);   // des pages existaient : IsNew n'est pas recalculé (reste faux)
    }

    [Fact]
    public void Migrate_AncienneApparenceCommune_EstRecopieeDansChaquePageSansOwnLook()
    {
        var deck = Read("""
            {"BackgroundColor":"#FF123456","BackgroundDim":0.5,"TileSize":90,"TileStyle":"Flat","ShowTileNames":false,"ClockOpacity":0.4,
             "Pages":[{"Name":"A"},{"Name":"B","OwnLook":true,"TileSize":200}]}
            """);
        deck.Migrate();

        var a = deck.Pages[0];
        Assert.True(a.OwnLook);
        Assert.Equal("#FF123456", a.BackgroundColor);
        Assert.Equal(0.5, a.BackgroundDim);
        Assert.Equal(90, a.TileSize);
        Assert.Equal(DeckTileStyle.Flat, a.TileStyle);
        Assert.False(a.ShowTileNames);
        Assert.Equal(0.4, a.ClockOpacity);

        var b = deck.Pages[1];
        Assert.Equal(200, b.TileSize);                    // OwnLook déjà vrai : garde le sien
        Assert.Equal("#0B0C10", b.BackgroundColor);       // et NE reçoit PAS l'ancienne apparence commune
    }

    [Fact]
    public void Migrate_ListeDePagesAvecNull_RetireLesNull()
    {
        var deck = Read("""{"Pages":[null,{"Name":"A"},null]}""");
        deck.Migrate();
        Assert.Equal("A", Assert.Single(deck.Pages).Name);
    }

    [Fact]
    public void Migrate_IdentifiantsDePageVidesOuDoubles_SontRegeneres()
    {
        var deck = new DeckSettings
        {
            Pages = { new DeckPage { Id = "x" }, new DeckPage { Id = "x" }, new DeckPage { Id = " " }, new DeckPage { Id = "y" } }
        };
        deck.Migrate();
        var ids = deck.Pages.Select(p => p.Id).ToList();
        Assert.Equal("x", ids[0]);                        // la première occurrence est gardée
        Assert.Equal("y", ids[3]);
        Assert.Equal(4, ids.Distinct().Count());
        Assert.All(ids, id => Assert.False(string.IsNullOrWhiteSpace(id)));
    }

    [Theory]
    [InlineData(-5, 0)]
    [InlineData(1, 1)]
    [InlineData(7, 1)]
    public void Migrate_PageCouranteBornee(int current, int expected)
    {
        var deck = new DeckSettings { CurrentPage = current, Pages = { new DeckPage(), new DeckPage() } };
        deck.Migrate();
        Assert.Equal(expected, deck.CurrentPage);
    }

    [Fact]
    public void Migrate_ValeursHorsPlage_SontRamenees()
    {
        var deck = new DeckSettings
        {
            Brightness = -10, NightBrightness = 500, PageTransitionDuration = 99999,
            PageTransition = (DeckPageTransition)42, PageTransitionEasing = (DeckTransitionEasing)42
        };
        deck.Migrate();
        Assert.Equal(0, deck.Brightness);
        Assert.Equal(100, deck.NightBrightness);
        Assert.Equal(1000, deck.PageTransitionDuration);
        Assert.Equal(DeckPageTransition.SlideFade, deck.PageTransition);
        Assert.Equal(DeckTransitionEasing.Smooth, deck.PageTransitionEasing);
    }

    [Fact]
    public void Migrate_ListesNull_SontRemplaceesParDesVides()
    {
        var deck = Read("""{"Pages":null,"Modules":null,"JoyCon":null}""");
        deck.Migrate();
        Assert.NotNull(deck.Modules);
        Assert.NotNull(deck.JoyCon);
        Assert.NotNull(deck.JoyCon.Buttons);
        var page = Read("""{"Pages":[{"Elements":null,"Apps":null,"JoyCon":{"Buttons":null}}]}""");
        page.Migrate();
        Assert.NotNull(page.Pages[0].Elements);
        Assert.NotNull(page.Pages[0].Apps);
        Assert.NotNull(page.Pages[0].JoyCon!.Buttons);
    }

    [Fact]
    public void Migrate_EstIdempotent()
    {
        var deck = Read("""{"Elements":[{"Id":"cpu"}],"BackgroundColor":"#FF010101","Brightness":300}""");
        deck.Migrate();
        var first = JsonSerializer.Serialize(deck);
        deck.Migrate();
        Assert.Equal(first, JsonSerializer.Serialize(deck));
    }

    // ---------- Accesseurs d'apparence (lus et écrits sur la page affichée) ----------

    [Fact]
    public void Apparence_SansPage_LitEtEcritLeModeleParDefaut()
    {
        var deck = new DeckSettings { BackgroundColor = "#FF999999", TileSize = 80 };
        Assert.Equal("#FF999999", deck.DefaultBackgroundColor);
        Assert.Equal(80, deck.DefaultTileSize);
        Assert.Equal(80, deck.TileSize);
    }

    [Fact]
    public void Apparence_AvecPages_LitEtEcritLaPageAffichee()
    {
        var deck = new DeckSettings { Pages = { new DeckPage { TileSize = 100 }, new DeckPage { TileSize = 150 } }, CurrentPage = 1 };
        Assert.Equal(150, deck.TileSize);
        deck.TileSize = 170;
        Assert.Equal(170, deck.Pages[1].TileSize);
        Assert.Equal(100, deck.Pages[0].TileSize);
        Assert.Equal(120, deck.DefaultTileSize);          // le modèle n'est plus touché
    }

    [Fact]
    public void Apparence_ImageDeFondNulle_DeLaPageNeRetombePasSurLeModele()
    {
        var deck = new DeckSettings { DefaultBackgroundImage = "modele.png" };
        deck.Pages.Add(new DeckPage { BackgroundImage = null });
        Assert.Null(deck.BackgroundImage);
    }

    [Fact]
    public void PageCourante_PageIndexHorsBornes_EstBornee()
    {
        var deck = new DeckSettings { Pages = { new DeckPage { Name = "A" }, new DeckPage { Name = "B" } }, CurrentPage = 99 };
        Assert.Equal("B", deck.Page.Name);
        deck.CurrentPage = -3;
        Assert.Equal("A", deck.Page.Name);
        Assert.ThrowsAny<ArgumentException>(() => new DeckSettings().Page);   // sans page : lève (Migrate doit précéder)
    }

    // ---------- CopyLookFrom ----------

    [Fact]
    public void CopyLookFrom_CopieTouteLApparence_MaisNiNomNiElementsNiTuilesNiColonnes()
    {
        var source = new DeckPage
        {
            Name = "Source", Id = "src", OwnLook = true, AppsColumns = 5,
            TileSize = 77, TileStyle = DeckTileStyle.Flat, TileIconScale = 0.8, ShowTileNames = false, AppsOpacity = 0.3,
            BackgroundColor = "#FF111111", BackgroundImage = "fond.png", BackgroundDim = 0.6, ClockOpacity = 0.2,
            AppsBackgroundEnabled = true, AppsBackgroundColor = "#FF222222", AppsBackgroundOpacity = 0.9, AppsBackgroundTexture = "grain", AppsWells = false,
            Elements = { new DeckElement { Id = "cpu" } }, Apps = { new ShortcutItem { Name = "T" } }, JoyCon = new JoyConSettings()
        };
        var target = new DeckPage { Name = "Cible", Id = "dst", AppsColumns = 2 };

        target.CopyLookFrom(source);

        Assert.Equal(77, target.TileSize);
        Assert.Equal(DeckTileStyle.Flat, target.TileStyle);
        Assert.Equal(0.8, target.TileIconScale);
        Assert.False(target.ShowTileNames);
        Assert.Equal(0.3, target.AppsOpacity);
        Assert.Equal("#FF111111", target.BackgroundColor);
        Assert.Equal("fond.png", target.BackgroundImage);
        Assert.Equal(0.6, target.BackgroundDim);
        Assert.Equal(0.2, target.ClockOpacity);
        Assert.True(target.AppsBackgroundEnabled);
        Assert.Equal("#FF222222", target.AppsBackgroundColor);
        Assert.Equal(0.9, target.AppsBackgroundOpacity);
        Assert.Equal("grain", target.AppsBackgroundTexture);
        Assert.False(target.AppsWells);
        // Non copiés :
        Assert.Equal("Cible", target.Name);
        Assert.Equal("dst", target.Id);
        Assert.Equal(2, target.AppsColumns);
        Assert.Empty(target.Elements);
        Assert.Empty(target.Apps);
        Assert.Null(target.JoyCon);
        Assert.False(target.OwnLook);
    }

    [Fact]
    public void ApplyLookToAllPages_DonneLApparenceDeLaPageAfficheeAuxAutres()
    {
        var deck = new DeckSettings { Pages = { new DeckPage { TileSize = 60 }, new DeckPage { TileSize = 140, Name = "B" }, new DeckPage { TileSize = 90 } }, CurrentPage = 1 };
        deck.ApplyLookToAllPages();
        Assert.All(deck.Pages, p => Assert.Equal(140, p.TileSize));
        Assert.Equal("B", deck.Pages[1].Name);
    }

    // ---------- ClampLook ----------

    [Fact]
    public void ClampLook_RamenneLesValeursHorsPlage()
    {
        var page = new DeckPage
        {
            TileSize = 5, AppsColumns = 99, TileStyle = (DeckTileStyle)9, TileIconScale = 7, AppsOpacity = 3, BackgroundDim = 2, ClockOpacity = -1,
            BackgroundColor = " ", AppsBackgroundOpacity = 8, AppsBackgroundColor = ""
        };
        page.ClampLook();
        Assert.Equal(60, page.TileSize);
        Assert.Equal(TileGrid.MaxColumns, page.AppsColumns);
        Assert.Equal(DeckTileStyle.Glass, page.TileStyle);
        Assert.Equal(1, page.TileIconScale);
        Assert.Equal(1, page.AppsOpacity);
        Assert.Equal(0.9, page.BackgroundDim);            // plafond du voile : 0,9 (et non 1)
        Assert.Equal(0, page.ClockOpacity);
        Assert.Equal("#0B0C10", page.BackgroundColor);
        Assert.Equal(1, page.AppsBackgroundOpacity);
        Assert.Equal("#FF1E2130", page.AppsBackgroundColor);
    }

    [Fact]
    public void ClampLook_NaN_RetombeSurLesDefauts_EtSousPagesBornees()
    {
        var page = new DeckPage
        {
            TileSize = double.NaN, TileIconScale = double.NaN, AppsOpacity = double.NaN, BackgroundDim = double.NaN, ClockOpacity = double.NaN,
            AppsBackgroundOpacity = double.NaN, Apps = { new ShortcutItem { AppsSubpage = 999 }, new ShortcutItem { AppsSubpage = -4 } }
        };
        page.ClampLook();
        Assert.Equal(120, page.TileSize);
        Assert.Equal(0.5, page.TileIconScale);
        Assert.Equal(1, page.AppsOpacity);
        Assert.Equal(0.35, page.BackgroundDim);
        Assert.Equal(1, page.ClockOpacity);
        Assert.Equal(0.6, page.AppsBackgroundOpacity);
        Assert.Equal(DeckPage.MaxAppsSubpages - 1, page.Apps[0].AppsSubpage);
        Assert.Equal(0, page.Apps[1].AppsSubpage);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(double.NaN, null)]
    [InlineData(0.0, 0.25)]
    [InlineData(0.6, 0.6)]
    [InlineData(5.0, 1.0)]
    public void ClampIconScale(double? input, double? expected) => Assert.Equal(expected, DeckSettings.ClampIconScale(input));

    // ---------- Aller-retour JSON ----------

    [Fact]
    public void AllerRetourJson_ApresMigrate_EstStable()
    {
        var deck = new DeckSettings();
        deck.Migrate();
        deck.Pages[0].TileSize = 99;
        deck.Pages[0].Apps.Add(new ShortcutItem { Name = "Tuile", GridCol = 2, GridRow = 1, AppsSubpage = 1 });
        deck.Pages.Add(new DeckPage { Name = "Deux", OwnLook = true, TileStyle = DeckTileStyle.Flat });
        deck.CurrentPage = 1;

        var back = Read(JsonSerializer.Serialize(deck));
        back.Migrate();

        Assert.Equal(JsonSerializer.Serialize(deck), JsonSerializer.Serialize(back));
        Assert.Equal(2, back.Pages.Count);
        Assert.Equal(DeckTileStyle.Flat, back.TileStyle);                 // page 2 affichée
        Assert.Equal((2, 1), (back.Pages[0].Apps[0].GridCol, back.Pages[0].Apps[0].GridRow));
    }

    [Fact]
    public void Serialisation_ECritLesAnciensNomsDeChampsDuModele_PasLesAccesseursDePage()
    {
        var deck = new DeckSettings();
        deck.Migrate();
        var json = JsonSerializer.Serialize(deck);
        using var doc = JsonDocument.Parse(json);
        // « BackgroundColor » à la racine est le modèle (DefaultBackgroundColor) : conservé pour une version précédente d'OXYN.
        Assert.True(doc.RootElement.TryGetProperty("BackgroundColor", out _));
        Assert.True(doc.RootElement.TryGetProperty("TileSize", out _));
        Assert.False(doc.RootElement.TryGetProperty("Elements", out _));
        Assert.False(doc.RootElement.TryGetProperty("AppsBackgroundEnabled", out _));
    }

    // ---------- TileGrid : compléments ----------

    private static List<ShortcutItem> Items(int n) => Enumerable.Range(0, n).Select(i => new ShortcutItem { Name = "T" + i }).ToList();

    [Fact]
    public void TileGrid_Constantes()
    {
        Assert.Equal(16, TileGrid.MaxColumns);
        Assert.Equal(9, TileGrid.MaxRows);
        Assert.Equal(132, TileGrid.CellSize(120));
    }

    [Fact]
    public void TileGrid_Arrange_TailleDeGrilleNulleOuNegative_EstRamenneeAUneCase()
    {
        var items = Items(2);
        var a = TileGrid.Arrange(items, 0, -3);
        Assert.Equal(1, a.Columns);
        Assert.Equal(1, a.Rows);
        Assert.Single(a.Cells);
        Assert.Single(a.Hidden);
    }

    [Fact]
    public void TileGrid_Arrange_PositionsEnregistreesGardeesEtConflitsReplaces()
    {
        var items = Items(3);
        items[0].GridCol = 1; items[0].GridRow = 0;
        items[1].GridCol = 1; items[1].GridRow = 0;      // même case : la seconde est replacée
        items[2].GridCol = 9; items[2].GridRow = 9;      // hors grille : replacée aussi
        var a = TileGrid.Arrange(items, 3, 2);
        Assert.Equal((1, 0), a.Cells[items[0]]);
        Assert.Equal((0, 0), a.Cells[items[1]]);
        Assert.Equal((2, 0), a.Cells[items[2]]);
    }

    [Fact]
    public void TileGrid_Arrange_NeLitPasLesSousPages()
    {
        // Comportement actuel : Arrange ignore AppsSubpage ; c'est l'appelant qui filtre les tuiles de la sous-page.
        var items = Items(2);
        items[1].AppsSubpage = 3;
        Assert.Equal(2, TileGrid.Arrange(items, 3, 1).Cells.Count);
    }

    [Fact]
    public void TileGrid_Neighbor_PrefereLaMemeLigne_EtSauteLesCasesVides()
    {
        var items = Items(3);
        items[0].GridCol = 0; items[0].GridRow = 0;
        items[1].GridCol = 3; items[1].GridRow = 0;      // même ligne, 3 cases à droite : score 3
        items[2].GridCol = 1; items[2].GridRow = 1;      // 1 à droite, 1 plus bas : score 1 + 3 = 4
        var cells = TileGrid.Arrange(items, 4, 2).Cells;
        Assert.Same(items[1], TileGrid.Neighbor(cells, items[0], 1, 0));
        Assert.Same(items[2], TileGrid.Neighbor(cells, items[0], 0, 1));
        Assert.Null(TileGrid.Neighbor(cells, items[0], -1, 0));
        Assert.Null(TileGrid.Neighbor(cells, new ShortcutItem(), 1, 0));
    }

    [Fact]
    public void TileGrid_Layout_ColonnesOuLignesNulles_NeDivisentPasParZero()
    {
        var layout = TileGrid.Layout(500, 300, 0, 0, 100);
        Assert.Equal(112, layout.PitchX);
        Assert.Equal(112, layout.PitchY);
        Assert.Equal(112, layout.Cell);
        Assert.Equal(250, layout.OffsetX);                // (500 - 0) / 2 : centré
    }

    [Fact]
    public void TileGrid_Step_EtMoveOrSwap_EnregistrentLesCasesDansLesTuiles()
    {
        var items = Items(2);
        Assert.True(TileGrid.Step(items, 2, 2, items[0], 1));
        Assert.Equal((1, 0), (items[0].GridCol, items[0].GridRow));
        Assert.Equal((0, 0), (items[1].GridCol, items[1].GridRow));
        Assert.False(TileGrid.Step(items, 2, 2, items[1], -1));          // avant la première case
        Assert.False(TileGrid.MoveOrSwap(items, 2, 2, new ShortcutItem(), 0, 0));
    }
}
