using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using GitVisualizer.Core;

namespace GitVisualizer.Git;

/// <summary>
/// One table in reftable format, see https://git-scm.com/docs/reftable.
/// The blocks are read sequentially, so the indexes in the file are not needed.
/// </summary>
internal sealed class Reftable
{
    private const int MaxLogBlock = 1 << 24;

    private readonly byte[] _data;
    private readonly int _headerLength;
    private readonly int _blockSize;
    private readonly ulong _minUpdateIndex;
    private readonly int _hashLength;
    private readonly int _logPosition;
    private readonly int _end;

    public Reftable(byte[] data)
    {
        _data = data;
        var reader = new ByteReader(data);
        if (!reader.Bytes(4).SequenceEqual("REFT"u8)) throw new CorruptDataException("File is not a reftable.");
        var version = reader.Byte();
        if (version is not (1 or 2)) throw new CorruptDataException($"Reftable version {version} is unknown.");
        _blockSize = reader.UInt24();
        _minUpdateIndex = reader.UInt64();
        reader.UInt64(); // Highest update index.
        _hashLength = version == 2 && reader.Bytes(4).SequenceEqual("s256"u8) ? 32 : 20;
        _headerLength = reader.Position;

        // The footer repeats the header, followed by five positions and a checksum.
        var footerLength = _headerLength + 5 * 8 + 4;
        _end = data.Length - footerLength;
        if (_end < _headerLength) throw new CorruptDataException("Reftable is incomplete.");
        var footer = data.AsSpan(_end);
        if (!footer[.._headerLength].SequenceEqual(data.AsSpan(0, _headerLength)))
            throw new CorruptDataException("Reftable is incomplete.");
        if (Crc32(footer[..^4]) != BinaryPrimitives.ReadUInt32BigEndian(footer[^4..]))
            throw new CorruptDataException("Reftable has a wrong checksum.");
        var logPosition = BinaryPrimitives.ReadUInt64BigEndian(footer[(_headerLength + 3 * 8)..]);
        if (logPosition > (ulong)_end) throw new CorruptDataException("Reftable is damaged.");
        _logPosition = (int)logPosition;
    }

    /// <summary>Applies the content of this table to the result of the older tables.</summary>
    public void AddTo(Dictionary<string, StoredRef> refs, Dictionary<(string RefName, ulong UpdateIndex), LogEntry> logs)
    {
        ReadRefBlocks(refs);

        // Without refs the log starts directly after the header and its position is recorded as zero.
        var startsWithLog = _headerLength < _end && _data[_headerLength] == 'g';
        if (_logPosition > 0 || startsWithLog) ReadLogBlocks(_logPosition, logs);
    }

    private void ReadRefBlocks(Dictionary<string, StoredRef> refs)
    {
        // The first block includes the file header.
        for (var start = 0; start < _end;)
        {
            var header = start == 0 ? _headerLength : start;
            if (header + 4 > _end || _data[header] != 'r') return;
            var length = ReadBlockLength(header);
            if (length <= header - start + 6 || start + length > _end) throw new CorruptDataException("Reftable is damaged.");

            ReadRefRecords(GetRecords(_data.AsSpan(start, length), header - start + 4), refs);

            // Blocks are padded with zeros if they are aligned.
            var next = start + length;
            start = _blockSize > 0 && next < _end && _data[next] == 0 ? start + _blockSize : next;
            if (start < next) throw new CorruptDataException("Reftable is damaged.");
        }
    }

    private int ReadBlockLength(int header) =>
        _data[header + 1] << 16 | _data[header + 2] << 8 | _data[header + 3];

    /// <summary>Removes the list of restart points at the end of a block.</summary>
    private static ReadOnlySpan<byte> GetRecords(ReadOnlySpan<byte> block, int start)
    {
        var restarts = BinaryPrimitives.ReadUInt16BigEndian(block[^2..]);
        var end = block.Length - 2 - 3 * restarts;
        return end >= start ? block[start..end] : throw new CorruptDataException("Reftable is damaged.");
    }

