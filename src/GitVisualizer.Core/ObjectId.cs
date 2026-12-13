using System.Buffers.Binary;

namespace GitVisualizer.Core;

/// <summary>Hash of a Git object, either SHA-1 (20 bytes) or SHA-256 (32 bytes).</summary>
public readonly struct ObjectId : IEquatable<ObjectId>, IComparable<ObjectId>
{
    private readonly ulong _a, _b, _c, _d;
    private readonly byte _length;

    public ObjectId(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length is not (20 or 32))
            throw new ArgumentException("An object id has 20 or 32 bytes.", nameof(bytes));
        Span<byte> buffer = stackalloc byte[32];
        buffer.Clear();
        bytes.CopyTo(buffer);
        _a = BinaryPrimitives.ReadUInt64BigEndian(buffer);
        _b = BinaryPrimitives.ReadUInt64BigEndian(buffer[8..]);
        _c = BinaryPrimitives.ReadUInt64BigEndian(buffer[16..]);
        _d = BinaryPrimitives.ReadUInt64BigEndian(buffer[24..]);
        _length = (byte)bytes.Length;
    }

    /// <summary>Number of bytes of the hash.</summary>
    public int Length => _length;

    /// <summary>True for the all-zero id that Git uses for "no object".</summary>
    public bool IsZero => (_a | _b | _c | _d) == 0;

    public static bool TryParse(ReadOnlySpan<char> hex, out ObjectId id)
    {
        id = default;
        if (hex.Length is not (40 or 64)) return false;
        Span<byte> bytes = stackalloc byte[hex.Length / 2];
        if (Convert.FromHexString(hex, bytes, out _, out _) != System.Buffers.OperationStatus.Done) return false;
        id = new ObjectId(bytes);
        return true;
    }

    public static ObjectId Parse(string hex) =>
        TryParse(hex, out var id) ? id : throw new FormatException($"'{hex}' is not an object id.");

    public void CopyTo(Span<byte> destination)
    {
        Span<byte> buffer = stackalloc byte[32];
        BinaryPrimitives.WriteUInt64BigEndian(buffer, _a);
        BinaryPrimitives.WriteUInt64BigEndian(buffer[8..], _b);
        BinaryPrimitives.WriteUInt64BigEndian(buffer[16..], _c);
        BinaryPrimitives.WriteUInt64BigEndian(buffer[24..], _d);
        buffer[.._length].CopyTo(destination);
    }

    public override string ToString()
    {
        Span<byte> bytes = stackalloc byte[_length];
        CopyTo(bytes);
        return Convert.ToHexStringLower(bytes);
    }

    public string ToShortString() => _length == 0 ? "" : ToString()[..7];

    public bool Equals(ObjectId other) =>
        _a == other._a && _b == other._b && _c == other._c && _d == other._d && _length == other._length;

    public override bool Equals(object? obj) => obj is ObjectId other && Equals(other);

    // The hash is already uniformly distributed.
    public override int GetHashCode() => (int)(_a >> 32);

    public int CompareTo(ObjectId other)
    {
        var result = _a.CompareTo(other._a);
        if (result == 0) result = _b.CompareTo(other._b);
        if (result == 0) result = _c.CompareTo(other._c);
        if (result == 0) result = _d.CompareTo(other._d);
        return result;
    }

    public static bool operator ==(ObjectId left, ObjectId right) => left.Equals(right);
    public static bool operator !=(ObjectId left, ObjectId right) => !left.Equals(right);
}
