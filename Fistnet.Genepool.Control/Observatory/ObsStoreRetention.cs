#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Fistnet.Genepool.Control.Observatory;

public sealed partial class ObsStore
{
    private sealed record Manifest(int SchemaVersion, string ViewerId, string RunId, string CaptureId,
        DateTimeOffset CapturedUtc, string[] Files);
    private sealed record Start(int SchemaVersion, string ViewerId, string RunId, DateTimeOffset StartedUtc);
    private sealed record Beat(string ViewerId, string RunId, DateTimeOffset HeartbeatUtc, string Status);
    private static readonly JsonSerializerOptions HeaderOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    // Only the identity, clocks and file list participate in retention. Never deserialize the data pages.
    private static T? Header<T>(Folder folder, string file) where T : class
    {
        if (!folder.Files.ContainsKey(file)) return null;
        RequireDirectory(folder.Path);
        try { return ObsJson.Read<JsonElement>(Path.Combine(folder.Path, file)).Deserialize<T>(HeaderOptions); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
        { return null; }
    }

    private static bool HistoryFile(string name) => name is "recent.json" or "tens.json" or "hundreds.json" or
        "samples.json" or "events.json";

    private static bool Page(string? path)
    {
        if (path == null) return false;
        string[] p = path.Split('/');
        if (p.Length != 1 && p is not ["board" or "selected", _]) return false;
        string[] parts = p[^1].Split('.');
        if (parts.Length != 2 || parts.Any(s => s.Length is < 1 or > 96 ||
            s.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_'))) return false;
        string stem = parts[0].ToUpperInvariant();
        return stem is not ("CON" or "AUX" or "NUL" or "PRN") &&
            !(stem.Length == 4 && stem[..3] is ("COM" or "LPT") && char.IsAsciiDigit(stem[3]));
    }

    private static bool Matches(Manifest? m, string id, string? run, IEnumerable<string> actual)
    {
        if (m is not { SchemaVersion: 1, Files.Length: > 0 and < 4096 } || !Id(m.ViewerId) || !Id(m.RunId) ||
            !Id(id) || m.CaptureId != id || (run != null && m.RunId != run) || m.CapturedUtc == default) return false;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "manifest.json" };
        foreach (string file in m.Files) if (!Page(file) || !names.Add(file)) return false;
        return actual.ToHashSet(StringComparer.Ordinal).SetEquals(names);
    }

    // The pinned allowance is a separate, non-evicting partition *inside* the total. If the owner
    // reduces it below existing pins, still charge those bytes before accepting any new ordinary data.
    private long OrdinaryLimit => Policy.BudgetMiB * MiB - Math.Max(Policy.PinMiB * MiB, pinned);

    private void Reserve(long amount, bool pin, string protect)
    {
        if (pin && amount > Policy.PinMiB * MiB - pinned) throw new IOException("Observatory pin allowance full.");
        long extra = pin ? 0 : amount;
        if (extra > OrdinaryLimit) throw new IOException("Capture exceeds available Observatory budget.");
        if (ordinary > OrdinaryLimit - extra) Prune(extra, protect);
    }

    public void Maintain()
    {
        CheckLease();
        Prune(0, null);
    }

    private sealed record Candidate(DateTimeOffset Stamp, Action DropUnit)
    {
        public void Remove()
        {
            try { DropUnit(); }
            catch (Exception ex) when (Busy(ex)) { /* Keep charging it and try another candidate. */ }
        }
    }

    private void Prune(long extra, string? protect)
    {
        var now = DateTimeOffset.UtcNow;
        var expiry = now.AddDays(-Policy.MaxDays);
        var archives = new List<Candidate>();
        var pressure = new List<Candidate>();
        void Rotate(List<Candidate> items, int keep)
        {
            foreach (var item in items.OrderByDescending(c => c.Stamp))
            {
                if (keep-- <= 0 || item.Stamp < expiry) item.Remove();
                else pressure.Add(item);
            }
        }

        foreach (var (runId, run) in runs.Dirs)
        {
            if (!Id(runId)) continue;
            var start = Header<Start>(run, "run.json");
            if (start is not { SchemaVersion: 1 } || start.RunId != runId ||
                !Id(start.ViewerId) || start.StartedUtc == default || !KnownLayout(run)) continue;
            string viewerId = start.ViewerId;
            var summary = Status(run, "summary.json", viewerId);
            if (run.Files.ContainsKey("summary.json") && summary?.RunId != runId) continue;
            var stamp = summary?.HeartbeatUtc ?? start.StartedUtc;
            if (run.Dirs.TryGetValue("snapshots", out var shots))
            {
                RequireDirectory(shots.Path);
                var valid = new List<Candidate>();
                foreach (var (id, shot) in shots.Dirs)
                {
                    var m = Header<Manifest>(shot, "manifest.json");
                    if (m == null || m.ViewerId != viewerId || shot.Dirs.Values.Any(d => d.Dirs.Count != 0 || d.Files.Count == 0)) continue;
                    var pages = shot.Files.Keys.Concat(shot.Dirs.SelectMany(d => d.Value.Files.Keys.Select(f => d.Key + "/" + f)));
                    if (!Matches(m, id, runId, pages)) continue;
                    if (m.CapturedUtc > stamp) stamp = m.CapturedUtc;
                    valid.Add(new Candidate(m.CapturedUtc, () => { if (runs.Dirs.ContainsKey(runId)) Drop(shots, id); }));
                }
                bool complete = valid.Count == shots.Dirs.Count && shots.Files.Count == 0;
                Rotate(valid, Policy.SnapshotsPerRun);
                if (!complete) continue; // An unreadable sibling protects the envelope, not other complete captures.
            }

            if (protect == runId || protect == viewerId) continue;
            live.Dirs.TryGetValue(viewerId, out var viewer);
            var beat = viewer == null ? null : Status(viewer, "status.json", viewerId);
            if (viewer != null && beat == null) continue;
            bool sameRun = beat?.RunId == runId;
            if (sameRun)
            {
                if (beat!.Status != "closed" && now - beat.HeartbeatUtc <= TimeSpan.FromSeconds(30)) continue;
                if (beat.HeartbeatUtc > stamp) stamp = beat.HeartbeatUtc;
            }
            else if (summary?.Status != "closed") continue;
            archives.Add(new Candidate(stamp, () =>
            {
                bool dropViewer = sameRun && viewer!.Files.Count == 1 && viewer.Dirs.Count == 0;
                if (dropViewer) CheckInventory(viewer!);
                Drop(runs, runId);
                if (dropViewer) Drop(live, viewerId);
            }));
        }
        Rotate(archives, Policy.CompletedRuns);
        foreach (var item in pressure.OrderBy(c => c.Stamp))
        {
            if (ordinary <= OrdinaryLimit - extra) return;
            item.Remove();
        }
        if (ordinary > OrdinaryLimit - extra) throw new IOException("Observatory budget full; no more eligible data to prune.");
    }

    private static Beat? Status(Folder folder, string name, string viewer)
    {
        var beat = Header<Beat>(folder, name);
        return beat != null && beat.ViewerId == viewer && Id(beat.RunId) && beat.HeartbeatUtc != default &&
            beat.Status is "running" or "paused" or "starting" or "closed" or "error" ? beat : null;
    }

    private static bool KnownLayout(Folder run) =>
        run.Files.Keys.All(n => n is "run.json" or "summary.json" or "settings.json") &&
        run.Dirs.Keys.All(n => n is "history" or "snapshots") &&
        (!run.Dirs.TryGetValue("history", out var h) || h.Dirs.Count == 0 && h.Files.Keys.All(HistoryFile));

    // Only the writer creates these reserved names and the lock excludes any in-flight producer.
    // Interrupted directories can lack the manifest (written last) or already have lost some pages.
    // Recognize only subsets of the v1 layouts, never a generic recursive temporary-file glob.
    private static bool Temporary(string name, string prefix) =>
        name.StartsWith(prefix, StringComparison.Ordinal) && Id(name[prefix.Length..]);

    private static bool PartialCapture(Folder item)
    {
        static bool Numbered(string file, string prefix, int digits) =>
            file.Length == prefix.Length + digits + 5 && file.StartsWith(prefix, StringComparison.Ordinal) &&
            file.EndsWith(".json", StringComparison.Ordinal) && file[prefix.Length..^5].All(char.IsAsciiDigit);

        if (!item.Files.Keys.All(f => f is "manifest.json" or "summary.json" or "settings.json" or "viewer.json" or
            "species.json" or "actions.json" or "screenshot.png" || Numbered(f, "species-", 4))) return false;
        foreach (var (name, dir) in item.Dirs)
        {
            if (dir.Dirs.Count != 0) return false;
            if (name == "board" && dir.Files.Keys.All(f => Numbered(f, "cells-", 4))) continue;
            if (name == "selected" && dir.Files.Keys.All(f => f is "organism.json" or "dna.json" or "brain.json" or
                "learning.json" || Numbered(f, "decisions-", 2))) continue;
            return false;
        }
        return true;
    }

    private bool Recoverable(Folder area, string name, Folder item)
    {
        if (Temporary(name, ".stage-")) return area != live && PartialCapture(item);
        if (!Temporary(name, ".retired-") || area == pins) return false;
        if (area == live) return item.Dirs.Count == 0 && item.Files.Keys.All(f => f == "status.json");
        if (PartialCapture(item)) return true;
        return KnownLayout(item) && (!item.Dirs.TryGetValue("snapshots", out var shots) || shots.Files.Count == 0 &&
            shots.Dirs.All(pair => Id(pair.Key) && PartialCapture(pair.Value)));
    }

    private void Recover(Folder area)
    {
        if (area != pins)
        {
            foreach (var (name, size) in area.Files.Where(pair => Temporary(pair.Key, ".write-")).ToArray())
            {
                string path = Path.Combine(area.Path, name);
                try
                {
                    if (!Exists(path, false) || new FileInfo(path).Length != size) continue;
                    File.Delete(path);
                    area.Files.Remove(name);
                    ordinary -= size;
                    entries--;
                }
                catch (Exception ex) when (Busy(ex)) { /* Still charged; retry on the next lease. */ }
            }
        }
        foreach (var (name, item) in area.Dirs.Where(pair => Recoverable(area, pair.Key, pair.Value)).ToArray())
        {
            try
            {
                int count = CheckInventory(item);
                DeleteKnown(item.Path, item);
                area.Dirs.Remove(name);
                if (area == pins) pinned -= item.Bytes; else ordinary -= item.Bytes;
                entries -= count;
            }
            catch (Exception ex) when (Busy(ex)) { /* A partial deletion also stays charged. */ }
        }
    }

    // Withdraw the whole unit before deleting it. Never recursively delete an arbitrary directory:
    // remove only the known inventory, refusing links; a concurrent foreign file prevents rmdir.
    private void Drop(Folder parent, string name)
    {
        var item = parent.Dirs[name];
        int count = CheckInventory(item);
        string retired = Path.Combine(parent == live ? live.Path : runs.Path, ".retired-" + Guid.NewGuid().ToString("N"));
        Directory.Move(item.Path, retired);
        parent.Dirs.Remove(name);
        DeleteKnown(retired, item);
        ordinary -= item.Bytes;
        entries -= count;
    }

    // A request can arrive without taking the writer lease. Do not even rename a changed tree.
    private static int CheckInventory(Folder folder)
    {
        RequireDirectory(folder.Path);
        int seen = 0, count = 1;
        foreach (var item in new DirectoryInfo(folder.Path).EnumerateFileSystemInfos())
        {
            seen++;
            if ((item.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("Link in Observatory cleanup.");
            if (item is FileInfo file && folder.Files.TryGetValue(item.Name, out long bytes) && file.Length == bytes)
            {
                // Skip an in-use unit before withdrawing it. A reader can still race the subsequent move.
                using var probe = File.OpenHandle(file.FullName, FileMode.Open, FileAccess.Read, FileShare.None);
                count++;
            }
            else if (item is DirectoryInfo && folder.Dirs.TryGetValue(item.Name, out var child)) count += CheckInventory(child);
            else throw new IOException("Observatory tree changed during cleanup.");
        }
        if (seen != folder.Files.Count + folder.Dirs.Count) throw new IOException("Observatory entry disappeared during cleanup.");
        return count;
    }

    private static void DeleteKnown(string path, Folder item)
    {
        if (!Exists(path, true)) return;
        foreach (var (name, child) in item.Dirs) DeleteKnown(Path.Combine(path, name), child);
        foreach (string name in item.Files.Keys)
        {
            string file = Path.Combine(path, name);
            if (Exists(file, false)) File.Delete(file);
        }
        Directory.Delete(path, false);
    }
}
