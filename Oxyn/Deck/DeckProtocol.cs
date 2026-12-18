using System.IO;
using System.Buffers.Binary;
using Oxyn.Infrastructure;

namespace Oxyn.Deck;

// NOTE : le firmware de la Switch est dans le dossier payload/ du dépôt (src/deck_proto.h, src/usb_descriptors.c).
// Toute modification du format des paquets doit être faite des deux côtés (version, magics, commandes,
// statuts, nombre d'événements).

/// <summary>
/// Protocole USB SwitchDeck. Doit rester identique à payload/src/deck_proto.h.
/// Le PC envoie un bloc commande de 512 octets (+ données éventuelles, multiple de 512),
/// la Switch répond par un bloc de 512 octets contenant les événements tactiles.
/// </summary>
public static class DeckProtocol
{
    /// <summary>
    /// Version du protocole, identique à DECK_PROTO_VERSION. La v8 apporte : réveil explicite (<see cref="Cmd.Wake"/>),
    /// tailles de données exactes par commande, rectangles compressés LZ4, vibration, confirmation des actions RCM/hekate.
    /// Un payload d'une autre version est refusé (voir DeckLink).
    /// </summary>
    public const int Version = 8;

    /// <summary>Octet « charging » de la réponse : bit 0 = en charge, bit 1 = première réponse d'une nouvelle session
    /// (la Switch est restée connectée entre deux sessions : le PC doit renvoyer tout l'affichage et la luminosité),
    /// bit 2 (v8) = la Switch dort (nuit ou attente) : elle refuse les commandes d'affichage jusqu'à <see cref="Cmd.Wake"/>.</summary>
    public const byte ReplyCharging = 1, ReplyNewSession = 2, ReplyAsleep = 4;
    public const byte ButtonVolDown = 2, ButtonVolUp = 4; // bits de Reply.Buttons (BTN_VOL_* de la BDK)
    public const int BlockSize = 512;
    public const uint CmdMagic = 0x4B434453;   // "SDCK"
    public const uint ReplyMagic = 0x52434453; // "SDCR"
    public const int ScreenWidth = 1280;
    public const int ScreenHeight = 720;
    public const int MaxEvents = 48;

    public enum Cmd : ushort
    {
        Ping = 1,
        Rect = 2,
        Present = 3,
        Brightness = 4,
        Bye = 5,
        Night = 6,     // kit nuit : en-tête + image + glyphes (stocké, sans changer l'affichage)
        NightTime = 7, // recale l'heure de nuit (arg = heure locale en secondes epoch « locale »)
        NightBrightness = 8, // (v5) change seulement la luminosité de veille du kit déjà reçu (arg = 0-100)
        SwitchAction = 9, // (v7) arg = SwitchActionKind ; (v8) | SwitchConfirm << 16 (voir SwitchActionArg)
        Wake = 10,        // (v8) allume l'écran : seule commande qui réveille la Switch (ni connexion, ni ping, ni kit nuit)
        Vibrate = 11,     // (v8) vibration des Joy-Con (voir VibrateArg)
    }

    public const ushort FlagPresent = 1;

    /// <summary>(v8) Rectangle compressé LZ4 : arg = taille compressée, data_len = arg arrondi à 512.</summary>
    public const ushort FlagLz4 = 2;

    /// <summary>(v8) Constante des 16 bits de poids fort de l'argument d'une action RCM ou hekate.</summary>
    public const uint SwitchConfirm = 0x5DEC;

    public enum Status : ushort
    {
        Ok = 0,
        BadCmd = 1,
        BadRect = 2,
        BadNight = 3,
        Asleep = 4, // (v8) commande d'affichage refusée : la Switch dort, envoyer Wake d'abord
    }

    /// <summary>Argument d'une action Switch (RCM, hekate) avec la confirmation exigée par le payload v8.</summary>
    public static uint SwitchActionArg(int action) => ((uint)action & 0xFFFF) | (SwitchConfirm << 16);

    /// <summary>Cible d'une vibration.</summary>
    public enum VibrateTarget : byte { Both = 0, Left = 1, Right = 2 }

    public const int MaxVibrateMs = 500;

    /// <summary>
    /// Argument de <see cref="Cmd.Vibrate"/> : durée en ms (bits 0-15, bornée à <see cref="MaxVibrateMs"/>), intensité
    /// 0-100 (bits 16-23), cible (bits 24-25).
    /// </summary>
    public static uint VibrateArg(int durationMs, int intensity, VibrateTarget target)
        => (uint)Math.Clamp(durationMs, 0, MaxVibrateMs)
           | ((uint)Math.Clamp(intensity, 0, 100) << 16)
           | ((uint)((byte)target & 3) << 24);

