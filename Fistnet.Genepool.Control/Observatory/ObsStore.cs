#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;

namespace Fistnet.Genepool.Control.Observatory;

/// <summary>One background writer. Batch all operations inside a single Enter lease.</summary>
public sealed partial class ObsStore
{
    private sealed record Index(string Format, int SchemaVersion, string StoreId);
    private readonly string storeId;
    private const long MiB = 1024 * 1024;
    private const int MaxEntries = 250_000;
    private bool writing;
    private Folder runs = null!, live = null!, pins = null!;
    private int entries;
    private long ordinary, pinned;
    public string Root { get; }
    public ObsPolicy Policy { get; private set; }
    public long UsedBytes => ordinary + pinned;

    public ObsStore(string root, string storeId)
    {
        if (!Id(storeId) || !Path.IsPathFullyQualified(root) || root.StartsWith(@"\\", StringComparison.Ordinal))
            throw new InvalidDataException("Expected a local Observatory root and store ID.");
        Root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        this.storeId = storeId;
        Policy = Verify();
    }

    private static bool Id(string? id) => id is { Length: 32 } && id.All(char.IsAsciiHexDigitLower);

    // Probe components from the top down. A sandbox may allow the project but not queries on F:\ itself.
    private void CheckParents()
    {
        string drive = Path.GetPathRoot(Root)!;
        if (drive == Root || (OperatingSystem.IsWindows() && drive.Length != 3))
            throw new InvalidDataException("Expected a dedicated local directory.");
        string path = drive;
        foreach (string part in Root[drive.Length..].Split(Path.DirectorySeparatorChar))
        {
            path = Path.Combine(path, part);
            RequireDirectory(path);
        }
    }

    private ObsPolicy Verify()
    {
        CheckParents();
        if (ObsJson.Read<Index>(Path.Combine(Root, "index.json")) != new Index("genepool-observatory", 1, storeId))
            throw new InvalidDataException("Observatory store identity or version changed.");
        foreach (string name in new[] { "live", "runs", "pinned" }) RequireDirectory(Path.Combine(Root, name));
        var policy = ObsJson.Read<ObsPolicy>(Path.Combine(Root, "policy.json"));
        policy.Validate();
        return policy;
    }

    private static void RequireDirectory(string path)
    {
        if (!Exists(path, true)) throw new DirectoryNotFoundException("Missing Observatory directory.");
    }

    private static bool Exists(string path, bool directory)
    {
        FileAttributes attributes;
        try { attributes = File.GetAttributes(path); }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
        if ((attributes & FileAttributes.ReparsePoint) != 0 || attributes.HasFlag(FileAttributes.Directory) != directory)
            throw new IOException("Unexpected Observatory link or entry type.");
        return true;
    }

