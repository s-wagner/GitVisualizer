using System.Collections.Concurrent;
using System.IO.Compression;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text;
using GitVisualizer.Core;

namespace GitVisualizer.Git;

/// <summary>Loose objects and packfiles of a repository and its alternates. Not thread-safe.</summary>
internal sealed class ObjectDatabase(string objectsDirectory, int hashLength)
{
    private const long MaxObjectSize = 64 << 20;
    private const int MaxAlternates = 32;
    private const int MaxParallelReads = 16;

    private readonly Dictionary<ObjectId, ObjectType> _types = [];
    private Dictionary<string, PackFile> _packs = [];

    /// <summary>Own objects directory followed by those of the alternates.</summary>
    public IReadOnlyList<string> Directories { get; private set; } = [objectsDirectory];

    /// <summary>Reads the list of alternates and packfiles again.</summary>
    /// <returns>The names of all packfiles, which allows to notice concurrent changes.</returns>
    public string Refresh(ICollection<string> problems)
    {
        Directories = FindDirectories();
        var packs = new Dictionary<string, PackFile>();
        foreach (var file in Directories.SelectMany(directory => GitFiles.List(Path.Combine(directory, "pack"))))
        {
            if (file.Extension != ".idx") continue;
            try
            {
                packs[file.FullName] = _packs.GetValueOrDefault(file.FullName) ?? PackFile.Load(file.FullName, hashLength);
            }
            catch (Exception e) when (GitFiles.IsMissing(e))
            {
                // Git has just replaced this packfile.
            }
            catch (CorruptDataException e)
            {
                problems.Add($"{file.Name}: {e.Message}");
            }
        }
        _packs = packs;
        return string.Join('\n', packs.Keys.Order(StringComparer.Ordinal));
    }

