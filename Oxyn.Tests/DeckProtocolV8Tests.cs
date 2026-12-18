using System.Buffers.Binary;
using System.IO;
using Oxyn.Deck;
using Xunit;

namespace Oxyn.Tests;

/// <summary>Protocole USB v8 : compression LZ4 des rectangles, encodage des commandes, réponses, garde de la liaison.</summary>
public class DeckProtocolV8Tests
{
    private static byte[] RoundTrip(byte[] raw, out int compressedSize)
    {
        var encoder = new DeckProtocol.Lz4Encoder();
        var buffer = new byte[raw.Length + raw.Length / 255 + 64];
        compressedSize = encoder.Compress(raw, buffer);
        Assert.True(compressedSize > 0);

        var back = new byte[raw.Length];
        Assert.Equal(raw.Length, DeckProtocol.Lz4Encoder.Decompress(buffer.AsSpan(0, compressedSize), back));
        return back;
    }

    [Fact]
    public void Lz4_flat_color_shrinks_a_lot()
    {
        var raw = new byte[1280 * 100 * 4];
        for (int i = 0; i < raw.Length; i += 4) { raw[i] = 0x18; raw[i + 1] = 0x14; raw[i + 2] = 0x10; raw[i + 3] = 0xFF; }

        Assert.Equal(raw, RoundTrip(raw, out var size));
        Assert.True(size < raw.Length / 100, $"aplat : {size} octets");
    }

    [Fact]
    public void Lz4_gradient_and_pattern_round_trip()
    {
        var raw = new byte[640 * 50 * 4];
        for (int y = 0; y < 50; y++)
            for (int x = 0; x < 640; x++)
            {
                int i = (y * 640 + x) * 4;
                raw[i] = (byte)(x / 3); raw[i + 1] = (byte)(y * 5); raw[i + 2] = (byte)((x / 40) % 2 * 200); raw[i + 3] = 0xFF;
            }

        Assert.Equal(raw, RoundTrip(raw, out var size));
        Assert.True(size < raw.Length);
    }

    [Fact]
    public void Lz4_random_noise_round_trips_or_is_refused_when_too_small_a_buffer()
    {
        var raw = new byte[64 * 1024];
        new Random(42).NextBytes(raw);
        Assert.Equal(raw, RoundTrip(raw, out _));

        // Sortie trop petite (incompressible) : -1, jamais d'écriture hors du tampon.
        var encoder = new DeckProtocol.Lz4Encoder();
        Assert.Equal(-1, encoder.Compress(raw, new byte[raw.Length * 3 / 4]));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(12)]
    [InlineData(13)]
    [InlineData(17)]
    [InlineData(255)]
    [InlineData(4096)]
    public void Lz4_small_sizes_round_trip(int length)
    {
        var raw = new byte[length];
        for (int i = 0; i < length; i++) raw[i] = (byte)(i % 7 == 0 ? 1 : 0);
        Assert.Equal(raw, RoundTrip(raw, out _));
    }

    [Fact]
    public void Lz4_decodes_a_block_written_by_hand_following_the_format()
    {
        // 1 littéral 'a', copie de 4 + 15 + 5 = 24 octets à la distance 1, puis 5 littéraux 'b'.
        byte[] block = { 0x1F, (byte)'a', 0x01, 0x00, 0x05, 0x50, (byte)'b', (byte)'b', (byte)'b', (byte)'b', (byte)'b' };
        var output = new byte[30];

        Assert.Equal(30, DeckProtocol.Lz4Encoder.Decompress(block, output));
        Assert.Equal(new string('a', 25) + new string('b', 5), System.Text.Encoding.ASCII.GetString(output));
    }