    // Kit nuit : voir deck_proto.h (DECK_CMD_NIGHT).
    public const uint NightMagic = 0x4B4E4453; // "SDNK"
    public const ushort NightVersion = 1;
    public const int NightGlyphs = 11; // '0'..'9' puis ':'
    public const int NightBatteryGlyphs = 11; // '0'..'9' puis '%'

    /// <summary>
    /// Icône de batterie du kit nuit (v4) : position du coin haut-gauche, taille du contour, intérieur à remplir
    /// (relatif au contour), éclair, texte « NN% » à droite et couleurs XRGB du remplissage.
    /// </summary>
    public sealed record NightBattery(int X, int Y, int Width, int Height, int FillX, int FillY, int FillWidth,
        int FillHeight, int FillRadius, int BoltWidth, int BoltHeight, int TextHeight, int TextGap, int[] TextWidths,
        uint ColorNormal, uint ColorLow, uint ColorCritical, uint ColorCharging);

    public const int NightImageBytes = ScreenWidth * ScreenHeight * 4;
    public const int MaxDataBytes = 8 * 1024 * 1024; // DECK_DATA_MAX = USB_EP_BULK_OUT_MAX_XFER de la BDK (8 Mo)

    /// <summary>
    /// Le payload exige une taille de données exacte par commande (v8) : 0 sauf Rect (w*h*4 arrondi à 512, ou la taille
    /// compressée arrondie à 512 avec <see cref="FlagLz4"/>) et Night (en-tête + image au moins, 8 Mo au plus).
    /// </summary>
    public static int RectDataLength(int w, int h) => PaddedLength(w * h * 4);

    public enum TouchType : ushort
    {
        Down = 1,
        Move = 2,
        Up = 3,
    }

    public readonly record struct TouchEvent(TouchType Type, int X, int Y);

    public const byte JoyConLeft = 1, JoyConRight = 2, JoyConLite = 4; // bits de JoyConState.Flags (DECK_JC_*)

    /// <summary>
    /// (v6) Joy-Con sur les rails ou commandes de la Switch Lite : touches enfoncées, appuis depuis la réponse
    /// précédente (bits <see cref="Deck.JoyConButton"/>), sticks bruts 12 bits, batteries brutes (niveau 0-4 dans les
    /// bits 1-3, bit 0 = en charge).
    /// </summary>
    public readonly record struct JoyConState(uint Buttons, uint Pressed, int LeftX, int LeftY, int RightX, int RightY,
        byte Flags, byte BatteryLeft, byte BatteryRight, byte DebugLeft = 0, byte DebugRight = 0)
    {
        /// <summary>Diagnostic du pilote d'un Joy-Con (bit 7 détecté sur le rail, bit 6 connecté, bits 0-3 étape) en clair.</summary>
        public static string DescribeDebug(byte debug)
        {
            if ((debug & 0x80) == 0) return "non détecté sur le rail";
            var step = (debug & 0xF) switch
            {
                0 => "début", 1 => "poignée de main faite", 2 => "infos lues", 3 => "vitesse changée",
                4 => "HID non connecté", 5 => "HID connecté", 6 => "prêt", _ => $"étape {debug & 0xF}"
            };
            return $"détecté, {((debug & 0x40) != 0 ? "connecté" : "pas connecté")} ({step})";
        }

        public bool LeftConnected => (Flags & JoyConLeft) != 0;
        public bool RightConnected => (Flags & JoyConRight) != 0;
        public bool Lite => (Flags & JoyConLite) != 0;
        public bool AnyConnected => (Flags & (JoyConLeft | JoyConRight)) != 0;
        public bool IsDown(Deck.JoyConButton button) => (Buttons & (1u << (int)button)) != 0;
        public bool WasPressed(Deck.JoyConButton button) => (Pressed & (1u << (int)button)) != 0;

        /// <summary>Batterie d'un Joy-Con en % approximatif (0, 25, 50, 75, 100) ; -1 si absent.</summary>
        public static int BatteryPercent(byte raw, bool connected) => connected ? Math.Clamp((raw >> 1) & 7, 0, 4) * 25 : -1;

        public static bool BatteryCharging(byte raw) => (raw & 1) != 0;
    }

    public sealed record Reply(
        Status Status, uint Seq, int Battery, bool Charging, byte Buttons, TouchEvent[] Events, bool NewSession = false)
    {
        /// <summary>(v8) La Switch dort : écran de nuit ou d'attente, pas de session normale.</summary>
        public bool Asleep { get; init; }

        /// <summary>Version du protocole du payload (5 = sans Joy-Con).</summary>
        public int Version { get; init; }
        public JoyConState JoyCon { get; init; }
    }

