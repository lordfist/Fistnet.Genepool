using System.Diagnostics;
using Fistnet.Genepool.Control;
using Fistnet.Genepool.Control.Presentation;
using Godot;
using DnaCommon = Fistnet.Genepool.Dna.Common;

namespace Fistnet.Genepool.GodotViewer.Verification;

/// <summary>Marks over the Full 3D board, and movement in worlds that a real worker calculates.</summary>
public partial class VerificationRunner
{
    private readonly SortedDictionary<string, int> observedNames = new();
    private int observedSeason, observedActions, unplacedActors, wrongSlots, movedFrames;

    /// <summary>One action of every organism, mostly with its effect, at a neighbouring cell. A full board leaves nowhere to move.</summary>
    private static (long, ViewAction)[] EveryoneActs(ViewFrame world, int season)
    {
        var random = new Random(61);
        return world.Cells.Where(cell => cell.OrganismId.HasValue).Select(cell =>
        {
            int slot = random.Next(8), type = Full3DView.SlotType(cell.ColorArgb, slot), x = cell.X + random.Next(-1, 2), y = cell.Y + random.Next(-1, 2);
            return (cell.OrganismId!.Value, Recorded(type, slot, x, y, type != 1 && random.Next(4) > 0, season) with { SourceX = cell.X, SourceY = cell.Y, DestinationX = cell.X, DestinationY = cell.Y });
        }).ToArray();
    }

