#nullable enable
using System.Text.Json;
using Fistnet.Genepool.Control;
using Fistnet.Genepool.Control.Observatory;
using Fistnet.Genepool.Dna;
using Godot;
using Env = System.Environment;

namespace Fistnet.Genepool.GodotViewer.Verification;

public partial class VerificationRunner
{
    /// <summary>A real window, worker and file consumer. Never use an inherited Observatory or change launcher configuration.</summary>
    private async Task ObservatoryChecks()
    {
        if (!gpu) throw new InvalidOperationException("Observatory verification requires a rendered Godot window.");
        viewer!.QueueFree(); await Frames(2); viewer = null;
        GetTree().Root.Size = BrainWindow;

        const string rootKey = "GENEPOOL_OBSERVATORY_ROOT", idKey = "GENEPOOL_OBSERVATORY_ID";
        string? oldRoot = Env.GetEnvironmentVariable(rootKey), oldId = Env.GetEnvironmentVariable(idKey);
        string storeId = Guid.NewGuid().ToString("N");
        string root = ObservatoryScratch(storeId);
        measurements.Add(new { kind = "observatory_scratch", folder = ".tools/" + Path.GetFileName(root), storeId });
        try
        {
            Env.SetEnvironmentVariable(rootKey, root);
            Env.SetEnvironmentVariable(idKey, storeId);
            Main main = await BrainWorld(LearningPolicy.Gp16, 0);
            var badge = Control<Label>("ObservatoryStatus");
            Check("Live viewer shows the Observatory pin shortcut", badge.IsVisibleInTree() && badge.Text.Contains("F8"), badge.Text);
            main.SpeedBox.Select(1); main.SpeedBox.EmitSignal(OptionButton.SignalName.ItemSelected, 1L);
            main.SetViewMode(ViewMode.Original2D);
            main.MarkersToggle.ButtonPressed = false;
            ViewFrame initial = main.DisplayedFrame!;
            ViewCell pick = initial.Cells.Where(c => c.OrganismId.HasValue)
                .OrderBy(c => Math.Abs(c.X - 50) + Math.Abs(c.Y - 50)).First();
            await BrainPick(main, pick);
            Check("Observatory starts a selected GP16 world at seed 29", main.HasSimulation && initial.Options.Seed == 29 &&
                initial.Gp16 != null && main.SelectedId == pick.OrganismId && main.BrainTab.IsVisibleInTree());

            Press(main.RunButton);
            await WaitFor(() => main.DisplayedFrame is { IsRunning: true, Season: >= 2 }, "Observatory Run", 20);
            Press(main.PauseButton);
            await WaitFor(() => main.DisplayedFrame is { Status: "Paused" } && main.PendingCommand == 0, "Observatory Pause", 20);
            ViewFrame paused = main.DisplayedFrame!;
            Check("Pause retains the selected organism and watched GP16 turns", paused.RunId == initial.RunId &&
                paused.Selected?.Id == pick.OrganismId && paused.Selected?.Brain?.LastTurn?.Gp16 != null);
            // Give the throttled details panel time to catch up with the completed season.
            await Delay(.65); await Frames(3);
            string live = await ObservatoryPublication(Path.Combine(root, "live"), "status.json");
            string viewerId = Path.GetFileName(live);
            string runId = await ObservatoryRun(root, viewerId, paused);
            string state = SimulationSnapshot.Capture().Sha256;

            foreach (bool pressed in new[] { true, false })
                Input.ParseInputEvent(new InputEventKey { Keycode = Godot.Key.F8, PhysicalKeycode = Godot.Key.F8,
                    Pressed = pressed, WindowId = GetWindow().GetWindowId() });
            Input.FlushBufferedEvents();
            string pin = await ObservatoryPublication(Path.Combine(root, "pinned"), "manifest.json");
            CheckObservatoryCapture(pin, "pin", viewerId, runId, paused);

            // Use the documented external interface, not a call into the session or its worker.
            string request = Path.Combine(live, "capture.request");
            ObservatoryCreate(request, Array.Empty<byte>());
            string snapshot = await ObservatoryPublication(Path.Combine(root, "runs", runId, "snapshots"), "manifest.json");
            CheckObservatoryCapture(snapshot, "request", viewerId, runId, paused);
            Check("An empty request was consumed without replacing the pin", !File.Exists(request) &&
                Path.GetFileName(pin) != Path.GetFileName(snapshot) && File.Exists(Path.Combine(pin, "manifest.json")));
            Check("Both captures preserve paused world state and RNGs", main.DisplayedFrame is { Status: "Paused" } same &&
                same.RunId == paused.RunId && same.Season == paused.Season && SimulationSnapshot.Capture().Sha256 == state);

            Press(main.RunButton);
            await WaitFor(() => main.DisplayedFrame is { IsRunning: true } f && f.Season > paused.Season && main.PendingCommand == 0,
                "Observatory resume before live restart", 20);
            Press(main.RestartButton);
            await WaitFor(() => main.DisplayedFrame is { Status: "Paused", Season: 0 } f && f.RunId != paused.RunId && main.PendingCommand == 0,
                "Observatory live restart", 20);
            ViewFrame restarted = main.DisplayedFrame!;
            string nextRun = await ObservatoryRun(root, viewerId, restarted);
            Check("Live restart archives the first run, retains its pin and starts a distinct run for the same viewer",
                runId != nextRun && restarted.Options.Seed == initial.Options.Seed && restarted.Selected == null &&
                ObservatoryJson(Path.Combine(root, "runs", runId, "summary.json")).GetProperty("status").GetString() == "closed" &&
                File.Exists(Path.Combine(pin, "screenshot.png")) && File.Exists(Path.Combine(snapshot, "manifest.json")));
            measurements.Add(new { kind = "observatory_window", viewerId, runId, nextRun, seed = initial.Options.Seed,
                selectedId = pick.OrganismId, pausedSeason = paused.Season, pin = Path.GetFileName(pin), request = Path.GetFileName(snapshot) });
            await Gp16End(main);
            JsonElement closed = ObservatoryJson(Path.Combine(live, "status.json"));
            Check("Shutdown closes the restarted run", closed.GetProperty("runId").GetString() == nextRun &&
                closed.GetProperty("status").GetString() == "closed");
        }
        finally
        {
            Env.SetEnvironmentVariable(rootKey, oldRoot);
            Env.SetEnvironmentVariable(idKey, oldId);
        }
    }

