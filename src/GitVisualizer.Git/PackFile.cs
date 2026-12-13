using System.Buffers.Binary;
using GitVisualizer.Core;
using Microsoft.Win32.SafeHandles;

namespace GitVisualizer.Git;

/// <summary>One packfile with its index. Only the index is kept in memory.</summary>
internal sealed class PackFile
{
    private const int MaxDeltaChain = 5000;
    private const int MaxCachedBytes = 16 << 20;

    private readonly string _path;
    private readonly byte[] _index;
    private readonly int _hashLength;
    private readonly int _version;
    private readonly int _idsStart;
    private readonly Dictionary<long, (ObjectType Type, byte[] Data)> _cache = [];
    private int _cachedBytes;

    private PackFile(string path, byte[] index, int hashLength)
    {
        _path = path;
        _index = index;
        _hashLength = hashLength;
        _version = index.Length >= 8 && UInt32(0) == 0xFF744F63 ? (int)UInt32(4) : 1;
        if (_version is not (1 or 2)) throw new CorruptDataException($"Pack index version {_version} is unknown.");

        _idsStart = (_version == 1 ? 0 : 8) + 256 * 4;
        if (index.Length < _idsStart) throw new CorruptDataException("Pack index is incomplete.");
        long count = UInt32(_idsStart - 4);
        var entrySize = _version == 1 ? hashLength + 4 : hashLength + 8;
        if (_idsStart + count * entrySize + 2 * hashLength > index.Length)
            throw new CorruptDataException("Pack index is incomplete.");
        Count = (int)count;
    }

    public int Count { get; }

    public static PackFile Load(string indexPath, int hashLength)
    {
        var index = GitFiles.TryReadAllBytes(indexPath) ?? throw new FileNotFoundException(null, indexPath);
        return new PackFile(Path.ChangeExtension(indexPath, ".pack"), index, hashLength);
    }

    public ObjectId GetId(int i) =>
        new(_version == 1
            ? _index.AsSpan(_idsStart + i * (_hashLength + 4) + 4, _hashLength)
            : _index.AsSpan(_idsStart + i * _hashLength, _hashLength));

    public long GetOffset(int i)
    {
        if (_version == 1) return UInt32(_idsStart + i * (_hashLength + 4));
        var offsets = _idsStart + Count * (_hashLength + 4);
        var offset = UInt32(offsets + i * 4);
        if ((offset & 0x80000000) == 0) return offset;
        // The highest bit marks a position in the table of 64-bit offsets.
        var position = offsets + Count * 4L + (offset & 0x7FFFFFFF) * 8L;
        if (position + 8 > _index.Length) throw new CorruptDataException("Pack index is incomplete.");
        return BinaryPrimitives.ReadInt64BigEndian(_index.AsSpan((int)position));
    }

    /// <summary>Returns the position in the index or -1.</summary>
    public int Find(ObjectId id)
    {
        int low = 0, high = Count - 1;
        while (low <= high)
        {
            var middle = (low + high) >>> 1;
            var order = GetId(middle).CompareTo(id);
            if (order == 0) return middle;
            if (order < 0) low = middle + 1; else high = middle - 1;
        }
        return -1;
    }

    /// <summary>Determines the type without unpacking the object.</summary>
    public ObjectType ReadType(ReadSession session, long offset)
    {
        var file = session.Open(_path);
        for (var depth = 0; depth < MaxDeltaChain; depth++)
        {
            var entry = ReadHeader(file, offset);
            if (entry.BaseOffset is not { } baseOffset) return entry.Type;
            offset = baseOffset;
        }
        throw new CorruptDataException("Delta chain is too long.");
    }