    private async Task Full3DMarkChecks()
    {
        Main main = viewer!; Full3DView view = main.FullView;
        ViewFrame world = Full3DFixture(10_000, 1) with { RunId = motionRun++, Season = 71, Selected = null! };
        var actions = EveryoneActs(world, 71); world = WithActions(world, 71, actions);
        main.DisplayFrame(world, true);
        foreach (int level in new[] { 1, 2, 4 })
        {
            view.SetPreset(Full3DPreset.Oblique); view.SetDetailLevel(level); await Frames(2);
            Check($"no marks at level {level} without a selection", view.DetailLevel == level && view.ActionCueCount == 0, "marks=" + view.ActionCueCount);
        }
        foreach (var (preset, x, y) in new[] { (Full3DPreset.Oblique, 50f, 50f), (Full3DPreset.Side, 50f, 50f), (Full3DPreset.Side, 3f, 88f) })
        {
            view.SetPreset(preset); view.SetDetailLevel(3); view.CenterOn(x, y); await Frames(2);
            // Counted with Godot's own projection: the actor's cell is in the picture and at least 32 pixels wide.
            int sure = 0, possible = 0, small = 0, flat = 0;
            foreach (ViewCell cell in world.Cells.Where(cell => cell.OrganismId.HasValue))
            {
                Vector3 At(float across, float along) => new(cell.X + across, 0, cell.Y + along);
                if (view.BoardCamera.IsPositionBehind(At(.5f, .5f))) continue;
                bool inside = InNativeImage(view, At(.5f, .5f)), near = inside || Enumerable.Range(0, 81).Any(i => !view.BoardCamera.IsPositionBehind(At(i % 9 / 8f, i / 9 / 8f)) && InNativeImage(view, At(i % 9 / 8f, i / 9 / 8f), 2));
                float pixels = view.BoardCamera.UnprojectPosition(At(1, .5f)).DistanceTo(view.BoardCamera.UnprojectPosition(At(0, .5f))) * view.Size.X / view.BoardViewport.Size.X;
                // Towards the horizon cells look flat, and their marks would pile up.
                float height = !near || view.BoardCamera.IsPositionBehind(At(.5f, 1)) ? 100 : (view.BoardCamera.UnprojectPosition(At(.5f, 1)).Y - view.BoardCamera.UnprojectPosition(At(.5f, 0)).Y) * view.Size.Y / view.BoardViewport.Size.Y;
                if (inside && pixels > 32.1f && height > Full3DView.MarkedCellHeight + .1f) sure++;
                if (inside && pixels > 32.1f && height < Full3DView.MarkedCellHeight - .1f) flat++;
                // A cell cut by the corner of the picture may count although no ground point of it is visible.
                if (near && pixels > 31.9f && height > Full3DView.MarkedCellHeight - .1f) possible++; else if (near && pixels < 32) small++;
            }
            Check($"level 3 marks every visible cell that is at least 32 pixels wide and 12 high: {preset} at {x},{y}", view.ActionCueCount >= sure && view.ActionCueCount <= possible + 4 && sure > 100 && small > 0 && flat > 0 == (preset == Full3DPreset.Side),
                $"marks={view.ActionCueCount}; centre in view={sure}; any ground in view={possible}; visible but smaller={small}; wide enough but too flat={flat}");
        }
        view.SetPreset(Full3DPreset.Oblique); view.SetDetailLevel(3); view.CenterOn(50, 50); await Frames(2); int marks = view.ActionCueCount;
        main.DisplayFrame(world with { IsRunning = true, Status = "Running" }, true); await Delay(1);
        Check("marks stay until the next season, running or paused", view.ActionCueCount == marks && marks > 0, $"before={marks}; after a second={view.ActionCueCount}");
        main.DisplayFrame(WithActions(world, 72, actions), true); await Frames(2);
        Check("a new season removes the marks of the last one", view.ActionCueCount == 0, "marks=" + view.ActionCueCount);

        ViewCell chosen = world.Cells.First(cell => cell.OrganismId.HasValue && cell.X > 50 && cell.Y > 50);
        main.DisplayFrame(world with { RunId = motionRun++ }, true); main.SelectCell(chosen.X, chosen.Y); view.FocusSelection(); await Frames(2);
        int focused = view.ActionCueCount; main.MarkersToggle.ButtonPressed = false; await Frames(2); int off = view.ActionCueCount; view.SetDetailLevel(3); await Frames(2); off += view.ActionCueCount;
        main.MarkersToggle.ButtonPressed = true; await Frames(2);
        Check("level 4 marks the selected organism only, and the Actions box removes all marks", focused == 1 && off == 0 && view.ActionCueCount > 100, $"focused={focused}; off={off}");

        // The organ stays still because its slot changed, but the outcome is still marked.
        ViewFrame before = ShowRestingWorld((50, 50, Dna(3, 1, 0))); view.SetPreset(Full3DPreset.Oblique); view.CenterOn(50.5f, 50.5f);
        main.DisplayFrame(WithActions(before with { Cells = WithOrganisms(before, (50, 50, Dna(5, 1, 0))).Cells }, 71, (5051, Recorded(3, 1, 52, 50))), true); await Frames(2);
        Check("an outcome whose slot has changed keeps its mark and moves nothing", view.ActionCueCount == 1 && !view.IsMoving);
        if (!gpu) return;
        using Image marked = BoardImage(); main.MarkersToggle.ButtonPressed = false; await Frames(2); using Image plain = BoardImage(); main.MarkersToggle.ButtonPressed = true;
        Vector2 from = view.BoardCamera.UnprojectPosition(new Vector3(50.5f, 0, 50.5f)), to = view.BoardCamera.UnprojectPosition(new Vector3(52.5f, 0, 50.5f));
        var arrow = new Difference(marked, plain);
        Check("the mark points from the actor to the recorded cell", arrow.Count > 20 && arrow.Bounds.Position.X >= from.X - 2 && arrow.Bounds.End.X >= to.X - 8 && arrow.Bounds.End.X <= to.X + 30 &&
            arrow.Bounds.Grow(6).HasPoint(new Vector2((from.X + to.X) / 2, from.Y)), $"from={from}; to={to}; mark={arrow.Bounds}; pixels={arrow.Count}");

        await MutedMarkCheck();
        ViewFrame followed = ViewerFixtures.Create(1000, run: motionRun++); main.DisplayFrame(followed, true); main.MarkersToggle.ButtonPressed = false;
        ViewAction[] path = BoardPresentation.MovementTrail(followed.Selected, 100, 100).ToArray(); var pictures = new Dictionary<int, int>(); Rect2 seen = default, expected = default;
        foreach (int level in new[] { 2, 3, 4 })
        {
            view.SetPreset(Full3DPreset.Oblique); view.SetDetailLevel(level); view.CenterOn(followed.Selected.X + .5f, followed.Selected.Y + .5f); await Frames(2); using Image without = BoardImage();
            main.TrailToggle.ButtonPressed = true; await Frames(2); using Image with = BoardImage(); main.TrailToggle.ButtonPressed = false;
            // The trail is a faint line, partly over bodies of nearly its own colour.
            var trail = new Difference(with, without, 3); pictures[level] = trail.Count;
            if (level != 3) continue;
            seen = trail.Bounds; expected = PixelBounds(view, path.SelectMany(step => new[] { new Vector3(step.SourceX + .5f, 0, step.SourceY + .5f), new Vector3(step.DestinationX + .5f, 0, step.DestinationY + .5f) }));
        }
        main.MarkersToggle.ButtonPressed = true;
        Check("the Selected trail shows the completed moves of the selected organism from level 3 on", path.Length > 1 && pictures[2] == 0 && pictures[3] > 10 && pictures[4] > 10 && BoundsError(seen, expected) < 5,
            $"moves={path.Length}; changed pixels at levels 2/3/4={string.Join('/', pictures.Values)}; seen {seen}, expected {expected}");
    }