    private async Task<string> ObservatoryRun(string root, string viewerId, ViewFrame frame)
    {
        string path = Path.Combine(root, "live", viewerId, "status.json");
        JsonElement status = default;
        await WaitFor(() =>
        {
            status = ObservatoryJson(path);
            return status.GetProperty("status").GetString() == "paused" && status.GetProperty("engineRunId").GetInt64() == frame.RunId &&
                status.GetProperty("season").GetInt32() == frame.Season;
        }, $"Observatory status for paused engine run {frame.RunId}, season {frame.Season}", 15);
        string runId = status.GetProperty("runId").GetString()!;
        Check($"Live identity and population at season {frame.Season}", Guid.TryParseExact(runId, "N", out _) &&
            status.GetProperty("viewerId").GetString() == viewerId && status.GetProperty("population").GetInt32() == frame.Population);
        JsonElement run = ObservatoryJson(Path.Combine(root, "runs", runId, "run.json"));
        Check($"Run metadata agrees with the viewer at season {frame.Season}", run.GetProperty("runId").GetString() == runId &&
            run.GetProperty("viewerId").GetString() == viewerId && run.GetProperty("engineRunId").GetInt64() == frame.RunId);
        return runId;
    }

    private async Task<string> ObservatoryPublication(string parent, string marker)
    {
        string? found = null;
        await WaitFor(() =>
        {
            string badge = Control<Label>("ObservatoryStatus").Text;
            if (badge.Contains("Error:")) throw new InvalidOperationException(badge);
            if (!Directory.Exists(parent)) return false;
            ObservatoryDirectory(parent);
            found = Directory.EnumerateDirectories(parent).SingleOrDefault(d => Guid.TryParseExact(Path.GetFileName(d), "N", out _) &&
                File.Exists(Path.Combine(d, marker)));
            return found != null;
        }, $"Observatory publication: {Path.GetFileName(parent)}/{marker}", 20);
        return found!;
    }

