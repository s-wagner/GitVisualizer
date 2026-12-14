using System.Text;

namespace GitVisualizer.Core;

public enum ContentKind { Text, Utf16Text, Binary, TooLarge }

/// <summary>Content of an object in a form that can be displayed.</summary>
/// <param name="Size">Number of bytes, as recorded by Git.</param>
/// <param name="Text">Null if the content is not a text.</param>
/// <param name="IsShortened">The text is longer than the part that is available here.</param>
public sealed record ObjectContent(ObjectType Type, long Size, ContentKind Kind, string? Text, bool IsShortened)
{
    /// <summary>Longer texts are cut off.</summary>
    public const int MaxTextSize = 100 * 1024;

    /// <summary>Git searches the same part for a zero byte to recognize binary files.</summary>
    private const int InspectedSize = 8000;

    public static ObjectContent Create(ObjectType type, byte[] data)
    {
        var isShortened = data.Length > MaxTextSize;
        var part = data.AsSpan(0, Math.Min(data.Length, MaxTextSize));
        // Windows PowerShell writes such files with "echo text > file". Git treats them as binary.
        if (part is [0xFF, 0xFE, ..] or [0xFE, 0xFF, ..])
        {
            var encoding = part[0] == 0xFF ? Encoding.Unicode : Encoding.BigEndianUnicode;
            return new ObjectContent(type, data.Length, ContentKind.Utf16Text, encoding.GetString(part[2..]), isShortened);
        }
        if (part[..Math.Min(part.Length, InspectedSize)].Contains((byte)0)) return new ObjectContent(type, data.Length, ContentKind.Binary, null, false);
        if (part is [0xEF, 0xBB, 0xBF, ..]) part = part[3..];
        if (isShortened)
        {
            // Not in the middle of a character.
            var length = part.Length;
            while (length > part.Length - 4 && (part[length - 1] & 0xC0) == 0x80) length--;
            if ((part[length - 1] & 0x80) != 0) length--;
            part = part[..length];
        }
        return new ObjectContent(type, data.Length, ContentKind.Text, Encoding.UTF8.GetString(part), isShortened);
    }

    /// <summary>One line for each entry, similar to "git cat-file -p".</summary>
    public static ObjectContent Create(Tree tree, long size)
    {
        const int maxEntries = 1000;
        var lines = tree.Entries.Take(maxEntries).Select(entry =>
            $"{Convert.ToString(entry.Mode, 8).PadLeft(6, '0')} {(entry.IsTree ? "tree" : entry.IsSubmodule ? "commit" : "blob")} {entry.Id.ToShortString()} {entry.Name}");
        return new ObjectContent(ObjectType.Tree, size, ContentKind.Text, string.Join('\n', lines), tree.Entries.Length > maxEntries);
    }
}