    public (ObjectType Type, byte[] Data) Read(ReadSession session, long offset, long limit)
    {
        var file = session.Open(_path);
        var deltas = new Stack<(long Offset, byte[] Delta)>();
        (ObjectType Type, byte[] Data) result;
        while (!_cache.TryGetValue(offset, out result))
        {
            if (deltas.Count > MaxDeltaChain) throw new CorruptDataException("Delta chain is too long.");
            var entry = ReadHeader(file, offset);
            using var stream = new HandleStream(file, entry.DataOffset);
            var content = GitFiles.Inflate(stream, entry.Size, limit);
            if (entry.BaseOffset is not { } baseOffset)
            {
                result = (entry.Type, content);
                AddToCache(offset, result);
                break;
            }
            deltas.Push((offset, content));
            offset = baseOffset;
        }
        while (deltas.TryPop(out var next))
        {
            result.Data = ApplyDelta(result.Data, next.Delta, limit);
            AddToCache(next.Offset, result);
        }
        return result;
    }

    private void AddToCache(long offset, (ObjectType Type, byte[] Data) content)
    {
        if (content.Data.Length > MaxCachedBytes / 16) return;
        if (_cachedBytes + content.Data.Length > MaxCachedBytes)
        {
            _cache.Clear();
            _cachedBytes = 0;
        }
        if (_cache.TryAdd(offset, content)) _cachedBytes += content.Data.Length;
    }

    private readonly record struct EntryHeader(ObjectType Type, long Size, long DataOffset, long? BaseOffset);

    private EntryHeader ReadHeader(SafeFileHandle file, long offset)
    {
        Span<byte> buffer = stackalloc byte[64];
        if (offset < 12) throw new CorruptDataException("Pack offset is invalid.");
        var reader = new ByteReader(buffer[..RandomAccess.Read(file, buffer, offset)]);
        var b = reader.Byte();
        var type = (b >> 4) & 7;
        long size = b & 15;
        for (var shift = 4; (b & 0x80) != 0; shift += 7)
        {
            if (shift > 53) throw new CorruptDataException("Object size is invalid.");
            b = reader.Byte();
            size |= (long)(b & 0x7F) << shift;
        }

        long? baseOffset = null;
        switch (type)
        {
            case 1 or 2 or 3 or 4:
                break;
            case 6:
                var distance = reader.OffsetVarInt();
                if (distance <= 0 || distance >= offset) throw new CorruptDataException("Delta base is invalid.");
                baseOffset = offset - distance;
                break;
            case 7:
                var index = Find(new ObjectId(reader.Bytes(_hashLength)));
                if (index < 0) throw new CorruptDataException("Delta base is missing.");
                baseOffset = GetOffset(index);
                break;
            default:
                throw new CorruptDataException($"Object type {type} is unknown.");
        }
        return new EntryHeader((ObjectType)type, size, offset + reader.Position, baseOffset);
    }

    internal static byte[] ApplyDelta(ReadOnlySpan<byte> source, ReadOnlySpan<byte> delta, long limit)
    {
        var reader = new ByteReader(delta);
        if (reader.SizeVarInt() != source.Length) throw new CorruptDataException("Delta does not match its base.");
        var size = reader.SizeVarInt();
        if (size > limit) throw new ObjectTooLargeException(size);

        var result = new byte[size];
        var target = result.AsSpan();
        while (reader.Remaining > 0)
        {
            var command = reader.Byte();
            ReadOnlySpan<byte> chunk;
            if ((command & 0x80) != 0)
            {
                long start = 0, length = 0;
                for (var i = 0; i < 4; i++)
                    if ((command & 1 << i) != 0) start |= (long)reader.Byte() << (8 * i);
                for (var i = 0; i < 3; i++)
                    if ((command & 0x10 << i) != 0) length |= (long)reader.Byte() << (8 * i);
                if (length == 0) length = 0x10000;
                if (start + length > source.Length) throw new CorruptDataException("Delta exceeds its base.");
                chunk = source.Slice((int)start, (int)length);
            }
            else
            {
                if (command == 0) throw new CorruptDataException("Delta command is invalid.");
                chunk = reader.Bytes(command);
            }
            if (chunk.Length > target.Length) throw new CorruptDataException("Delta result is too long.");
            chunk.CopyTo(target);
            target = target[chunk.Length..];
        }
        if (target.Length > 0) throw new CorruptDataException("Delta result is too short.");
        return result;
    }

    private uint UInt32(int position) => BinaryPrimitives.ReadUInt32BigEndian(_index.AsSpan(position));
}