    /// <summary>Taille des données arrondie au bloc supérieur.</summary>
    public static int PaddedLength(int length) => (length + BlockSize - 1) / BlockSize * BlockSize;

    public static void WriteCmd(Span<byte> block, Cmd cmd, uint seq, ushort flags = 0,
        int x = 0, int y = 0, int w = 0, int h = 0, int dataLen = 0, uint arg = 0)
    {
        block[..BlockSize].Clear();
        BinaryPrimitives.WriteUInt32LittleEndian(block[0..], CmdMagic);
        BinaryPrimitives.WriteUInt16LittleEndian(block[4..], (ushort)cmd);
        BinaryPrimitives.WriteUInt16LittleEndian(block[6..], flags);
        BinaryPrimitives.WriteUInt32LittleEndian(block[8..], seq);
        BinaryPrimitives.WriteUInt16LittleEndian(block[12..], (ushort)x);
        BinaryPrimitives.WriteUInt16LittleEndian(block[14..], (ushort)y);
        BinaryPrimitives.WriteUInt16LittleEndian(block[16..], (ushort)w);
        BinaryPrimitives.WriteUInt16LittleEndian(block[18..], (ushort)h);
        BinaryPrimitives.WriteUInt32LittleEndian(block[20..], (uint)dataLen);
        BinaryPrimitives.WriteUInt32LittleEndian(block[24..], arg);
    }

    /// <summary>Heure locale en secondes depuis 1970 comptées en heure locale (sans fuseau), pour la RTC de la Switch.</summary>
    public static uint LocalEpoch(DateTime local)
        => (uint)(DateTime.SpecifyKind(local, DateTimeKind.Utc) - DateTime.UnixEpoch).TotalSeconds;

    /// <summary>Met à jour la luminosité dans l'en-tête d'un kit nuit déjà assemblé (renvoi ultérieur cohérent).</summary>
    public static void PatchNightBrightness(Span<byte> kit, int brightness)
        => BinaryPrimitives.WriteUInt16LittleEndian(kit[6..], (ushort)Math.Clamp(brightness, 0, 100));

    /// <summary>Écrit l'en-tête du kit nuit (bloc de 512 octets, deck_night_hdr_t).</summary>
    public static void WriteNightHeader(Span<byte> block, int brightness, uint localTime, int centerX, int topY,
        int glyphHeight, ReadOnlySpan<int> glyphWidths, NightBattery? battery = null)
    {
        block[..BlockSize].Clear();
        BinaryPrimitives.WriteUInt32LittleEndian(block[0..], NightMagic);
        BinaryPrimitives.WriteUInt16LittleEndian(block[4..], NightVersion);
        BinaryPrimitives.WriteUInt16LittleEndian(block[6..], (ushort)Math.Clamp(brightness, 0, 100));
        BinaryPrimitives.WriteUInt32LittleEndian(block[8..], localTime);
        BinaryPrimitives.WriteUInt16LittleEndian(block[12..], (ushort)centerX);
        BinaryPrimitives.WriteUInt16LittleEndian(block[14..], (ushort)topY);
        BinaryPrimitives.WriteUInt16LittleEndian(block[16..], (ushort)glyphHeight);
        for (int i = 0; i < NightGlyphs; i++)
            BinaryPrimitives.WriteUInt16LittleEndian(block[(18 + i * 2)..], (ushort)(i < glyphWidths.Length ? glyphWidths[i] : 0));

        if (battery is null) return; // octets à zéro : la Switch affiche un simple texte de batterie
        PutU16(block, 40, battery.X); PutU16(block, 42, battery.Y); PutU16(block, 44, battery.Width); PutU16(block, 46, battery.Height);
        PutU16(block, 48, battery.FillX); PutU16(block, 50, battery.FillY); PutU16(block, 52, battery.FillWidth); PutU16(block, 54, battery.FillHeight);
        PutU16(block, 56, battery.FillRadius); PutU16(block, 58, battery.BoltWidth); PutU16(block, 60, battery.BoltHeight);
        PutU16(block, 62, battery.TextHeight); PutU16(block, 64, battery.TextGap);
        for (int i = 0; i < NightBatteryGlyphs; i++) PutU16(block, 66 + i * 2, battery.TextWidths[i]);
        BinaryPrimitives.WriteUInt32LittleEndian(block[88..], battery.ColorNormal);
        BinaryPrimitives.WriteUInt32LittleEndian(block[92..], battery.ColorLow);
        BinaryPrimitives.WriteUInt32LittleEndian(block[96..], battery.ColorCritical);
        BinaryPrimitives.WriteUInt32LittleEndian(block[100..], battery.ColorCharging);
    }

