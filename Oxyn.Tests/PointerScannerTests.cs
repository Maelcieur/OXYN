using Oxyn.ConsoleMode.Cheats;
using Xunit;

namespace Oxyn.Tests;

public class PointerScannerTests
{
    private const long GiB = 1L << 30, MiB = 1L << 20;
    private const long Ram = 0x200_0000_0000, VBase = Ram + GiB, MainBase = 0x8000_0000, Heap = 0x21_0000_0000;

    /// <summary>Petite Switch simulée : RAM de 1 Gio, code de 64 Kio à MainBase, tas de 64 Mio, mémoire creuse.</summary>
    private sealed class FakeGame
    {
        public readonly Dictionary<long, long> Words = new();   // adresse de la Switch -> valeur 64 bits
        public readonly GuestMemory Guest;
        public readonly LoadedProgram Program = new("0400A3A01EE4C000", "816C5358E8178D80", MainBase, 0x10000);

        public FakeGame()
        {
            var r = new List<MemInfo>
            {
                new(Ram, GiB, Ram, MemState.Committed, true),
                new(VBase, MainBase, VBase, MemState.Reserved, false),
                new(VBase + MainBase, 0x10000, VBase + MainBase, MemState.Committed, true),
            };
            var after = VBase + MainBase + 0x10000;
            r.Add(new(after, VBase + Heap - after, after, MemState.Reserved, false));
            r.Add(new(VBase + Heap, 64 * MiB, VBase + Heap, MemState.Committed, true));
            after = VBase + Heap + 64 * MiB;
            r.Add(new(after, VBase + GuestMemory.AddressSpace - after, after, MemState.Reserved, false));
            Guest = GuestMemory.FromRegions(r, MainBase, 0x10000)!;
        }

        public bool Read(long host, byte[] buffer, int length)
        {
            Array.Clear(buffer, 0, length);
            var g = host - VBase;
            foreach (var (at, v) in Words)
                if (at >= g && at + 8 <= g + length) BitConverter.GetBytes(v).CopyTo(buffer, (int)(at - g));
            return true;
        }
    }

    [Fact]
    public void Scan_FindsTheChainFromMainToTheValue()
    {
        var game = new FakeGame();
        var a1 = Heap + 0x100000;
        var p2 = Heap + 0x200000;
        var target = p2 + 0x10;
        game.Words[MainBase + 0x1000] = a1;          // variable globale -> objet
        game.Words[a1 + 0x48] = p2 | unchecked((long)0x8000_0000_0000_0000);   // pointeur étiqueté (octet du haut)
        game.Words[target] = 9999;                   // l'argent
        game.Words[Heap + 0x300000] = p2;            // leurre : pointe aussi la structure, sans racine
        var chains = PointerScanner.Scan(game.Read, game.Guest, game.Program, new[] { target }, null, CancellationToken.None);
        Assert.NotEmpty(chains);
        Assert.Equal("main+1000 > 48 > 10", chains[0].ToString());
        Assert.Equal(target, PointerScanner.Resolve(game.Read, game.Guest, game.Program, chains[0]));

        // Au lancement suivant le jeu a tout rangé ailleurs : le chemin suit.
        game.Words.Clear();
        var b1 = Heap + 0x1A0000;
        var q2 = Heap + 0x2F0000;
        game.Words[MainBase + 0x1000] = b1;
        game.Words[b1 + 0x48] = q2;
        Assert.Equal(q2 + 0x10, PointerScanner.Resolve(game.Read, game.Guest, game.Program, chains[0]));
        game.Words[MainBase + 0x1000] = 0x1234;      // pointeur hors de la mémoire du jeu
        Assert.Null(PointerScanner.Resolve(game.Read, game.Guest, game.Program, chains[0]));
    }

    [Fact]
    public void Scan_ReturnsNothingWithoutAStaticRoot()
    {
        var game = new FakeGame();
        game.Words[Heap + 0x500] = Heap + 0x9000;
        Assert.Empty(PointerScanner.Scan(game.Read, game.Guest, game.Program, new[] { Heap + 0x9010 }, null, CancellationToken.None));
    }

    [Fact]
    public void CreatePointer_WritesAtmosphereRegisterCode()
    {
        var chain = new PointerChain { MainOffset = 0x1000, Offsets = new long[] { 0x48, 0x10 } };
        var code = CheatCodeMaker.CreatePointer("Argent = 9999", chain, CheatType.Int32, 9999);
        Assert.Equal("[Argent = 9999]\n580F0000 00001000\n985FF100 00FFFFFF FFFFFFFF\n580F1000 00000048\n985FF100 00FFFFFF FFFFFFFF\n780F0000 00000010\n640F0000 00000000 0000270F\n", code.Body);
        Assert.Single(CheatCodes.Parse(code.Body));
        var direct = CheatCodeMaker.CreatePointer("Vies = 5", new PointerChain { MainOffset = 0x1_2345_6780, Offsets = new long[] { 0 } }, CheatType.Byte, 5);
        Assert.Equal("[Vies = 5]\n580F0001 23456780\n985FF100 00FFFFFF FFFFFFFF\n610F0000 00000000 00000005\n", direct.Body);
    }
}