    /// <summary>Muted marks are quieter than in Habitat, equally strong during a movement and after it, and still there for every cell.</summary>
    private async Task MutedMarkCheck()
    {
        Main main = viewer!; Full3DView view = main.FullView; SelectLayerThroughUi(main, 0); Node2D overlay = view.BoardViewport.GetNode<Node2D>("Full3DSelection");
        ViewFrame world = WithFood(WithOrganisms(Full3DFixture(0, 1), Enumerable.Range(0, 24).Select(i => (39 + i % 6 * 4, 45 + i / 6 * 3, 0x053977)).ToArray()), (_, _) => 5) with { RunId = motionRun++, Season = 70, SeasonActions = System.Array.Empty<ViewObservedAction>() };
        main.DisplayFrame(world, true); view.SetPreset(Full3DPreset.Oblique); view.SetDetailLevel(3); view.CenterOn(50, 50); motionTime += 1; await Frames(2); ViewCell[] actors = world.Cells.Where(cell => cell.OrganismId.HasValue).ToArray();
        main.DisplayFrame(WithActions(world, 71, actors.Select((cell, i) => (cell.OrganismId!.Value, Recorded(i % 8, i % 8, cell.X + 1, cell.Y, i % 8 != 1 && i / 8 != 1) with { SourceX = cell.X, SourceY = cell.Y, DestinationX = cell.X, DestinationY = cell.Y })).ToArray()), true);
        double start = motionTime; var strongest = new List<float>(); int fewest = int.MaxValue; bool moved = false;
        foreach (double moment in new[] { PeakSeconds, 1 })
        {
            motionTime = start + moment; await Frames(2); moved |= view.IsMoving; using Image with = BoardImage(); overlay.Visible = false; await Frames(2); using Image without = BoardImage(); overlay.Visible = true;
            byte[] a = with.GetData(), b = without.GetData(); int width = with.GetWidth(); Color food = BoardView3D.FoodColor(5); var changes = new List<int>(); var found = new int[actors.Length];
            Vector2[] centres = actors.Select(cell => view.BoardCamera.UnprojectPosition(new Vector3(cell.X + .5f, 0, cell.Y + .5f))).ToArray();
            for (int i = 0; i < a.Length / 3; i++)
            {
                int change = Math.Max(Math.Abs(a[i * 3] - b[i * 3]), Math.Max(Math.Abs(a[i * 3 + 1] - b[i * 3 + 1]), Math.Abs(a[i * 3 + 2] - b[i * 3 + 2]))); if (change < 8) continue;
                var pixel = new Vector2(i % width, i / width); found[Enumerable.Range(0, centres.Length).MinBy(c => centres[c].DistanceSquaredTo(pixel))]++;
                // Tissue can differ more from a mark than the ground does.
                if (ColorDistance(new Color(b[i * 3] / 255f, b[i * 3 + 1] / 255f, b[i * 3 + 2] / 255f), food) < .08f) changes.Add(change);
            }
            // Where two lines of a mark cross, both count, so the few strongest pixels say nothing.
            changes.Sort(); strongest.Add(changes[changes.Count * 9 / 10] / 255f); fewest = Math.Min(fewest, found.Min());
        }
        SelectLayerThroughUi(main, 1);
        Check("muted marks are quiet, do not change with the movement and are visible for every cell", moved && fewest >= 10 && strongest.All(value => value is >= .06f and <= .20f) && MathF.Abs(strongest[0] - strongest[1]) < .02f,
            $"change of the ground by all but the strongest tenth of the pixels while moving={strongest[0]:0.000}, at rest={strongest[1]:0.000}; fewest pixels of one mark={fewest}");
    }

