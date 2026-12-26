using Fistnet.Genepool.Control;
using Fistnet.Genepool.Control.Presentation;
using Godot;

namespace Fistnet.Genepool.GodotViewer.Verification;

/// <summary>Movement of recorded outcomes in Full 3D, looked at on a clock that the checks set themselves.</summary>
public partial class VerificationRunner
{
    private static readonly string[] ActionNames = { "Eat reserves", "Move", "Gather local food", "Attack", "Reproduce", "Mutate", "Heal", "Infect" };
    /// <summary>The height of an organ movement, in seconds after its start.</summary>
    private const double PeakSeconds = .12;
    private double motionTime;
    private long motionRun = 5000;

    /// <summary>DNA with one type in one slot and another type everywhere else.</summary>
    private static int Dna(int type, int slot, int others) =>
        Enumerable.Range(0, 8).Aggregate(0, (code, i) => code << 3 | (i == slot ? type : others));

    /// <summary>A recorded choice of organism 5051 in cell 50,50, with the result that its type exists for.</summary>
    private static ViewAction Recorded(int type, int slot, int targetX = 50, int targetY = 50, bool effect = true, int season = 71)
    {
        var action = new ViewAction(season, slot, ActionNames[type], "Synthetic", "synthetic outcome", 0, 0, 0, 50, 50, 50, 50, "", "", TargetX: targetX, TargetY: targetY);
        if (!effect) return action;
        return type switch
        {
            0 => action with { FoodSpent = 1 }, 1 => action with { Moved = true, DestinationX = targetX, DestinationY = targetY },
            2 => action with { FoodGathered = 2 }, 3 => action with { Damage = 7 }, 4 => action with { BirthPlaced = true },
            6 => action with { Healing = 5 }, _ => action with { Mutations = 1 }
        };
    }

    private static ViewFrame WithActions(ViewFrame frame, int season, params (long Organism, ViewAction Action)[] actions) => frame with
    {
        Season = season, SeasonActions = System.Array.AsReadOnly(actions.Select(item => new ViewObservedAction(item.Organism, item.Action)).ToArray())
    };

    /// <summary>Shows a new run at rest in season 70, then lets one second pass.</summary>
    private ViewFrame ShowRestingWorld(params (int X, int Y, int Rgb)[] organisms)
    {
        ViewFrame world = WithOrganisms(Full3DFixture(0, 1), organisms) with { RunId = motionRun++, Season = 70, SeasonActions = System.Array.Empty<ViewObservedAction>() };
        viewer!.DisplayFrame(world, true); motionTime += 1;
        return world;
    }

    private Image BoardImage()
    {
        Image image = viewer!.FullView.BoardViewport.GetTexture().GetImage(); image.Convert(Image.Format.Rgb8); return image;
    }

    private async Task Full3DMotionChecks()
    {
        Main main = viewer!; Full3DView view = main.FullView; Func<double> real = view.MotionClock;
        GetTree().Root.Size = new Vector2I(1920, 1080); main.SetViewMode(ViewMode.Full3D); SelectLayerThroughUi(main, 1);
        motionTime = 100; view.MotionClock = () => motionTime;
        try
        {
            Full3DOrganRuleChecks();
            await Full3DOnceChecks();
            Full3DTimingChecks();
            Full3DMovingBoundsCheck();
            await Full3DStabCheck();
            await Full3DMovingEdgeCheck();
            await Full3DGrownEdgeCheck();
            await Full3DMovingClickCheck();
            await Full3DMarkChecks();
            if (gpu)
            {
                await Full3DOrganImageChecks();
                await Full3DTravelImageChecks();
                await Full3DRestImageChecks();
            }
        }
        finally { view.MotionClock = real; SelectLayerThroughUi(main, 0); }
    }

    /// <summary>The same organisms under one identity, wherever they stand.</summary>
    private static ViewFrame Named(ViewFrame frame, long organism) => frame with
    {
        Cells = System.Array.AsReadOnly(frame.Cells.Select(cell => cell.OrganismId.HasValue ? cell with { OrganismId = organism } : cell).ToArray())
    };