    private void CheckObservatoryCapture(string folder, string reason, string viewerId, string runId, ViewFrame frame)
    {
        JsonElement manifest = ObservatoryJson(Path.Combine(folder, "manifest.json"));
        Check($"{reason}: manifest identifies the paused frame", manifest.GetProperty("schemaVersion").GetInt32() == 1 &&
            manifest.GetProperty("reason").GetString() == reason && manifest.GetProperty("captureId").GetString() == Path.GetFileName(folder) &&
            manifest.GetProperty("viewerId").GetString() == viewerId && manifest.GetProperty("runId").GetString() == runId &&
            manifest.GetProperty("engineRunId").GetInt64() == frame.RunId && manifest.GetProperty("selectedId").GetInt64() == frame.Selected.Id &&
            manifest.GetProperty("season").GetInt32() == frame.Season && manifest.GetProperty("detailsSeason").GetInt32() == frame.Season);
        var files = manifest.GetProperty("files").EnumerateArray().Select(p => p.GetString()).ToHashSet();
        string[] required = { "screenshot.png", "summary.json", "viewer.json", "selected/organism.json", "selected/brain.json" };
        Check($"{reason}: screenshot and selection are listed and present", required.All(f => files.Contains(f) && File.Exists(Path.Combine(folder, f))),
            manifest.GetProperty("imageNote").GetString());
        JsonElement view = ObservatoryJson(Path.Combine(folder, "viewer.json"));
        JsonElement brain = ObservatoryJson(Path.Combine(folder, "selected", "brain.json"));
        Check($"{reason}: viewer and selected GP16 data match the displayed brain", !view.GetProperty("isRunning").GetBoolean() &&
            view.GetProperty("season").GetInt32() == frame.Season && view.GetProperty("brainTab").GetBoolean() &&
            view.GetProperty("selectedId").GetInt64() == frame.Selected.Id && !view.GetProperty("selectionPending").GetBoolean() &&
            brain.GetProperty("id").GetInt64() == frame.Selected.Id && brain.GetProperty("turnCount").GetInt32() == frame.Selected.Brain.Turns.Count &&
            brain.GetProperty("lastTurnSeason").GetInt32() == frame.Selected.Brain.LastTurn.Season &&
            brain.GetProperty("gp16").GetProperty("activations").EnumerateArray().Select(v => v.GetSingle()).SequenceEqual(frame.Selected.Brain.Gp16.Activations));
        byte[] png = ObservatoryBytes(Path.Combine(folder, "screenshot.png"), 3_750_000);
        using var image = new Image();
        using var window = GetViewport().GetTexture().GetImage();
        Check($"{reason}: a readable full-window PNG", image.LoadPngFromBuffer(png) == Error.Ok && image.GetSize() == window.GetSize() &&
            image.GetSize() == BrainWindow, $"{png.Length} bytes, {image.GetSize()}");
        // The live status label can change. Compare the paused board itself, not the entire UI.
        var board = viewer!.BoardView;
        var colors = new HashSet<string>();
        int matches = 0, samples = 0;
        for (int y = 2; y < frame.Height; y += 5)
            for (int x = 2; x < frame.Width; x += 5)
            {
                Vector2I p = (Vector2I)(board.GlobalPosition + board.CellCenter(x, y));
                string color = image.GetPixel(p.X, p.Y).ToHtml(false);
                colors.Add(color); samples++;
                if (window.GetPixel(p.X, p.Y).ToHtml(false) == color) matches++;
            }
        Check($"{reason}: screenshot matches paused board pixels", colors.Count > 3 && matches >= samples * .95,
            $"{matches}/{samples} sample centers match; {colors.Count} colors");
    }

    // Evidence stays in a new ignored folder. All test writes are create-only, with no recursive cleanup.
    private static string ObservatoryScratch(string storeId)
    {
        string repo = Path.GetFullPath(Path.Combine(ProjectSettings.GlobalizePath("res://"), ".."));
        ObservatoryDirectory(repo);
        string tools = Directory.CreateDirectory(Path.Combine(repo, ".tools")).FullName;
        ObservatoryDirectory(tools);
        string root = Path.Combine(tools, "obs-" + storeId);
        if (Path.Exists(root)) throw new IOException("Observatory scratch folder already exists.");
        Directory.CreateDirectory(root);
        ObservatoryCreate(Path.Combine(root, "index.json"), ObsJson.Bytes(new { format = "genepool-observatory", schemaVersion = 1, storeId }));
        ObservatoryCreate(Path.Combine(root, "policy.json"), ObsJson.Bytes(new ObsPolicy()));
        foreach (string name in new[] { "live", "runs", "pinned" }) Directory.CreateDirectory(Path.Combine(root, name));
        return root;
    }

    private static void ObservatoryDirectory(string path)
    {
        // Match ObsStore: include every directory below the drive, without requiring access to the drive root itself.
        string drive = Path.GetPathRoot(path)!;
        if (!Path.IsPathFullyQualified(path) || drive.Length != 3 || drive == path) throw new IOException("Expected a local test directory.");
        string current = drive;
        foreach (string part in path[drive.Length..].Split(Path.DirectorySeparatorChar))
        {
            current = Path.Combine(current, part);
            if ((File.GetAttributes(current) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory)
                throw new IOException("Unsafe Observatory test directory.");
        }
    }

    private static void ObservatoryCreate(string path, byte[] bytes)
    {
        ObservatoryDirectory(Path.GetDirectoryName(path)!);
        using var file = new FileStream(path, FileMode.CreateNew, System.IO.FileAccess.Write, FileShare.Read | FileShare.Delete);
        file.Write(bytes);
    }

    private static JsonElement ObservatoryJson(string path) => JsonSerializer.Deserialize<JsonElement>(ObservatoryBytes(path, 65_536));

    private static byte[] ObservatoryBytes(string path, int limit)
    {
        ObservatoryDirectory(Path.GetDirectoryName(path)!);
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new IOException("Unsafe Observatory test file.");
        // Do not block a concurrent atomic status replacement on Windows.
        using var file = new FileStream(path, FileMode.Open, System.IO.FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (file.Length < 1 || file.Length > limit) throw new InvalidDataException($"Invalid length for {Path.GetFileName(path)}: {file.Length}");
        byte[] bytes = new byte[(int)file.Length]; file.ReadExactly(bytes); return bytes;
    }
}