    [Fact]
    public void Lz4_decoder_refuses_corrupt_or_oversized_blocks()
    {
        byte[] block = { 0x1F, (byte)'a', 0x01, 0x00, 0x05, 0x50, (byte)'b', (byte)'b', (byte)'b', (byte)'b', (byte)'b' };
        Assert.Equal(-1, DeckProtocol.Lz4Encoder.Decompress(block, new byte[29]));               // sortie trop petite
        Assert.Equal(-1, DeckProtocol.Lz4Encoder.Decompress(block.AsSpan(0, 3), new byte[64]));  // coupé avant le décalage
        Assert.Equal(-1, DeckProtocol.Lz4Encoder.Decompress(new byte[] { 0x10, 1, 0x09, 0x00 }, new byte[64])); // décalage hors de la sortie
        Assert.Equal(-1, DeckProtocol.Lz4Encoder.Decompress(new byte[] { 0x10, 1, 0x00, 0x00 }, new byte[64])); // décalage nul
    }

    [Fact]
    public void Command_block_encodes_every_field_little_endian()
    {
        var block = new byte[DeckProtocol.BlockSize];
        DeckProtocol.WriteCmd(block, DeckProtocol.Cmd.Rect, 0x01020304, (ushort)(DeckProtocol.FlagPresent | DeckProtocol.FlagLz4),
            x: 10, y: 20, w: 300, h: 40, dataLen: 4096, arg: 3500);

        Assert.Equal(DeckProtocol.CmdMagic, BinaryPrimitives.ReadUInt32LittleEndian(block));
        Assert.Equal((ushort)DeckProtocol.Cmd.Rect, BinaryPrimitives.ReadUInt16LittleEndian(block.AsSpan(4)));
        Assert.Equal((ushort)3, BinaryPrimitives.ReadUInt16LittleEndian(block.AsSpan(6)));
        Assert.Equal(0x01020304u, BinaryPrimitives.ReadUInt32LittleEndian(block.AsSpan(8)));
        Assert.Equal(10, BinaryPrimitives.ReadUInt16LittleEndian(block.AsSpan(12)));
        Assert.Equal(20, BinaryPrimitives.ReadUInt16LittleEndian(block.AsSpan(14)));
        Assert.Equal(300, BinaryPrimitives.ReadUInt16LittleEndian(block.AsSpan(16)));
        Assert.Equal(40, BinaryPrimitives.ReadUInt16LittleEndian(block.AsSpan(18)));
        Assert.Equal(4096u, BinaryPrimitives.ReadUInt32LittleEndian(block.AsSpan(20)));
        Assert.Equal(3500u, BinaryPrimitives.ReadUInt32LittleEndian(block.AsSpan(24)));
    }

    [Fact]
    public void Version_and_command_numbers_match_the_payload_header()
    {
        Assert.Equal(8, DeckProtocol.Version);
        Assert.Equal(10, (int)DeckProtocol.Cmd.Wake);
        Assert.Equal(11, (int)DeckProtocol.Cmd.Vibrate);
        Assert.Equal(4, (int)DeckProtocol.Status.Asleep);
        Assert.Equal(2, DeckProtocol.FlagLz4);
        Assert.Equal(4, DeckProtocol.ReplyAsleep);

        // Le même fichier d'en-tête côté Switch fait foi : on le relit pour détecter une dérive.
        var header = FindPayloadHeader();
        if (header is null) return; // dépôt incomplet (sources du payload absentes) : rien à comparer
        Assert.Contains("#define DECK_PROTO_VERSION 8", header);
        Assert.Contains("DECK_CMD_WAKE       = 10", header);
        Assert.Contains("DECK_CMD_VIBRATE    = 11", header);
        Assert.Contains("DECK_STATUS_ASLEEP      = 4", header);
        Assert.Contains("#define DECK_FLAG_LZ4     BIT(1)", header);
        Assert.Contains("#define DECK_SWITCH_CONFIRM 0x5DEC", header);
        Assert.Contains("#define DECK_DATA_MAX (8 * 1024 * 1024)", header);
    }

