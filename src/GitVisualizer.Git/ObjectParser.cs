using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using GitVisualizer.Core;

namespace GitVisualizer.Git;

/// <summary>Interprets the content of commits, trees and annotated tags.</summary>
internal static class ObjectParser
{
    public static ObjectType? ParseType(string name) => name switch
    {
        "commit" => ObjectType.Commit,
        "tree" => ObjectType.Tree,
        "blob" => ObjectType.Blob,
        "tag" => ObjectType.Tag,
        _ => null
    };

    public static Commit ParseCommit(ObjectId id, byte[] data)
    {
        ObjectId? tree = null;
        var parents = ImmutableArray.CreateBuilder<ObjectId>();
        byte[] author = [], committer = [];
        string? encodingName = null;

        var message = ReadHeaders(data, (key, value) =>
        {
            switch (key)
            {
                case "tree": tree = ParseId(value); break;
                case "parent": parents.Add(ParseId(value)); break;
                case "author": author = value; break;
                case "committer": committer = value; break;
                case "encoding": encodingName = Encoding.ASCII.GetString(value); break;
            }
        });
        if (tree is null) throw new CorruptDataException("Commit has no tree.");

        var encoding = GetEncoding(encodingName);
        return new Commit(id, tree.Value, parents.ToImmutable(),
            ParseSignature(encoding.GetString(author)), ParseSignature(encoding.GetString(committer)), encoding.GetString(message));
    }

    public static TagObject ParseTag(ObjectId id, byte[] data)
    {
        ObjectId? target = null;
        ObjectType? type = null;
        var name = "";
        Signature? tagger = null;
        var message = ReadHeaders(data, (key, value) =>
        {
            switch (key)
            {
                case "object": target = ParseId(value); break;
                case "type": type = ParseType(Encoding.ASCII.GetString(value)); break;
                case "tag": name = Encoding.UTF8.GetString(value); break;
                case "tagger": tagger = ParseSignature(Encoding.UTF8.GetString(value)); break;
            }
        });
        if (target is null || type is null) throw new CorruptDataException("Tag has no target.");
        return new TagObject(id, target.Value, type.Value, name, tagger, Encoding.UTF8.GetString(message));
    }

    public static Tree ParseTree(ObjectId id, byte[] data)
    {
        var entries = ImmutableArray.CreateBuilder<TreeEntry>();
        var reader = new ByteReader(data);
        while (reader.Remaining > 0)
        {
            var mode = 0;
            foreach (var digit in reader.Until((byte)' '))
            {
                if (digit is < (byte)'0' or > (byte)'7' || mode > 0xFFFFF)
                    throw new CorruptDataException("Tree entry has an invalid mode.");
                mode = mode * 8 + digit - '0';
            }
            // Early versions of Git stored further permissions of files. Like Git, only those for executing are used.
            if ((mode & 0xF000) == 0x8000) mode = (mode & 0x40) != 0 ? 0x81ED : 0x81A4;
            var name = Encoding.UTF8.GetString(reader.Until(0));
            entries.Add(new TreeEntry(name, new ObjectId(reader.Bytes(id.Length)), mode));
        }
        return new Tree(id, entries.ToImmutable());
    }

    /// <summary>Passes every header to the action and returns the message after the empty line.</summary>
    private static byte[] ReadHeaders(byte[] data, Action<string, byte[]> action)
    {
        var position = 0;
        while (position < data.Length)
        {
            var length = data.AsSpan(position).IndexOf((byte)'\n');
            if (length < 0) length = data.Length - position;
            var line = data.AsSpan(position, length);
            position = Math.Min(data.Length, position + length + 1);
            if (line.IsEmpty) return data[position..];
            // Lines with a leading space continue the previous header, e.g. a signature.
            var space = line.IndexOf((byte)' ');
            if (space > 0) action(Encoding.ASCII.GetString(line[..space]), line[(space + 1)..].ToArray());
        }
        return [];
    }

    private static ObjectId ParseId(byte[] hex) =>
        ObjectId.TryParse(Encoding.ASCII.GetString(hex), out var id) ? id : throw new CorruptDataException("Object id is invalid.");

    /// <summary>Format: name &lt;email&gt; seconds offset</summary>
    public static Signature ParseSignature(string text)
    {
        var open = text.IndexOf('<');
        var close = text.LastIndexOf('>');
        if (open < 0 || open > close) return new Signature(text.Trim(), "", DateTimeOffset.UnixEpoch);
        var time = text[(close + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var when = ParseTime(time.ElementAtOrDefault(0), time.ElementAtOrDefault(1));
        return new Signature(text[..open].Trim(), text[(open + 1)..close], when);
    }

    private static DateTimeOffset ParseTime(string? seconds, string? zone)
    {
        if (!long.TryParse(seconds, CultureInfo.InvariantCulture, out var value)) return DateTimeOffset.UnixEpoch;
        _ = int.TryParse(zone, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var offset);
        return CreateTime(value, offset);
    }

    /// <param name="offset">Time zone as written by Git, e.g. 130 for one and a half hours.</param>
    public static DateTimeOffset CreateTime(long seconds, int offset)
    {
        // Damaged data can contain any number, DateTimeOffset cannot.
        var value = Math.Clamp(seconds, -60_000_000_000, 250_000_000_000);
        var minutes = Math.Clamp(offset / 100 * 60 + offset % 100, -14 * 60, 14 * 60);
        return DateTimeOffset.FromUnixTimeSeconds(value).ToOffset(TimeSpan.FromMinutes(minutes));
    }

    private static Encoding GetEncoding(string? name)
    {
        if (name is null) return Encoding.UTF8;
        try
        {
            return Encoding.GetEncoding(name);
        }
        catch (ArgumentException)
        {
            return Encoding.Latin1;
        }
    }
}