    private static void PutU16(Span<byte> block, int offset, int value)
        => BinaryPrimitives.WriteUInt16LittleEndian(block[offset..], (ushort)value);

    /// <summary>Met à jour l'heure locale d'un en-tête de kit déjà écrit.</summary>
    public static void SetNightTime(Span<byte> block, uint localTime)
        => BinaryPrimitives.WriteUInt32LittleEndian(block[8..], localTime);

    public static Reply ParseReply(ReadOnlySpan<byte> block)
    {
        if (block.Length < BlockSize || BinaryPrimitives.ReadUInt32LittleEndian(block) != ReplyMagic)
            throw new InvalidDataException("Réponse SwitchDeck invalide.");

        var status = (Status)BinaryPrimitives.ReadUInt16LittleEndian(block[6..]);
        uint seq = BinaryPrimitives.ReadUInt32LittleEndian(block[8..]);
        byte battery = block[16];
        bool charging = (block[17] & ReplyCharging) != 0;
        bool newSession = (block[17] & ReplyNewSession) != 0;
        byte buttons = block[18];
        int declared = block[19];
        int count = Math.Min(declared, MaxEvents);
        // Au-delà de MaxEvents le bloc de 512 octets ne contient plus rien d'exploitable : les derniers événements
        // (peut-être un Up) sont perdus. On le signale ; le contrôleur se resynchronise sur « aucun doigt ».
        if (declared > MaxEvents)
            Log.WarnOnce("deck:events-truncated", $"Réponse Switch : {declared} événements tactiles annoncés, {MaxEvents} lus");

        var events = new TouchEvent[count];
        for (int i = 0; i < count; i++)
        {
            var ev = block[(20 + i * 8)..];
            events[i] = new TouchEvent(
                (TouchType)BinaryPrimitives.ReadUInt16LittleEndian(ev),
                BinaryPrimitives.ReadUInt16LittleEndian(ev[2..]),
                BinaryPrimitives.ReadUInt16LittleEndian(ev[4..]));
        }

        int version = BinaryPrimitives.ReadUInt16LittleEndian(block[4..]);
        var joyCon = version >= 6
            ? new JoyConState(
                BinaryPrimitives.ReadUInt32LittleEndian(block[404..]),
                BinaryPrimitives.ReadUInt32LittleEndian(block[408..]),
                BinaryPrimitives.ReadUInt16LittleEndian(block[412..]),
                BinaryPrimitives.ReadUInt16LittleEndian(block[414..]),
                BinaryPrimitives.ReadUInt16LittleEndian(block[416..]),
                BinaryPrimitives.ReadUInt16LittleEndian(block[418..]),
                block[420], block[421], block[422], block[423], block[424])
            : default;
        return new Reply(status, seq, battery == 0xFF ? -1 : battery, charging, buttons, events, newSession)
        {
            Asleep = (block[17] & ReplyAsleep) != 0,
            Version = version,
            JoyCon = joyCon
        };
    }

    /// <summary>
    /// Compresseur LZ4 (format « bloc » sans en-tête, celui que décompresse LZ4_decompress_safe de la BDK côté Switch).
    /// Glouton à table de hachage : peu coûteux, très efficace sur les aplats et les motifs répétés d'une interface.
    /// Un exemplaire par thread (la table est réutilisée).
    /// </summary>
    public sealed class Lz4Encoder
    {
        private const int HashLog = 12;
        private const int MinMatch = 4;
        private const int LastLiterals = 5;   // les 5 derniers octets d'un bloc sont toujours des littéraux
        private const int MatchFlimit = 12;   // le dernier match commence au moins 12 octets avant la fin
        private const int MaxOffset = 65535;

        private readonly int[] _table = new int[1 << HashLog]; // position + 1 ; 0 = case vide