    /// <summary>Which organ moves, where to and how strongly; and everything that must not move one.</summary>
    private void Full3DOrganRuleChecks()
    {
        Main main = viewer!; Full3DView view = main.FullView;
        Full3DView.ActionType(ActionNames[3]); long allocated = System.GC.GetAllocatedBytesForCurrentThread(); int found = 0;
        for (int i = 0; i < 10_000; i++) found += Full3DView.ActionType(ActionNames[i & 7]);
        allocated = System.GC.GetAllocatedBytesForCurrentThread() - allocated;
        Check("recognising ten thousand action names creates no objects", allocated == 0 && found == 35_000, $"bytes={allocated}");
        Check("the collector's eight action names and Wait are recognised", Enumerable.Range(0, 8).All(type => Full3DView.ActionType(ActionNames[type]) == type) &&
            Full3DView.ActionType("Wait") == -1 && Full3DView.ActionType("Teleport") == -1);
        for (int type = 0; type < 8; type++)
        {
            int others = (type + 3) % 8; bool right = true, weak = true, still = true; string detail = "";
            foreach (int slot in new[] { 0, 3, 7 })
            {
                Full3DView.Motion Show(ViewAction action, int? rgb = null, long organism = 5051, int season = 71)
                {
                    ViewFrame world = ShowRestingWorld((50, 50, Dna(type, slot, others)), (51, 49, 0x123456));
                    ViewFrame next = WithActions(world, season, (organism, action));
                    if (rgb is { } changed) next = next with { Cells = WithOrganisms(world, (50, 50, changed), (51, 49, 0x123456)).Cells };
                    main.DisplayFrame(next, true);
                    if (view.MotionAt(51, 49) != default) { still = false; detail += " the target reacted;"; }
                    return view.MotionAt(50, 50);
                }
                var toward = new Vector2(1, -1).Normalized();
                Full3DView.Motion weakly = Show(Recorded(type, slot, 51, 49, false));
                weak &= weakly.Acts && weakly.Slot == slot && weakly.Type == type && MathF.Abs(weakly.Strength - 1 / 3f) < .001f && weakly.Toward.IsEqualApprox(toward);
                // A move that succeeded is a glide, not an organ movement.
                if (type != 1)
                {
                    Full3DView.Motion full = Show(Recorded(type, slot, 51, 49)), own = Show(Recorded(type, slot));
                    right &= full.Acts && full.Slot == slot && full.Type == type && full.Strength == 1 && full.Toward.IsEqualApprox(toward) &&
                        full.Glide == default && own.Acts && own.Toward == default;
                }
                void Nothing(string reason, Full3DView.Motion motion) { if (motion == default) return; still = false; detail += $" slot {slot}: {reason} moved something;"; }
                Nothing("an earlier season", Show(Recorded(type, slot, 51, 49, type != 1, 70)));
                Nothing("a later season", Show(Recorded(type, slot, 51, 49, type != 1, 72)));
                Nothing("a dead actor", Show(Recorded(type, slot, 51, 49, type != 1), organism: 77));
                Nothing("a slot that changed type", Show(Recorded(type, slot, 51, 49, type != 1), Dna(others, slot, type)));
                Nothing("a wait", Show(Recorded(type, slot, 51, 49, false) with { Action = "Wait", Slot = -1 }));
                Nothing("no slot", Show(Recorded(type, slot, 51, 49, false) with { Slot = -1 }));
            }
            if (type != 1) Check($"a recorded effect moves the organ of its own slot towards the recorded cell: {ActionNames[type]}", right);
            Check($"a chosen slot without an effect moves the same organ a third as much: {ActionNames[type]}", weak);
            Check($"nothing moves for another season, a dead actor, a changed slot, a wait or a target: {ActionNames[type]}", still, detail);
        }

        const long walker = 4711;
        ViewFrame walk = ShowRestingWorld((49, 51, 0x05A3C7)); ViewFrame arrived = Named(walk with { Cells = WithOrganisms(walk, (50, 50, 0x05A3C7)).Cells }, walker);
        ViewAction moved = Recorded(1, 1, 50, 50) with { SourceX = 49, SourceY = 51 };
        main.DisplayFrame(WithActions(arrived, 71, (walker, moved)), true); Full3DView.Motion glide = view.MotionAt(50, 50);
        Check("a completed move glides from the source to the destination, as one body", glide.Glide == new Vector2(-1, 1) && !glide.Acts && view.MotionAt(49, 51) == default);
        motionTime += 1; main.DisplayFrame(WithActions(arrived, 72, (walker, moved)), true);
        Check("a move of an earlier season does not glide", view.MotionAt(50, 50) == default);

        ViewAction birth = Recorded(4, 2) with { BirthX = 51, BirthY = 50, BirthOrganismId = 5052 };
        Full3DView.Motion[] Family(ViewAction action, params (int, int, int)[] alive)
        {
            ViewFrame world = ShowRestingWorld((50, 50, Dna(4, 2, 0)));
            main.DisplayFrame(WithActions(world with { Cells = WithOrganisms(world, alive).Cells }, 71, (5051, action)), true);
            return new[] { view.MotionAt(50, 50), view.MotionAt(51, 50) };
        }
        (int, int, int) parent = (50, 50, Dna(4, 2, 0)), child = (51, 50, 0x224466);
        var both = Family(birth, parent, child); var other = Family(birth with { BirthOrganismId = 9 }, parent, child); var orphan = Family(birth, child);
        Check("a recorded child grows while its parent's bloom opens", both[1].Grows && !both[1].Acts && both[0] is { Acts: true, Slot: 2, Type: 4, Strength: 1, Grows: false });
        Check("only the recorded child grows, also when its parent is already dead", other[1] == default && other[0].Acts && orphan[1].Grows && orphan[0] == default);
    }

