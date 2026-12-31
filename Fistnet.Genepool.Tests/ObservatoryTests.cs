#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Fistnet.Genepool.Control;
using Fistnet.Genepool.Control.Gameboard;
using Fistnet.Genepool.Control.Observatory;
using Fistnet.Genepool.Dna;

namespace Fistnet.Genepool.Tests;

internal static class ObservatoryTests
{
    public static IEnumerable<TestCase> Cases()
    {
        yield return new("observatory: UTF-8 JSON, policy bounds and store identity", "observatory", JsonAndPolicy);
        yield return new("observatory: exclusive writer, relative paths and single-use requests", "observatory", Access);
        yield return new("observatory: readers do not block viewer calls or invalidate published captures", "observatory", Readers);
        yield return new("observatory: age and count retention protect live runs, pins and foreign files", "observatory", Retention);
        yield return new("observatory: bounded publication, reserved pins and no partial captures", "observatory", Budget);
        yield return new("observatory: concurrent viewers and same-seed restarts have separate archives", "observatory", Sessions);
        yield return new("observatory: complete manifest, board and species beyond the top twelve", "observatory", Snapshot);
        yield return new("observatory: exact selected neural state and decisions, no invented observations", "observatory", Neural);
        yield return new("observatory: intervening seasons, gaps, one-shot triggers and bounded history", "observatory", History);
    }

    private static string Id() => Guid.NewGuid().ToString("N");
    private static JsonElement Json(byte[] bytes) => JsonSerializer.Deserialize<JsonElement>(bytes);
    private static ViewFrame Frame(ViewCollector collector) => collector.Capture(1, 0, "Paused", false, null, 0, 0, 20);
    private static ObsCapture Capture(ViewFrame frame, DateTimeOffset when, ViewFrame? details = null) =>
        new(frame, details ?? frame, new { tab = "Brain", zoom = 1.25 }, null, when, 0, "headless");

    // Test the store, not the launcher. Even the target of an attempted escape is inside our disposable directory.
    private sealed class Sandbox : IDisposable
    {
        private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("genepool-");
        public readonly string StoreId = Id();
        public string Root => Path.Combine(folder.FullName, "store");
        public string FileAt(string relative) => Path.Combine(Root, relative);
        public ObsStore Open() => new(Root, StoreId);

        public Sandbox(ObsPolicy? policy = null)
        {
            try
            {
                foreach (string dir in new[] { "runs", "live", "pinned" }) Directory.CreateDirectory(FileAt(dir));
                File.WriteAllBytes(FileAt("index.json"), ObsJson.Bytes(new { format = "genepool-observatory", schemaVersion = 1, storeId = StoreId }));
                File.WriteAllBytes(FileAt("policy.json"), ObsJson.Bytes(policy ?? new ObsPolicy()));
            }
            catch { Dispose(); throw; }
        }

        public void Dispose() => folder.Delete(recursive: true);
    }

    private static void Refused(Action attempt, string what)
    {
        try { attempt(); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or InvalidOperationException or UnauthorizedAccessException or JsonException) { return; }
        throw new InvalidOperationException("Accepted " + what);
    }

    private static void JsonAndPolicy()
    {
        var policy = new ObsPolicy(BudgetMiB: 8, PinMiB: 2);
        policy.Validate();
        Refused(() => (policy with { BudgetMiB = 7 }).Validate(), "undersized store");
        Refused(() => (policy with { PinMiB = 9 }).Validate(), "pins larger than store");
        Refused(() => (policy with { DominancePercent = 101 }).Validate(), "invalid trigger");
        using var box = new Sandbox(policy);
        Check.Equal(policy, ObsJson.Read<ObsPolicy>(box.FileAt("policy.json")));
        var bytes = ObsJson.Bytes(new { Label = "α → β", Choice = LearningPolicy.Gp16, Point = (X: 2, Y: 3) });
        Check.Equal((byte)'{', bytes[0], "Unexpected preamble");
        var data = Json(bytes);
        Check.Equal("α → β", data.GetProperty("label").GetString());
        Check.True(string.Equals("Gp16", data.GetProperty("choice").GetString(), StringComparison.OrdinalIgnoreCase), "Enum is not a name");
        Check.Equal(2, data.GetProperty("point").GetProperty("item1").GetInt32(), "Public field omitted");
        string large = box.FileAt("large.json");
        File.WriteAllText(large, "{}" + new string(' ', 65535));
        Refused(() => ObsJson.Read<JsonElement>(large), "JSON over the read limit");
        Refused(() => { using var held = new ObsStore(box.Root, Id()).Enter(); }, "different store ID");
        var store = box.Open();
        using (store.Enter()) Check.Equal(policy, store.Policy);
        File.WriteAllBytes(box.FileAt("index.json"), ObsJson.Bytes(new { format = "genepool-observatory", schemaVersion = 1, storeId = Id() }));
        Refused(() => { using var held = store.Enter(); }, "changed marker on re-entry");
    }