    /// <summary>Collects what a real worker records, once per displayed season.</summary>
    private void Observe(ViewFrame shown)
    {
        if (viewer!.FullView.IsMoving) movedFrames++;
        if (shown.Season == observedSeason) return;
        observedSeason = shown.Season;
        var places = shown.Cells.Where(cell => cell.OrganismId.HasValue).ToDictionary(cell => cell.OrganismId!.Value);
        foreach (ViewObservedAction item in shown.SeasonActions)
        {
            ViewAction action = item.Action; observedActions++;
            observedNames[action.Action] = observedNames.GetValueOrDefault(action.Action) + 1;
            int type = Full3DView.ActionType(action.Action);
            if (type < 0 != action.Slot < 0) wrongSlots++;
            if (!places.TryGetValue(item.OrganismId, out ViewCell cell)) continue;
            // The view looks for a living actor only where its record says that it is.
            if ((cell.X, cell.Y) != (action.Moved ? (action.DestinationX, action.DestinationY) : (action.SourceX, action.SourceY))) unplacedActors++;
        }
    }

    private void Full3DObservedNamesCheck(string world)
    {
        string[] unknown = observedNames.Keys.Where(name => name != "Wait" && Full3DView.ActionType(name) < 0).ToArray();
        Check($"every action a real run records is recognised, and its living actor stands where the record says: {world}", observedActions > 100 && unknown.Length == 0 && wrongSlots == 0 && unplacedActors == 0,
            $"actions={observedActions}; {string.Join(", ", observedNames.Select(item => $"{item.Key} {item.Value}"))}; unknown={string.Join(',', unknown)}; slot without a name={wrongSlots}; actor elsewhere={unplacedActors}");
        observedNames.Clear(); observedActions = wrongSlots = unplacedActors = 0;
    }

    /// <summary>The same world calculated without any viewer.</summary>
    private async Task<(string State, string Random, long Draws)> WithoutViewer(int seed, int seasons)
    {
        using var runner = new SimulationRunner(new SimulationRunOptions { Mode = SimulationMode.DeterministicReference, Seed = seed });
        await runner.Ready; runner.SetSpeed(null);
        for (int season = 8; season <= seasons; season += 8)
        {
            runner.Step(8);
            await WaitFor(() => runner.LatestFrame is { Status: "Paused" } frame && frame.Season == season, "world without a viewer", 60);
        }
        var result = (SimulationSnapshot.Capture().Sha256, DnaCommon.RandomSource.State, DnaCommon.RandomSource.DrawCount);
        await runner.StopAsync().WaitAsync(TimeSpan.FromSeconds(10));
        return result;
    }