    /// <summary>One play for every season and organism, whatever else happens to the view.</summary>
    private async Task Full3DOnceChecks()
    {
        Main main = viewer!; Full3DView view = main.FullView; int dna = Dna(3, 1, 0);
        ViewFrame world = ShowRestingWorld((50, 50, dna)); view.SetPreset(Full3DPreset.Oblique); await Frames(1);
        ViewFrame first = WithActions(world, 71, (5051, Recorded(3, 1, 51, 50)));
        double start = motionTime; main.DisplayFrame(first, true); await Frames(1);
        bool Same() => view.MotionAt(50, 50) is { Acts: true, Slot: 1 } motion && motion.Start == start;
        int uploads = view.UploadCount;
        for (int i = 1; i <= 5; i++) { motionTime = start + i * .01; await Frames(1); }
        Check("a running movement uploads nothing", view.UploadCount == uploads && view.IsMoving && Same(), $"uploads={view.UploadCount - uploads}");
        main.DisplayFrame(first with { IsRunning = true, Status = "Running" }, true); bool command = Same();
        view.CenterOn(50, 51); view.ZoomBy(1.2f); await Frames(1); bool camera = Same();
        SelectLayerThroughUi(main, 0); await Frames(1); SelectLayerThroughUi(main, 1); view.HighlightedPattern = "other"; view.HighlightedPattern = null; bool layer = Same();
        main.SelectCell(50, 50); await Frames(1); bool selection = Same();
        Check("the same season again, camera, layer, highlight and selection neither restart nor cut a movement", command && camera && layer && selection,
            $"command={command}; camera={camera}; layer={layer}; selection={selection}");
        motionTime = start + .41; bool ended = view.MotionAt(50, 50) == default && !view.IsMoving;
        main.DisplayFrame(first with { IsRunning = false, Status = "Paused" }, true); main.DisplayFrame(first with { IsRunning = true }, true); view.ZoomBy(1.1f); await Frames(1);
        Check("a finished movement does not play again on pause, resume or a camera move", ended && view.MotionAt(50, 50) == default && !view.IsMoving);

        ViewFrame At(int season, int targetX = 51) => WithActions(world, season, (5051, Recorded(3, 1, targetX, 50, season: season)));
        world = ShowRestingWorld((50, 50, dna)); start = motionTime; main.DisplayFrame(At(71), true); bool kept = true;
        for (int season = 72; season <= 74; season++) { motionTime = start + (season - 71) * .13; main.DisplayFrame(At(season, 49), true); kept &= Same() && view.MotionAt(50, 50).Toward.X > 0; }
        motionTime = start + .52; main.DisplayFrame(At(75, 49), true);
        Check("a busy organism finishes its movement, skips what happened meanwhile and then takes the current one", kept &&
            view.MotionAt(50, 50) is { Acts: true, Toward.X: < 0 } next && next.Start == motionTime);

        bool Cancelled(params (int, int, int)[] after)
        {
            world = ShowRestingWorld((50, 50, dna)); main.DisplayFrame(At(71), true); bool ran = view.MotionAt(50, 50).Acts; motionTime += .1;
            main.DisplayFrame(WithActions(world with { Cells = WithOrganisms(world, after).Cells }, 72), true);
            return ran && !view.MotionAt(50, 50).Acts && !view.IsMoving;
        }
        Check("death, a changed slot and leaving the cell cancel an organ movement", Cancelled() && Cancelled((50, 50, Dna(5, 1, 0))) && Cancelled((51, 50, dna)));

        world = ShowRestingWorld((50, 50, dna)); main.DisplayFrame(At(71), true); motionTime += .05;
        main.SetViewMode(ViewMode.HabitatAngled); await Frames(1); main.SetViewMode(ViewMode.Full3D); bool back = view.MotionAt(50, 50) == default;
        main.SetViewMode(ViewMode.HabitatAngled); main.DisplayFrame(At(72), true); main.SetViewMode(ViewMode.Full3D); bool unseen = view.MotionAt(50, 50) == default;
        motionTime += .13; main.DisplayFrame(At(73), true); bool resumes = view.MotionAt(50, 50).Acts;
        main.DisplayFrame(At(71) with { RunId = motionRun++ }, true);
        Check("entering Full 3D and a new world start at rest, and the next season moves again", back && unseen && resumes && view.MotionAt(50, 50) == default && !view.IsMoving,
            $"back={back}; unseen={unseen}; resumes={resumes}");

        world = ShowRestingWorld((50, 50, dna)); main.DisplayFrame(At(71), true); motionTime += .05;
        main.MarkersToggle.ButtonPressed = false; bool stopped = !view.IsMoving; motionTime += .2; main.DisplayFrame(At(72), true); bool off = view.MotionAt(50, 50) == default;
        main.MarkersToggle.ButtonPressed = true; bool noReplay = !view.IsMoving; motionTime += .2; main.DisplayFrame(At(73), true);
        Check("the Actions box stops all movement at once and replays nothing when it is ticked again", stopped && off && noReplay && view.MotionAt(50, 50).Acts,
            $"stopped={stopped}; off={off}; noReplay={noReplay}");
    }

    /// <summary>Glide and growth end before the next season is expected, at every speed the viewer offers.</summary>
    private void Full3DTimingChecks()
    {
        Main main = viewer!; Full3DView view = main.FullView;
        // The worker publishes a season at most every 0.1 s, so 15 per second shows every second one.
        foreach (var (speed, interval) in new[] { ("1 season/s", 1.0), ("5 seasons/s", .2), ("15 seasons/s", 2 / 15.0), ("Fastest", .1) })
        {
            ViewFrame world = ShowRestingWorld((50, 50, 0x05A3C7)); double longest = 0; bool ended = true, moved = true;
            for (int step = 1; step <= 6; step++)
            {
                motionTime += interval; int x = 50 + step % 2;
                ViewFrame next = Named(world with { Cells = WithOrganisms(world, (x, 50, 0x05A3C7)).Cells }, 5051);
                main.DisplayFrame(WithActions(next, 70 + step, (5051, Recorded(1, 1, x, 50, season: 70 + step) with { SourceX = 101 - x })), true);
                moved &= view.MotionAt(x, 50).Glide != default;
                longest = Math.Max(longest, view.TravelLength); double now = motionTime;
                motionTime = now + Math.Max(view.TravelLength, interval * .8) + 1e-6; ended &= view.MotionAt(x, 50) == default && !view.IsMoving && motionTime < now + interval || step == 1; motionTime = now;
            }
            // The first season after the rest came later than the others.
            Check("a glide ends before the next season is expected: " + speed, moved && ended && longest <= Full3DView.TravelSeconds && view.TravelLength <= interval * .8 + 1e-9,
                $"seasons every {interval:0.000}s; glide {view.TravelLength:0.000}s");
        }
    }

    /// <summary>The vertex shader's movement repeated on the processor. The image checks compare it with real pixels.</summary>
    private static Vector3 MovedPoint(Full3DShapes.Shape shape, Transform3D place, int vertex, Vector2 toward, float amount, float cellPixels = 1000)
    {
        var (positions, normals) = shape.Peaks!.Value; int at = vertex * 4;
        Vector3 point = shape.Vertices[vertex].Lerp(new Vector3(positions[at], positions[at + 1], positions[at + 2]), amount) *
            (1 + Full3DView.OrganGrowth * amount * (1 - Mathf.SmoothStep(Full3DView.GrowingPixels * .8f, Full3DView.GrowingPixels, cellPixels)));
        if (toward == Vector2.Zero) return place * point;
        Vector3 aim = (place.Basis.Inverse() * new Vector3(toward.X, 0, toward.Y)).Normalized();
        point = point.Rotated(Vector3.Up.Cross(aim).Normalized(), positions[at + 3] * amount) + aim * normals[at + 3] * amount;
        return place * point;
    }

