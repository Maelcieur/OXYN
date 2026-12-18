using System.Runtime.InteropServices;
using Oxyn.Infrastructure;

namespace Oxyn.Interop;

/// <summary>
/// Rattache une fenêtre au niveau du bureau Windows (comme Rainmeter en mode "sur le bureau" ou un
/// moteur de fond d'écran animé) : la fenêtre reste visible en permanence sur le bureau, mais toute
/// fenêtre normale (jeu, logiciel) s'affiche AU-DESSUS d'elle, exactement comme les icônes du bureau.
///
/// Deux organisations du bureau existent :
/// - jusqu'à Windows 11 23H2 : les icônes (SHELLDLL_DefView) sont dans un WorkerW de premier niveau, et un second
///   WorkerW, juste derrière, accueille les fonds tiers : on se rattache à ce WorkerW ;
/// - depuis Windows 11 24H2 : SHELLDLL_DefView et le WorkerW sont des ENFANTS de Progman ; on se rattache alors à
///   Progman lui-même, au-dessus des icônes (sinon la couche des icônes prendrait tous les clics).
/// Dans les deux cas, l'hôte couvre tout le bureau virtuel : son coin haut-gauche est celui de l'écran le plus à
/// gauche / en haut, d'où la conversion de coordonnées faite par <see cref="MoveToScreen"/>.
/// </summary>
internal static class DesktopWidgetHost
{
    private const uint WM_SPAWN_WORKER = 0x052C;
    private const uint SMTO_NORMAL = 0x0000;
    private const uint GA_PARENT = 1;
    private const uint SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002, SWP_NOZORDER = 0x0004, SWP_NOACTIVATE = 0x0010;
    private static readonly nint HWND_TOP = 0;

    // L'hôte trouvé est gardé : SendMessageTimeout vers Progman peut bloquer jusqu'à 1 s si Explorer est occupé, et la
    // recherche est faite pour chaque module. On ne cherche à nouveau que si la fenêtre n'existe plus (Explorer redémarré).
    private static nint _cachedHost;
    private static bool _cachedAboveIcons;

    /// <summary>Rattachement à Progman (Windows 11 24H2) : désactivé, voir <see cref="FindDesktopHost"/>.</summary>
    internal static bool AllowProgmanHost = false;

    /// <summary>Vrai si le bureau a l'organisation de Windows 11 24H2 (icônes dans Progman).</summary>
    public static bool IsModernDesktop { get; private set; }

    /// <summary>
    /// Fenêtre du bureau qui hébergera les modules, ou 0. <paramref name="aboveIcons"/> : vrai quand l'hôte est Progman
    /// (Windows 11 24H2 et suivants) : le module doit alors passer au-dessus de la couche des icônes.
    /// </summary>
    public static nint FindDesktopHost(out bool aboveIcons)
    {
        if (_cachedHost != 0 && NativeMethods.IsWindow(_cachedHost))
        {
            aboveIcons = _cachedAboveIcons;
            return _cachedHost;
        }
        _cachedHost = 0;
        aboveIcons = false;

        var progman = NativeMethods.FindWindow("Progman", null);
        if (progman == 0)
            return 0;

        // Demande à Progman de faire apparaître un WorkerW pour héberger un fond d'écran tiers.
        // Le résultat n'est pas utilisé : c'est l'effet de bord (création de la fenêtre) qui compte.
        NativeMethods.SendMessageTimeout(progman, WM_SPAWN_WORKER, 0, 0, SMTO_NORMAL, 1000, out _);

        // Ancienne organisation : le WorkerW qui suit (en Z-order) la fenêtre de premier niveau qui porte les icônes.
        nint host = 0;
        NativeMethods.EnumWindows((hwnd, _) =>
        {
            if (NativeMethods.FindWindowEx(hwnd, 0, "SHELLDLL_DefView", null) != 0)
            {
                var worker = NativeMethods.FindWindowEx(0, hwnd, "WorkerW", null);
                if (worker != 0) host = worker;
            }
            return true;
        }, 0);

        // Windows 11 24H2 : les icônes sont directement dans Progman. Le rattachement à Progman a été essayé le 12/12/2026 :
        // WPF y place mal ses fenêtres (modules envoyés hors des écrans). DÉSACTIVÉ : les modules restent des fenêtres
        // normales, comme avant. Pour le réactiver : mettre AllowProgmanHost à vrai et le valider en vrai à deux écrans.
        if (host == 0 && NativeMethods.FindWindowEx(progman, 0, "SHELLDLL_DefView", null) != 0)
        {
            IsModernDesktop = true;
            if (AllowProgmanHost)
            {
                host = progman;
                aboveIcons = true;
            }
        }

        _cachedHost = host;
        _cachedAboveIcons = aboveIcons;
        return host;
    }