    public IDisposable Enter()
    {
        Verify(); // Check ancestors before even opening the lock.
        string path = Path.Combine(Root, ".writer.lock");
        var wait = Stopwatch.StartNew();
        FileStream handle;
        while (true)
        {
            Exists(path, false);
            try { handle = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); break; }
            catch (IOException) when (wait.ElapsedMilliseconds < 1000) { Thread.Sleep(25); }
        }
        try
        {
            if (handle.Length != 0) throw new InvalidDataException("Unexpected Observatory lock contents.");
            Policy = Verify();
            entries = 0;
            runs = Scan(Path.Combine(Root, "runs"));
            live = Scan(Path.Combine(Root, "live"));
            pins = Scan(Path.Combine(Root, "pinned"));
            ordinary = checked(runs.Bytes + live.Bytes);
            pinned = pins.Bytes;
            _ = checked(ordinary + pinned);
            Recover(runs);
            Recover(live);
            Recover(pins);
            writing = true;
            return new Lease(this, handle);
        }
        catch { handle.Dispose(); throw; }
    }

    private sealed class Lease(ObsStore owner, FileStream handle) : IDisposable
    {
        private int closed;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref closed, 1) != 0) return;
            owner.writing = false;
            owner.runs = owner.live = owner.pins = null!;
            handle.Dispose();
        }
    }

    private void CheckLease()
    {
        if (!writing) throw new InvalidOperationException("An Observatory writer lease is required.");
        CheckParents();
        RequireDirectory(runs.Path);
        RequireDirectory(live.Path);
        RequireDirectory(pins.Path);
    }

    // One inventory per lease. Unknown entries and interrupted staging also consume budget.
    private sealed class Folder(string path)
    {
        public string Path { get; } = path;
        public readonly Dictionary<string, Folder> Dirs = new(StringComparer.Ordinal);
        public readonly Dictionary<string, long> Files = new(StringComparer.Ordinal);
        public long Bytes => checked(Files.Values.Sum() + Dirs.Values.Sum(d => d.Bytes));
    }

    private Folder Scan(string path, int depth = 0)
    {
        if (depth > 6) throw new IOException("Unexpected Observatory directory depth.");
        var folder = new Folder(path);
        foreach (var item in new DirectoryInfo(path).EnumerateFileSystemInfos())
        {
            if (++entries > MaxEntries || (item.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Too many Observatory entries or a link in the data tree.");
            if (item is FileInfo file) folder.Files.Add(file.Name, file.Length);
            else folder.Dirs.Add(item.Name, Scan(item.FullName, depth + 1));
        }
        return folder;
    }

    private Folder Child(Folder parent, string name)
    {
        string path = Path.Combine(parent.Path, name);
        if (parent.Dirs.TryGetValue(name, out var child)) { RequireDirectory(path); return child; }
        if (Exists(path, true) || ++entries > MaxEntries) throw new IOException("Unexpected Observatory directory or entry limit.");
        Directory.CreateDirectory(path);
        return parent.Dirs[name] = new Folder(path);
    }

    // A reader denying delete sharing does not mean the underlying run or capture vanished.
    public bool HasRun(string runId)
    {
        CheckLease();
        return Id(runId) && runs.Dirs.TryGetValue(runId, out var run) && run.Files.ContainsKey("run.json");
    }

    public bool HasCapture(string relativePath)
    {
        CheckLease();
        string[] p = relativePath.Split('/');
        Folder? parent = p switch
        {
            ["pinned", _] => pins,
            ["runs", var id, "snapshots", _] when Id(id) && runs.Dirs.TryGetValue(id, out var run)
                => run.Dirs.GetValueOrDefault("snapshots"),
            _ => null
        };
        return parent != null && Id(p[^1]) && parent.Dirs.TryGetValue(p[^1], out var capture) &&
            capture.Files.ContainsKey("manifest.json");
    }

    // Win32 can report ACCESS_DENIED as well as SHARING/LOCK_VIOLATION on rename.
    private static bool Busy(Exception ex) => ex is UnauthorizedAccessException ||
        ex is IOException && (ex.HResult & 0xffff) is 5 or 32 or 33 or 1224;

    private static void WriteNew(string path, byte[] contents)
    {
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        file.Write(contents);
    }

    public void Put(string relativeFile, byte[] contents)
    {
        CheckLease();
        string[] p = relativeFile.Split('/');
        Folder area = p switch
        {
            ["live", var v, "status.json"] when Id(v) => live,
            ["runs", var r, "run.json" or "summary.json" or "settings.json"] when Id(r) => runs,
            ["runs", var r, "history", var f] when Id(r) && HistoryFile(f) => runs,
            _ => throw new InvalidDataException("Invalid Observatory file path.")
        };
        Reserve(contents.Length, false, p[1]); // Both old and new must fit until the rename.
        Folder folder = Child(area, p[1]);
        if (p.Length == 4) folder = Child(folder, "history");
        string name = p[^1], target = Path.Combine(folder.Path, name);
        bool replacing = folder.Files.TryGetValue(name, out long previous);
        if (replacing != Exists(target, false) || (!replacing && ++entries > MaxEntries))
            throw new IOException("Unexpected Observatory file or entry limit.");
        string temp = Path.Combine(area.Path, ".write-" + Guid.NewGuid().ToString("N"));
        ordinary += contents.Length;
        try
        {
            WriteNew(temp, contents);
            for (int attempt = 0; ; attempt++)
            {
                try { File.Move(temp, target, replacing); break; }
                catch (Exception ex) when (replacing && attempt < 5 && Busy(ex)) { Thread.Sleep(10 << attempt); }
            }
            folder.Files[name] = contents.Length;
            ordinary -= previous;
        }
        catch
        {
            File.Delete(temp);
            ordinary -= contents.Length;
            throw;
        }
    }

    public bool TakeRequest(string viewerId)
    {
        CheckLease();
        if (!Id(viewerId)) throw new InvalidDataException("Invalid Observatory viewer ID.");
        if (!live.Dirs.TryGetValue(viewerId, out var viewer)) return false;
        RequireDirectory(viewer.Path);
        string path = Path.Combine(viewer.Path, "capture.request");
        try
        {
            if (!Exists(path, false)) return false;
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Delete);
            if (file.Length != 0) return false;
            File.Delete(path);
            if (viewer.Files.Remove("capture.request")) entries--;
            return true;
        }
        catch (Exception ex) when (ex is FileNotFoundException || Busy(ex)) { return false; }
    }

    public void Publish(string relativeDirectory, IReadOnlyDictionary<string, byte[]> files)
    {
        CheckLease();
        string[] p = relativeDirectory.Split('/');
        bool pin = p is ["pinned", _];
        if (!Id(p[^1]) || (!pin && (p is not ["runs", _, "snapshots", _] || !Id(p[1]))) ||
            files.Count > 4096 || !files.TryGetValue("manifest.json", out var json) || json.Length > 65536)
            throw new InvalidDataException("Invalid Observatory capture path or manifest.");
        var header = JsonSerializer.Deserialize<Manifest>(json, HeaderOptions);
        if (!Matches(header, p[^1], pin ? null : p[1], files.Keys))
            throw new InvalidDataException("Observatory capture identity or files do not match manifest.");
        Folder parent = pin ? pins : Child(Child(runs, p[1]), "snapshots");
        string target = Path.Combine(parent.Path, p[^1]);
        if (Exists(target, true)) throw new IOException("Observatory capture already exists.");
        var capture = new Folder(target);
        foreach (var (name, data) in files)
        {
            var parts = name.Split('/');
            Folder dir = capture;
            if (parts.Length == 2 && !capture.Dirs.TryGetValue(parts[0], out dir!))
                capture.Dirs.Add(parts[0], dir = new Folder(Path.Combine(target, parts[0])));
            dir.Files.Add(parts[^1], data.Length);
        }
        entries += 1 + capture.Dirs.Count + files.Count;
        if (entries > MaxEntries) throw new IOException("Observatory entry limit reached.");
        long bytes = capture.Bytes;
        Reserve(bytes, pin, header!.RunId);
        // Keep interrupted writes outside all final units, but on the same volume and in the same budget.
        string stage = Path.Combine(pin ? pins.Path : runs.Path, ".stage-" + Guid.NewGuid().ToString("N"));
        if (Exists(stage, true)) throw new IOException("Observatory staging directory collision.");
        Directory.CreateDirectory(stage);
        if (pin) pinned += bytes; else ordinary += bytes;
        try
        {
            foreach (string dir in capture.Dirs.Keys) Directory.CreateDirectory(Path.Combine(stage, dir));
            foreach (var (name, data) in files) WriteNew(Path.Combine(stage, name), data);
            Directory.Move(stage, target);
        }
        catch
        {
            DeleteKnown(stage, capture);
            if (pin) pinned -= bytes; else ordinary -= bytes;
            throw;
        }
        parent.Dirs.Add(p[^1], capture);
        if (!pin && parent.Dirs.Count > Policy.SnapshotsPerRun)
        {
            // Directory.Move committed the capture. A deferred cleanup is not a failed save.
            try { Prune(0, header.RunId); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { }
        }
    }
}