    /// <summary>A running world at the offered speeds: glides end in time, a pause becomes completely still, and resuming replays nothing.</summary>
    private async Task Full3DLiveSpeedChecks(Main main)
    {
        Full3DView view = main.FullView; view.SetPreset(Full3DPreset.Oblique);
        foreach (var (item, name, seconds) in new[] { (0, "1 season/s", 4.0), (1, "5 seasons/s", 3.0), (2, "15 seasons/s", 3.0), (5, "Fastest", 3.0) })
        {
            // Seasons arrive unevenly, so a glide can still be replaced early now and then; none is longer than the rule allows.
            // The first glide after a change of speed has nothing to guess from and is held to the rule only.
            main.SpeedBox.Select(item); main.SpeedBox.EmitSignal(OptionButton.SignalName.ItemSelected, (long)item); await Frames(2);
            main.RunButton.EmitSignal(Button.SignalName.Pressed);
            await WaitFor(() => main.DisplayedFrame!.IsRunning && main.PendingCommand == 0, "running at " + name, 10);
            int season = main.DisplayedFrame!.Season, shown = 0, cut = 0; bool tooLong = false; var gaps = new List<string>(); double started = view.TravelStart, length = view.TravelLength, worst = 0, longest = 0; var clock = Stopwatch.StartNew();
            while (clock.Elapsed.TotalSeconds < seconds)
            {
                await Frames(1); if (main.DisplayedFrame.Season == season) continue;
                double passed = view.TravelStart - started, left = shown > 0 && length > 0 ? Math.Max(0, 1 - passed / length) : 0;
                tooLong |= shown > 0 && view.TravelLength > .8 * passed + 1e-6; if (shown > 1) { worst = Math.Max(worst, left * left); if (left > 0) cut++; }
                gaps.Add($"{(main.DisplayedFrame.Season - season)}:{passed * 1000:0}"); season = main.DisplayedFrame.Season; started = view.TravelStart; length = view.TravelLength; longest = Math.Max(longest, length); shown++;
            }
            main.PauseButton.EmitSignal(Button.SignalName.Pressed);
            await WaitFor(() => main.DisplayedFrame is { Status: "Paused" } && main.PendingCommand == 0, "pause at " + name, 10);
            Check("live glides keep to their share of the last interval and nearly always end in time: " + name, shown >= 2 && longest <= Full3DView.TravelSeconds && cut * 4 <= shown && !tooLong,
                $"seasons shown={shown}; longest glide={longest:0.000}s; replaced early={cut}, at most {worst:P2} of the way missing; seasons:ms between displays={string.Join(" ", gaps)}", false);
            await Delay(.6); int paused = main.DisplayedFrame.Season; bool still = !view.IsMoving; int uploads = view.UploadCount;
            if (gpu)
            {
                using Image first = BoardImage(); await Delay(.4); using Image second = BoardImage();
                still &= first.GetData().AsSpan().SequenceEqual(second.GetData());
            }
            Check("a paused world is completely still: " + name, still && uploads == view.UploadCount);
            // Resuming: until a new season is shown nothing may move again.
            main.RunButton.EmitSignal(Button.SignalName.Pressed); bool replayed = false;
            await WaitFor(() => { if (main.DisplayedFrame.Season != paused) return true; replayed |= view.IsMoving; return false; }, "resume at " + name, 10);
            main.PauseButton.EmitSignal(Button.SignalName.Pressed);
            await WaitFor(() => main.DisplayedFrame is { Status: "Paused" } && main.PendingCommand == 0, "second pause at " + name, 10);
            Check("resuming replays nothing: " + name, !replayed);
        }
    }

    /// <summary>One more season of a paused live world, on a clock that stands still at the moment it appears.</summary>
    private async Task StepLiveSeason(Main main)
    {
        motionTime += 1; int season = main.DisplayedFrame!.Season + 1;
        main.StepButton.EmitSignal(Button.SignalName.Pressed);
        await WaitFor(() => main.DisplayedFrame is { Status: "Paused" } frame && frame.Season == season && main.PendingCommand == 0, "Full 3D live step", 30);
    }

    /// <summary>Whether this record moves something in the view: a glide or an organ with its full strength.</summary>
    private static bool Expressive(Full3DView view, ViewObservedAction item)
    {
        ViewAction action = item.Action; var (x, y) = action.Moved ? (action.DestinationX, action.DestinationY) : (action.SourceX, action.SourceY);
        return view.MotionAt(x, y) is var motion && (motion.Glide != default || motion.Acts && motion.Strength == 1);
    }

    private async Task Full3DMotionCaptures(Main main, string world)
    {
        Full3DView view = main.FullView; string folder = Path.GetDirectoryName(output)!;
        await WithFixedClock(main, async () =>
        {
            // Every ninth season of an organism is a pause for aging, so take a season in which many act.
            for (int i = 0; i < 12; i++) { await StepLiveSeason(main); if (main.DisplayedFrame!.SeasonActions.Count(item => Expressive(view, item)) * 4 > main.DisplayedFrame.Population) break; }
            ViewFrame frame = main.DisplayedFrame!; double start = motionTime;
            ViewObservedAction[] lively = frame.SeasonActions.Where(item => Expressive(view, item)).ToArray();
            int Near(ViewObservedAction item) => lively.Count(other => Math.Abs(other.Action.SourceX - item.Action.SourceX) <= 4 && Math.Abs(other.Action.SourceY - item.Action.SourceY) <= 2) + (item.Action.Damage > 0 || item.Action.Moved ? 1 : 0);
            ViewAction subject = lively.Where(item => item.Action.SourceX is > 12 and < 88 && item.Action.SourceY is > 12 and < 88).OrderByDescending(Near).ThenBy(item => item.OrganismId).First().Action;
            var (x, y) = subject.Moved ? (subject.DestinationX, subject.DestinationY) : (subject.SourceX, subject.SourceY);
            main.SelectCell(x, y); await WaitFor(() => main.DisplayedFrame!.Selected?.Id == main.SelectedId, "capture selection", 10);
            foreach (int level in new[] { 3, 4 })
                foreach (bool moving in new[] { true, false })
                {
                    motionTime = moving ? start + PeakSeconds : start + 1; view.SetPreset(Full3DPreset.Oblique); view.SetDetailLevel(level); view.CenterOn(x + .5f, y + .5f);
                    // The text above the board refreshes less often than the board itself.
                    await Delay(.7);
                    using Image image = GetViewport().GetTexture().GetImage();
                    string path = Path.Combine(folder, $"r04_look_motion_{world}_level{level}_{(moving ? "moving" : "rest")}.png");
                    Check($"live world motion capture: {world} level {level} {(moving ? "moving" : "at rest")}", view.IsMoving == moving && image.SavePng(path) == Error.Ok,
                        $"{path}; season={frame.Season}; population={frame.Population}; full movements={lively.Length}; marks={view.ActionCueCount}");
                }
        });
    }

