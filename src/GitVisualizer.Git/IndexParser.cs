using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using GitVisualizer.Core;

namespace GitVisualizer.Git;

/// <summary>Reads the index file in versions 2 to 4.</summary>
internal static class IndexParser
{
    private const int ExtendedFlag = 0x4000;
    private const int IntentToAddFlag = 0x2000;

    public static ImmutableArray<IndexEntry> Parse(byte[] data, int hashLength)
    {
        if (data.Length < 12 + hashLength) throw new CorruptDataException("Index is incomplete.");
        var content = data.AsSpan(..^hashLength);
        VerifyChecksum(content, data.AsSpan(^hashLength..));

        var reader = new ByteReader(content);
        if (!reader.Bytes(4).SequenceEqual("DIRC"u8)) throw new CorruptDataException("File is not an index.");
        var version = reader.UInt32();
        if (version is < 2 or > 4) throw new CorruptDataException($"Index version {version} is not supported.");
        var count = reader.UInt32();

        var entries = ImmutableArray.CreateBuilder<IndexEntry>();
        byte[] path = [];
        for (var i = 0; i < count; i++)
        {
            var start = reader.Position;
            reader.Bytes(24); // Timestamps, device and inode.
            var mode = (int)reader.UInt32();
            reader.Bytes(12); // Owner, group and size.
            var id = new ObjectId(reader.Bytes(hashLength));
            var flags = reader.UInt16();
            var extended = version >= 3 && (flags & ExtendedFlag) != 0 ? reader.UInt16() : 0;

            if (version == 4)
            {
                // The path is stored without the prefix it shares with the previous path.
                var removed = reader.OffsetVarInt();
                if (removed > path.Length) throw new CorruptDataException("Index contains an invalid path.");
                path = [.. path.AsSpan(0, path.Length - (int)removed), .. reader.Until(0)];
            }
            else
            {
                path = reader.Until(0).ToArray();
                // Entries are padded with zeros to a multiple of 8 bytes.
                var length = reader.Position - start;
                reader.Bytes((8 - length % 8) % 8);
            }
            entries.Add(new IndexEntry(Encoding.UTF8.GetString(path), id, mode, flags >> 12 & 3, (extended & IntentToAddFlag) != 0));
        }

        while (reader.Remaining >= 8)
        {
            var name = Encoding.ASCII.GetString(reader.Bytes(4));
            var size = reader.UInt32();
            if (size > reader.Remaining) throw new CorruptDataException("Index is incomplete.");
            reader.Bytes((int)size);
            // Extensions with a lower case name cannot be ignored. "sdir" only announces entries for directories.
            if (name[0] is < 'A' or > 'Z' && name != "sdir")
                throw new CorruptDataException(name == "link" ? "A split index is not supported." : $"Index extension '{name}' is not supported.");
        }
        return entries.ToImmutable();
    }

    private static void VerifyChecksum(ReadOnlySpan<byte> content, ReadOnlySpan<byte> checksum)
    {
        // Git omits the checksum if index.skipHash is set.
        if (checksum.IndexOfAnyExcept((byte)0) < 0) return;
        Span<byte> actual = stackalloc byte[checksum.Length];
        if (checksum.Length == 32) SHA256.HashData(content, actual);
        else SHA1.HashData(content, actual);
        if (!actual.SequenceEqual(checksum)) throw new CorruptDataException("Index has a wrong checksum.");
    }
}