    /// <summary>
    /// Rattache la fenêtre au bureau. Doit être appelé après la création du handle natif (SourceInitialized) ; la
    /// fenêtre ne doit pas être Topmost. Renvoie l'hôte (0 en cas d'échec : la fenêtre reste une fenêtre normale).
    /// La position à l'écran n'est PAS conservée par Windows : la replacer ensuite avec <see cref="MoveToScreen"/>.
    /// </summary>
    public static nint AttachToDesktop(nint windowHandle)
    {
        // Deux essais : le premier échec vient souvent d'un hôte mémorisé devenu périmé (Explorer relancé) ;
        // le second repart d'une recherche complète. Chaque échec est journalisé.
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            var host = FindDesktopHost(out var aboveIcons);
            if (host == 0 && IsModernDesktop && !AllowProgmanHost)
            {
                Log.WarnOnce("desktop:modern", "Bureau de Windows 11 24H2 : les modules restent des fenêtres normales (rattachement au bureau désactivé)");
                return 0;
            }
            if (host == 0)
            {
                Log.Warn($"Rattachement au bureau : hôte du bureau introuvable (essai {attempt}/2)");
                _cachedHost = 0;
                continue;
            }

            // SetParent renvoie l'ancien parent (NULL est normal pour une fenêtre de premier niveau) : le succès se
            // vérifie avec le vrai parent (GetParent renverrait aussi un propriétaire).
            NativeMethods.SetParent(windowHandle, host);
            var error = Marshal.GetLastWin32Error();
            if (NativeMethods.GetAncestor(windowHandle, GA_PARENT) == host)
            {
                if (aboveIcons)
                    NativeMethods.SetWindowPos(windowHandle, HWND_TOP, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
                return host;
            }

            Log.Warn($"Rattachement au bureau refusé (SetParent, erreur Win32 {error}, essai {attempt}/2)");
            _cachedHost = 0;
        }
        return 0;
    }

    /// <summary>
    /// Place le coin haut-gauche de la fenêtre au point (pixels, coordonnées d'écran) demandé, qu'elle soit rattachée
    /// à <paramref name="host"/> (coordonnées relatives à l'hôte) ou non (host = 0). La position obtenue est relue et
    /// corrigée une fois : le résultat est juste quelle que soit la façon dont Windows interprète les coordonnées.
    /// </summary>
    public static void MoveToScreen(nint windowHandle, nint host, int x, int y)
    {
        var target = new NativeMethods.POINT { X = x, Y = y };
        if (host != 0) NativeMethods.ScreenToClient(host, ref target);
        const uint flags = SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE;
        NativeMethods.SetWindowPos(windowHandle, 0, target.X, target.Y, 0, 0, flags);

        if (!NativeMethods.GetWindowRect(windowHandle, out var r)) return;
        var dx = x - r.Left;
        var dy = y - r.Top;
        if (dx != 0 || dy != 0)
            NativeMethods.SetWindowPos(windowHandle, 0, target.X + dx, target.Y + dy, 0, 0, flags);
    }

    /// <summary>Coin haut-gauche de la fenêtre en pixels, coordonnées d'écran (null si inconnu).</summary>
    public static (int X, int Y)? ScreenPosition(nint windowHandle)
        => NativeMethods.GetWindowRect(windowHandle, out var r) ? (r.Left, r.Top) : null;
}
