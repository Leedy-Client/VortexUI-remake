using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;

namespace VortexUI.Core;

/// <summary>
/// Unterschied zwischen zwei Programmdateien. In VortexUI.exe steckt die ganze .NET-Laufzeit, von Version zu Version ändert sich nur ein kleiner Teil.
/// Der Unterschied besteht aus Anweisungen „übernimm aus der alten Datei“ und „hier kommt Neues“, zusammen mit Brotli gepackt.
/// Ohne alte Datei erstellt enthält er alles und dient als gepacktes Gesamtpaket, das zu jeder Version passt.
/// Aufbau: Kennung, Länge und SHA-256 der alten Datei, Länge und SHA-256 der neuen, danach gepackt Paare aus (Länge neu, Daten, Länge alt, Versatz).
/// </summary>
public static class FilePatch
{
    private static readonly byte[] Magic = "VXPATCH1"u8.ToArray();
    private const int HeaderSize = 8 + 8 + 32 + 8 + 32, Block = 32, BufferSize = 1 << 17;
    private const long MaxSize = 2_000_000_000;

    // ---------------------------------------------------------------- Erstellen (nur beim Bauen einer Version)

    public static void Create(byte[] old, byte[] fresh, Stream output)
    {
        output.Write(Magic);
        WriteLong(output, old.Length);
        output.Write(SHA256.HashData(old));
        WriteLong(output, fresh.Length);
        output.Write(SHA256.HashData(fresh));

        using var encoder = new BrotliEncoderStream(output);
        var index = new BlockIndex(old);
        int at = 0, pending = 0;
        long shift = 0;
        uint hash = 0;
        var hashed = -1;
        while (at + Block <= fresh.Length)
        {
            // Meist geht es an derselben Stelle weiter wie zuvor, nur ein paar Bytes sind anders.
            var from = at + shift;
            if (!(from >= 0 && from + Block <= old.Length && fresh.AsSpan(at, Block).SequenceEqual(old.AsSpan((int)from, Block))))
            {
                hash = hashed == at - 1 && at > 0 ? BlockIndex.Roll(hash, fresh[at - 1], fresh[at + Block - 1]) : BlockIndex.Hash(fresh.AsSpan(at, Block));
                hashed = at;
                from = index.Find(hash, fresh.AsSpan(at, Block));
                if (from < 0) { at++; continue; }
            }
            // Treffer nach beiden Seiten so weit wie möglich ausdehnen.
            int start = at, source = (int)from;
            while (start > pending && source > 0 && fresh[start - 1] == old[source - 1]) { start--; source--; }
            var length = at - start + Block;
            length += fresh.AsSpan(start + length).CommonPrefixLength(old.AsSpan(source + length));
            Emit(encoder, fresh.AsSpan(pending, start - pending), length, source - start);
            shift = source - start;
            at = pending = start + length;
        }
        if (pending < fresh.Length) Emit(encoder, fresh.AsSpan(pending), 0, 0);
    }

    private static void Emit(BrotliEncoderStream to, ReadOnlySpan<byte> added, int copied, long shift)
    {
        to.WriteNumber((ulong)added.Length);
        to.Write(added);
        to.WriteNumber((ulong)copied);
        if (copied > 0) to.WriteNumber((ulong)(shift << 1 ^ shift >> 63)); // Vorzeichen ins unterste Bit, damit kleine Zahlen kurz bleiben.
    }

    /// <summary>Findet Blöcke der alten Datei an beliebiger Stelle der neuen.</summary>
    private sealed class BlockIndex
    {
        private const uint Prime = 16777619;
        private static readonly uint Leading = Power(Prime, Block - 1);
        private readonly byte[] _data;
        private readonly int[] _slots;
        private readonly int _shift;

        public BlockIndex(byte[] data)
        {
            _data = data;
            var bits = 16;
            while (1 << bits < data.Length / Block * 2 && bits < 26) bits++;
            _shift = 32 - bits;
            _slots = new int[1 << bits];
            // Rückwärts, damit bei gleichen Blöcken (etwa lauter Nullen) der erste gilt.
            for (var at = data.Length / Block * Block - Block; at >= 0; at -= Block) _slots[Slot(Hash(data.AsSpan(at, Block)))] = at + 1;
        }

        private int Slot(uint hash) => (int)(hash * 2654435769 >> _shift);

        public int Find(uint hash, ReadOnlySpan<byte> block)
        {
            var at = _slots[Slot(hash)] - 1;
            return at >= 0 && block.SequenceEqual(_data.AsSpan(at, Block)) ? at : -1;
        }

        public static uint Hash(ReadOnlySpan<byte> block)
        {
            uint hash = 0;
            foreach (var value in block) hash = unchecked(hash * Prime + value + 1);
            return hash;
        }

        /// <summary>Schiebt das Fenster um ein Byte weiter, ohne alles neu zu rechnen.</summary>
        public static uint Roll(uint hash, byte gone, byte added) => unchecked((hash - (gone + 1u) * Leading) * Prime + added + 1);