    private static void Access()
    {
        using var box = new Sandbox();
        var store = box.Open();
        string viewer = Id(), request = box.FileAt($"live/{viewer}/capture.request");
        Directory.CreateDirectory(Path.GetDirectoryName(request)!);
        File.WriteAllText(request, "not a command");
        using var held = store.Enter();
        string writer = box.FileAt(".writer.lock");
        Check.True(File.Exists(writer), "No shared writer lock");
        Refused(() => { using var other = File.Open(writer, FileMode.Open, FileAccess.ReadWrite, FileShare.None); }, "second writer");
        Refused(() => store.Put("../outside.json", "{}"u8.ToArray()), "path traversal");
        Check.True(!File.Exists(box.FileAt("../outside.json")), "Write escaped the store");
        Check.True(!store.TakeRequest(viewer), "Nonempty request acted on");
        Check.Equal("not a command", File.ReadAllText(request));
        File.WriteAllBytes(request, Array.Empty<byte>());
        Check.True(!store.TakeRequest(Id()) && store.TakeRequest(viewer) && !store.TakeRequest(viewer), "Request not scoped and single-use");
        Check.True(!File.Exists(request), "Consumed request still on disk");
    }

    private static void Run(ObsStore store, ViewFrame frame, string viewerId, string runId, DateTimeOffset startedUtc,
        DateTimeOffset heartbeatUtc, string status)
    {
        var run = new { schemaVersion = 1, runId, viewerId, engineRunId = frame.RunId, startedUtc, build = "test" };
        var summary = ObsJson.Bytes(new { schemaVersion = 1, runId, viewerId, engineRunId = frame.RunId, heartbeatUtc, status,
            frame.Season, frame.Population, latestCapture = (string?)null, lastError = (string?)null, usedBytes = store.UsedBytes });
        store.Put($"runs/{runId}/run.json", ObsJson.Bytes(run));
        store.Put($"runs/{runId}/settings.json", ObsJson.Bytes(ObsSnapshot.Settings(frame.Options)));
        store.Put($"runs/{runId}/summary.json", summary);
        store.Put($"live/{viewerId}/status.json", summary);
    }

