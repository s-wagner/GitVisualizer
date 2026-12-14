using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Skia.Helpers;
using SkiaSharp;

namespace GitVisualizer.App;

/// <summary>Saves the visible part of the graph as PNG or SVG.</summary>
internal static class GraphExport
{
    /// <summary>Pictures are often enlarged or printed, so they have more pixels than the screen.</summary>
    private const int PixelsPerUnit = 2;

    private sealed class Snapshot(GraphView graph, Size size) : Control
    {
        public override void Render(DrawingContext context) => graph.Draw(context, size, isAnimated: false);
    }

    /// <param name="path">The extension determines the format.</param>
    /// <param name="forbiddenDirectories">Directories of the repository, which must never be changed.</param>
    /// <returns>The reason if the picture could not be saved, otherwise null.</returns>
    public static async Task<string?> SaveAsync(GraphView graph, string path, IEnumerable<string> forbiddenDirectories)
    {
        try
        {
            if (forbiddenDirectories.Any(directory => IsInside(path, directory)))
                return "The picture was not saved. GitVisualizer never changes the opened repository, so please choose a folder outside of it.";
            var size = graph.ExportSize;
            if (size.Width < 1 || size.Height < 1) return "The picture was not saved because there is nothing to see.";
            var snapshot = new Snapshot(graph, size);
            snapshot.Measure(size);
            snapshot.Arrange(new Rect(size));

            // Nothing is written before the picture is complete.
            using var content = new MemoryStream();
            if (Path.GetExtension(path).Equals(".svg", StringComparison.OrdinalIgnoreCase)) await DrawSvgAsync(snapshot, size, content);
            else DrawPng(snapshot, size, content);
            await File.WriteAllBytesAsync(path, content.ToArray());
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return $"The picture was not saved: {e.Message}";
        }
    }

    private static void DrawPng(Snapshot snapshot, Size size, Stream stream)
    {
        var pixels = new PixelSize((int)Math.Ceiling(size.Width * PixelsPerUnit), (int)Math.Ceiling(size.Height * PixelsPerUnit));
        using var bitmap = new RenderTargetBitmap(pixels, new Vector(96, 96) * PixelsPerUnit);
        bitmap.Render(snapshot);
        bitmap.Save(stream, PngBitmapEncoderOptions.Default);
    }

    private static async Task DrawSvgAsync(Snapshot snapshot, Size size, Stream stream)
    {
        // The end of the document is written when the canvas is disposed.
        using var canvas = SKSvgCanvas.Create(new SKRect(0, 0, (float)size.Width, (float)size.Height), stream);
        await DrawingContextHelper.RenderAsync(canvas, snapshot);
    }

    /// <summary>Links are followed, otherwise they could lead into the repository.</summary>
    internal static bool IsInside(string path, string directory)
    {
        var comparison = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var root = Path.TrimEndingDirectorySeparator(Resolve(directory)) + Path.DirectorySeparatorChar;
        return Resolve(path).StartsWith(root, comparison);
    }

    private static string Resolve(string path)
    {
        path = Path.GetFullPath(path);
        if (Path.GetDirectoryName(path) is not { } parent) return path;
        FileSystemInfo item = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
        // The target of a link can be located below another link.
        if (item.LinkTarget is not null && item.ResolveLinkTarget(returnFinalTarget: true) is { } target) return Resolve(target.FullName);
        return Path.Combine(Resolve(parent), Path.GetFileName(path));
    }
}
