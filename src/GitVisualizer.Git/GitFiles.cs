using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace GitVisualizer.Git;

/// <summary>Data in the repository violates the expected format.</summary>
internal sealed class CorruptDataException(string message, Exception? inner = null) : Exception(message, inner);

internal sealed class ObjectTooLargeException(long size) : Exception($"Object with {size} bytes is too large.")
{
    public long Size => size;
}

/// <summary>The only place where files of a repository are opened, always read-only and without locking.</summary>
internal static class GitFiles
{
    private const int MaxTextFile = 1 << 20;
    private const int MaxFile = 1 << 28;

    // Delete sharing allows Git to replace or remove the file while it is open.
    private const FileShare Share = FileShare.ReadWrite | FileShare.Delete;

    public static FileStream Open(string path) =>
        new(path, FileMode.Open, FileAccess.Read, Share, bufferSize: 1);

    public static SafeFileHandle OpenHandle(string path) =>
        File.OpenHandle(path, FileMode.Open, FileAccess.Read, Share, FileOptions.RandomAccess);

    /// <summary>Returns null if the file does not exist.</summary>
    public static byte[]? TryReadAllBytes(string path, int maxLength = MaxFile)
    {
        try
        {
            using var stream = Open(path);
            if (stream.Length > maxLength) throw new CorruptDataException($"{path} is too large.");
            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            return bytes;
        }
        catch (Exception e) when (IsMissing(e))
        {
            return null;
        }
        catch (EndOfStreamException e)
        {
            throw new IOException($"{path} changed while it was read.", e);
        }
    }

    /// <summary>Returns null if the file does not exist.</summary>
    public static string? TryReadText(string path) =>
        TryReadAllBytes(path, MaxTextFile) is { } bytes ? Encoding.UTF8.GetString(bytes) : null;

    public static bool IsMissing(Exception e) => e is FileNotFoundException or DirectoryNotFoundException;

    /// <summary>Returns no entries if the directory does not exist.</summary>
    public static FileSystemInfo[] List(string directory)
    {
        try
        {
            return new DirectoryInfo(directory).GetFileSystemInfos();
        }
        catch (DirectoryNotFoundException)
        {
            return [];
        }
    }

    /// <summary>Decompresses exactly the given number of bytes.</summary>
    public static byte[] Inflate(Stream compressed, long size, long limit)
    {
        if (size > limit) throw new ObjectTooLargeException(size);
        try
        {
            using var zlib = new ZLibStream(compressed, CompressionMode.Decompress, leaveOpen: true);
            return ReadToEnd(zlib, (int)size);
        }
        catch (InvalidDataException e)
        {
            throw new CorruptDataException("Compressed data is damaged.", e);
        }
    }

    /// <summary>
    /// Reads a stream that must have exactly the given size. The buffer grows with the data that really exists,
    /// so a wrong size in a damaged file cannot exhaust the memory.
    /// </summary>
    public static byte[] ReadToEnd(Stream stream, int size)
    {
        var buffer = new byte[Math.Min(size, 1 << 16)];
        var count = 0;
        while (count < size)
        {
            if (count == buffer.Length) Array.Resize(ref buffer, (int)Math.Min(size, buffer.Length * 2L));
            var read = stream.Read(buffer, count, buffer.Length - count);
            if (read == 0) throw new CorruptDataException("Data ends unexpectedly.");
            count += read;
        }
        // Reading the end also makes the decompressor verify the checksum.
        if (stream.ReadByte() >= 0) throw new CorruptDataException("Data is longer than declared.");
        return buffer;
    }
}

/// <summary>Keeps packfiles open for the duration of one operation, so that Git can remove them afterwards.</summary>
internal sealed class ReadSession : IDisposable
{
    private readonly Dictionary<string, SafeFileHandle> _handles = [];

    public SafeFileHandle Open(string path)
    {
        if (!_handles.TryGetValue(path, out var handle)) _handles[path] = handle = GitFiles.OpenHandle(path);
        return handle;
    }

    public void Dispose()
    {
        foreach (var handle in _handles.Values) handle.Dispose();
    }
}

/// <summary>Sequential read-only view of a file handle or of bytes in memory.</summary>
internal abstract class ForwardStream : Stream
{
    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
    public abstract override int Read(Span<byte> buffer);
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

internal sealed class HandleStream(SafeFileHandle file, long position) : ForwardStream
{
    private long _position = position;

    public override int Read(Span<byte> buffer)
    {
        var count = RandomAccess.Read(file, buffer, _position);
        _position += count;
        return count;
    }
}

/// <summary>Bounds-checked sequential access to binary data with big-endian numbers.</summary>
internal ref struct ByteReader(ReadOnlySpan<byte> data)
{
    private readonly ReadOnlySpan<byte> _data = data;

    public int Position { get; private set; }

    public readonly int Remaining => _data.Length - Position;

    public ReadOnlySpan<byte> Bytes(int count)
    {
        if (count < 0 || count > Remaining) throw new CorruptDataException("Data ends unexpectedly.");
        var result = _data.Slice(Position, count);
        Position += count;
        return result;
    }

    public byte Byte() => Bytes(1)[0];
    public ushort UInt16() => BinaryPrimitives.ReadUInt16BigEndian(Bytes(2));
    public int UInt24() => Byte() << 16 | Byte() << 8 | Byte();
    public uint UInt32() => BinaryPrimitives.ReadUInt32BigEndian(Bytes(4));
    public ulong UInt64() => BinaryPrimitives.ReadUInt64BigEndian(Bytes(8));

    /// <summary>Variable length number as used for pack offsets, index version 4 and reftable.</summary>
    public long OffsetVarInt()
    {
        var b = Byte();
        long value = b & 0x7F;
        while ((b & 0x80) != 0)
        {
            if (value > long.MaxValue >> 8) throw new CorruptDataException("Number is too large.");
            b = Byte();
            value = ((value + 1) << 7) | (uint)(b & 0x7F);
        }
        return value;
    }

    /// <summary>Little-endian variable length number as used in deltas.</summary>
    public long SizeVarInt()
    {
        long value = 0;
        for (var shift = 0; shift < 56; shift += 7)
        {
            var b = Byte();
            value |= (long)(b & 0x7F) << shift;
            if ((b & 0x80) == 0) return value;
        }
        throw new CorruptDataException("Number is too large.");
    }

    /// <summary>Reads a length that has to fit into the remaining data.</summary>
    public int Length()
    {
        var value = OffsetVarInt();
        return value <= Remaining ? (int)value : throw new CorruptDataException("Data ends unexpectedly.");
    }

    /// <summary>Reads up to the given terminator and skips it.</summary>
    public ReadOnlySpan<byte> Until(byte terminator)
    {
        var length = _data[Position..].IndexOf(terminator);
        if (length < 0) throw new CorruptDataException("Terminator is missing.");
        var result = Bytes(length);
        Position++;
        return result;
    }
}