    private static string? FindPayloadHeader()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "payload", "src", "deck_proto.h");
            if (File.Exists(path)) return File.ReadAllText(path);
        }
        return null;
    }

    [Fact]
    public void Switch_action_argument_carries_the_confirmation_constant()
    {
        var arg = DeckProtocol.SwitchActionArg(2);
        Assert.Equal(2u, arg & 0xFFFF);
        Assert.Equal(DeckProtocol.SwitchConfirm, arg >> 16);
    }

    [Fact]
    public void Vibrate_argument_packs_duration_intensity_and_target_with_limits()
    {
        var arg = DeckProtocol.VibrateArg(40, 70, DeckProtocol.VibrateTarget.Right);
        Assert.Equal(40u, arg & 0xFFFF);
        Assert.Equal(70u, (arg >> 16) & 0xFF);
        Assert.Equal(2u, (arg >> 24) & 3);

        var clamped = DeckProtocol.VibrateArg(99999, 500, DeckProtocol.VibrateTarget.Both);
        Assert.Equal((uint)DeckProtocol.MaxVibrateMs, clamped & 0xFFFF);
        Assert.Equal(100u, (clamped >> 16) & 0xFF);
        Assert.Equal(0u, clamped >> 24);
    }

    [Fact]
    public void Rect_data_length_is_the_size_rounded_up_to_a_block()
    {
        Assert.Equal(512, DeckProtocol.RectDataLength(1, 1));
        Assert.Equal(1280 * 720 * 4, DeckProtocol.RectDataLength(1280, 720));
        Assert.True(DeckProtocol.RectDataLength(1280, 720) <= DeckProtocol.MaxDataBytes);
    }

    private static byte[] ReplyBlock(int version, byte charging, ushort status = 0)
    {
        var block = new byte[DeckProtocol.BlockSize];
        BinaryPrimitives.WriteUInt32LittleEndian(block, DeckProtocol.ReplyMagic);
        BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(4), (ushort)version);
        BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(6), status);
        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(8), 7);
        block[16] = 55;
        block[17] = charging;
        return block;
    }

    [Fact]
    public void Reply_reports_asleep_new_session_and_charging_bits()
    {
        var reply = DeckProtocol.ParseReply(ReplyBlock(8, DeckProtocol.ReplyAsleep, (ushort)DeckProtocol.Status.Asleep));
        Assert.True(reply.Asleep);
        Assert.False(reply.NewSession);
        Assert.False(reply.Charging);
        Assert.Equal(DeckProtocol.Status.Asleep, reply.Status);
        Assert.Equal(8, reply.Version);
        Assert.Equal(55, reply.Battery);

        var awake = DeckProtocol.ParseReply(ReplyBlock(8, (byte)(DeckProtocol.ReplyNewSession | DeckProtocol.ReplyCharging)));
        Assert.False(awake.Asleep);
        Assert.True(awake.NewSession);
        Assert.True(awake.Charging);
    }

    [Fact]
    public void Switch_device_path_needs_the_vendor_and_product_ids()
    {
        Assert.True(DeckUsb.IsSwitchDevicePath(@"\\?\usb#vid_1209&pid_5dec#0001#{7d3e5a1c-4b2f-4e8a-9c61-5d0b8f2a3e17}"));
        Assert.True(DeckUsb.IsSwitchDevicePath(@"\\?\USB#VID_1209&PID_5DEC#X#{GUID}"));
        Assert.False(DeckUsb.IsSwitchDevicePath(@"\\?\usb#vid_1209&pid_0001#0001#{7d3e5a1c-4b2f-4e8a-9c61-5d0b8f2a3e17}"));
        Assert.False(DeckUsb.IsSwitchDevicePath(@"\\?\usb#vid_057e&pid_5dec#0001#{7d3e5a1c}"));
        Assert.False(DeckUsb.IsSwitchDevicePath(null));
    }

    [Fact]
    public void Transient_errors_are_retried_but_a_removed_device_is_not()
    {
        Assert.True(DeckUsb.IsTransient(new IOException("Lecture USB échouée.", new System.ComponentModel.Win32Exception(121))));
        Assert.True(DeckUsb.IsTransient(new InvalidDataException("décalée")));
        Assert.False(DeckUsb.IsTransient(new IOException("Écriture USB échouée.", new System.ComponentModel.Win32Exception(1167))));
        Assert.False(DeckUsb.IsTransient(new InvalidOperationException()));
    }
}