    /// <summary>On the screen a full attack points at the attacked cell in all eight directions, and its tip comes down there.</summary>
    private async Task Full3DStabCheck()
    {
        Full3DView view = viewer!.FullView; ShowRestingWorld((50, 50, Dna(3, 0, 0)));
        view.SetPreset(Full3DPreset.Oblique); view.SetDetailLevel(4); view.CenterOn(50.5f, 50.5f); await Frames(2);
        Full3DShapes.Shape thorn = Full3DShapes.Shared.Organ(3); int tip = System.Array.IndexOf(thorn.Vertices, thorn.Vertices.MaxBy(vertex => vertex.Y));
        var place = new Transform3D(Basis.Identity.Scaled(Vector3.One * 1.18f), new Vector3(50.5f, .10f, 50.5f)); Vector2 root = view.BoardCamera.UnprojectPosition(place.Origin);
        float worst = 0, shortest = float.MaxValue; bool falls = true; var angles = new List<string>();
        for (int direction = 0; direction < 8; direction++)
        {
            float angle = direction * Mathf.Tau / 8; var step = new Vector2(MathF.Round(MathF.Cos(angle)), MathF.Round(MathF.Sin(angle)));
            Vector3 end = MovedPoint(thorn, place, tip, step.Normalized(), 1);
            Vector2 aim = view.BoardCamera.UnprojectPosition(new Vector3(50.5f + step.X, .10f, 50.5f + step.Y)) - root;
            float off = Mathf.RadToDeg(MathF.Abs(aim.AngleTo(view.BoardCamera.UnprojectPosition(end) - root)));
            angles.Add($"{off:0}"); worst = MathF.Max(worst, off); shortest = MathF.Min(shortest, new Vector2(end.X - 50.5f, end.Z - 50.5f).Length());
            falls &= Enumerable.Range(0, thorn.Vertices.Length).Max(i => MovedPoint(thorn, place, i, step.Normalized(), 1).Y) > end.Y + .1f;
        }
        Check("an attack points at the attacked cell on the screen and strikes down on it", worst <= 12 && shortest >= .9f && falls,
            $"degrees off, clockwise from the right={string.Join('/', angles)}; shortest reach={shortest:0.00}; tip below the bend={falls}");
    }

    /// <summary>Every organ in every place, direction and phase stays inside the bounds that decide what is drawn.</summary>
    private void Full3DMovingBoundsCheck()
    {
        Full3DShapes shapes = Full3DShapes.Shared;
        // The highest film under any place up to this far from the cell centre.
        float Film(float reach)
        {
            float best = 0;
            for (int variant = 0; variant < Full3DShapes.Variants; variant++)
                for (int mask = 0; mask < 16; mask++)
                    for (int turn = 0; turn < 24; turn++)
                        for (int ring = 0; ring <= 4; ring++)
                            best = MathF.Max(best, shapes.MatHeight(variant, mask, MathF.Cos(turn * Mathf.Tau / 24) * reach * ring / 4, MathF.Sin(turn * Mathf.Tau / 24) * reach * ring / 4));
            return best * 1.06f;
        }
        float central = Enumerable.Range(0, Full3DShapes.Variants).Max(variant => shapes.Crown(variant).Length()) + .03f;
        var places = new[] { (central, Full3DView.CentralOrganScale, Film(central)), (Full3DView.OrganReach, Full3DView.OrganScale, Film(Full3DView.OrganReach)) };
        // Close by at their own size, and in small cells grown.
        foreach (var (size, pixels, tallest, farthest) in new[] { ("near", 1000f, Full3DView.MovingHeight, Full3DView.MovingReach), ("small", 32f, Full3DView.GrownHeight, Full3DView.GrownReach) })
        {
            float highest = 0, widest = 0; string high = "", wide = "";
            foreach (var (root, scale, film) in places)
                for (int type = 0; type < 8; type++)
                    for (int turn = 0; turn < 8; turn++)
                        for (int direction = 0; direction <= 8; direction++)
                            for (int phase = 1; phase <= 10; phase++)
                            {
                                // Direction 8 is an action on the own cell or past the edge of the board: the organ rises without leaning over.
                                Vector2 toward = direction == 8 ? Vector2.Zero : Vector2.Right.Rotated(direction * Mathf.Tau / 8);
                                float angle = turn * Mathf.Tau / 8; var outward = new Vector3(MathF.Cos(angle), 0, MathF.Sin(angle));
                                var place = new Transform3D(new Basis(outward * scale, Vector3.Up * scale, new Vector3(-outward.Z, 0, outward.X) * scale), outward * root + Vector3.Up * film);
                                for (int i = 0; i < shapes.Organ(type).Vertices.Length; i++)
                                {
                                    Vector3 point = MovedPoint(shapes.Organ(type), place, i, toward, phase / 10f, pixels);
                                    float reach = MathF.Max(MathF.Abs(point.X), MathF.Abs(point.Z));
                                    if (point.Y > highest) { highest = point.Y; high = ActionNames[type]; }
                                    if (reach > widest) { widest = reach; wide = ActionNames[type]; }
                                }
                            }
            Check($"moving organs stay inside the bounds for movement: {size} cells", highest <= tallest && widest <= farthest,
                $"highest={highest:0.000} ({high})/{tallest}; widest={widest:0.000} ({wide})/{farthest}; roots up to {places[0].Item1:0.000} and {places[1].Item1:0.000}, film {places[0].Item3:0.000} and {places[1].Item3:0.000}");
        }
    }

