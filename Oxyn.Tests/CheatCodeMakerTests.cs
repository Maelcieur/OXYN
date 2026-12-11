using Oxyn.ConsoleMode.Cheats;
using Xunit;

namespace Oxyn.Tests;

public class CheatCodeMakerTests
{
    private const long GiB = 1L << 30, MiB = 1L << 20;

    [Fact]
    public void Line_WritesAtmosphereStoreCode()
    {
        Assert.Equal("04000000 00123456 000003E7", CheatCodeMaker.Line(0, 0x123456, CheatType.Int32, 999));
        Assert.Equal("01100001 00000010 000000FF", CheatCodeMaker.Line(1, 0x1_0000_0010, CheatType.Byte, 255));
        Assert.Equal("02100000 00000020 0000FFFF", CheatCodeMaker.Line(1, 0x20, CheatType.Int16, -1));
        Assert.Equal("04000000 00000008 3F800000", CheatCodeMaker.Line(0, 8, CheatType.Float, 1.0));
    }

    [Fact]
    public void ParseLoadedPrograms_KeepsTheGameNotTheApplet()
    {
        // Extrait réel (Lichii) : compilation qui lance son 2e programme, puis une applet système.
        const string log = """
            [   0.79] Loader <Info> PatchExeFS: Patching ExeFS for title_id=010049900F546000
            [   0.85] Loader <Info> HasNSOPatch: Querying NSO patch existence for build_id=7F54BCFB4062DCD911EEBC66BD07832492042D81, name=main
            [   0.85] Loader <Info> LoadModule: Module main loaded at 0x80695000 (size 0x90b000)
            [  38.54] Loader <Info> ResolveIndexedProgram: Program index 2 resolved to 010049900F546002
            [  38.57] Loader <Info> PatchExeFS: Patching ExeFS for title_id=010049900F546002
            [  38.69] Loader <Info> HasNSOPatch: Querying NSO patch existence for build_id=31A2773EA6928FFE3D32B17B3AD08F54826DA39F, name=rtld
            [  38.69] Loader <Info> LoadModule: Module rtld loaded at 0x803b9000 (size 0x4000)
            [  38.69] Loader <Info> HasNSOPatch: Querying NSO patch existence for build_id=B21E3733E11D6FCF1A8D57CE51BEF4A5001CCF66, name=main
            [  38.69] Loader <Info> LoadModule: Module main loaded at 0x803bd000 (size 0x202000)
            [  40.87] Loader <Info> PatchExeFS: Patching ExeFS for title_id=010000000000100F
            [  40.92] Loader <Info> HasNSOPatch: Querying NSO patch existence for build_id=0F20276C46BAEFF61762EBB4765DFA08EB56385B, name=main
            [  40.92] Loader <Info> LoadModule: Module main loaded at 0x80890000 (size 0xaff000)
            """;
        var all = CheatCodeMaker.ParseLoadedPrograms(log);
        Assert.Equal(3, all.Count);
        var game = all.Last(p => CheatCodeMaker.SameGame(p.TitleId, "010049900F546000"));
        Assert.Equal(new LoadedProgram("010049900F546002", "B21E3733E11D6FCF", 0x803bd000, 0x202000), game);
    }

    /// <summary>Disposition relevée sur Pokopia (Lichii) : RAM de 14 Gio, puis l'espace d'adresses du jeu.</summary>
    private static (List<MemInfo> Regions, long Ram, long VBase) PokopiaLayout()
    {
        const long ram = 0x10F1C830000, vbase = ram + 14 * GiB;
        var r = new List<MemInfo>
        {
            new(ram - 64 * MiB, 64 * MiB, ram - 64 * MiB, MemState.Committed, false),   // voisin collé, sans rapport
            new(ram, 14 * GiB, ram, MemState.Committed, true),                             // RAM physique
            new(vbase, 0x80373000, vbase, MemState.Reserved, false),
            new(vbase + 0x80373000, 77 * MiB, vbase + 0x80373000, MemState.Committed, true), // code du jeu
        };
        void Gap(long to) { var from = r[^1].End; r.Add(new(from, to - from, from, MemState.Reserved, false)); }
        void View(long guest, long size) { Gap(vbase + guest); r.Add(new(vbase + guest, size, vbase + guest, MemState.Committed, true)); }
        View(0x10851D4000, 3 * MiB);                  // petite zone isolée (alias)
        View(0x21051D0000, GiB);                      // tas : 1 Gio...
        View(0x21051D0000 + GiB + 4 * MiB, 2 * GiB);  // ... puis la suite après un petit trou
        Gap(vbase + GuestMemory.AddressSpace + 4 * GiB);
        return (r, ram, vbase);
    }

