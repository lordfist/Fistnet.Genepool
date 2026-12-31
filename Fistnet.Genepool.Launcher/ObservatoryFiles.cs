#nullable enable
using System;
using System.IO;
using System.Text;
using System.Text.Json;

namespace Fistnet.Genepool.Launcher;

/// <summary>Local drive paths only. Check components from the drive down, including files
/// and missing parents. Never use Exists to infer that a path is safe to create: it also
/// returns false for access errors. As with the viewer, use a trusted, dedicated folder.</summary>
internal static class ObservatoryFiles
{
    private static readonly char[] Invalid = Path.GetInvalidFileNameChars();

    internal static string LocalPath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (Path.IsPathRooted(path) && !Path.IsPathFullyQualified(path))
            throw new IOException("Use a full drive path or a path relative to the current directory.");
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (full.Length <= 3 || !char.IsAsciiLetter(full[0]) || full[1] != ':' || full[2] != '\\')
            throw new IOException("Choose a dedicated local folder, not a drive root, network or device path.");
        foreach (string part in full[3..].Split('\\'))
        {
            string stem = part.Split('.')[0].TrimEnd(' ').ToUpperInvariant();
            if (part.Length == 0 || part[^1] is ' ' or '.' || part.IndexOfAny(Invalid) >= 0 ||
                stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" ||
                (stem.Length == 4 && (stem[..3] is "COM" or "LPT") && "0123456789¹²³".Contains(stem[3])))
                throw new IOException($"Invalid or ambiguous Windows path component: {part}");
        }
        return full;
    }

    // No query of the bare drive root: a sandbox may permit access only to its workspace.
    internal static bool DirectoryPresent(string path, bool create = false)
    {
        string current = path[..3];
        if (path.Length == 3) return true;
        foreach (string part in path[3..].Split('\\'))
        {
            current = Path.Combine(current, part);
            if (Present(current, directory: true)) continue;
            if (!create) return false;
            Directory.CreateDirectory(current);
            if (!Present(current, directory: true)) throw new IOException($"Could not create {current}");
        }
        return true;
    }

    internal static void RequireDirectory(string path)
    {
        if (!DirectoryPresent(path)) throw new DirectoryNotFoundException($"Missing folder: {path}");
    }

    internal static bool FilePresent(string path) =>
        DirectoryPresent(Path.GetDirectoryName(path)!) && Present(path, directory: false);

    private static bool Present(string path, bool directory)
    {
        FileAttributes attributes;
        try { attributes = File.GetAttributes(path); }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
        if ((attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException($"Refusing link or reparse point: {path}");
        if (((attributes & FileAttributes.Directory) != 0) != directory)
            throw new IOException($"Expected a {(directory ? "folder" : "file")} at {path}");
        return true;
    }

    internal static byte[] Read(string path, int limit = 64 * 1024)
    {
        if (!FilePresent(path)) throw new FileNotFoundException($"Missing file: {path}");
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        long length = stream.Length;
        if (length > limit) throw new IOException($"File exceeds {limit} bytes: {path}");
        byte[] bytes = new byte[(int)length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    internal static JsonElement Json(string path)
    {
        try
        {
            ReadOnlyMemory<byte> bytes = Read(path);
            if (bytes.Span.StartsWith(Encoding.UTF8.Preamble)) bytes = bytes[3..];
            using var doc = JsonDocument.Parse(bytes, new JsonDocumentOptions { AllowDuplicateProperties = false });
            if (doc.RootElement.ValueKind != JsonValueKind.Object) throw new JsonException("Expected an object.");
            return doc.RootElement.Clone();
        }
        catch (JsonException ex) { throw new IOException($"Invalid JSON in {path}: {ex.Message}", ex); }
    }

    internal static void Create(string path, byte[] bytes)
    {
        if (FilePresent(path)) throw new IOException($"File already exists: {path}");
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        stream.Write(bytes);
    }
}