    /// <summary>Whatever reaches into the picture while it moves must be drawn, also when its own cell lies outside.</summary>
    private async Task Full3DMovingEdgeCheck()
    {
        Main main = viewer!; Full3DView view = main.FullView; var random = new Random(53);
        foreach (bool travelling in new[] { false, true })
        {
            // A full board of large thorns, which reach farthest; or gliders with room around them.
            ViewFrame world = Full3DFixture(10_000, 1) with { RunId = motionRun++, Season = 70, Selected = null! };
            world = world with { Cells = System.Array.AsReadOnly(world.Cells.Select(cell => !travelling ? cell with { ColorArgb = cell.ColorArgb & ~0xE00000 | 3 << 21 } :
                cell.X % 2 == 1 && cell.Y % 2 == 1 ? cell : cell with { OrganismId = null }).ToArray()) };
            var actions = new List<(long, ViewAction)>();
            foreach (ViewCell cell in world.Cells.Where(cell => cell.OrganismId.HasValue))
            {
                int dx = random.Next(-1, 2), dy = random.Next(-1, 2);
                if (dx == 0 && dy == 0) dx = 1;
                actions.Add((cell.OrganismId!.Value, travelling ? Recorded(1, 0) with { SourceX = cell.X + dx, SourceY = cell.Y + dy, DestinationX = cell.X, DestinationY = cell.Y } :
                    Recorded(3, 0, cell.X + dx, cell.Y + dy) with { SourceX = cell.X, SourceY = cell.Y, DestinationX = cell.X, DestinationY = cell.Y }));
            }
            main.DisplayFrame(world, true); motionTime += 1; view.SetPreset(Full3DPreset.Side); await Frames(2);
            main.DisplayFrame(WithActions(world, 71, actions.ToArray()), true);
            // Near cells at their own size and small ones with grown organs, each from many places, because few organs just cross the border of a picture.
            foreach (int level in new[] { 3, 4 })
            {
                int missed = 0, reaching = 0;
                foreach (float x in Enumerable.Range(0, 12).Select(i => 30 + i * 3.37f))
                {
                    view.SetPreset(level == 3 ? Full3DPreset.Oblique : Full3DPreset.Side); view.CenterOn(x, 50 + x * .13f); await Frames(1);
                    foreach (ViewCell cell in world.Cells)
                    {
                        if (!cell.OrganismId.HasValue) continue;
                        Full3DView.Motion motion = view.MotionAt(cell.X, cell.Y); var offset = new Vector3(motion.Glide.X, 0, motion.Glide.Y);
                        var place = new Vector3(cell.X + .5f, 0, cell.Y + .5f);
                        // Only near cells have organs, and only cells close to the border of the picture are in question.
                        if (view.BoardCamera.IsPositionBehind(place) || view.CellPixelsAt(place) < 34 || InNativeImage(view, place, -150) || !InNativeImage(view, place, 400)) continue;
                        IReadOnlyList<Full3DView.Part> parts = view.RestingParts(cell.X, cell.Y, 3);
                        bool Seen(Vector3 point) => point.Y > .001f && InNativeImage(view, point);
                        bool resting = parts.Any(part => part.Shape.Vertices.Any(vertex => Seen(part.Transform * vertex)));
                        Full3DView.Part organ = parts[1];
                        bool moving = travelling ? parts.Any(part => part.Shape.Vertices.Any(vertex => Seen(part.Transform * vertex + offset))) :
                            Enumerable.Range(0, organ.Shape.Vertices.Length).Any(i => Seen(MovedPoint(organ.Shape, organ.Transform, i, motion.Toward, motion.Strength, view.CellPixelsAt(organ.Transform.Origin))));
                        if (moving && !resting) reaching++;
                        if (moving && view.DrawnTier(cell.X, cell.Y) == 0) missed++;
                    }
                }
                Check($"what moves into the picture is drawn: {(travelling ? "glides" : "organs")} at level {level}", missed == 0 && reaching > 20, $"in the picture only while moving={reaching}; missed={missed}");
            }
        }
    }