    private List<string> FindDirectories()
    {
        var result = new List<string> { objectsDirectory };
        for (var i = 0; i < result.Count && result.Count < MaxAlternates; i++)
        {
            if (GitFiles.TryReadText(Path.Combine(result[i], "info", "alternates")) is not { } text) continue;
            foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (line.StartsWith('#') || line.Contains('\0')) continue;
                var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(line.Trim('"'), result[i]));
                if (!result.Contains(path) && Directory.Exists(path)) result.Add(path);
            }
        }
        return result;
    }

    /// <summary>Lists all objects. Types are only determined for objects that were not seen before.</summary>
    public Dictionary<ObjectId, ObjectType> ListObjects(
        ReadSession session, ICollection<string> problems, CancellationToken cancellationToken)
    {
        var result = new Dictionary<ObjectId, ObjectType>();
        var damaged = new ConcurrentBag<string>();
        // Loose objects come first because Git packs them before it deletes them.
        var loose = ListLooseObjects(cancellationToken);
        ReadLooseTypes(loose, damaged, cancellationToken);
        foreach (var id in loose.Keys)
            if (_types.TryGetValue(id, out var type)) result[id] = type;

        foreach (var pack in _packs.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (var i = 0; i < pack.Count; i++)
            {
                var id = pack.GetId(i);
                if (result.ContainsKey(id)) continue;
                if (!_types.TryGetValue(id, out var type))
                {
                    if (TryReadType(id, () => pack.ReadType(session, pack.GetOffset(i)), damaged) is not { } read) continue;
                    _types[id] = type = read;
                }
                result[id] = type;
            }
        }
        foreach (var problem in damaged.Order(StringComparer.Ordinal)) problems.Add(problem);

        // Forget removed objects, their number would otherwise only grow.
        if (_types.Count > 2 * result.Count + 1000)
        {
            _types.Clear();
            foreach (var (id, type) in result) _types[id] = type;
        }
        return result;
    }

    /// <returns>The path of every object that is stored as a single file.</returns>
    private Dictionary<ObjectId, string> ListLooseObjects(CancellationToken cancellationToken)
    {
        var result = new Dictionary<ObjectId, string>();
        var name = new char[hashLength * 2];
        foreach (var folder in Directories.SelectMany(GitFiles.List))
        {
            if (folder.Name.Length != 2 || folder is not DirectoryInfo) continue;
            cancellationToken.ThrowIfCancellationRequested();
            folder.Name.CopyTo(name);
            foreach (var file in GitFiles.List(folder.FullName))
            {
                if (file.Name.Length != name.Length - 2) continue;
                file.Name.CopyTo(name.AsSpan(2));
                if (ObjectId.TryParse(name, out var id)) result[id] = file.FullName;
            }
        }
        return result;
    }

    /// <summary>
    /// Opens several files at the same time, because virus scanners delay the first access to every file.
    /// </summary>
    private void ReadLooseTypes(Dictionary<ObjectId, string> objects, ConcurrentBag<string> problems, CancellationToken cancellationToken)
    {
        var unknown = objects.Where(pair => !_types.ContainsKey(pair.Key)).ToList();
        var types = new ObjectType?[unknown.Count];
        var options = new ParallelOptions { MaxDegreeOfParallelism = MaxParallelReads, CancellationToken = cancellationToken };
        try
        {
            Parallel.For(0, unknown.Count, options, i => types[i] = TryReadType(unknown[i].Key, () => ReadLooseType(unknown[i].Value), problems));
        }
        catch (AggregateException e)
        {
            // The first cause is sufficient, the caller decides about another attempt.
            ExceptionDispatchInfo.Throw(e.InnerExceptions[0]);
        }
        for (var i = 0; i < types.Length; i++)
            if (types[i] is { } type) _types[unknown[i].Key] = type;
    }

    /// <summary>Returns null if the object was removed in the meantime or is damaged.</summary>
    private static ObjectType? TryReadType(ObjectId id, Func<ObjectType> read, ConcurrentBag<string> problems)
    {
        try
        {
            return read();
        }
        catch (Exception e) when (GitFiles.IsMissing(e))
        {
            return null;
        }
        catch (CorruptDataException e)
        {
            problems.Add($"Object {id}: {e.Message}");
            return null;
        }
    }

    /// <summary>Returns null if the object does not exist or is damaged.</summary>
    public ObjectType? ReadType(ReadSession session, ObjectId id, ICollection<string> problems)
    {
        if (_types.TryGetValue(id, out var known)) return known;
        var damaged = new ConcurrentBag<string>();
        var type = _packs.Values
            .Select(pack => (Pack: pack, Index: pack.Find(id))).Where(found => found.Index >= 0)
            .Select(found => TryReadType(id, () => found.Pack.ReadType(session, found.Pack.GetOffset(found.Index)), damaged))
            .Concat(Directories.Select(directory => TryReadType(id, () => ReadLooseType(GetLoosePath(directory, id)), damaged)))
            .FirstOrDefault(result => result is not null);
        if (type is { } read) _types[id] = read;
        else foreach (var problem in damaged) problems.Add(problem);
        return type;
    }

    /// <summary>
    /// Reads those of the given objects that are stored as single files. Several files are opened at the same time,
    /// because virus scanners delay the first access to every file. Objects that cannot be read are omitted.
    /// </summary>
    public Dictionary<ObjectId, (ObjectType Type, byte[] Data)> ReadLooseObjects(IEnumerable<ObjectId> ids, long limit, CancellationToken cancellationToken)
    {
        var loose = ids.Where(id => _packs.Values.All(pack => pack.Find(id) < 0)).ToList();
        var results = new (ObjectType Type, byte[] Data)?[loose.Count];
        var options = new ParallelOptions { MaxDegreeOfParallelism = MaxParallelReads, CancellationToken = cancellationToken };
        Parallel.For(0, loose.Count, options, i =>
        {
            foreach (var directory in Directories)
            {
                try
                {
                    var content = ReadLoose(GetLoosePath(directory, loose[i]), limit);
                    if (ComputeId(content.Type, content.Data) != loose[i]) continue;
                    results[i] = content;
                    return;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or CorruptDataException or ObjectTooLargeException)
                {
                    // The object is read again if it is really needed. Only then the reason matters.
                }
            }
        });
        var found = new Dictionary<ObjectId, (ObjectType, byte[])>();
        for (var i = 0; i < loose.Count; i++)
        {
            if (results[i] is not { } content) continue;
            found[loose[i]] = content;
            _types[loose[i]] = content.Type;
        }
        return found;
    }

    private static string GetLoosePath(string directory, ObjectId id)
    {
        var hex = id.ToString();
        return Path.Combine(directory, hex[..2], hex[2..]);
    }

    /// <summary>Returns null if the object does not exist.</summary>
    /// <exception cref="CorruptDataException">The object is damaged.</exception>
    public (ObjectType Type, byte[] Data)? Read(ReadSession session, ObjectId id, long limit = MaxObjectSize)
    {
        var result = TryRead(session, id, limit);
        if (result is null)
        {
            // Git may have moved the object into another packfile.
            Refresh([]);
            result = TryRead(session, id, limit);
        }
        if (result is { } found && ComputeId(found.Type, found.Data) != id)
            throw new CorruptDataException("Content does not match the hash.");
        return result;
    }

    private (ObjectType Type, byte[] Data)? TryRead(ReadSession session, ObjectId id, long limit)
    {
        // Packfiles come first because the lookup does not access the file system.
        foreach (var pack in _packs.Values)
        {
            var index = pack.Find(id);
            if (index < 0) continue;
            try
            {
                return pack.Read(session, pack.GetOffset(index), limit);
            }
            catch (Exception e) when (GitFiles.IsMissing(e))
            {
                // The packfile was deleted, look for another copy.
            }
        }
        foreach (var directory in Directories)
        {
            try
            {
                return ReadLoose(GetLoosePath(directory, id), limit);
            }
            catch (Exception e) when (GitFiles.IsMissing(e))
            {
                // Not in this directory.
            }
        }
        return null;
    }

    private static ObjectType ReadLooseType(string path)
    {
        using var file = GitFiles.Open(path);
        using var zlib = new ZLibStream(file, CompressionMode.Decompress);
        return ParseLooseHeader(zlib).Type;
    }

    private static (ObjectType Type, byte[] Data) ReadLoose(string path, long limit)
    {
        using var file = GitFiles.Open(path);
        using var zlib = new ZLibStream(file, CompressionMode.Decompress);
        var (type, size) = ParseLooseHeader(zlib);
        if (size > limit) throw new ObjectTooLargeException(size);
        try
        {
            return (type, GitFiles.ReadToEnd(zlib, (int)size));
        }
        catch (InvalidDataException e)
        {
            throw new CorruptDataException("Compressed data is damaged.", e);
        }
    }

    /// <summary>The decompressed file starts with "type size" and a zero byte.</summary>
    private static (ObjectType Type, long Size) ParseLooseHeader(Stream stream)
    {
        Span<byte> header = stackalloc byte[32];
        var length = 0;
        try
        {
            for (var b = stream.ReadByte(); b != 0; b = stream.ReadByte())
            {
                if (b < 0 || length == header.Length) throw new CorruptDataException("Object header is damaged.");
                header[length++] = (byte)b;
            }
        }
        catch (InvalidDataException e)
        {
            throw new CorruptDataException("Compressed data is damaged.", e);
        }
        var parts = Encoding.ASCII.GetString(header[..length]).Split(' ');
        if (parts.Length != 2 || ObjectParser.ParseType(parts[0]) is not { } type || !long.TryParse(parts[1], out var size) || size < 0)
            throw new CorruptDataException("Object header is damaged.");
        return (type, size);
    }

    private ObjectId ComputeId(ObjectType type, byte[] data)
    {
        using var hash = IncrementalHash.CreateHash(hashLength == 32 ? HashAlgorithmName.SHA256 : HashAlgorithmName.SHA1);
        hash.AppendData(Encoding.ASCII.GetBytes($"{type.ToString().ToLowerInvariant()} {data.Length}\0"));
        hash.AppendData(data);
        return new ObjectId(hash.GetHashAndReset());
    }
}