    /// <summary>Six moments of one real attack or of one real glide, side by side.</summary>
    private async Task Full3DMotionStrip(Main main, string name)
    {
        Full3DView view = main.FullView; const int tile = 480, gap = 6; bool attack = name == "attack";
        bool Wanted(ViewObservedAction item) => Expressive(view, item) && item.Action.SourceX is > 8 and < 92 && item.Action.SourceY is > 8 and < 92 &&
            (attack ? item.Action.Slot == 0 && item.Action.Damage > 0 && item.Action.TargetX != item.Action.SourceX : item.Action.Moved && item.Action.SourceX != item.Action.DestinationX);
        int Crowd(ViewObservedAction item) => Enumerable.Range(-2, 5).Sum(dy => Enumerable.Range(-2, 5).Count(dx => main.DisplayedFrame!.Cells[(item.Action.SourceY + dy) * 100 + item.Action.SourceX + dx].OrganismId.HasValue));
        await WithFixedClock(main, async () =>
        {
            // The first slot is the largest organ, which shows an attack best.
            ViewObservedAction? found = null;
            for (int i = 0; i < 100 && found == null; i++)
            {
                await StepLiveSeason(main);
                found = main.DisplayedFrame!.SeasonActions.Where(Wanted).OrderBy(Crowd).FirstOrDefault();
            }
            Check("a real season to show in six pictures: " + name, found != null);
            ViewAction action = found!.Action; double start = motionTime; int toX = attack ? action.TargetX : action.DestinationX, toY = attack ? action.TargetY : action.DestinationY;
            view.SetPreset(Full3DPreset.Oblique); view.SetDetailLevel(4); view.ZoomBy(1.55f); view.CenterOn((action.SourceX + toX + 1) / 2f, (action.SourceY + toY + 1) / 2f);
            double[] moments = attack ? new[] { 0, .06, .12, .20, .28, .40 } : new[] { 0, .03, .06, .10, .15, .25 };
            using var strip = Image.CreateEmpty((tile + gap) * moments.Length - gap, tile, false, Image.Format.Rgb8); strip.Fill(Colors.White);
            for (int i = 0; i < moments.Length; i++)
            {
                motionTime = start + moments[i]; await Frames(3); using Image image = BoardImage(); Vector2I middle = image.GetSize() / 2;
                strip.BlitRect(image, new Rect2I(middle.X - tile / 2, middle.Y - tile / 2, tile, tile), new Vector2I(i * (tile + gap), 0));
            }
            string path = Path.Combine(Path.GetDirectoryName(output)!, $"r04_look_motion_strip_{name}.png");
            Check("six pictures of one " + name, strip.SavePng(path) == Error.Ok, $"{path}; season={main.DisplayedFrame!.Season}; organism={found.OrganismId}; slot={action.Slot + 1}; " +
                $"from ({action.SourceX},{action.SourceY}) to ({toX},{toY}); damage={action.Damage}; seconds={string.Join(", ", moments)}");
        });
    }

    /// <summary>Looks at a live world on a clock that stands still, and enters the view afresh on its own clock afterwards.</summary>
    private async Task WithFixedClock(Main main, Func<Task> look)
    {
        Full3DView view = main.FullView; Func<double> real = view.MotionClock; motionTime = real(); view.MotionClock = () => motionTime;
        try { await look(); }
        finally { view.MotionClock = real; main.SetViewMode(ViewMode.HabitatAngled); main.SetViewMode(ViewMode.Full3D); }
    }
}