    /// <summary>One grown thorn aimed straight at the lower edge of the picture, from so far below that only its extra size brings it in.</summary>
    private async Task Full3DGrownEdgeCheck()
    {
        Main main = viewer!; Full3DView view = main.FullView; var ahead = new Vector2(0, -1); string detail = ""; bool drawn = true; int cases = 0;
        // Lone organisms of many shapes, all of them with eight thorns.
        ViewFrame world = ShowRestingWorld(Enumerable.Range(0, 30 * 30).Select(i => (20 + i % 30 * 2, 20 + i / 30 * 2, Dna(3, 0, 3))).ToArray());
        foreach (Full3DPreset preset in Full3DPresets)
        {
            // Presets keep their angle when the camera comes closer.
            view.SetPreset(preset); view.SetDetailLevel(3); view.CenterOn(50, 50); await Frames(1);
            Plane edge = view.BoardCamera.GetFrustum().MaxBy(plane => MathF.Abs(plane.Normal.X) > .1f || plane.Normal.Y > 0 ? -1 : plane.Normal.Z);
            // How far something reaches towards the picture from the ground at its cell centre.
            float Into(Vector3 from) => -edge.Normal.Dot(from); float plain = -edge.Normal.Y * Full3DView.MovingHeight + edge.Normal.Z * Full3DView.MovingReach, farthest = 0; ViewCell best = default; int slot = 0;
            foreach (ViewCell cell in world.Cells.Where(cell => cell.OrganismId.HasValue))
            {
                IReadOnlyList<Full3DView.Part> parts = view.RestingParts(cell.X, cell.Y, 3); var centre = new Vector3(cell.X + .5f, 0, cell.Y + .5f);
                for (int i = 0; i < 8; i++)
                {
                    Full3DView.Part thorn = parts[i + 1]; float into = Enumerable.Range(0, thorn.Shape.Vertices.Length).Max(vertex => Into(MovedPoint(thorn.Shape, thorn.Transform, vertex, ahead, 1, 32) - centre));
                    if (into > farthest) (farthest, best, slot) = (into, cell, i);
                }
            }
            detail += $" {preset}: reaches {farthest:0.000}, bounds without growth {plain:0.000}";
            if (farthest <= plain + .01f) { detail += ";"; continue; }
            // Halfway between the two, the bounds without growth would leave it out.
            var place = new Vector3(best.X + .5f, 0, best.Y + .5f);
            view.CenterOn(best.X + .5f, 50 + (edge.DistanceTo(place) - (farthest + plain) / 2) / edge.Normal.Z); await Frames(1);
            motionTime += 1; main.DisplayFrame(WithActions(world, main.DisplayedFrame!.Season + 1, (best.OrganismId!.Value, Recorded(3, slot, best.X, best.Y - 1, season: main.DisplayedFrame.Season + 1) with { SourceX = best.X, SourceY = best.Y, DestinationX = best.X, DestinationY = best.Y })), true);
            motionTime += PeakSeconds; await Frames(1); cases++;
            Full3DView.Part organ = view.RestingParts(best.X, best.Y, 3)[slot + 1]; float pixels = view.CellPixelsAt(organ.Transform.Origin);
            bool inside = view.MotionAt(best.X, best.Y).Acts && Enumerable.Range(0, organ.Shape.Vertices.Length).Any(i => InNativeImage(view, MovedPoint(organ.Shape, organ.Transform, i, ahead, 1, pixels)));
            bool shown = view.DrawnTier(best.X, best.Y) == 3; drawn &= inside && shown; detail += $", cell of {pixels:0}px at {best.X},{best.Y}, in the picture={inside}, drawn={shown};";
        }
        Check("a grown thorn that only its extra size brings into the picture is drawn", drawn && cases > 0, detail);
    }

    /// <summary>A click tests the resting shapes, whatever moves at that moment.</summary>
    private async Task Full3DMovingClickCheck()
    {
        Main main = viewer!; Full3DView view = main.FullView; const int thorn = 3 << 21 | 0x012345;
        ViewFrame world = ShowRestingWorld((49, 50, thorn), (53, 50, thorn)); view.SetPreset(Full3DPreset.Side); view.CenterOn(51.5f, 50.5f); await Frames(1);
        ViewFrame next = WithActions(world with { Cells = WithOrganisms(world, (50, 50, thorn), (53, 50, thorn)).Cells }, 71, (5051, Recorded(1, 1) with { SourceX = 49 }),
            (5054, Recorded(3, 0, 54, 50) with { SourceX = 53, DestinationX = 53 }));
        main.DisplayFrame(next, true); double start = motionTime; var random = new Random(59);
        Vector2[] places = Enumerable.Range(0, 1500).Select(_ => view.Project(new Vector3(48.5f + 7 * (float)random.NextDouble(), .5f * (float)random.NextDouble(), 50.5f))!.Value).ToArray();
        motionTime = start + PeakSeconds / 2; await Frames(1); bool moving = view.MotionAt(50, 50).Glide != default && view.MotionAt(53, 50).Acts;
        var during = places.Select(place => view.CellAt(place)).ToArray();
        Vector3 Tip(int x) => view.RestingParts(x, 50, 3)[1].Transform * new Vector3(.027f, .315f, 0);
        var glider = view.CellAt(view.Project(Tip(50))!.Value); var left = view.CellAt(view.Project(new Vector3(49.3f, 0, 50.5f))!.Value); var thornTip = view.CellAt(view.Project(Tip(53))!.Value);
        motionTime = start + 1; view.CenterOn(51.5f, 50.5f); await Frames(1);
        Check("a click during a glide and an organ movement selects by the resting shapes", moving && !view.IsMoving && glider == (50, 50) && left == (49, 50) && thornTip == (53, 50) &&
            during.SequenceEqual(places.Select(place => view.CellAt(place))) && during.Count(cell => cell == (50, 50)) > 30, $"glider={glider}; empty source={left}; resting thorn={thornTip}");
    }

    /// <summary>Where two pictures differ: all pixels that something covers in one of them.</summary>
    private sealed class Difference
    {
        internal readonly bool[] Pixels; internal readonly int Count; internal readonly Rect2 Bounds; internal readonly Vector2 Centre;
        internal Difference(Image first, Image second, int least = 24)
        {
            byte[] a = first.GetData(), b = second.GetData(); int width = first.GetWidth(); Pixels = new bool[a.Length / 3];
            Vector2 low = Vector2.Inf, high = -Vector2.Inf, sum = Vector2.Zero;
            for (int i = 0; i < Pixels.Length; i++)
            {
                if (Math.Abs(a[i * 3] - b[i * 3]) + Math.Abs(a[i * 3 + 1] - b[i * 3 + 1]) + Math.Abs(a[i * 3 + 2] - b[i * 3 + 2]) < least) continue;
                var pixel = new Vector2(i % width, i / width); Pixels[i] = true; Count++; sum += pixel; low = low.Min(pixel); high = high.Max(pixel + Vector2.One);
            }
            Bounds = Count == 0 ? default : new Rect2(low, high - low); Centre = Count == 0 ? default : sum / Count;
        }
    }

    private static float BoundsError(Rect2 seen, Rect2 expected) => MathF.Max(MathF.Max(MathF.Abs(seen.Position.X - expected.Position.X), MathF.Abs(seen.Position.Y - expected.Position.Y)),
        MathF.Max(MathF.Abs(seen.End.X - expected.End.X), MathF.Abs(seen.End.Y - expected.End.Y)));