    private static void Readers()
    {
        using var box = new Sandbox(new ObsPolicy(SnapshotsPerRun: 1));
        using var collector = new ViewCollector();
        var frame = Frame(collector);
        var limit = TimeSpan.FromSeconds(15);
        var session = OpenSession(box);
        try
        {
            session.Offer(frame);
            string[] StatusFiles() => Directory.GetFiles(box.FileAt("live"), "status.json", SearchOption.AllDirectories);
            Check.True(SpinWait.SpinUntil(() => StatusFiles().Length == 1, limit), "No initial heartbeat");
            string status = StatusFiles().Single();
            JsonElement Read(string file) => ObsJson.Read<JsonElement>(file);
            bool Saved() => Read(status).GetProperty("lastReason").GetString() == "pin";
            // Hold the old heartbeat without delete sharing. A pin forces a fresh report. Wait for the staged
            // replacement, not a guessed retry interval. Some filesystems allow the rename even while open.
            using (File.Open(status, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var viewerCalls = Task.Run(() =>
                {
                    var moving = frame with { IsRunning = true, Status = "Running" };
                    session.Offer(moving);
                    session.Pin();
                    session.Submit(Capture(moving, DateTimeOffset.UtcNow));
                });
                Check.True(viewerCalls.Wait(limit), "Viewer blocked behind a reader");
                Check.True(SpinWait.SpinUntil(() => Directory.EnumerateFiles(box.FileAt("live"), ".write-*").Any() || Saved(), limit), "Writer did not reach the status update");
            }
            Check.True(SpinWait.SpinUntil(Saved, limit), "Status did not recover after unlock");
            var updated = Read(status);
            Check.Equal("running", updated.GetProperty("status").GetString());
            Check.Equal(0L, updated.GetProperty("failures").GetInt64(), "Short read reported a write failure");
        }
        finally
        {
            session.Dispose();
            Check.True(session.Completion.Wait(limit), "Writer did not stop");
        }

        var store = box.Open();
        string viewer = Id(), run = Id(), first = Id(), second = Id(), shots = $"runs/{run}/snapshots";
        var now = DateTimeOffset.UtcNow;
        using (store.Enter())
        {
            Run(store, frame, viewer, run, now.AddMinutes(-2), now, "paused");
            store.Publish($"{shots}/{first}", ObsSnapshot.Build(Capture(frame, now.AddMinutes(-1)), viewer, run, first, "request"));
            var files = ObsSnapshot.Build(Capture(frame, now), viewer, run, second, "request");
            // Pruning the first unit may be deferred, but Publish must acknowledge the committed second unit.
            using (File.Open(box.FileAt($"{shots}/{first}/summary.json"), FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                store.Publish($"{shots}/{second}", files);
                foreach (var (name, data) in files)
                    Check.True(File.ReadAllBytes(box.FileAt($"{shots}/{second}/{name}")).SequenceEqual(data), "Incomplete publication: " + name);
            }
        }
        using (store.Enter()) store.Maintain();
        Check.True(!Directory.Exists(box.FileAt($"{shots}/{first}")) && File.Exists(box.FileAt($"{shots}/{second}/manifest.json")), "Deferred pruning did not recover");
    }

    private static void Retention()
    {
        using var box = new Sandbox(new ObsPolicy(SnapshotsPerRun: 1, CompletedRuns: 1, MaxDays: 7));
        using var collector = new ViewCollector();
        var frame = Frame(collector);
        var now = DateTimeOffset.UtcNow;
        var store = box.Open();
        string viewer = Id(), active = Id(), expired = Id(), older = Id(), newer = Id(), pin = Id(), first = Id(), second = Id();
        string snapshots = $"runs/{active}/snapshots";
        bool Exists(string run) => File.Exists(box.FileAt($"runs/{run}/run.json"));
        using (store.Enter())
        {
            Run(store, frame, viewer, active, now.AddDays(-12), now, "paused");
            Run(store, frame, Id(), expired, now.AddDays(-11), now.AddDays(-10), "closed");
            var files = ObsSnapshot.Build(Capture(frame, now.AddDays(-11)), viewer, active, pin, "pin");
            store.Publish($"pinned/{pin}", files);
            Refused(() => store.Publish($"pinned/{pin}", files), "replacement of immutable pin");
            Refused(() => store.Publish($"pinned/{Id()}", files), "manifest with different capture ID");
            store.Publish($"{snapshots}/{first}", ObsSnapshot.Build(Capture(frame, now.AddHours(-2)), viewer, active, first, "request"));
            store.Publish($"{snapshots}/{second}", ObsSnapshot.Build(Capture(frame, now.AddHours(-1)), viewer, active, second, "request"));
            store.Maintain();
        }
        Check.True(!Exists(expired), "Expired run retained even without count pressure");
        Check.True(!Directory.Exists(box.FileAt($"{snapshots}/{first}")) && File.Exists(box.FileAt($"{snapshots}/{second}/manifest.json")), "Wrong snapshot retained");
        // A fresh instance must discover the other writer's live run and pin, not rely on an in-memory cache.
        var next = box.Open();
        string stale = Id(), foreign = Id();
        using (next.Enter())
        {
            Run(next, frame, Id(), stale, now.AddDays(-5), now.AddDays(-4), "running");
            Run(next, frame, Id(), older, now.AddDays(-3), now.AddDays(-2), "closed");
            Run(next, frame, Id(), newer, now.AddDays(-1), now.AddHours(-1), "closed");
            next.Maintain();
        }
        Check.True(!Exists(older) && !Exists(stale) && Exists(newer) && Exists(active), "Completed count did not distinguish active, stale and closed runs");
        Check.True(File.Exists(box.FileAt($"pinned/{pin}/manifest.json")), "Pin pruned");
        // The metadata alone would make this run eligible for removal. A foreign file must veto it.
        using (next.Enter()) Run(next, frame, Id(), foreign, now.AddDays(-11), now.AddDays(-10), "closed");
        string note = box.FileAt($"runs/{foreign}/notes.txt");
        File.WriteAllText(note, "not ours");
        using (next.Enter()) next.Maintain();
        Check.Equal("not ours", File.ReadAllText(note), "Foreign tree damaged");
    }

    private static void Budget()
    {
        const long mib = 1024 * 1024;
        using var box = new Sandbox(new ObsPolicy(BudgetMiB: 8, PinMiB: 2));
        using var collector = new ViewCollector();
        var frame = Frame(collector);
        var now = DateTimeOffset.UtcNow;
        var store = box.Open();
        string viewer = Id(), run = Id(), snapshots = $"runs/{run}/snapshots";
        using var held = store.Enter();
        Run(store, frame, viewer, run, now.AddMinutes(-5), now, "paused");
        long Disk(string name) => Directory.EnumerateFiles(box.FileAt(name), "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);

        // Use actual complete data-only captures; stop just beyond capacity, before the count limit can intervene.
        long submitted = 0;
        var ids = new List<string>();
        while (submitted <= 6 * mib && ids.Count < store.Policy.SnapshotsPerRun)
        {
            string id = Id();
            var files = ObsSnapshot.Build(Capture(frame, now.AddSeconds(ids.Count - 60)), viewer, run, id, "request");
            store.Publish($"{snapshots}/{id}", files);
            ids.Add(id);
            submitted += files.Values.Sum(f => (long)f.Length);
            Check.True(store.UsedBytes <= 6 * mib, "Snapshots consumed the pin reserve");
        }
        Check.True(submitted > 6 * mib && !Directory.Exists(box.FileAt($"{snapshots}/{ids[0]}")), "Byte pressure did not prune the oldest capture");
        Check.True(File.Exists(box.FileAt($"{snapshots}/{ids[^1]}/manifest.json")), "Latest publication missing");
        long pinned = 0;
        var pins = new List<string>();
        for (int i = 0; i < 32; i++)
        {
            string id = Id(), path = $"pinned/{id}";
            var files = ObsSnapshot.Build(Capture(frame, now), viewer, run, id, "pin");
            long size = files.Values.Sum(f => (long)f.Length);
            if (pinned + size > 2 * mib)
            {
                bool full = false;
                try { store.Publish(path, files); }
                catch (IOException) { full = true; }
                Check.True(full && !Directory.Exists(box.FileAt(path)), "Over-budget pin visible or not rejected");
                break;
            }
            store.Publish(path, files);
            pins.Add(path);
            pinned += size;
        }
        Check.True(pins.Count is > 0 and < 32 && pins.All(p => File.Exists(box.FileAt(p + "/manifest.json"))), "A pin was evicted to make room");
        Check.Equal(pinned, Disk("pinned"), "Incomplete pin or staging leak");
        Check.Equal(Disk("runs") + Disk("live") + pinned, store.UsedBytes, "Accounting differs from managed file lengths");
    }

    // Program runs cases serially. Only the two Open calls see the temporary binding; do not touch any launcher config.
    private static ObservatorySession OpenSession(Sandbox box)
    {
        const string root = "GENEPOOL_OBSERVATORY_ROOT", id = "GENEPOOL_OBSERVATORY_ID";
        string? oldRoot = Environment.GetEnvironmentVariable(root), oldId = Environment.GetEnvironmentVariable(id);
        try
        {
            Environment.SetEnvironmentVariable(root, box.Root);
            Environment.SetEnvironmentVariable(id, box.StoreId);
            return ObservatorySession.Open() ?? throw new InvalidOperationException("Session not enabled");
        }
        finally
        {
            Environment.SetEnvironmentVariable(root, oldRoot);
            Environment.SetEnvironmentVariable(id, oldId);
        }
    }

    private static void Sessions()
    {
        using var box = new Sandbox();
        using var collector = new ViewCollector();
        var frame = Frame(collector);
        var sessions = new List<ObservatorySession>();
        void Await(Func<bool> ready, string what)
        {
            var timer = Stopwatch.StartNew();
            while (!ready())
            {
                if (timer.Elapsed > TimeSpan.FromSeconds(15))
                    throw new TimeoutException(what + ": " + string.Join("; ", sessions.Select(s => s.Status)));
                Thread.Sleep(20);
            }
        }
        JsonElement[] Status() => Directory.EnumerateFiles(box.FileAt("live"), "status.json", SearchOption.AllDirectories)
            .Select(ObsJson.Read<JsonElement>).ToArray();
        string viewer, run, other;
        try
        {
            sessions.Add(OpenSession(box));
            sessions.Add(OpenSession(box));
            var first = sessions[0];
            var second = sessions[1];
            var moving = frame with { IsRunning = true, Status = "Running" };
            first.Offer(frame);
            second.Offer(moving);
            Await(() => Status().Length == 2, "Missing live viewers");
            var statuses = Status();
            var paused = statuses.Single(s => s.GetProperty("status").GetString() == "paused");
            viewer = paused.GetProperty("viewerId").GetString()!;
            run = paused.GetProperty("runId").GetString()!;
            var running = statuses.Single(s => s.GetProperty("status").GetString() == "running");
            other = running.GetProperty("runId").GetString()!;
            Check.True(run != other && viewer != running.GetProperty("viewerId").GetString(), "Viewers collided");
            File.WriteAllBytes(box.FileAt($"live/{viewer}/capture.request"), Array.Empty<byte>());
            Await(() => first.WantsCapture, "Request not picked up");
            Check.True(!second.WantsCapture, "Other viewer took the request");
            var restart = frame with { RunId = frame.RunId + 1 };
            first.Submit(Capture(restart, DateTimeOffset.UtcNow));
            Check.True(first.WantsCapture, "Wrong run satisfied request");
            first.Submit(Capture(frame, DateTimeOffset.UtcNow));
            first.Offer(restart); // The queued picture must still be filed under the previous run.
            second.Pin();
            second.Submit(Capture(moving, DateTimeOffset.UtcNow));
            Await(() => Status().Any(s => s.GetProperty("engineRunId").GetInt64() == restart.RunId), "Restart not archived");
        }
        finally
        {
            foreach (var session in sessions) session.Dispose();
            Check.True(Task.WaitAll(sessions.Select(s => s.Completion).ToArray(), TimeSpan.FromSeconds(15)), "Writers did not close");
        }
        var dirs = Directory.GetDirectories(box.FileAt("runs"));
        Check.Equal(3, dirs.Length, "Same seed reused an archive");
        foreach (string dir in dirs)
        {
            var summary = ObsJson.Read<JsonElement>(Path.Combine(dir, "summary.json"));
            Check.Equal("closed", summary.GetProperty("status").GetString());
            Check.Equal(Path.GetFileName(dir), summary.GetProperty("runId").GetString());
            Check.True(File.Exists(Path.Combine(dir, "history/recent.json")), "History not flushed");
            var path = summary.GetProperty("latestCapture").GetString();
            if (Path.GetFileName(dir) == run) Check.True(path?.StartsWith($"runs/{run}/snapshots/", StringComparison.Ordinal) == true, "Capture crossed a restart");
            else if (Path.GetFileName(dir) == other) Check.True(path?.StartsWith("pinned/", StringComparison.Ordinal) == true, "Pin not saved");
            else Check.True(path == null && summary.GetProperty("viewerId").GetString() == viewer, "Stale capture on restart");
            if (path != null)
            {
                var manifest = ObsJson.Read<JsonElement>(box.FileAt(path + "/manifest.json"));
                Check.Equal(Path.GetFileName(dir), manifest.GetProperty("runId").GetString());
                Check.Equal(summary.GetProperty("viewerId").GetString(), manifest.GetProperty("viewerId").GetString());
            }
        }
    }

    private static void Reset(LearningPolicy learning, int population) => Board.Reset(new SimulationRunOptions
    {
        Seed = 29, Mode = SimulationMode.DeterministicReference, InitialPopulationPercent = population,
        Policy = new SimulationPolicy { Learning = learning }
    });

    private static void Snapshot()
    {
        Reset(LearningPolicy.Gp16, 10);
        using var collector = new ViewCollector();
        var details = Frame(collector);
        collector.BeginSeason();
        Board.ExecuteSingleSeason(false);
        var frame = Frame(collector);
        string viewer = Id(), run = Id(), id = Id();
        var capture = Capture(frame, DateTimeOffset.UtcNow, details);
        var files = ObsSnapshot.Build(capture, viewer, run, id, "request");
        var pages = files.ToDictionary(f => f.Key, f => Json(f.Value));
        var manifest = pages["manifest.json"];
        Check.Equal(1, manifest.GetProperty("schemaVersion").GetInt32());
        Check.Equal(viewer, manifest.GetProperty("viewerId").GetString());
        Check.Equal(run, manifest.GetProperty("runId").GetString());
        Check.Equal(id, manifest.GetProperty("captureId").GetString());
        Check.Equal(frame.Season, manifest.GetProperty("season").GetInt32());
        Check.Equal(details.Season, manifest.GetProperty("detailsSeason").GetInt32());
        Check.Equal("headless", manifest.GetProperty("imageNote").GetString());
        Check.Equal(1.25, pages["viewer.json"].GetProperty("zoom").GetDouble());
        Check.Equal(frame.Options.Seed, pages["settings.json"].GetProperty("seed").GetInt32());
        Check.True(!pages["settings.json"].TryGetProperty("randomSource", out _), "Random source leaked");
        var listed = manifest.GetProperty("files").EnumerateArray().Select(p => p.GetString()!).Order(StringComparer.Ordinal);
        Check.True(listed.SequenceEqual(files.Keys.Except(["manifest.json"]).Order(StringComparer.Ordinal)), "Manifest is not an exact inventory");
        foreach (var (name, data) in files)
            Check.True(data.Length <= 65536 && !Path.IsPathRooted(name) && !name.Contains('\\') && !name.Contains("..") &&
                !name.StartsWith("selected/", StringComparison.Ordinal), "Invalid or unexpected snapshot page: " + name);

        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var board = pages.Where(p => p.Key.StartsWith("board/", StringComparison.Ordinal)).Select(p => p.Value)
            .OrderBy(p => p.GetProperty("offset").GetInt32()).ToArray();
        Check.True(board.Length > 1 && board.SelectMany(p => p.GetProperty("cells").Deserialize<ViewCell[]>(web)!).SequenceEqual(frame.Cells), "Cells missing or reordered across pages");
        Check.True(board.SelectMany(p => p.GetProperty("published").EnumerateArray()).Select(n => n.GetSingle()).SequenceEqual(frame.Gp16.Published), "Channel order differs from board");
        if (frame.Gp16.Influence == null)
            Check.True(board.All(p => p.GetProperty("influence").ValueKind == JsonValueKind.Null), "Influence invented");
        var counts = frame.Cells.Where(c => c.OrganismId.HasValue).GroupBy(c => c.PatternKey).ToDictionary(g => g.Key, g => g.Count());
        var exported = pages.Where(p => p.Key.StartsWith("species", StringComparison.Ordinal))
            .SelectMany(p => p.Value.GetProperty("species").EnumerateArray()).ToDictionary(s => s.GetProperty("key").GetString()!, s => s.GetProperty("count").GetInt32());
        Check.True(counts.Count > frame.Patterns.Count && counts.Count == exported.Count && counts.All(p => exported[p.Key] == p.Value), "Species truncated or miscounted");
        Check.Equal(frame.SeasonActions.Count, pages["actions.json"].GetProperty("results").EnumerateArray().Sum(r => r.GetProperty("count").GetInt32()));
        Refused(() => ObsSnapshot.Build(capture with { Frame = frame with { Width = 1 } }, viewer, run, id, "request"), "incorrect board dimensions");
    }

    private static void Neural()
    {
        static void Same(IReadOnlyList<float> expected, JsonElement record, string name) =>
            Check.True(expected.Select(BitConverter.SingleToInt32Bits).SequenceEqual(record.GetProperty(name).EnumerateArray()
                .Select(n => BitConverter.SingleToInt32Bits(n.GetSingle()))), "Changed neural values: " + name);
        foreach (var rule in new[] { LearningPolicy.RepairedLegacy, LearningPolicy.Gp8, LearningPolicy.Gp16 })
        {
            Reset(rule, 1);
            using var collector = new ViewCollector();
            collector.Select(Frame(collector).Cells.First(c => c.OrganismId.HasValue).OrganismId);
            var before = Frame(collector);
            collector.BeginSeason();
            Board.ExecuteSingleSeason(false);
            var frame = Frame(collector);
            var actor = frame.Selected;
            var world = SimulationSnapshot.Capture().Sha256;
            var files = ObsSnapshot.Build(Capture(frame, DateTimeOffset.UtcNow, before), Id(), Id(), Id(), "pin");
            Check.Equal(world, SimulationSnapshot.Capture().Sha256, "Export changed the simulation");
            Check.Equal(actor.Id, Json(files["selected/organism.json"]).GetProperty("id").GetInt64());
            Check.Equal(actor.Genes.Count, Json(files["selected/dna.json"]).GetProperty("genes").GetArrayLength());
            if (rule == LearningPolicy.RepairedLegacy)
            {
                Check.True(!files.ContainsKey("selected/brain.json") && !files.ContainsKey("selected/learning.json") &&
                    !files.Keys.Any(k => k.StartsWith("selected/decisions", StringComparison.Ordinal)), "Invented neural data");
                continue;
            }
            var brain = actor.Brain;
            var turn = brain.LastTurn;
            var manifest = Json(files["manifest.json"]);
            Check.Equal(brain.Season, manifest.GetProperty("brainSeason").GetInt32());
            Check.Equal(before.Selected.Brain.Season, manifest.GetProperty("detailsBrainSeason").GetInt32());
            var present = Json(files["selected/brain.json"]);
            var decision = Json(files["selected/decisions-00.json"]);
            Same(brain.Weights, present, "weights");
            Same(brain.Activations, present, "activations");
            Same(brain.Learned, Json(files["selected/learning.json"]), "learned");
            Check.Equal(128, turn.Sensors.Count);
            Same(turn.Sensors, decision, "sensors");
            Same(turn.Weights, decision, "weights");
            Same(turn.After, decision, "after");
            Check.Equal(turn.Slot, decision.GetProperty("slot").GetInt32());
            var inference = decision.GetProperty("gp16");
            if (rule == LearningPolicy.Gp8) Check.Equal(JsonValueKind.Null, inference.ValueKind);
            else
            {
                Same(brain.Gp16.Weights, present.GetProperty("gp16"), "weights");
                Same(turn.Gp16.Received, inference, "received");
                Same(turn.Gp16.Sent, inference, "sent");
                Check.Equal(9, inference.GetProperty("sources").GetArrayLength());
            }
        }
    }

    private static void History()
    {
        using var collector = new ViewCollector();
        var history = new ObsHistory();
        var policy = new ObsPolicy(PopulationDropPercent: 50, DominancePercent: 75);
        const string a = "0,0,0,0,0,0,0,0", b = "1,1,1,1,1,1,1,1";
        ViewCell[] Cells(int count) => Enumerable.Range(0, 4).Select(x => new ViewCell(x, 0, 2, x + 1, 0, x < count ? a : b)).ToArray();
        ViewHistory Point(int season) => new(season, season == 1 ? 2 : 4, 8, 0, season >= 2 ? 2 : 0, season >= 1 ? 2 : 0, 3L * season);
        var start = Frame(collector) with { Width = 4, Height = 1, Cells = Cells(2), Population = 4, History = [Point(0)] };
        Check.True(history.Observe(start, policy) == null, "Spurious first event");
        var recovered = start with { Season = 2, History = [Point(0), Point(1), Point(2)] };
        Check.Equal("populationDrop", history.Observe(recovered, policy), "Intervening drop missed");
        Check.True(history.Observe(recovered, policy) == null, "Repeated frame retriggered");
        // The worker never supplied season 3. Season 1 had a chart point, but no species or neural sample.
        var leader = start with { Season = 4, Cells = Cells(3), History = [Point(4)],
            Gp16 = new ViewGp16Frame(4, [1, 0, 0, 0, -0.5f, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0], null!) };
        Check.Equal("dominance", history.Observe(leader, policy));
        Check.True(history.Observe(leader with { Season = 5, History = [Point(5)], Gp16 = null }, policy) == null, "Continuing dominance retriggered");
        var files = history.Files();
        JsonElement Page(string name) => Json(files[$"history/{name}.json"]);
        var recent = Page("recent");
        Check.Equal(1, recent.GetProperty("missingSeasons").GetInt32());
        Check.True(recent.GetProperty("rows").EnumerateArray().Select(r => r[0].GetInt32()).SequenceEqual(new[] { 0, 1, 2, 4, 5 }), "Season invented, lost or repeated");
        var events = Page("events").GetProperty("rows");
        Check.Equal(2, events.GetArrayLength());
        Check.Equal(1, events[0].GetProperty("season").GetInt32(), "Trigger mislabeled with delivery season");
        Check.Equal(a, events[1].GetProperty("key").GetString());
        var samples = Page("samples").GetProperty("rows");
        Check.Equal(4, samples.GetArrayLength());
        var gp = samples[2].GetProperty("gp16");
        Check.Equal(0.5, gp.GetProperty("publishedSum")[0].GetDouble());
        Check.Equal(1.5, gp.GetProperty("publishedAbsSum")[0].GetDouble());
        Check.Equal(JsonValueKind.Null, gp.GetProperty("influence").ValueKind, "No comparison is not zero changes");

        // Feed rolling chart windows, not 100,000 full board frames. The first ten points span eleven seasons.
        void Feed(int first, int end)
        {
            for (int i = first; i <= end; i += 200)
            {
                var points = Enumerable.Range(i, Math.Min(200, end - i + 1)).Select(Point).ToArray();
                history.Observe(start with { Season = points[^1].Season, History = points }, policy);
            }
        }
        Feed(6, 1001);
        files = history.Files();
        var firstTen = Page("tens").GetProperty("rows")[0];
        Check.True(firstTen.EnumerateArray().Take(6).Select(n => n.GetInt32()).SequenceEqual(new[] { 0, 10, 10, 2, 4, 38 }), "Wrong compacted coverage, extrema or sum");
        Check.Equal(30, firstTen[14].GetInt32(), "Cumulative actions were summed instead of sampled at the end");
        Feed(1002, 100101);
        files = history.Files();
        recent = Page("recent");
        int fine = recent.GetProperty("rows").GetArrayLength(), tens = Page("tens").GetProperty("rows").GetArrayLength();
        int hundreds = Page("hundreds").GetProperty("rows").GetArrayLength();
        Check.True(fine <= 1000 && tens <= 900 && hundreds <= 900 && Page("samples").GetProperty("rows").GetArrayLength() <= 256, "Unbounded history");
        Check.Equal(100101, fine + 10 * tens + 100 * hundreds + recent.GetProperty("discardedPoints").GetInt32(), "History lost points silently");
        Check.Equal(100101, recent.GetProperty("rows")[fine - 1][0].GetInt32(), "Latest point lost");
    }
}
