#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Fistnet.Genepool.Control.Observatory;

/// <summary>One opt-in viewer. Only immutable frames and finished images cross into the writer.
/// There is no simulation handle, scene tree or command dispatcher here.</summary>
public sealed class ObservatorySession : IDisposable
{
    private sealed record Request(long Run, string Reason);
    private sealed record Packet(ObsCapture Image, string Reason);
    private readonly string viewerId = Guid.NewGuid().ToString("N");
    private readonly string root, storeId;
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly object gate = new();
    private volatile bool stopping;
    private volatile string label = "Starting";
    private ViewFrame? latest;
    private Request? request;
    private Packet? ready;
    private long rejected;

    // Owned by the writer only. At most one rendered capture waits while another is written.
    private ObsStore store = null!;
    private ObsHistory history = new();
    private ViewFrame? observed;
    private string runId = "";
    private string? latestCapture, lastError, lastReason, lastEvent;
    private long nextCapture, nextStatus, nextHistory, nextInterval, nextCleanup, nextRequestCheck;
    private bool badRequest;
    private int? writtenSeason;
    private long captures, bytesPublished, failures;
    private double readbackMs, serializeMs, publishMs;
    private string RunPath => "runs/" + runId;
    private string LivePath => "live/" + viewerId;

    private ObservatorySession(string root, string storeId)
    {
        this.root = root;
        this.storeId = storeId;
        Completion = Task.Run(WriteLoop);
    }

    public static ObservatorySession? Open()
    {
        string? path = Environment.GetEnvironmentVariable("GENEPOOL_OBSERVATORY_ROOT");
        string? id = Environment.GetEnvironmentVariable("GENEPOOL_OBSERVATORY_ID");
        return string.IsNullOrEmpty(path) || !Path.IsPathFullyQualified(path) || !Guid.TryParseExact(id, "N", out _)
            ? null : new ObservatorySession(path, id!);
    }

    public string Status => label;
    public Task Completion { get; }
    public void Dispose() => stopping = true;
    public bool WantsCapture { get { lock (gate) return !stopping && request != null; } }

    public void Offer(ViewFrame frame)
    {
        lock (gate)
        {
            if (request != null && request.Run != frame.RunId) { request = null; rejected++; }
            latest = frame;
        }
    }

    public void Pin()
    {
        lock (gate)
        {
            if (stopping || latest == null || ready != null || request?.Reason == "pin")
            {
                label = "Busy; pin not queued";
                rejected++;
                return;
            }
            // Owner priority. A pin can also satisfy an outstanding read for this viewer.
            request = new Request(latest.RunId, "pin");
            label = "Pin requested";
        }
    }

    public void Submit(ObsCapture capture)
    {
        lock (gate)
        {
            if (stopping || request == null || request.Run != capture.Frame.RunId) return;
            ready = new Packet(capture, request.Reason);
            request = null;
        }
    }

    private async Task WriteLoop()
    {
        try
        {
            store = new ObsStore(root, storeId);
            do
            {
                bool closing = stopping;
                ViewFrame? frame;
                Packet? packet;
                lock (gate) { frame = latest; packet = ready; ready = null; }
                try
                {
                    // A completed picture belongs to the old run even if a restart arrived meanwhile.
                    if (packet != null)
                    {
                        Observe(packet.Image.Frame);
                        Save(packet);
                    }
                    if (frame != null) Observe(frame);
                    if (observed != null) Tick(closing);
                }
                catch (Exception ex)
                {
                    Failure(ex);
                    if (observed != null)
                    {
                        try { using (store.Enter()) if (store.HasRun(runId)) Heartbeat(closing ? "closed" : "error"); }
                        catch (Exception) { /* Stale heartbeat is the fallback when the drive is unavailable. */ }
                    }
                    if (!closing) await Task.Delay(750).ConfigureAwait(false);
                }
                if (closing) break;
                await Task.Delay(200).ConfigureAwait(false);
            } while (true);
        }
        catch (Exception ex) { Failure(ex); }
    }

    private void Failure(Exception ex)
    {
        failures++;
        // Never export local paths or arbitrary file contents in diagnostics.
        lastError = ex.Message.StartsWith("Observatory ", StringComparison.Ordinal) &&
            !ex.Message.Contains('\\') && !ex.Message.Contains('/') && ex.Message.Length <= 180
            ? ex.Message.ReplaceLineEndings(" ") : ex.GetType().Name + ": check the folder, policy and available space.";
        label = "Error: " + lastError;
    }

    private void Observe(ViewFrame frame)
    {
        if (ReferenceEquals(observed, frame)) return;
        if (observed?.RunId != frame.RunId)
        {
            if (observed != null) Tick(true);
            string id = Guid.NewGuid().ToString("N");
            using (store.Enter())
            {
                store.Put($"runs/{id}/run.json", ObsJson.Bytes(new { schemaVersion = 1, viewerId, runId = id,
                    engineRunId = frame.RunId, startedUtc = DateTimeOffset.UtcNow, firstSeason = frame.Season,
                    build = typeof(ViewFrame).Assembly.ManifestModule.ModuleVersionId.ToString("N"), frame.Options.Seed, frame.Options.Mode }));
                store.Put($"runs/{id}/settings.json", ObsJson.Bytes(ObsSnapshot.Settings(frame.Options)));
            }
            runId = id;
            history = new ObsHistory();
            latestCapture = lastReason = lastError = lastEvent = null;
            writtenSeason = null;
            nextStatus = nextHistory = nextCleanup = 0;
            nextInterval = clock.ElapsedMilliseconds + 1000L * store.Policy.IntervalSeconds;
        }
        // The UI can deliver the image from an earlier render after newer frames were sampled.
        if (observed?.RunId == frame.RunId && observed.Season > frame.Season) return;
        observed = frame;
        string? cause = history.Observe(frame, store.Policy);
        if (cause != null) lastEvent = cause;
    }