    private static Rect2 PixelBounds(Full3DView view, IEnumerable<Vector3> points)
    {
        Vector2 low = Vector2.Inf, high = -Vector2.Inf;
        foreach (Vector3 point in points) { if (point.Y < 0) continue; Vector2 pixel = view.BoardCamera.UnprojectPosition(point); low = low.Min(pixel); high = high.Max(pixel); }
        return new Rect2(low, high - low);
    }

    /// <summary>Until the next upload, draws one node of organisms and the ground.</summary>
    private void ShowOnly(MultiMeshInstance3D? shown)
    {
        foreach (MultiMeshInstance3D node in viewer!.FullView.BoardViewport.FindChildren("*", nameof(MultiMeshInstance3D), true, false).OfType<MultiMeshInstance3D>()) node.Visible = node == shown;
    }

    private static readonly Vector2I[] Directions = { new(1, 0), new(1, 1), new(0, 1), new(-1, 1), new(-1, 0), new(-1, -1), new(0, -1), new(1, -1) };

    /// <summary>Real pixels of the acting organ alone: it moves in the recorded direction, and by the expected amount.</summary>
    private async Task Full3DOrganImageChecks()
    {
        Main main = viewer!; Full3DView view = main.FullView;
        for (int type = 0; type < 8; type++)
        {
            bool aimed = type is 1 or 2 or 3 or 6 or 7; int others = (type + 3) % 8, cases = 0, wrongWay = 0; float worst = 0; double least = double.MaxValue; string first = "";
            foreach (int slot in new[] { 0, 5 })
                foreach (bool effect in type == 1 ? new[] { false } : new[] { true, false })
                    for (int direction = 0; direction < (aimed && (effect || type == 1) ? 8 : 1); direction++)
                    {
                        Vector2I step = Directions[direction];
                        ViewFrame world = ShowRestingWorld((50, 50, Dna(type, slot, others)));
                        view.SetPreset(Full3DPreset.Oblique); view.SetDetailLevel(4); view.ZoomBy(1.5f); view.CenterOn(50.5f, 50.5f); await Frames(1);
                        main.DisplayFrame(WithActions(world, 71, (5051, Recorded(type, slot, 50 + step.X, 50 + step.Y, effect))), true); double start = motionTime; await Frames(1);
                        Full3DView.Motion motion = view.MotionAt(50, 50); Full3DView.Part organ = view.DrawnParts(50, 50)[slot + 1];
                        ShowOnly(view.NodeOf(Full3DShapes.Shared.Organ(type))); await Frames(2); using Image rest = BoardImage();
                        motionTime = start + PeakSeconds; await Frames(2); using Image moved = BoardImage();
                        ShowOnly(null); await Frames(2); using Image bare = BoardImage();
                        var before = new Difference(rest, bare); var after = new Difference(moved, bare); var change = new Difference(rest, moved); cases++;
                        Rect2 expected = PixelBounds(view, Enumerable.Range(0, organ.Shape.Vertices.Length).Select(i => MovedPoint(organ.Shape, organ.Transform, i, motion.Toward, effect ? 1 : 1 / 3f)));
                        float error = BoundsError(after.Bounds, expected); worst = MathF.Max(worst, error); least = Math.Min(least, change.Count / (double)Math.Max(1, before.Count));
                        // Leaning straight away from the camera also lowers an organ on the screen, so that case is left to the expected outline.
                        Vector2 travelled = after.Centre - before.Centre;
                        bool wrong = aimed && (step.X != 0 ? travelled.X * step.X <= .5f : step.Y > 0 && travelled.Y <= .5f);
                        if (wrong) wrongWay++;
                        if ((wrong || error > 4) && first.Length == 0) first = $"; first: slot {slot + 1}, effect {effect}, step {step}, seen {after.Bounds}, expected {expected}, centre moved {travelled}";
                    }
            Check($"real pixels: the acting organ moves the recorded way: {ActionNames[type]}", wrongWay == 0 && worst <= 4 && least > .03,
                $"cases={cases}; wrong way={wrongWay}; largest edge error={worst:0.0}px; smallest change={least:P0} of the organ{first}");
        }
        // DNA FF0000 has no green or blue; Infect in slot 1 swells and leans over the mat.
        ViewFrame red = ShowRestingWorld((50, 50, 0xFF0000)); view.SetPreset(Full3DPreset.Oblique); view.SetDetailLevel(4); view.CenterOn(50.5f, 50.5f); await Frames(2); using Image restingRed = BoardImage();
        main.DisplayFrame(WithActions(red, 71, (5051, Recorded(7, 0, 51, 50))), true); motionTime += PeakSeconds; await Frames(2); using Image movingRed = BoardImage();
        ShowOnly(null); await Frames(2); using Image ground = BoardImage();
        (int Pixels, int Foreign, int Lightened) Pure(Image image)
        {
            var tissue = new Difference(image, ground); byte[] data = image.GetData(); int width = image.GetWidth(), pixels = 0, foreign = 0, lightened = 0;
            for (int i = width; i < tissue.Pixels.Length - width; i++)
                if (tissue.Pixels[i] && tissue.Pixels[i - 1] && tissue.Pixels[i + 1] && tissue.Pixels[i - width] && tissue.Pixels[i + width])
                {
                    // Up to .06 of neutral light belongs to the raised strands.
                    pixels++; int green = data[i * 3 + 1], blue = data[i * 3 + 2];
                    if (Math.Abs(green - blue) > 12 || data[i * 3] < green) foreign++; else if (green > 28) lightened++;
                }
            return (pixels, foreign, lightened);
        }
        // Step 4 lightens the acting organ. White adds as much green as blue; any other light would turn the hue.
        var pureRest = Pure(restingRed); var pureMoving = Pure(movingRed);
        Check("an acting organ only mixes white into its DNA colour", pureMoving.Pixels > pureRest.Pixels && pureMoving.Lightened > pureMoving.Pixels / 20 && pureMoving.Foreign <= pureRest.Foreign + pureMoving.Pixels / 200,
            $"tissue pixels with another hue: resting {pureRest.Foreign}/{pureRest.Pixels}, moving {pureMoving.Foreign}/{pureMoving.Pixels}; lightened {pureRest.Lightened}, {pureMoving.Lightened}");
    }