        private static uint Power(uint value, int exponent)
        {
            uint result = 1;
            for (var i = 0; i < exponent; i++) result = unchecked(result * value);
            return result;
        }
    }

    private sealed class BrotliEncoderStream(Stream output) : IDisposable
    {
        // Großes Fenster: Die Laufzeit enthält ähnliche Stellen, die weit auseinander liegen.
        private readonly BrotliStream _stream = new(output, new BrotliCompressionOptions { Quality = 9 }, leaveOpen: true);
        public void Write(ReadOnlySpan<byte> data) => _stream.Write(data);
        public void WriteNumber(ulong value)
        {
            for (; value >= 0x80; value >>= 7) _stream.WriteByte((byte)(value | 0x80));
            _stream.WriteByte((byte)value);
        }
        public void Dispose() => _stream.Dispose();
    }

    // ---------------------------------------------------------------- Anwenden (beim Nutzer)

    /// <summary>
    /// Setzt die neue Datei zusammen. Aufgerufen wird das nur mit Unterschieden, deren eigene Prüfsumme in der signierten Liste steht.
    /// Das Ergebnis wird trotzdem noch einmal vollständig geprüft, denn erst seine Prüfsumme macht es zur neuen Version.
    /// </summary>
    /// <param name="old">Alte Datei. Wird nicht gebraucht, wenn der Unterschied alles enthält.</param>
    public static void Apply(string? old, string patch, string target, long size, string sha256, Action<double>? progress = null, CancellationToken token = default)
    {
        using var input = new FileStream(patch, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize);
        var header = new byte[HeaderSize];
        if (input.ReadAtLeast(header, HeaderSize, throwOnEndOfStream: false) < HeaderSize || !header.AsSpan(0, 8).SequenceEqual(Magic)) throw Damaged();
        long oldSize = BinaryPrimitives.ReadInt64LittleEndian(header.AsSpan(8)), newSize = BinaryPrimitives.ReadInt64LittleEndian(header.AsSpan(48));
        if (newSize != size || newSize is <= 0 or > MaxSize || oldSize is < 0 or > MaxSize || !Convert.ToHexString(header, 56, 32).Equals(sha256, StringComparison.OrdinalIgnoreCase))
            throw new UpdateException("Das Teil-Update gehört zu einer anderen Version.");
        if (oldSize > 0 && (old is null || !UpdateFiles.Matches(old, oldSize, Convert.ToHexString(header, 16, 32)))) throw new UpdateException("Das Teil-Update passt nicht zur installierten Datei.");

        // Die laufende EXE darf gelesen werden, solange niemand sie exklusiv verlangt.
        using var source = oldSize > 0 ? new FileStream(old!, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.RandomAccess) : null;
        using var output = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, BufferSize);
        using var packed = new BufferedStream(new BrotliStream(input, CompressionMode.Decompress), BufferSize);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[BufferSize];
        long done = 0;

        void Copy(Stream from, long length)
        {
            if (length < 0 || length > newSize - done) throw Damaged();
            while (length > 0)
            {
                token.ThrowIfCancellationRequested();
                var read = from.Read(buffer, 0, (int)Math.Min(length, buffer.Length));
                if (read == 0) throw Damaged();
                output.Write(buffer, 0, read);
                hash.AppendData(buffer, 0, read);
                done += read;
                length -= read;
            }
            progress?.Invoke((double)done / newSize);
        }

        try
        {
            while (done < newSize)
            {
                var before = done;
                Copy(packed, ReadNumber(packed));
                var copied = ReadNumber(packed);
                if (copied > 0)
                {
                    var zigzag = (ulong)ReadNumber(packed);
                    var from = done + ((long)(zigzag >> 1) ^ -(long)(zigzag & 1));
                    if (source is null || from < 0 || from > oldSize - copied) throw Damaged();
                    source.Position = from;
                    Copy(source, copied);
                }
                if (done == before) throw Damaged(); // Sonst liefe eine leere Anweisung endlos.
            }
        }
        catch (InvalidDataException) { throw Damaged(); }
        catch (InvalidOperationException) { throw Damaged(); } // So meldet BrotliStream beschädigte Daten.
        output.Flush(flushToDisk: true);
        if (!Convert.ToHexString(hash.GetHashAndReset()).Equals(sha256, StringComparison.OrdinalIgnoreCase)) throw new UpdateException("Das zusammengesetzte Update stimmt nicht mit der signierten Prüfsumme überein.");
    }

    private static UpdateException Damaged() => new("Das Teil-Update ist beschädigt.");

    private static long ReadNumber(Stream from)
    {
        ulong value = 0;
        for (var shift = 0; shift < 63; shift += 7)
        {
            var next = from.ReadByte();
            if (next < 0) throw Damaged();
            value |= (ulong)(next & 0x7F) << shift;
            if (next < 0x80) return (long)value;
        }
        throw Damaged();
    }

    private static void WriteLong(Stream to, long value)
    {
        Span<byte> bytes = stackalloc byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(bytes, value);
        to.Write(bytes);
    }
}