    private void Tick(bool closing)
    {
        ViewFrame frame = observed!;
        long now = clock.ElapsedMilliseconds;
        bool flush = closing || now >= nextHistory;
        bool report = closing || now >= nextStatus;
        bool poll;
        lock (gate) poll = !closing && now >= nextCapture && request == null && ready == null;
        // Cheap existence hint. Never read or remove a request except through the checked store.
        bool requested = false;
        if (poll && now >= nextRequestCheck)
        {
            var notice = new FileInfo(Path.Combine(root, LivePath, "capture.request"));
            badRequest = notice.Exists && (notice.Attributes.HasFlag(FileAttributes.ReparsePoint) || notice.Length != 0);
            requested = notice.Exists && !badRequest;
            nextRequestCheck = now + (badRequest ? 2000 : 200);
        }
        bool interval = store.Policy.IntervalSeconds > 0 && now >= nextInterval;
        bool trigger = poll && (requested || interval || lastEvent != null);
        if (!flush && !report && !trigger) return;
        var pages = flush && writtenSeason != frame.Season ? history.Files() : null;
        using (store.Enter())
        {
            // After a prolonged sleep a different viewer may already have retired this run.
            // Re-open with a fresh ID rather than manufacturing a partial archive.
            if (!store.HasRun(runId))
            {
                observed = null;
                latestCapture = null;
                label = "Run expired; opening a new record";
                return;
            }
            if (trigger)
            {
                bool take = requested && store.TakeRequest(viewerId);
                if (requested && !take) nextRequestCheck = now + 1000;
                if (take || lastEvent != null || interval)
                {
                    lock (gate)
                    {
                        if (latest?.RunId == frame.RunId && request == null && ready == null)
                            request = new Request(frame.RunId, take ? "request" : lastEvent != null ? "event" : "interval");
                    }
                    nextInterval = now + 1000L * store.Policy.IntervalSeconds;
                    lastEvent = null;
                }
            }
            if (report)
            {
                Heartbeat(closing ? "closed" : frame.Fault != null ? "error" : frame.IsRunning ? "running" : "paused");
                nextStatus = now + 2000;
            }
            if (flush)
            {
                if (pages != null)
                    foreach (var page in pages) store.Put(RunPath + "/" + page.Key, page.Value);
                writtenSeason = frame.Season;
                nextHistory = now + 5000;
            }
            if (closing || now >= nextCleanup)
            {
                store.Maintain();
                nextCleanup = now + 60000;
            }
        }
    }

    private void Save(Packet packet)
    {
        string id = Guid.NewGuid().ToString("N");
        string path = (packet.Reason == "pin" ? "pinned/" : RunPath + "/snapshots/") + id;
        nextCapture = clock.ElapsedMilliseconds + 1000;
        var timer = Stopwatch.StartNew();
        var files = ObsSnapshot.Build(packet.Image, viewerId, runId, id, packet.Reason);
        serializeMs = timer.Elapsed.TotalMilliseconds;
        timer.Restart();
        using (store.Enter())
        {
            if (!store.HasRun(runId) && packet.Reason != "pin")
                throw new IOException("Observatory run expired before capture. Request a new snapshot.");
            store.Publish(path, files);
        }
        publishMs = timer.Elapsed.TotalMilliseconds;
        readbackMs = packet.Image.ReadbackMs;
        latestCapture = path;
        lastReason = packet.Reason;
        lastError = null;
        captures++;
        bytesPublished += files.Values.Sum(f => (long)f.Length);
        nextStatus = 0;
    }

    private void Heartbeat(string status)
    {
        ViewFrame frame = observed!;
        if (latestCapture != null && !store.HasCapture(latestCapture)) latestCapture = lastReason = null;
        const string invalid = "Invalid capture.request: expected an empty file. Its creator must correct it.";
        byte[] bytes = ObsJson.Bytes(new
        {
            schemaVersion = 1, viewerId, runId, engineRunId = frame.RunId, heartbeatUtc = DateTimeOffset.UtcNow,
            status, frame.Season, frame.Population, frame.LocalFood, frame.StoredFood, frame.Births, frame.Deaths,
            frame.ActualSeasonsPerSecond, selectedId = frame.Selected?.Id, latestCapture, lastReason, lastError = badRequest ? invalid : lastError,
            store.UsedBytes, store.Policy.BudgetMiB, captures, bytesPublished, failures,
            dropped = Interlocked.Read(ref rejected), readbackMs, serializeMs, publishMs, pending = WantsCapture
        });
        store.Put(RunPath + "/summary.json", bytes);
        store.Put(LivePath + "/status.json", bytes);
        if (badRequest) label = invalid;
        else if (lastError == null && !WantsCapture)
        {
            string action = lastReason == "pin" ? "Pinned" : lastReason == null ? "On" : "Saved";
            label = $"{action} · {store.UsedBytes / 1048576d:0.#}/{store.Policy.BudgetMiB} MiB";
        }
    }
}