        /// <summary>
        /// Compresse <paramref name="src"/> dans <paramref name="dst"/>. Renvoie la taille obtenue, ou -1 si le résultat
        /// ne tient pas dans <paramref name="dst"/> (on envoie alors le rectangle brut).
        /// </summary>
        public int Compress(ReadOnlySpan<byte> src, Span<byte> dst)
        {
            int n = src.Length, op = 0, anchor = 0, ip = 0;

            if (n >= MatchFlimit + 1)
            {
                Array.Clear(_table);
                int lastMatchStart = n - MatchFlimit, matchLimit = n - LastLiterals, misses = 0;

                while (ip <= lastMatchStart)
                {
                    uint seq = BinaryPrimitives.ReadUInt32LittleEndian(src[ip..]);
                    int h = (int)((seq * 2654435761u) >> (32 - HashLog));
                    int cand = _table[h] - 1;
                    _table[h] = ip + 1;

                    if (cand < 0 || ip - cand > MaxOffset || BinaryPrimitives.ReadUInt32LittleEndian(src[cand..]) != seq)
                    {
                        // Image sans motif : on saute de plus en plus vite pour ne pas perdre de temps.
                        ip += 1 + (++misses >> 6);
                        continue;
                    }

                    misses = 0;
                    int max = matchLimit - ip - MinMatch; // >= 3 car ip <= n - 12
                    int length = MinMatch + src.Slice(cand + MinMatch, max).CommonPrefixLength(src.Slice(ip + MinMatch, max));

                    if (!WriteSequence(src, anchor, ip - anchor, ip - cand, length, dst, ref op))
                        return -1;

                    ip += length;
                    anchor = ip;
                }
            }

            // Derniers octets : littéraux seuls.
            int lit = n - anchor;
            if (!Reserve(dst, op, 1 + ExtraBytes(lit, 15) + lit)) return -1;
            dst[op++] = (byte)(Math.Min(lit, 15) << 4);
            WriteExtra(dst, ref op, lit, 15);
            src.Slice(anchor, lit).CopyTo(dst[op..]);
            return op + lit;
        }

        private static bool WriteSequence(ReadOnlySpan<byte> src, int litStart, int litLen, int offset, int matchLen,
            Span<byte> dst, ref int op)
        {
            int ml = matchLen - MinMatch;
            if (!Reserve(dst, op, 1 + ExtraBytes(litLen, 15) + litLen + 2 + ExtraBytes(ml, 15))) return false;

            dst[op++] = (byte)((Math.Min(litLen, 15) << 4) | Math.Min(ml, 15));
            WriteExtra(dst, ref op, litLen, 15);
            src.Slice(litStart, litLen).CopyTo(dst[op..]);
            op += litLen;
            BinaryPrimitives.WriteUInt16LittleEndian(dst[op..], (ushort)offset);
            op += 2;
            WriteExtra(dst, ref op, ml, 15);
            return true;
        }

        private static bool Reserve(Span<byte> dst, int op, int needed) => op + needed <= dst.Length;

        /// <summary>Nombre d'octets de prolongation d'une longueur (255, 255, ..., reste) au-delà de 15.</summary>
        private static int ExtraBytes(int length, int field) => length < field ? 0 : (length - field) / 255 + 1;

        private static void WriteExtra(Span<byte> dst, ref int op, int length, int field)
        {
            if (length < field) return;
            int rest = length - field;
            while (rest >= 255) { dst[op++] = 255; rest -= 255; }
            dst[op++] = (byte)rest;
        }

        /// <summary>
        /// Décompresse un bloc LZ4 (même contrat que LZ4_decompress_safe : jamais d'écriture hors de
        /// <paramref name="dst"/>). Renvoie la taille obtenue, ou -1 si le bloc est invalide ou trop gros.
        /// </summary>
        public static int Decompress(ReadOnlySpan<byte> src, Span<byte> dst)
        {
            int ip = 0, op = 0;
            while (ip < src.Length)
            {
                int token = src[ip++];

                int lit = token >> 4;
                if (lit == 15) { if (!ReadExtra(src, ref ip, ref lit)) return -1; }
                if (lit > src.Length - ip || lit > dst.Length - op) return -1;
                src.Slice(ip, lit).CopyTo(dst[op..]);
                ip += lit;
                op += lit;
                if (ip == src.Length) return op; // dernière séquence : littéraux seuls

                if (ip + 2 > src.Length) return -1;
                int offset = BinaryPrimitives.ReadUInt16LittleEndian(src[ip..]);
                ip += 2;
                if (offset == 0 || offset > op) return -1;

                int ml = token & 15;
                if (ml == 15) { if (!ReadExtra(src, ref ip, ref ml)) return -1; }
                ml += MinMatch;
                if (ml > dst.Length - op) return -1;
                for (int i = 0; i < ml; i++, op++) dst[op] = dst[op - offset]; // copie octet par octet : recouvrement permis
            }
            return -1; // bloc sans séquence finale
        }

        private static bool ReadExtra(ReadOnlySpan<byte> src, ref int ip, ref int length)
        {
            int b;
            do
            {
                if (ip >= src.Length) return false;
                b = src[ip++];
                length += b;
                if (length < 0) return false;
            } while (b == 255);
            return true;
        }
    }
}