    [Fact]
    public void GuestMemory_FindsTheGameAddressSpaceAfterTheRam()
    {
        var (regions, ram, vbase) = PokopiaLayout();
        var g = GuestMemory.FromRegions(regions, 0x801C3000, 0x3C00000);
        Assert.NotNull(g);
        Assert.Equal(vbase, g!.Base);
        Assert.Equal(0x80400000, g.ToGuest(vbase + 0x80400000));
        Assert.Null(g.ToGuest(ram + 0x1000));                          // copie dans la RAM physique
        Assert.Null(g.ToGuest(vbase + 0x1000));                        // réservé, pas engagé
        Assert.Equal(0x21051D0000, g.HeapBase(0x21051D0000 + 2 * GiB, 0x801C3000, 0x3C00000));
        Assert.Null(g.HeapBase(0x10851D4000 + 16, 0x801C3000, 0x3C00000));       // trop petit pour être le tas
        Assert.Null(g.HeapBase(0x80400000, 0x801C3000, 0x3C00000));               // bloc du code
        Assert.Null(GuestMemory.FromRegions(regions, 0x5000_0000, 0x1000)); // « main » sans pages : refusé
    }

    [Fact]
    public void GuestMemory_FindsTheAddressSpaceAwayFromTheRam()
    {
        // Relevé en pleine partie (Pokopia) : RAM de 14 Gio d'un côté, réservation de 512 Gio ailleurs.
        const long ram = 0x1E4D0330000, vbase = 0x2A61A2B0000;
        var r = new List<MemInfo>
        {
            new(ram, 14 * GiB, ram, MemState.Committed, true),
            new(ram + 14 * GiB, 0x1000000, ram + 14 * GiB, MemState.Free, false),
            new(vbase, 0x80C58000 + 0x200000, vbase, MemState.Reserved, false),
            new(vbase + 0x80C58000 + 0x200000, 64 * MiB, vbase + 0x80C58000 + 0x200000, MemState.Committed, true),
        };
        var after = r[^1].End;
        r.Add(new(after, vbase + GuestMemory.AddressSpace - after, after, MemState.Reserved, false));
        var g = GuestMemory.FromRegions(r, 0x80C58000, 0x3C00000);
        Assert.NotNull(g);
        Assert.Equal(vbase, g!.Base);
    }

    [Fact]
    public void Create_TranslatesMainAndHeapAddresses()
    {
        var (regions, ram, vbase) = PokopiaLayout();
        var program = new LoadedProgram("0400A3A01EE4C000", "BCF5E512E7B0DF65", 0x801C3000, 0x3C00000);
        var g = GuestMemory.FromRegions(regions, program.MainBase, program.MainSize)!;
        var made = CheatCodeMaker.Create("Argent = 9999", new[]
        {
            (ram + 0x5000, CheatType.Int32),                         // copie physique : ignorée
            (vbase + 0x801C3000 + 0x302A10, CheatType.Int32),        // main (données, après le code non projeté)
            (vbase + 0x801C3000 + 0x302A10, CheatType.Int32),        // doublon
            (vbase + 0x21051D0000 + 0x1234560, CheatType.Int16),     // tas
        }, 9999, g, program, allowHeap: true);
        Assert.True(made.Heap);
        Assert.NotNull(made.Code);
        Assert.True(made.Code!.Enabled);
        Assert.Equal("[Argent = 9999]\n04000000 00302A10 0000270F\n02100000 01234560 0000270F\n", made.Code.Body);
        Assert.Single(CheatCodes.Parse(made.Code.Body));
    }
}