    private void ReadRefRecords(ReadOnlySpan<byte> records, Dictionary<string, StoredRef> refs)
    {
        var reader = new ByteReader(records);
        byte[] key = [];
        while (reader.Remaining > 0)
        {
            var type = ReadKey(ref reader, ref key);
            var name = Encoding.UTF8.GetString(key);
            reader.OffsetVarInt(); // Update index.
            switch (type)
            {
                case 0:
                    refs.Remove(name);
                    break;
                case 1:
                    refs[name] = new StoredRef(new ObjectId(reader.Bytes(_hashLength)), null);
                    break;
                case 2:
                    // The second id is the target of the tag, which is read from the tag itself.
                    refs[name] = new StoredRef(new ObjectId(reader.Bytes(_hashLength)), null);
                    reader.Bytes(_hashLength);
                    break;
                case 3:
                    refs[name] = new StoredRef(null, Encoding.UTF8.GetString(reader.Bytes(reader.Length())));
                    break;
                default:
                    throw new CorruptDataException("Reftable contains an unknown record.");
            }
        }
    }

    private void ReadLogBlocks(int position, Dictionary<(string, ulong), LogEntry> logs)
    {
        while (position < _end)
        {
            var header = position == 0 ? _headerLength : position;
            if (header + 4 > _end || _data[header] != 'g') return;
            // The length refers to the decompressed block including its header.
            var offset = header - position + 4;
            var size = ReadBlockLength(header) - offset;
            if (size is < 2 or > MaxLogBlock) throw new CorruptDataException("Reftable is damaged.");

            var source = new SingleByteStream(_data, header + 4, _end);
            var block = GitFiles.Inflate(source, size, MaxLogBlock);
            ReadLogRecords(GetRecords(block, 0), logs);
            position = source.Consumed;
        }
    }

    private void ReadLogRecords(ReadOnlySpan<byte> records, Dictionary<(string, ulong), LogEntry> logs)
    {
        var reader = new ByteReader(records);
        byte[] key = [];
        while (reader.Remaining > 0)
        {
            var type = ReadKey(ref reader, ref key);
            if (key.Length < 9) throw new CorruptDataException("Reftable is damaged.");
            // The key is the ref name, a zero byte and the inverted update index.
            var name = Encoding.UTF8.GetString(key.AsSpan(..^9));
            var updateIndex = ulong.MaxValue - BinaryPrimitives.ReadUInt64BigEndian(key.AsSpan(^8..));
            if (type == 0)
            {
                logs.Remove((name, updateIndex));
                continue;
            }
            if (type != 1) throw new CorruptDataException("Reftable contains an unknown record.");
            var oldId = new ObjectId(reader.Bytes(_hashLength));
            var newId = new ObjectId(reader.Bytes(_hashLength));
            reader.Bytes(reader.Length()); // Name.
            reader.Bytes(reader.Length()); // E-mail address.
            var seconds = reader.OffsetVarInt();
            var when = ObjectParser.CreateTime(seconds, (short)reader.UInt16());
            var message = Encoding.UTF8.GetString(reader.Bytes(reader.Length())).TrimEnd('\n');
            // Git keeps an entry with zero ids to mark an existing but empty log.
            if (!oldId.IsZero || !newId.IsZero)
                logs[(name, updateIndex)] = new LogEntry(name, oldId.IsZero ? null : oldId, newId.IsZero ? null : newId, when, message);
        }
    }

    /// <summary>Keys are stored without the prefix they share with the previous key.</summary>
    private static int ReadKey(ref ByteReader reader, ref byte[] key)
    {
        var prefixLength = reader.OffsetVarInt();
        var suffix = reader.OffsetVarInt();
        if (prefixLength > key.Length || suffix >> 3 > reader.Remaining) throw new CorruptDataException("Reftable is damaged.");
        key = [.. key.AsSpan(0, (int)prefixLength), .. reader.Bytes((int)(suffix >> 3))];
        return (int)(suffix & 7);
    }

    private static uint Crc32(ReadOnlySpan<byte> data)
    {
        var crc = uint.MaxValue;
        foreach (var b in data)
        {
            crc ^= b;
            for (var i = 0; i < 8; i++) crc = (crc & 1) != 0 ? crc >> 1 ^ 0xEDB88320 : crc >> 1;
        }
        return ~crc;
    }

    /// <summary>
    /// Delivers one byte at a time. The decompressor therefore never reads beyond the end of its data,
    /// which is the only way to find the start of the next block.
    /// </summary>
    private sealed class SingleByteStream(byte[] data, int position, int end) : ForwardStream
    {
        public int Consumed { get; private set; } = position;

        public override int Read(Span<byte> buffer)
        {
            if (buffer.IsEmpty || Consumed >= end) return 0;
            buffer[0] = data[Consumed++];
            return 1;
        }
    }
}