    /// <summary>Real pixels of a glide in every direction and of a growing child, at a distant and a near tier.</summary>
    private async Task Full3DTravelImageChecks()
    {
        Main main = viewer!; Full3DView view = main.FullView;
        foreach (int level in new[] { 2, 4 })
        {
            float worst = 0; int wrong = 0, cases = 0; string first = "";
            for (int direction = 0; direction < 9; direction++)
            {
                bool grows = direction == 8; Vector2I step = grows ? Vector2I.Zero : Directions[direction], from = new Vector2I(50, 50) - step;
                ViewFrame world = grows ? ShowRestingWorld() : ShowRestingWorld((from.X, from.Y, 0x05A3C7));
                view.SetPreset(Full3DPreset.Oblique); view.SetDetailLevel(level); view.CenterOn(50.5f, 50.5f); await Frames(1);
                ViewFrame there = world with { Cells = WithOrganisms(world, (50, 50, 0x05A3C7)).Cells };
                ViewAction action = grows ? Recorded(4, 1) with { SourceX = 51, BirthX = 50, BirthY = 50, BirthOrganismId = 5051 } : Recorded(1, 1) with { SourceX = from.X, SourceY = from.Y };
                main.DisplayFrame(WithActions(there, 71, (grows ? 1 : 5051, action)), true); double start = motionTime;
                foreach (double moment in new[] { 0, .05, .125 })
                {
                    motionTime = start + moment; await Frames(2); using Image moving = BoardImage();
                    float left = (float)((1 - moment / view.TravelLength) * (1 - moment / view.TravelLength)), size = grows ? Mathf.Lerp(1, .12f, left) : 1;
                    var middle = new Vector3(50.5f, 0, 50.5f); Vector3 offset = new Vector3(-step.X, 0, -step.Y) * left;
                    Rect2 expected = PixelBounds(view, view.DrawnParts(50, 50).SelectMany(part => part.Shape.Vertices.Select(vertex => middle + (part.Transform * vertex - middle) * size + offset)));
                    ShowOnly(null); await Frames(2); using Image bare = BoardImage(); view.CenterOn(50.5f, 50.5f); await Frames(1);
                    // A second body would lie outside the first one's outline.
                    var seen = new Difference(moving, bare); float error = BoundsError(seen.Bounds, expected); worst = MathF.Max(worst, error); cases++;
                    if (error > 4) { wrong++; if (first.Length == 0) first = $"; first: step {step}, at {moment}s, seen {seen.Bounds}, expected {expected}"; }
                }
            }
            Check($"real pixels: one body glides from the source, and a child grows in its cell: level {level}", wrong == 0, $"cases={cases}; largest edge error={worst:0.0}px{first}");
        }
    }

    /// <summary>When a movement is over, not one pixel differs from the same season shown at rest.</summary>
    private async Task Full3DRestImageChecks()
    {
        Main main = viewer!; Full3DView view = main.FullView; int moved = 0, wrong = 0; string first = "";
        foreach (int type in Enumerable.Range(0, 9))
        {
            ViewFrame world = type == 1 ? ShowRestingWorld((49, 50, 0x05A3C7)) : ShowRestingWorld((50, 50, Dna(type == 8 ? 4 : type, 0, 1)), (52, 50, 0x3399AA));
            view.SetPreset(Full3DPreset.Oblique); view.SetDetailLevel(4); view.CenterOn(50.5f, 50.5f); await Frames(1);
            // Case 8 is a birth, in which two organisms move at once.
            ViewFrame next = type switch
            {
                1 => WithActions(world with { Cells = WithOrganisms(world, (50, 50, 0x05A3C7)).Cells }, 71, (5051, Recorded(1, 1) with { SourceX = 49 })),
                8 => WithActions(world with { Cells = WithOrganisms(world, (50, 50, Dna(4, 0, 1)), (51, 50, 0x3399AA)).Cells }, 71, (5051, Recorded(4, 0) with { BirthX = 51, BirthY = 50, BirthOrganismId = 5052 })),
                _ => WithActions(world, 71, (5051, Recorded(type, 0, 51, 50)))
            };
            main.DisplayFrame(next, true); double start = motionTime;
            motionTime = start + PeakSeconds; await Frames(2); using Image middle = BoardImage();
            motionTime = start + Full3DView.OrganSeconds + .001; await Frames(2); using Image after = BoardImage();
            await Frames(3); using Image later = BoardImage();
            main.SetViewMode(ViewMode.HabitatAngled); await Frames(1); main.SetViewMode(ViewMode.Full3D); await Frames(2); using Image rest = BoardImage();
            if (!middle.GetData().AsSpan().SequenceEqual(rest.GetData())) moved++;
            if (after.GetData().AsSpan().SequenceEqual(rest.GetData()) && later.GetData().AsSpan().SequenceEqual(rest.GetData())) continue;
            wrong++; first += $"; case {type}: {new Difference(after, rest).Count} pixels";
        }
        Check("after a movement the picture is identical to the picture at rest", moved == 9 && wrong == 0, $"cases that moved={moved}/9; wrong={wrong}{first}");
    }
}
