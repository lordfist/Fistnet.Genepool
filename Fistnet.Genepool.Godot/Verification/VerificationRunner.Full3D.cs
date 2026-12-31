using System.Diagnostics;
using System.Text.Json;
using Fistnet.Genepool.Control;
using Fistnet.Genepool.Control.Presentation;
using Godot;
using DnaCommon = Fistnet.Genepool.Dna.Common;

namespace Fistnet.Genepool.GodotViewer.Verification;

public partial class VerificationRunner
{
    private static readonly Full3DPreset[] Full3DPresets = { Full3DPreset.Fit, Full3DPreset.Oblique, Full3DPreset.Side };

    /// <summary>The middle of the board, and its front edge seen from the side.</summary>
    private static readonly (Full3DPreset Preset, float X, float Y)[] Full3DPickingPoses =
        { (Full3DPreset.Fit, 50, 50), (Full3DPreset.Oblique, 50, 50), (Full3DPreset.Side, 50, 50), (Full3DPreset.Side, 20, 99) };

    private async Task Full3DChecks()
    {
        Main main = viewer!;
        GetTree().Root.Size = new Vector2I(1920, 1080);
        main.DisplayFrame(Full3DFixture(1000, 600), true); await Frames(4);
        bool unused = !Full3DShapes.AreBaked && !main.FullView.HasTextures && main.CurrentView != ViewMode.Full3D;
        main.SetViewMode(ViewMode.Full3D); await Frames(4);
        Check("shapes and textures are baked only when Full 3D is first shown", unused && Full3DShapes.AreBaked && main.FullView.HasTextures);
        Check("Full 3D is the fourth selectable view and shows the displayed snapshot", main.CameraBox.ItemCount == 4 &&
            main.CameraBox.GetItemText(3) == "Full 3D" && main.CurrentView == ViewMode.Full3D && ReferenceEquals(main.FullView.Frame, main.DisplayedFrame));
        await Full3DViewSwitchChecks();
        await Full3DVisibilityChecks();
        await Full3DShapeChecks();
        await Full3DUploadChecks();
        await Full3DPickingChecks();
        await Full3DMinimapChecks();
        await Full3DEdgeAndResizeChecks();
        await Full3DSelectionChecks();
        await Full3DMotionChecks();
        await Full3DCoverChecks();
        if (gpu)
        {
            await WithFull3DTestColors(Full3DImageChecks, Full3DLookChecks, Full3DLookSheets);
            await Full3DSpeciesPixelChecks();
            await Full3DClickCheck();
            await Full3DLateLayoutCheck();
        }
        await PanelChecks();
        await Full3DLiveChecks();
    }

    /// <summary>Give the material known RGB inputs for picking by pixel ID, channel and light checks. Never used with live worlds.</summary>
    private async Task WithFull3DTestColors(params Func<Task>[] checks)
    {
        var view = viewer!.FullView;
        view.InstanceColorOverride = static cell => Rgb(cell.ColorArgb);
        try { foreach (var check in checks) await check(); }
        finally { view.InstanceColorOverride = null; }
    }

    /// <summary>A synthetic board with arbitrary DNA codes, so every organ type occurs in every slot.</summary>
    private static ViewFrame Full3DFixture(int population, long run)
    {
        ViewFrame bare = ViewerFixtures.Create(population, run: run);
        return bare with { Cells = System.Array.AsReadOnly(bare.Cells.Select(cell => cell.OrganismId is { } id ? cell with
            { ColorArgb = unchecked((int)0xFF000000 | (int)((uint)id * 2654435761 >> 8)) } : cell).ToArray()) };
    }

    private static ViewFrame WithOrganisms(ViewFrame frame, params (int X, int Y, int Rgb)[] organisms)
    {
        var cells = frame.Cells.Select(cell => cell with { OrganismId = null, ColorArgb = 0, PatternKey = null! }).ToArray();
        foreach (var organism in organisms)
        {
            int index = organism.Y * frame.Width + organism.X;
            cells[index] = cells[index] with { OrganismId = index + 1, ColorArgb = unchecked((int)0xFF000000) | organism.Rgb, PatternKey = "specimen" };
        }
        return frame with { Cells = System.Array.AsReadOnly(cells), Population = organisms.Length, Selected = null! };
    }

    private async Task Full3DViewSwitchChecks()
    {
        Main main = viewer!; var panels = new Dictionary<ViewMode, string>(); ViewFrame shown = main.DisplayedFrame!;
        // Nothing selected, so the side panel shows its general text.
        main.DisplayFrame(Full3DFixture(1000, 599) with { Selected = null! }, true);
        foreach (ViewMode mode in new[] { ViewMode.HabitatAngled, ViewMode.HabitatTopDown, ViewMode.Original2D, ViewMode.Full3D })
        {
            main.SetViewMode((int)mode); await Frames(2);
            panels[mode] = Control<RichTextLabel>("InspectorText").GetParsedText();
            static bool Renders(SubViewport viewport) => viewport.RenderTargetUpdateMode != SubViewport.UpdateMode.Disabled;
            Check($"only the shown view renders: {mode}", main.CurrentView == mode && main.CameraBox.Selected == (int)mode &&
                Renders(main.BoardView.BoardViewport) == (mode == ViewMode.Original2D) &&
                Renders(main.DepthView.BoardViewport) == (mode is ViewMode.HabitatAngled or ViewMode.HabitatTopDown) &&
                Renders(main.FullView.BoardViewport) == (mode == ViewMode.Full3D));
        }
        const string promised = "3 Organism · muted visible actions";
        string panel = panels[ViewMode.HabitatAngled];
        string[] organs = { "Sac · Eat reserves", "Runner · Move", "Root tuft · Gather local food", "Thorn · Attack", "Bloom · Reproduce", "Fiddlehead · Mutate", "Pad · Heal", "Spore pod · Infect" };
        Check("the side panel explains the organs in Full 3D and stays the same in the other views", panel.Contains(promised) && panel.Contains("Shape is decorative.") &&
            panels[ViewMode.HabitatTopDown] == panel && panels[ViewMode.Original2D] == panel && !organs.Any(panel.Contains) &&
            organs.All(panels[ViewMode.Full3D].Contains) && panels[ViewMode.Full3D].Contains("one DNA slot") && !panels[ViewMode.Full3D].Contains("Shape is decorative.") &&
            panels[ViewMode.Full3D].Contains("Grass grows only where there is food") && panels[ViewMode.Full3D].Contains("Detail: Low") && !panel.Contains("Detail"),
            "starts: " + string.Join(" | ", panels.Select(item => item.Key + "=" + item.Value[..Math.Min(60, item.Value.Length)].Replace("\n", " "))));
        var hints = new List<string>(); Label hint = main.FindChildren("*", nameof(Label), true, false).OfType<Label>().Single(label => label.Text.EndsWith("drag to explore"));
        foreach (int level in new[] { 1, 2, 3, 4 }) { main.FullView.SetDetailLevel(level); await Frames(1); hints.Add(hint.Text); }
        main.MarkersToggle.ButtonPressed = false; await Frames(1); hints.Add(hint.Text); main.MarkersToggle.ButtonPressed = true; main.FullView.Fit();
        bool plain = !hint.Text.Contains("detail"); ChooseDetail(1); await Frames(1); bool told = hint.Text.Contains("low detail"); ChooseDetail(0); await Frames(1);
        Check("the hint line describes the level of the Full 3D view", plain && told && hints.Distinct().Count() == 5 && hints.All(text => text.StartsWith("Full 3D · ") && !text.Contains("rough")) &&
            new[] { "World", "Habitat", "Organism", "Inspect", "quiet view" }.Zip(hints).All(pair => pair.Second.Contains(pair.First)), string.Join(" | ", hints));
        main.DisplayFrame(shown, true);
        main.FullView.Layer = BoardLayer.Combined;
        main.SetViewMode(ViewMode.HabitatAngled);
        ViewFrame? before = main.FullView.Frame; int instances = main.FullView.OrganismInstanceCount, uploads = main.FullView.UploadCount;
        main.DisplayFrame(Full3DFixture(3000, 600) with { Season = 70 }, true); main.FullView.ZoomBy(1.1f); await Frames(2);
        Check("a hidden Full 3D view uploads nothing", ReferenceEquals(before, main.FullView.Frame) && instances == main.FullView.OrganismInstanceCount &&
            uploads == main.FullView.UploadCount);
        main.SetViewMode(ViewMode.Full3D); await Frames(2);
        Check("showing Full 3D again catches up with the displayed snapshot", ReferenceEquals(main.FullView.Frame, main.DisplayedFrame) &&
            main.FullView.OrganismInstanceCount > instances);

        ViewCell chosen = main.DisplayedFrame!.Cells.First(cell => cell.OrganismId.HasValue && cell.X > 40 && cell.Y > 40);
        main.SelectCell(chosen.X, chosen.Y); SelectLayerThroughUi(main, 1);
        foreach (int mode in new[] { 0, 1, 2, 3 }) { main.SetViewMode(mode); await Frames(1); }
        Check("switching through all four views keeps selection and layer", main.SelectedId == chosen.OrganismId &&
            main.FullView.SelectedOrganismId == chosen.OrganismId && main.FullView.SelectedCell == (chosen.X, chosen.Y) && main.FullView.Layer == BoardLayer.Organisms);
        SelectLayerThroughUi(main, 2); await Frames(1);
        Check("the Food layer draws no organisms", main.FullView.OrganismInstanceCount == 0);
        SelectLayerThroughUi(main, 0);
        // The real pattern row, so the highlight reaches this view the way a user sets it.
        Button? row = Control<VBoxContainer>("PatternList").FindChildren("*", nameof(Button), true, false).OfType<Button>().FirstOrDefault();
        row?.EmitSignal(Button.SignalName.Pressed); await Frames(2);
        string? highlighted = main.FullView.HighlightedPattern;
        foreach (int mode in new[] { 0, 1, 2, 3 }) { main.SetViewMode(mode); await Frames(1); }
        Check("a highlighted pattern reaches Full 3D and survives view switches", highlighted != null &&
            main.FullView.HighlightedPattern == highlighted && main.DepthView.HighlightedPattern == highlighted, "pattern=" + highlighted);
        Control<VBoxContainer>("PatternList").FindChildren("*", nameof(Button), true, false).OfType<Button>().First().EmitSignal(Button.SignalName.Pressed);
        await Frames(2);
        Check("clearing the highlight reaches Full 3D", main.FullView.HighlightedPattern == null);
    }

    private async Task Full3DVisibilityChecks()
    {
        Main main = viewer!; Full3DView view = main.FullView;
        long run = 610;
        foreach (int population in new[] { 0, 100, 5000, 10_000 })
        {
            ViewFrame fixture = Full3DFixture(population, run++);
            main.DisplayFrame(fixture, true);
            foreach (Full3DPreset preset in Full3DPresets)
            {
                view.SetPreset(preset); await Frames(2);
                var (drawn, missed, extra) = CompareWithNativeView(view, fixture);
                Check($"drawn organisms match the native camera: population {population}, {preset}", missed == 0 && extra == 0 &&
                    drawn == view.OrganismInstanceCount && (population == 0 ? drawn == 0 : drawn > 0) &&
                    (preset != Full3DPreset.Fit || drawn == population) && view.OrganInstanceCount == view.NearBodyCount * 8 &&
                    view.LowBodyCount + view.MiddleBodyCount + view.NearBodyCount == drawn,
                    $"drawn={drawn}; missed={missed}; extra={extra}; low={view.LowBodyCount}; middle={view.MiddleBodyCount}; near={view.NearBodyCount}; " +
                    $"triangles={view.SubmittedTriangleCount}; batches={view.DrawnBatchCount}; upload={view.LastUploadMilliseconds:0.0}ms");
            }
        }
        // A crowded board must not look stamped: count the different bodies the Oblique view really draws.
        foreach (var (population, least) in new[] { (5000, 100), (10_000, 8) })
        {
            main.DisplayFrame(Full3DFixture(population, run++), true); view.SetPreset(Full3DPreset.Oblique); await Frames(2);
            var bodies = main.DisplayedFrame!.Cells.Where(cell => view.DrawnTier(cell.X, cell.Y) >= 2)
                .GroupBy(cell => view.DrawnParts(cell.X, cell.Y)[0].Shape).Select(group => group.Count()).ToArray();
            Check($"Oblique draws many different body shapes: population {population}", bodies.Length >= least && bodies.Max() <= bodies.Sum() / 8,
                $"bodies={bodies.Sum()}; shapes={bodies.Length} (there are 128 per tier; a full board joins every side, which leaves 8); most common={bodies.Max()}");
        }
        // Just below the bottom edge of the image: the cell centre is outside but its tall crown is inside.
        ViewFrame full = main.DisplayedFrame!; view.SetPreset(Full3DPreset.Side); await Frames(2);
        int crownOnly = 0;
        foreach (ViewCell cell in full.Cells)
        {
            if (view.DrawnTier(cell.X, cell.Y) == 0) continue;
            var center = new Vector3(cell.X + .5f, 0, cell.Y + .5f);
            if (!InNativeImage(view, center) && InNativeImage(view, center + Vector3.Up * .45f)) crownOnly++;
        }
        Check("organisms whose ground is off screen but whose top is visible are still drawn", crownOnly > 0, "count=" + crownOnly);
    }

    private static bool InNativeImage(Full3DView view, Vector3 point, float margin = 0)
    {
        if (view.BoardCamera.IsPositionBehind(point)) return false;
        Vector2 pixel = view.BoardCamera.UnprojectPosition(point);
        return new Rect2(Vector2.Zero, view.BoardViewport.Size).Grow(margin).HasPoint(pixel);
    }

    /// <summary>Uses only Godot's own projection. Production uses frustum planes against boxes.</summary>
    private static (int Drawn, int Missed, int Extra) CompareWithNativeView(Full3DView view, ViewFrame frame)
    {
        int drawn = 0, missed = 0, extra = 0;
        var image = new Rect2(Vector2.Zero, view.BoardViewport.Size);
        foreach (ViewCell cell in frame.Cells)
        {
            bool isDrawn = view.DrawnTier(cell.X, cell.Y) != 0;
            if (isDrawn) drawn++;
            if (!cell.OrganismId.HasValue) { if (isDrawn) extra++; continue; }
            var center = new Vector3(cell.X + .5f, 0, cell.Y + .5f);
            if (!isDrawn)
            {
                // Places where every organism has tissue: around its mat and up its middle organ.
                bool visible = InNativeImage(view, center + Vector3.Up * .12f);
                for (int i = 0; i < 12 && !visible; i++)
                    visible = InNativeImage(view, center + new Vector3(MathF.Cos(i * .5236f), .1f, MathF.Sin(i * .5236f)) * .33f);
                if (visible) missed++;
                continue;
            }
            Vector2 low = Vector2.Inf, high = -Vector2.Inf; bool behind = false;
            for (int corner = 0; corner < 8; corner++)
            {
                Vector3 point = center + new Vector3((corner & 1) == 0 ? -.78f : .78f, (corner & 2) == 0 ? 0 : .62f, (corner & 4) == 0 ? -.78f : .78f);
                if (view.BoardCamera.IsPositionBehind(point)) { behind = true; break; }
                Vector2 pixel = view.BoardCamera.UnprojectPosition(point); low = low.Min(pixel); high = high.Max(pixel);
            }
            if (!behind && !new Rect2(low, high - low).Grow(2).Intersects(image)) extra++;
        }
        return (drawn, missed, extra);
    }

    private async Task Full3DShapeChecks()
    {
        Main main = viewer!; Full3DView view = main.FullView;
        Check("DNA slots decode most significant first", Enumerable.Range(0, 8).All(slot => Full3DView.SlotType(unchecked((int)0xFF053977), slot) == slot));
        // Still at the Side preset over a full board: near bodies with organs, in every neighbour situation at the borders.
        float highest = 0, widest = 0; int organisms = 0;
        foreach (ViewCell cell in main.DisplayedFrame!.Cells)
        {
            if (view.DrawnTier(cell.X, cell.Y) != 3) continue;
            organisms++;
            foreach (Full3DView.Part part in view.DrawnParts(cell.X, cell.Y))
                foreach (Vector3 vertex in part.Shape.Vertices)
                {
                    Vector3 point = part.Transform * vertex; highest = MathF.Max(highest, point.Y);
                    if (point.Y > 0) widest = MathF.Max(widest, MathF.Max(MathF.Abs(point.X - cell.X - .5f), MathF.Abs(point.Z - cell.Y - .5f)));
                }
        }
        Check("all drawn tissue stays inside the bounds that visibility and picking use", organisms > 50 &&
            highest <= Full3DShapes.MaximumHeight && widest <= Full3DShapes.Reach + .0001f, $"organisms={organisms}; highest={highest:0.000}; widest={widest:0.000}");

        Full3DBakedShapeCheck();

        ViewCell resident = main.DisplayedFrame!.Cells.First(cell => view.DrawnTier(cell.X, cell.Y) == 3);
        var earlier = view.DrawnParts(resident.X, resident.Y);
        main.DisplayFrame(main.DisplayedFrame with { Season = main.DisplayedFrame.Season + 1, Cells = System.Array.AsReadOnly(main.DisplayedFrame.Cells
            .Select(cell => cell with { Food = (byte)(10 - cell.Food) }).ToArray()) }, true);
        await Frames(1);
        Check("an organism that stays in its cell keeps its shape in the next season", earlier.Count == 9 &&
            view.DrawnParts(resident.X, resident.Y).SequenceEqual(earlier));

        ViewFrame board = Full3DFixture(0, 640);
        async Task<List<Vector3>> Specimen(int x, int y)
        {
            ViewFrame moved = WithOrganisms(board with { RunId = 640 + x }, (x, y, 0x5A3C71));
            moved = moved with { Cells = System.Array.AsReadOnly(moved.Cells.Select(cell => cell.OrganismId.HasValue ? cell with { OrganismId = 4711 } : cell).ToArray()) };
            main.DisplayFrame(moved, true); view.SetDetailLevel(4); view.CenterOn(x + .5f, y + .5f);
            await Frames(1);
            return view.DrawnParts(x, y).SelectMany(part => part.Shape.Vertices.Select(vertex => part.Transform * vertex - new Vector3(x, 0, y))).ToList();
        }
        List<Vector3> here = await Specimen(20, 30), there = await Specimen(71, 64);
        Check("a lone organism keeps its exact shape when it moves", here.Count > 500 && here.Count == there.Count &&
            here.Zip(there).All(pair => pair.First.DistanceTo(pair.Second) < .0005f), $"vertices={here.Count}/{there.Count}");
    }

    /// <summary>Every baked shape at its largest possible size, whether or not a fixture happens to draw it.</summary>
    private void Full3DBakedShapeCheck()
    {
        Full3DShapes shapes = Full3DShapes.Shared; const float thickest = .92f + .14f;
        float body = 0, near = 0, reach = 0, organ = 0, organReach = 0; int count = 0;
        void Body(Full3DShapes.Shape shape, ref float height)
        {
            count++;
            foreach (Vector3 vertex in shape.Vertices)
            {
                height = MathF.Max(height, vertex.Y * thickest);
                if (vertex.Y > 0) reach = MathF.Max(reach, MathF.Max(MathF.Abs(vertex.X), MathF.Abs(vertex.Z)));
            }
        }
        for (int mask = 0; mask < Full3DShapes.Masks; mask++)
        {
            for (int variant = 0; variant < Full3DShapes.Variants; variant++) { Body(shapes.Low(variant, mask), ref body); Body(shapes.Middle(variant, mask), ref body); Body(shapes.Near(variant, mask), ref near); }
        }
        // Slot 1 is the largest and stands .03 from the crown; the others stand farther out. All stand on the film.
        float Film(float distance) => Enumerable.Range(0, Full3DShapes.Masks * Full3DShapes.Variants * 32).Max(i => shapes.MatHeight(i / 32 / Full3DShapes.Masks,
            i / 32 % Full3DShapes.Masks, distance * MathF.Cos(i % 32 * Mathf.Tau / 32), distance * MathF.Sin(i % 32 * Mathf.Tau / 32))) * thickest;
        float crown = Enumerable.Range(0, Full3DShapes.Variants).Max(variant => shapes.Crown(variant).Length()) + .03f;
        float middle = Enumerable.Range(0, 7).Max(i => Film(crown * i / 6)), around = Enumerable.Range(0, 13).Max(i => Film(Full3DView.OrganReach * i / 12));
        for (int type = 0; type < Full3DShapes.OrganTypes; type++)
            foreach (Vector3 vertex in shapes.Organ(type).Vertices)
            {
                organ = MathF.Max(organ, MathF.Max(middle + vertex.Y * Full3DView.CentralOrganScale, around + vertex.Y * Full3DView.OrganScale));
                float flat = new Vector2(vertex.X, vertex.Z).Length();
                organReach = MathF.Max(organReach, MathF.Max(crown + flat * Full3DView.CentralOrganScale, Full3DView.OrganReach + flat * Full3DView.OrganScale));
            }
        Check("every baked shape stays inside the height and reach that visibility and picking assume", count == 16 * 24 && body <= Full3DView.BodyHeight &&
            organ <= Full3DShapes.MaximumHeight && reach <= Full3DShapes.Reach && organReach <= Full3DShapes.Reach,
            $"shapes={count}+8; distant body={body:0.000}/{Full3DView.BodyHeight}; near body={near:0.000}; tallest organ={organ:0.000}/{Full3DShapes.MaximumHeight}; body reach={reach:0.000}, organ reach={organReach:0.000}/{Full3DShapes.Reach}");
    }

    private async Task Full3DUploadChecks()
    {
        Main main = viewer!; Full3DView view = main.FullView; ViewFrame full = Full3DFixture(10_000, 650);
        main.DisplayFrame(full, true); view.SetPreset(Full3DPreset.Oblique); await Frames(3);
        async Task Expect(string change, int organisms, int ground, Action act)
        {
            int before = view.UploadCount, groundBefore = view.GroundUploadCount;
            act(); await Frames(4);
            int uploads = view.UploadCount - before, grounds = view.GroundUploadCount - groundBefore;
            Check("uploads needed for " + change, uploads == organisms && grounds == ground, $"organisms={uploads}/{organisms}; ground={grounds}/{ground}");
        }
        await Expect("nothing", 0, 0, () => { });
        await Expect("many camera changes in one frame", 1, 0, () => { MoveFull3DCamera(view, 0); view.CenterOn(30, 40); view.SetPreset(Full3DPreset.Side); view.ZoomBy(1.2f); });
        void PressPattern() => Control<VBoxContainer>("PatternList").FindChildren("*", nameof(Button), true, false).OfType<Button>().First().EmitSignal(Button.SignalName.Pressed);
        // The highlight ring crosses both the body and its ground.
        await Expect("a highlighted pattern", 1, 1, PressPattern);
        await Expect("a cleared highlight", 1, 1, PressPattern);
        await Expect("another layer", 1, 1, () => SelectLayerThroughUi(main, 1));
        await Expect("a new season during a camera move", 1, 1, () => { MoveFull3DCamera(view, 1); main.DisplayFrame(full with { Season = 66 }, true); view.ZoomBy(1.1f); });
        await Expect("a hidden view", 0, 0, () => { main.SetViewMode(ViewMode.HabitatAngled); main.DisplayFrame(full with { Season = 67 }, true); });
        await Expect("showing the view again", 1, 1, () => main.SetViewMode(ViewMode.Full3D));
        await Expect("a restart", 1, 1, () => main.DisplayFrame(Full3DFixture(10_000, 651), true));
        SelectLayerThroughUi(main, 0);

        // Clicks that arrive before the moved camera has been drawn even once.
        view.SetPreset(Full3DPreset.Fit); await Frames(2);
        view.SetPreset(Full3DPreset.Side); view.CenterOn(20, 99); view.ZoomAt(1.3f, view.Size * .6f);
        int waiting = view.UploadCount; var random = new Random(47);
        var clicks = Enumerable.Range(0, 400).Select(_ => new Vector2((float)random.NextDouble(), (float)random.NextDouble())).Select(place => (Place: place, Picked: view.CellAt(place * view.Size))).ToArray();
        Vector2[] outline = main.Minimap.ViewFootprint.ToArray(); bool early = view.UploadCount == waiting;
        await Frames(2);
        var geometry = new ScreenGeometry(view); int wrong = 0, organisms = 0;
        foreach (var click in clicks)
        {
            var expected = geometry.At(click.Place * (Vector2)view.BoardViewport.Size);
            if (expected.Organism.HasValue) organisms++;
            if (click.Picked != (expected.Organism ?? expected.Ground)) wrong++;
        }
        Check("clicks right after a camera change select what the next image shows", early && wrong == 0 && organisms > 100 &&
            outline.SequenceEqual(main.Minimap.ViewFootprint), $"clicks={clicks.Length}; on organisms={organisms}; wrong={wrong}");

        foreach (var (width, height) in new[] { (40, 30), (150, 120) })
        {
            var cells = Enumerable.Range(0, width * height).Select(i => full.Cells[i / width % 100 * 100 + i % width % 100] with { X = i % width, Y = i / width, OrganismId = i + 1 }).ToArray();
            view.SetFrame(full with { RunId = 652 + width, Width = width, Height = height, Cells = System.Array.AsReadOnly(cells), Selected = null! }); await Frames(2);
            const float over = Full3DView.GrownReach - .5f;
            var bounds = view.BoardViewport.FindChildren("*", nameof(MultiMeshInstance3D), true, false).OfType<MultiMeshInstance3D>().Select(node => node.Multimesh.CustomAabb).ToArray();
            Check($"every batch covers a board of {width} x {height}", bounds.Length > 0 && view.OrganismInstanceCount == cells.Length &&
                bounds.All(box => box.Encloses(new Aabb(new Vector3(-over, 0, -over), new Vector3(width + 2 * over, Full3DView.GrownHeight, height + 2 * over))) &&
                    box.Size.X <= width + 4 && box.Size.Z <= height + 4), "batches=" + bounds.Length);
        }
    }

    /// <summary>All drawn triangles projected by the native camera; a pixel is resolved in screen space.</summary>
    private sealed class ScreenGeometry
    {
        internal sealed record Item(int X, int Y, bool Grass, Rect2 Bounds, Vector2[] Pixels, float[] InverseDepth, float[] Heights, int[] Indices);
        internal readonly List<Item> Items = new();
        private readonly Full3DView view;

        internal ScreenGeometry(Full3DView view)
        {
            this.view = view;
            Transform3D inverse = view.BoardCamera.GlobalTransform.AffineInverse();
            foreach (ViewCell cell in view.Frame!.Cells)
                foreach (Full3DView.Part part in view.DrawnGrass(cell.X, cell.Y) is { } grass ? view.DrawnParts(cell.X, cell.Y).Append(grass) : view.DrawnParts(cell.X, cell.Y))
                {
                    int count = part.Shape.Vertices.Length;
                    var pixels = new Vector2[count]; var depths = new float[count]; var heights = new float[count];
                    Vector2 low = Vector2.Inf, high = -Vector2.Inf; bool behind = false;
                    for (int i = 0; i < count && !behind; i++)
                    {
                        Vector3 point = part.Transform * part.Shape.Vertices[i];
                        float depth = -(inverse * point).Z;
                        if (depth < .05f) { behind = true; break; }
                        pixels[i] = view.BoardCamera.UnprojectPosition(point); depths[i] = 1 / depth; heights[i] = point.Y / depth;
                        low = low.Min(pixels[i]); high = high.Max(pixels[i]);
                    }
                    if (!behind) Items.Add(new Item(cell.X, cell.Y, part.Shape.IsGrass, new Rect2(low, high - low), pixels, depths, heights, part.Shape.Indices));
                }
        }

        /// <summary>The frontmost organism at a pixel, whether a nearer organism's outline box was passed through, and the ground cell, or that of the grass in front of it.</summary>
        internal ((int X, int Y)? Organism, bool PassedGap, (int X, int Y)? Ground) At(Vector2 pixel)
        {
            float nearest = 0; (int X, int Y)? organism = null, blade = null;
            var boxes = new List<(int X, int Y, float Depth)>();
            foreach (Item item in Items)
            {
                if (!item.Bounds.HasPoint(pixel)) continue;
                if (!item.Grass) boxes.Add((item.X, item.Y, item.InverseDepth[0]));
                for (int i = 0; i < item.Indices.Length; i += 3)
                {
                    int ia = item.Indices[i], ib = item.Indices[i + 1], ic = item.Indices[i + 2];
                    Vector2 a = item.Pixels[ia], b = item.Pixels[ib], c = item.Pixels[ic];
                    float area = (b - a).Cross(c - a);
                    if (MathF.Abs(area) < 1e-9f) continue;
                    float u = (b - pixel).Cross(c - pixel) / area, v = (c - pixel).Cross(a - pixel) / area, w = 1 - u - v;
                    if (u < 0 || v < 0 || w < 0) continue;
                    // 1/depth and height/depth are linear on screen, unlike depth and height.
                    float inverseDepth = u * item.InverseDepth[ia] + v * item.InverseDepth[ib] + w * item.InverseDepth[ic];
                    float height = (u * item.Heights[ia] + v * item.Heights[ib] + w * item.Heights[ic]) / inverseDepth;
                    if (height > 0 && inverseDepth > nearest) { nearest = inverseDepth; organism = item.Grass ? null : (item.X, item.Y); blade = item.Grass ? (item.X, item.Y) : null; }
                }
            }
            Vector3 origin = view.BoardCamera.ProjectRayOrigin(pixel), direction = view.BoardCamera.ProjectRayNormal(pixel);
            (int X, int Y)? ground = null;
            if (direction.Y < -.0001f)
            {
                Vector3 hit = origin - direction * (origin.Y / direction.Y);
                int x = (int)MathF.Floor(hit.X), y = (int)MathF.Floor(hit.Z);
                if (x >= 0 && y >= 0 && x < view.Frame!.Width && y < view.Frame.Height) ground = (x, y);
            }
            ground = blade ?? ground; var answer = organism ?? ground;
            return (organism, boxes.Any(box => box.Depth > nearest && (box.X, box.Y) != answer), ground);
        }
    }

    private async Task Full3DPickingChecks()
    {
        Main main = viewer!; Full3DView view = main.FullView;
        ViewFrame board = Full3DFixture(0, 700);
        // Slot 1 is Attack (3): a thorn in the middle, the tallest shape there is.
        const int thorn = 3 << 21 | 0x012345;
        main.DisplayFrame(WithOrganisms(board, (50, 50, thorn), (47, 50, thorn), (50, 46, 0x2AC5F1)), true);
        foreach (Full3DPreset preset in Full3DPresets)
        {
            view.SetPreset(preset); view.CenterOn(50, 50); await Frames(2);
            Vector2 Local(Vector3 point) => view.BoardCamera.UnprojectPosition(point) * view.Size / (Vector2)view.BoardViewport.Size;
            Check($"picking a body centre: {preset}", view.CellAt(Local(new Vector3(50.5f, .08f, 50.5f))) == (50, 50));
            Check($"picking an empty cell: {preset}", view.CellAt(Local(new Vector3(52.5f, 0, 50.5f))) == (52, 50));
            Check($"picking outside the view: {preset}", view.CellAt(new Vector2(-1, 20)) == null && view.CellAt(view.Size + Vector2.One) == null);
            if (preset == Full3DPreset.Fit) continue;
            // The thorn's axis three quarters up: the ray continues to the ground in a cell farther back.
            Vector3 tip = view.DrawnParts(50, 50)[1].Transform * new Vector3(.027f, .315f, 0);
            Vector2 pixel = Local(tip); Vector2 ground = view.GroundAt(pixel)!.Value;
            Check($"picking a tall tip selects its organism, not the cell behind it: {preset}", view.CellAt(pixel) == (50, 50) && (int)ground.Y < 50,
                $"tip={tip}; ground behind={ground}; picked={view.CellAt(pixel)}");
            Vector2 beside = Local(tip + new Vector3(.12f, 0, 0)); Vector2 through = view.GroundAt(beside)!.Value;
            Check($"picking the gap beside a tall tip goes through to what is behind: {preset}",
                view.CellAt(beside) == ((int)through.X, (int)through.Y) && (int)through.Y < 50, $"ground={through}; picked={view.CellAt(beside)}");
        }
        view.SetPreset(Full3DPreset.Fit); view.ZoomBy(.5f); await Frames(2);
        Vector2 margin = view.Project(new Vector3(-1.5f, 0, 50))!.Value;
        Check("picking beside the board selects nothing", new Rect2(Vector2.Zero, view.Size).HasPoint(margin) && view.CellAt(margin) == null, margin.ToString());

        long run = 710;
        foreach (int population in new[] { 1500, 10_000 })
        {
            main.DisplayFrame(Full3DFixture(population, run++), true);
            foreach (var (preset, x, y) in Full3DPickingPoses)
            {
                view.SetPreset(preset); view.CenterOn(x, y); await Frames(2);
                var geometry = new ScreenGeometry(view); var random = new Random(41);
                int samples = 0, wrong = 0, covering = 0, gaps = 0, groundRight = 0; string first = "";
                // Few bodies cover another cell on a sparse board, so it takes more samples to meet some.
                for (int i = 0; i < (population < 10_000 ? 3000 : 600); i++)
                {
                    var pixel = new Vector2((float)random.NextDouble(), (float)random.NextDouble()) * (Vector2)view.BoardViewport.Size;
                    var expected = geometry.At(pixel);
                    var picked = view.CellAt(pixel * view.Size / (Vector2)view.BoardViewport.Size);
                    samples++;
                    if (picked != (expected.Organism ?? expected.Ground))
                    { wrong++; if (first.Length == 0) first = $"; first at {pixel}: picked={picked}, expected={expected}"; }
                    if (expected.Organism.HasValue && expected.Organism != expected.Ground) covering++;
                    if (expected.PassedGap) gaps++;
                    if (expected.Ground == (expected.Organism ?? expected.Ground)) groundRight++;
                }
                Check($"picking agrees with the projected drawn triangles: population {population}, {preset} at {x},{y}", wrong == 0 &&
                    // Separate far bodies stay within their own cell on screen in the steep whole-board view.
                    (covering > 0 && gaps > 0 || population < 10_000 && preset == Full3DPreset.Fit),
                    $"samples={samples}; wrong={wrong}; organism covers another cell={covering}; seen through a gap={gaps}; " +
                    $"a ground-only picker would get {samples - groundRight} wrong{first}");
            }
        }
    }

    private async Task Full3DMinimapChecks()
    {
        Main main = viewer!; Full3DView view = main.FullView;
        foreach (var pose in new[] { (Full3DPreset.Fit, 50f, 50f), (Full3DPreset.Oblique, 50f, 50f), (Full3DPreset.Oblique, 3f, 96f),
            (Full3DPreset.Side, 50f, 50f), (Full3DPreset.Side, 97f, 4f), (Full3DPreset.Side, 20f, 99f) })
        {
            view.SetPreset(pose.Item1);
            if (pose.Item1 != Full3DPreset.Fit) view.CenterOn(pose.Item2, pose.Item3);
            await Frames(2);
            bool horizon = view.BoardCamera.ProjectRayNormal(new Vector2(view.BoardViewport.Size.X / 2f, 1)).Y > 0;
            Vector2[] outline = main.Minimap.ViewFootprint.ToArray();
            int inside = 0, wrong = 0;
            // Every ground point of a fine lattice is either in the native image or not; the outline must say the same.
            for (int row = 0; row < 400; row++)
            for (int column = 0; column < 400; column++)
            {
                var ground = new Vector2(column * .25f + .125f, row * .25f + .125f);
                var point = new Vector3(ground.X, 0, ground.Y);
                bool seen = InNativeImage(view, point), sure = seen ? InNativeImage(view, point, -1) : !InNativeImage(view, point, 1);
                if (seen) inside++;
                if (sure && seen != InsidePolygon(ground, outline)) wrong++;
            }
            Check($"minimap outline matches the native image: {pose}, horizon {(horizon ? "in" : "out of")} view",
                wrong == 0 && inside > 0 && outline.All(point => point.IsFinite() && point.X >= -.001f && point.Y >= -.001f && point.X <= 100.001f && point.Y <= 100.001f) &&
                horizon == (pose.Item1 == Full3DPreset.Side), $"lattice points in view={inside}; wrong={wrong}; outline={string.Join(' ', outline)}");
        }
        view.SetPreset(Full3DPreset.Oblique);
        main.Minimap._GuiInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = main.Minimap.Size * .25f });
        await Frames(2);
        Check("a minimap click moves the Full 3D camera and keeps its preset", view.Focus.X < 35 && view.Focus.Y < 35 && Math.Abs(view.ElevationDegrees - 35) < .01f,
            "focus=" + view.Focus);
    }

    private async Task Full3DEdgeAndResizeChecks()
    {
        Main main = viewer!; Full3DView view = main.FullView;
        main.DisplayFrame(Full3DFixture(10_000, 720), true); await Frames(2);
        float outside = 0; int borderOrganisms = 0;
        foreach (var corner in new[] { (0, 0), (99, 0), (0, 99), (99, 99) })
        {
            view.SetDetailLevel(4); view.CenterOn(corner.Item1 + .5f, corner.Item2 + .5f); await Frames(1);
            foreach (ViewCell cell in view.Frame!.Cells)
            {
                if ((cell.X is > 0 and < 99 && cell.Y is > 0 and < 99) || view.DrawnTier(cell.X, cell.Y) == 0) continue;
                borderOrganisms++;
                foreach (Full3DView.Part part in view.DrawnParts(cell.X, cell.Y))
                    foreach (Vector3 vertex in part.Shape.Vertices)
                    {
                        Vector3 point = part.Transform * vertex;
                        if (point.Y > 0) outside = MathF.Max(outside, MathF.Max(MathF.Max(-point.X, point.X - 100), MathF.Max(-point.Z, point.Z - 100)));
                    }
            }
            Check($"the board corner stays pickable {corner}", view.CellAt(view.Project(new Vector3(corner.Item1 + .5f, .13f, corner.Item2 + .5f))!.Value) == corner);
        }
        Check("border organisms do not hang over the edge of the board", borderOrganisms > 20 && outside <= 0, $"organisms={borderOrganisms}; overhang={outside:0.000}");

        foreach (var size in new[] { new Vector2I(1366, 768), new Vector2I(1920, 1080) })
        {
            GetTree().Root.Size = size; view.Fit(); await Frames(4);
            bool whole = new[] { Vector3.Zero, new Vector3(100, 0, 0), new Vector3(100, 0, 100), new Vector3(0, 0, 100) }.All(corner => InNativeImage(view, corner));
            view.SetPreset(Full3DPreset.Side); view.CenterOn(50.5f, 50.5f); await Frames(3);
            var (_, missed, extra) = CompareWithNativeView(view, view.Frame!);
            Check($"resizing keeps fit, visibility and picking coherent {size}", whole && missed == 0 && extra == 0 &&
                view.CellAt(view.Project(view.DrawnParts(50, 50)[0].Transform * new Vector3(0, .13f, 0))!.Value) is { } picked && picked.X == 50 && picked.Y is 50 or 51,
                $"whole board={whole}; missed={missed}; extra={extra}");
            Check($"the Full 3D controls fit the window {size}", main.CameraBox.GetGlobalRect().End.X <= size.X &&
                view.GetGlobalRect().End.X <= Control<TabContainer>("DetailTabs").GetGlobalRect().Position.X + 1 &&
                Control<Button>("SideButton").Visible && Control<Button>("SideButton").GetGlobalRect().End.X <= size.X);
        }

        view.SetPreset(Full3DPreset.Oblique); view.CenterOn(50, 50); await Frames(2);
        Vector2 anchor = view.Size * new Vector2(.3f, .7f), held = view.GroundAt(anchor)!.Value;
        view._GuiInput(new InputEventMouseButton { ButtonIndex = MouseButton.WheelUp, Pressed = true, Position = anchor });
        Check("the wheel zooms at the cursor", view.GroundAt(anchor)!.Value.DistanceTo(held) < .02f && view.Distance < 40);
        Vector2 end = anchor + new Vector2(140, -90); held = view.GroundAt(anchor)!.Value;
        view._GuiInput(new InputEventMouseButton { ButtonIndex = MouseButton.Middle, Pressed = true, Position = anchor });
        view._GuiInput(new InputEventMouseMotion { Position = end, Relative = end - anchor, ButtonMask = MouseButtonMask.Middle });
        view._GuiInput(new InputEventMouseButton { ButtonIndex = MouseButton.Middle, Pressed = false, Position = end });
        Check("dragging keeps the grabbed ground under the cursor", view.GroundAt(end)!.Value.DistanceTo(held) < .02f);
        view.SetPreset(Full3DPreset.Side); view.ZoomAt(1.2f, new Vector2(view.Size.X / 2, 2)); view.ZoomBy(1000); await Frames(1);
        Check("zooming above the horizon and to the limit keeps the camera above all tissue", view.BoardCamera.Position.IsFinite() &&
            view.BoardCamera.Position.Y > Full3DShapes.MaximumHeight + .2f, view.BoardCamera.Position.ToString());
        view.ZoomBy(.00001f); await Frames(1);
        Check("zooming out ends at the whole board", Math.Abs(view.Zoom - 1) < .001f && new[] { Vector3.Zero, new Vector3(100, 0, 0),
            new Vector3(100, 0, 100), new Vector3(0, 0, 100) }.All(corner => InNativeImage(view, corner)));
    }

    private async Task Full3DSelectionChecks()
    {
        Main main = viewer!; Full3DView view = main.FullView;
        ViewFrame alive = Step4Fixtures.Create(1000, run: 730);
        main.DisplayFrame(alive, true); view.FocusSelection(); await Frames(2);
        ViewOrganism followed = alive.Selected; int index = followed.Y * alive.Width + followed.X;
        Check("a living selection is not marked as ended", main.SelectedId == followed.Id && !view.SelectionIsHistorical &&
            view.Focus.DistanceTo(new Vector2(followed.X + .5f, followed.Y + .5f)) < .001f);
        var cells = alive.Cells.ToArray(); cells[index] = cells[index] with { OrganismId = 900_002 };
        var ended = alive with { Season = 65, Cells = System.Array.AsReadOnly(cells), Selected = followed with { IsAlive = false, Health = 0 } };
        main.DisplayFrame(ended, true); await Frames(2);
        Check("a replacement occupant does not inherit the selection", view.SelectedOrganismId == followed.Id && view.SelectionIsHistorical);
        main.SelectCell(followed.X, followed.Y); await Frames(1);
        Check("the replacement can be selected explicitly", view.SelectedOrganismId == 900_002 && !view.SelectionIsHistorical);
        view.HighlightedPattern = "pattern-0";
        main.DisplayFrame(alive with { RunId = 731, Season = 0, Selected = null! }, true); await Frames(1);
        Check("restart clears selection and highlight", main.SelectedId == null && view.SelectedOrganismId == null && view.SelectedCell == null &&
            view.HighlightedPattern == null && !view.SelectionIsHistorical);
    }

    private const string IdentityShader = """
        shader_type spatial;
        render_mode unshaded, cull_disabled;
        uniform bool ground = false;
        void fragment() { ALBEDO = ground ? vec3(0.0) : COLOR.rgb; }
        """;

    /// <summary>Compares picking with real GPU pixels: every organism is drawn in one flat colour that names its cell.</summary>
    private async Task Full3DImageChecks()
    {
        Main main = viewer!; Full3DView view = main.FullView;
        ViewFrame board = Full3DFixture(10_000, 740);
        // Channels from 50 up: the engine's own colour conversion shifts darker values by several steps.
        static int Name(int index) => (index % 25 * 8 + 50) << 16 | (index / 25 % 25 * 8 + 50) << 8 | (index / 625 * 8 + 50);
        var cells = board.Cells.Select((cell, index) => index * 31 % 100 < 55 ? cell with { ColorArgb = unchecked((int)0xFF000000) | Name(index) } :
            cell with { OrganismId = null }).ToArray();
        main.DisplayFrame(board with { Cells = System.Array.AsReadOnly(cells), Selected = null! }, true);
        using var tissue = new ShaderMaterial { Shader = new Shader { Code = IdentityShader } };
        using var ground = new ShaderMaterial { Shader = new Shader { Code = IdentityShader } };
        using var blades = new ShaderMaterial { Shader = new Shader { Code = GrassIdentityShader } };
        ground.SetShaderParameter("ground", true);
        Viewport.Msaa smoothing = view.BoardViewport.Msaa3D; view.BoardViewport.Msaa3D = Viewport.Msaa.Disabled;
        view.SelectedCell = null; view.SelectedOrganismId = null;
        var replaced = new List<(GeometryInstance3D Node, Material Material)>();
        try
        {
            foreach (var (preset, focusX, focusY, close) in Full3DPickingPoses.Select(pose => (pose.Preset, pose.X, pose.Y, false)).Append((Full3DPreset.Side, 50, 50, true)).Append((Full3DPreset.Oblique, 50, 50, true)))
            {
                // Close to a meadow, blades are wide enough to be sampled.
                if (close) main.DisplayFrame(WithFood(main.DisplayedFrame!, (_, _) => 10), true);
                view.SetPreset(preset); view.CenterOn(focusX, focusY); if (close) view.ZoomBy(100); await Frames(1);
                foreach (GeometryInstance3D node in view.BoardViewport.FindChildren("*", nameof(GeometryInstance3D), true, false).OfType<GeometryInstance3D>())
                {
                    if (node.MaterialOverride == tissue || node.MaterialOverride == ground || node.MaterialOverride == blades) continue;
                    replaced.Add((node, node.MaterialOverride)); node.MaterialOverride = IsGrass(node) ? blades : node is MultiMeshInstance3D ? tissue : ground;
                }
                await Frames(4);
                using Image image = view.BoardViewport.GetTexture().GetImage();
                var random = new Random(43); int samples = 0, wrong = 0, organisms = 0, covering = 0, grass = 0, beyond = 0; string first = "";
                // From the edge, half of the image is backdrop, so it takes more samples to meet enough organisms.
                int wanted = focusY > 90 || close ? 3000 : 1500;
                for (int attempt = 0; attempt < wanted * 4 && samples < wanted; attempt++)
                {
                    int x = random.Next(1, image.GetWidth() - 1), y = random.Next(1, image.GetHeight() - 1);
                    Color color = image.GetPixel(x, y);
                    // Borders between two shapes depend on the exact raster rule, so sample inside flat areas only.
                    bool flat = true;
                    for (int dy = -1; dy <= 1 && flat; dy++) for (int dx = -1; dx <= 1 && flat; dx++) flat = image.GetPixel(x + dx, y + dy) == color;
                    if (!flat) continue;
                    samples++;
                    Vector2 local = new Vector2(x + .5f, y + .5f) * view.Size / (Vector2)view.BoardViewport.Size;
                    Vector2? groundPoint = view.GroundAt(local);
                    (int X, int Y)? under = groundPoint is { } p && p.X >= 0 && p.Y >= 0 && p.X < 100 && p.Y < 100 ? ((int)p.X, (int)p.Y) : null;
                    (int X, int Y)? expected = under;
                    int red = (int)MathF.Round((color.R8 - 50) / 8f), green = (int)MathF.Round((color.G8 - 50) / 8f), blue = (int)MathF.Round((color.B8 - 50) / 8f);
                    // Ground is black and the backdrop darker than any code.
                    if (color.R8 > 40 && color.G8 > 40 && color.B8 > 40)
                    {
                        int index = red + green * 25 + blue * 625;
                        expected = (index % 100, index / 100);
                        if (cells[index].OrganismId.HasValue) { organisms++; if (expected != under) covering++; } else { grass++; if (expected != under) beyond++; }
                    }
                    var picked = view.CellAt(local);
                    if (picked != expected) { wrong++; if (first.Length == 0) first = $"; first at ({x},{y}) rgb={color.R8},{color.G8},{color.B8}: picked={picked}, expected={expected}"; }
                }
                Check($"picking agrees with GPU pixels: {preset} at {focusX},{focusY}{(close ? " close to grass" : "")}", samples >= 800 && wrong == 0 && (!close || grass > 60 && (beyond > 0 || preset != Full3DPreset.Side)) &&
                    // Whole-board cells are about seven pixels wide, so few flat areas lie on a body and none on an overlap.
                    (preset == Full3DPreset.Fit ? organisms > 40 : organisms > 200 && covering > 0),
                    $"samples={samples}; organism pixels={organisms}; covering another cell={covering}; grass pixels={grass}; grass in front of another cell={beyond}; wrong={wrong}{first}");
            }
        }
        finally
        {
            foreach (var (node, material) in replaced) node.MaterialOverride = material;
            view.BoardViewport.Msaa3D = smoothing;
            tissue.Shader.Dispose(); ground.Shader.Dispose(); blades.Shader.Dispose();
        }

        await Full3DFarOutlineCheck();
        var colors = new[] { 0xFF0000, 0x00FF00, 0x0000FF, 0x808080, 0xFFFFFF, 0x000000, 0xFF8000, 0x3399AA };
        main.DisplayFrame(WithOrganisms(Full3DFixture(0, 741), colors.Select((rgb, i) => (46 + i % 4 * 2, 48 + i / 4 * 2, rgb)).ToArray()), true);
        view.SetPreset(Full3DPreset.Fit); view.SetDetailLevel(4); view.CenterOn(49.5f, 49.5f); view.ZoomBy(.8f); await Frames(4);
        using (Image lit = view.BoardViewport.GetTexture().GetImage())
        {
            double worst = 0; string detail = "";
            for (int i = 0; i < colors.Length; i++)
            {
                // Always the same place on the swelling around the crown, which stands off the cell centre.
                Vector3 crown = view.DrawnParts(46 + i % 4 * 2, 48 + i / 4 * 2)[1].Transform.Origin;
                Vector2 pixel = view.BoardCamera.UnprojectPosition(new Vector3(crown.X, 0, crown.Z) + new Vector3(-.10f, .115f, .06f));
                Color seen = AveragePatch(lit, pixel, 3), source = Color.Color8((byte)(colors[i] >> 16), (byte)(colors[i] >> 8), (byte)colors[i]);
                double error = Math.Max(Math.Abs(seen.R - source.R), Math.Max(Math.Abs(seen.G - source.G), Math.Abs(seen.B - source.B)));
                worst = Math.Max(worst, error); detail += $"{colors[i]:X6}->{seen.R8:X2}{seen.G8:X2}{seen.B8:X2} ";
            }
            using Image bareGround = await GroundImage(); Color soil = AveragePatch(bareGround, view.BoardCamera.UnprojectPosition(new Vector3(47.5f, 0, 49.5f)), 3);
            Color food = BoardView3D.FoodColor(main.DisplayedFrame!.Cells[4947].Food);
            measurements.Add(new { kind = "full3d_colour", lit = detail.Trim(), soilSeen = soil.ToHtml(false), soilSource = food.ToHtml(false) });
            Check("lit bodies stay close to their supplied test colour", worst <= .20, $"largest channel error={worst:0.000}; {detail}");
            Check("the food ground keeps its exact colour", ColorDistance(soil, food) < .03f, $"seen={soil.ToHtml(false)}; source={food.ToHtml(false)}");
        }
    }

    /// <summary>Owner decision DEC-0038: below 12 pixels a body may only blend its own colour with the bare ground.</summary>
    private async Task Full3DFarOutlineCheck()
    {
        Main main = viewer!; Full3DView view = main.FullView; SelectLayerThroughUi(main, 0);
        ViewFrame bare = Full3DFixture(0, 742);
        ViewFrame occupied = WithOrganisms(bare, Step5RgbSamples.Select((sample, i) => (30 + i % 4 * 12, 30 + i / 4 * 12, sample.Rgb)).ToArray());
        view.SetPreset(Full3DPreset.Fit); main.DisplayFrame(bare, true); await Frames(4);
        using Image ground = view.BoardViewport.GetTexture().GetImage();
        main.DisplayFrame(occupied, true); await Frames(4);
        using Image bodies = view.BoardViewport.GetTexture().GetImage();
        int offenders = 0, changed = 0; double worst = 0; string first = "";
        for (int i = 0; i < Step5RgbSamples.Length; i++)
        {
            var center = new Vector3(30.5f + i % 4 * 12, 0, 30.5f + i / 4 * 12);
            Vector2 middle = view.BoardCamera.UnprojectPosition(center); int reach = (int)(view.ProjectedCellSize * 1.2f);
            int rgb = Step5RgbSamples[i].Rgb;
            Color source = Color.Color8((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb), core = bodies.GetPixel((int)middle.X, (int)middle.Y);
            worst = Math.Max(worst, Math.Max(Math.Abs(core.R - source.R), Math.Max(Math.Abs(core.G - source.G), Math.Abs(core.B - source.B))));
            for (int y = (int)middle.Y - reach; y <= (int)middle.Y + reach; y++)
            for (int x = (int)middle.X - reach; x <= (int)middle.X + reach; x++)
            {
                Color now = bodies.GetPixel(x, y), before = ground.GetPixel(x, y);
                if (now == before) continue;
                changed++;
                bool Outside(float value, float a, float b) => value < Math.Min(a, b) - .03f || value > Math.Max(a, b) + .03f;
                if (!Outside(now.R, before.R, source.R) && !Outside(now.G, before.G, source.G) && !Outside(now.B, before.B, source.B)) continue;
                offenders++; if (first.Length == 0) first = $"; first {Step5RgbSamples[i].Name} at ({x},{y}): {now.ToHtml(false)}, ground {before.ToHtml(false)}";
            }
        }
        Check("the far view shows unhighlighted test colours without dark or pale outlines", view.DetailLevel == 1 && changed > 160 && offenders == 0 && worst <= .04,
            $"changed pixels={changed}; outline pixels={offenders}; largest centre channel error={worst:0.000}{first}", false);
    }

    /// <summary>Use the actual species palette. On joined mats the ring must light tissue, not just the bare ground.</summary>
    private async Task Full3DSpeciesPixelChecks()
    {
        Main main = viewer!; Full3DView view = main.FullView;
        const string key = "1,4,2,1,1,4,2,5";
        var block = Enumerable.Range(0, 9).Select(i => (48 + i % 3, 49 + i / 3, 0x311315)).Append((52, 50, 0x311514));
        ViewFrame world = WithOrganisms(Full3DFixture(0, motionRun++), block.ToArray());
        var cells = world.Cells.Select(cell => cell.OrganismId.HasValue ? cell with
            { PatternKey = cell.X == 52 ? "1,4,2,1,2,4,2,4" : key } : cell).ToArray();
        main.DisplayFrame(world with { Cells = System.Array.AsReadOnly(cells) }, true);
        SelectLayerThroughUi(main, 1); view.SetPreset(Full3DPreset.Fit); view.SetDetailLevel(3); view.CenterOn(50.5f, 50.5f); await Frames(4);
        using Image plain = BoardImage(); bool[] tissue = await TissueMask();
        try
        {
            view.HighlightedPattern = key; await Frames(4);
            using Image lit = BoardImage(); int white = 0, dimmed = 0, pink = 0, width = lit.GetWidth();
            for (int i = 0; i < tissue.Length; i++)
            {
                if (!Inside(tissue, i, width)) continue;
                Color before = plain.GetPixel(i % width, i / width), after = lit.GetPixel(i % width, i / width);
                if (before.R > before.G + .15f && before.R > before.B)
                {
                    if (Math.Min(after.R, Math.Min(after.G, after.B)) > .85f) white++;
                    if (ChannelError(before, after) < .02f) pink++;
                }
                if (before.B > before.R + .2f && after.B < before.B * .6f) dimmed++;
            }
            Check("Full 3D lights the joined pink species, keeps its colour inside and dims the blue neighbour",
                white > 20 && pink > 20 && dimmed > 20, $"white ring={white}, pink tissue={pink}, dimmed blue={dimmed}");
        }
        finally { view.HighlightedPattern = null; SelectLayerThroughUi(main, 0); }
    }

    private async Task Full3DClickCheck()
    {
        Main main = viewer!; Full3DView view = main.FullView;
        const int thorn = 3 << 21 | 0x012345;
        main.DisplayFrame(WithOrganisms(Full3DFixture(0, 750), (50, 50, thorn)), true);
        view.SetPreset(Full3DPreset.Side); view.CenterOn(50.5f, 50.5f); await Frames(3);
        Vector2 local = view.Project(view.DrawnParts(50, 50)[1].Transform * new Vector3(.027f, .315f, 0))!.Value, click = view.GlobalPosition + local;
        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = click, GlobalPosition = click });
        await Frames(1);
        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = click, GlobalPosition = click });
        await Frames(2);
        Check("a real click on a tall tip selects that organism", main.SelectedId == 50 * 100 + 50 + 1, "selected=" + main.SelectedId);
    }

    /// <summary>The first image after the board changed size must already be the settled one, also when the layout moved late in the frame.</summary>
    private async Task Full3DLateLayoutCheck()
    {
        Main main = viewer!; Full3DView view = main.FullView;
        main.DisplayFrame(Full3DFixture(5000, 755), true);
        ViewCell chosen = main.DisplayedFrame!.Cells.First(cell => cell.OrganismId.HasValue && cell.X > 48 && cell.Y > 48);
        main.SelectCell(chosen.X, chosen.Y); view.SetPreset(Full3DPreset.Oblique); await Frames(4);
        foreach (bool late in new[] { false, true })
            foreach (bool shown in new[] { !main.HistoryToggle.ButtonPressed, main.HistoryToggle.ButtonPressed })
            {
                Vector2I before = view.BoardViewport.Size;
                void Change() => main.HistoryToggle.ButtonPressed = shown;
                if (late) Callable.From(Change).CallDeferred(); else Change();
                await Frames(1);
                using Image first = view.BoardViewport.GetTexture().GetImage(); await Frames(5);
                using Image settled = view.BoardViewport.GetTexture().GetImage();
                Check($"the first image after a board size change is already right: history {(shown ? "shown" : "hidden")}, {(late ? "late" : "early")} in the frame",
                    before != settled.GetSize() && first.GetSize() == settled.GetSize() && first.GetData().AsSpan().SequenceEqual(settled.GetData()),
                    $"{before} to {settled.GetSize()}; first image {first.GetSize()}");
            }
    }

    private async Task Full3DLiveChecks()
    {
        // GeneLead measured two typical end states: seed 29 fills the board, seed 11 stays sparse.
        int seasons = gpu ? 504 : 40; var alone = await WithoutViewer(29, seasons);
        viewer!.QueueFree(); await Frames(2);
        viewer = await Full3DLiveWorld(29, seasons); Main main = viewer;
        Full3DView view = main.FullView; ViewFrame shown = main.DisplayedFrame!;
        Check("Full 3D follows the live worker", ReferenceEquals(view.Frame, shown) && shown.Population > 0, $"season={shown.Season}; population={shown.Population}");
        Check("organ slots agree with the collector's own pattern text", shown.Cells.Where(cell => cell.OrganismId.HasValue).All(cell =>
            string.Join(',', Enumerable.Range(0, 8).Select(slot => Full3DView.SlotType(cell.ColorArgb, slot))) == cell.PatternKey));
        string state = SimulationSnapshot.Capture().Sha256, random = DnaCommon.RandomSource.State;
        long draws = DnaCommon.RandomSource.DrawCount, run = shown.RunId;
        Check("a world watched in Full 3D with movements has the same state, RNG and draw count as one without a viewer", alone == (state, random, draws) && movedFrames > 0,
            $"season={shown.Season}; drawn frames with movement={movedFrames}; draws={draws}; state={state[..16]}");
        Full3DObservedNamesCheck("seed 29");
        foreach (int mode in new[] { 3, 0, 3, 1, 3, 2, 3 })
        {
            main.SetViewMode(mode); ChooseDetail(mode == 1 ? 1 : 0); await Frames(2);
            if (mode != 3) continue;
            foreach (Full3DPreset preset in Full3DPresets)
            {
                view.SetPreset(preset); view.ZoomBy(1.3f); view.CenterOn(30, 60); view.CellAt(view.Size / 2); await Frames(2);
            }
        }
        Check("four views and every preset leave the paused run, state, RNG and draw count unchanged", state == SimulationSnapshot.Capture().Sha256 &&
            random == DnaCommon.RandomSource.State && draws == DnaCommon.RandomSource.DrawCount && main.DisplayedFrame!.RunId == run && main.DisplayedFrame.Season == shown.Season);
        await PanelLiveChecks(main);
        if (gpu) { await PanelCaptures(main); await Full3DCaptures(main, "full"); await Full3DMotionCaptures(main, "full"); await Full3DMotionStrip(main, "attack"); }
        await Full3DLiveSpeedChecks(main);
        await PanelRestartCheck(main);
        await main.StopSimulationAsync().WaitAsync(TimeSpan.FromSeconds(10));
        Check("Full 3D live worker shuts down", !main.HasSimulation);
        main.QueueFree(); await Frames(2);
        viewer = await Full3DLiveWorld(11, gpu ? 400 : 40);
        Full3DObservedNamesCheck("seed 11");
        if (!gpu) return;
        await Full3DCaptures(viewer, "sparse"); await Full3DMotionCaptures(viewer, "sparse"); await Full3DMotionStrip(viewer, "glide");
    }

    /// <summary>A default world advanced through the real Cycle button.</summary>
    private async Task<Main> Full3DLiveWorld(int seed, int seasons)
    {
        Main main = GD.Load<PackedScene>("res://Scenes/Main.tscn").Instantiate<Main>();
        main.InitialOptions = new SimulationRunOptions { Mode = SimulationMode.DeterministicReference, Seed = seed };
        viewer = main; AddChild(main); main.SetViewMode(ViewMode.Full3D);
        await WaitFor(() => main.DisplayedFrame is { Season: 0, Status: "Paused" }, "Full 3D initial paused worker");
        main.SpeedBox.Select(5); main.SpeedBox.EmitSignal(OptionButton.SignalName.ItemSelected, 5L);
        for (int season = 8; season <= seasons; season += 8)
        {
            main.CycleButton.EmitSignal(Button.SignalName.Pressed);
            await WaitFor(() => { Observe(main.DisplayedFrame!); return main.DisplayedFrame is { Status: "Paused" } frame && frame.Season == season && main.PendingCommand == 0; }, "Full 3D live cycle", 60);
        }
        return main;
    }

    private async Task Full3DCaptures(Main main, string world)
    {
        GetTree().Root.Size = new Vector2I(1920, 1080);
        // The text above the board refreshes less often than the board itself.
        await ToSignal(GetTree().CreateTimer(1), SceneTreeTimer.SignalName.Timeout);
        Full3DView view = main.FullView; ViewFrame frame = main.DisplayedFrame!;
        // The most crowded place that also has open edges, away from the border.
        int Around(ViewCell cell) => Enumerable.Range(-3, 7).Sum(dy => Enumerable.Range(-3, 7).Count(dx =>
            frame.Cells[(cell.Y + dy) * frame.Width + cell.X + dx].OrganismId.HasValue));
        ViewCell subject = frame.Cells.Where(cell => cell.OrganismId.HasValue && cell.X is > 15 and < 85 && cell.Y is > 15 and < 85)
            .OrderByDescending(cell => Math.Min(Around(cell), 34)).ThenBy(cell => cell.OrganismId).First();
        foreach (string name in new[] { "fit", "oblique", "side", "close", "organisms-layer", "food-layer", "oblique-low", "close-low" })
        {
            SelectLayerThroughUi(main, name == "organisms-layer" ? 1 : name == "food-layer" ? 2 : 0); ChooseDetail(name.EndsWith("-low") ? 1 : 0);
            view.SetPreset(name switch { "fit" => Full3DPreset.Fit, "side" => Full3DPreset.Side, _ => Full3DPreset.Oblique });
            if (name != "fit") view.CenterOn(subject.X + .5f, subject.Y + .5f);
            if (name.StartsWith("close")) view.ZoomBy(5);
            if (name == "organisms-layer") view.ZoomBy(2);
            await Frames(5);
            using Image image = GetViewport().GetTexture().GetImage();
            string path = Path.Combine(Path.GetDirectoryName(output)!, $"r04_look_{world}_{name}.png");
            Check($"live world capture: {world} {name}", image.SavePng(path) == Error.Ok, $"{path}; season={frame.Season}; population={frame.Population}; " +
                $"drawn={view.OrganismInstanceCount}; triangles={view.SubmittedTriangleCount}");
        }
        SelectLayerThroughUi(main, 0); ChooseDetail(0);
    }

    private async Task Full3DBenchmark()
    {
        if (!gpu) throw new InvalidOperationException("Full 3D benchmark requires an actual GPU window.");
        GetTree().Root.Size = new Vector2I(1920, 1080);
        Main main = viewer!; main.SetViewMode(ViewMode.Full3D); await Frames(4);
        // Same method as DepthBenchmark: 3 s warmup, 7 s sample, ten detached snapshots per second.
        const double warmupSeconds = 3, sampleSeconds = 7, snapshotHz = 10;
        const long firstSampleSlot = 30, lastReplaySlot = 99; const int expectedSampleSnapshots = 70;
        static int CountSampleSlots(long first, long last) => (int)Math.Max(0, Math.Min(last, lastReplaySlot) - Math.Max(first, firstSampleSlot) + 1);
        RenderingServer.ViewportSetMeasureRenderTime(main.FullView.BoardViewport.GetViewportRid(), true);
        // The settled picture near one organism, in addition to the presets.
        const bool near = true;
        foreach (int low in new[] { 0, 1 })
        foreach (var ((population, preset, moving, acting, close), full) in new[] { (0, Full3DPreset.Oblique, false, false, near), (1000, Full3DPreset.Oblique, false, false, near), (10_000, Full3DPreset.Oblique, false, false, near), (0, Full3DPreset.Fit, false, false, !near), (1000, Full3DPreset.Fit, false, false, !near), (10_000, Full3DPreset.Fit, false, false, !near),
            (0, Full3DPreset.Oblique, false, false, !near), (1000, Full3DPreset.Oblique, false, false, !near), (10_000, Full3DPreset.Oblique, false, false, !near), (10_000, Full3DPreset.Side, false, false, !near),
            (10_000, Full3DPreset.Oblique, true, false, !near), (10_000, Full3DPreset.Oblique, false, true, !near), (10_000, Full3DPreset.Oblique, true, true, !near) }.Select(item => (item, false))
            // The largest board: all panels hidden.
            .Concat(new[] { ((10_000, Full3DPreset.Oblique, false, false, !near), true), ((10_000, Full3DPreset.Oblique, false, true, !near), true) }))
        {
            // Its own run every time: a season already shown in a run never plays again.
            ViewFrame fixture = Full3DFixture(population, 800 + population + (int)preset) with { RunId = motionRun++ };
            var actions = acting ? EveryoneActs(fixture, 0) : System.Array.Empty<(long, ViewAction)>(); var movingIntervals = new List<double>(); int fewestMarks = int.MaxValue;
            // Making ten thousand records is the worker's job in the viewer; here it is part of the measured frame.
            ViewFrame Shown(int season) => acting ? WithActions(fixture, season, actions.Select(item => (item.Item1, item.Item2 with { Season = season })).ToArray()) : fixture with { Season = season };
            await AllPanels(!full); main.DisplayFrame(fixture, true); ChooseDetail(low); main.FullView.SetPreset(preset); if (close) main.FullView.SetDetailLevel(4);
            var intervals = new List<double>(700); var graphics = new List<double>(700); var uploads = new List<double>(100);
            long started = Stopwatch.GetTimestamp(), previous = started, ended = started, nextReplaySlot = 1; long? sampleStarted = null;
            int replayed = 0, skipped = 0, step = 0, uploadsBefore = main.FullView.UploadCount, mostUploads = 0; double spentBefore = main.FullView.TotalUploadMilliseconds;
            GD.Print($"FULL3D_BENCHMARK population={population} preset={preset}: warmup3s sample7s replay10Hz");
            while (true)
            {
                await Frames(1);
                long now = Stopwatch.GetTimestamp(); double elapsed = (now - started) / (double)Stopwatch.Frequency;
                if (elapsed >= warmupSeconds) { sampleStarted ??= previous; intervals.Add((now - previous) * 1000d / Stopwatch.Frequency); graphics.Add(RenderingServer.ViewportGetMeasuredRenderTimeGpu(main.FullView.BoardViewport.GetViewportRid())); ended = now; }
                previous = now;
                int frameUploads = main.FullView.UploadCount - uploadsBefore; double spent = main.FullView.TotalUploadMilliseconds - spentBefore;
                uploadsBefore += frameUploads; spentBefore += spent;
                if (elapsed >= warmupSeconds && main.FullView.IsMoving) movingIntervals.Add(intervals[^1]);
                if (elapsed >= warmupSeconds) fewestMarks = Math.Min(fewestMarks, main.FullView.ActionCueCount);
                if (elapsed >= warmupSeconds && frameUploads > 0) { uploads.Add(spent); mostUploads = Math.Max(mostUploads, frameUploads); }
                if (elapsed >= warmupSeconds + sampleSeconds) { skipped += CountSampleSlots(nextReplaySlot, lastReplaySlot); break; }
                if (moving) MoveFull3DCamera(main.FullView, step++);
                long dueSlot = Math.Min((long)Math.Floor(elapsed * snapshotHz), lastReplaySlot);
                if (dueSlot < nextReplaySlot) continue;
                skipped += CountSampleSlots(nextReplaySlot, dueSlot - 1);
                main.DisplayFrame(Shown(fixture.Season + (int)dueSlot), false);
                if (dueSlot >= firstSampleSlot) replayed++;
                nextReplaySlot = dueSlot + 1;
            }
            double graphicsMean = graphics.Count > 0 ? graphics.Average() : 0; intervals.Sort(); uploads.Sort(); movingIntervals.Sort(); graphics.Sort();
            double movingP95 = movingIntervals.Count > 0 ? movingIntervals[(int)Math.Ceiling(movingIntervals.Count * .95) - 1] : 0;
            double seconds = sampleStarted.HasValue ? (ended - sampleStarted.Value) / (double)Stopwatch.Frequency : 0;
            double p95 = intervals.Count > 0 ? intervals[(int)Math.Ceiling(intervals.Count * .95) - 1] : double.PositiveInfinity;
            var result = new { kind = "full3d_renderer", population, preset = close ? "Close" : preset.ToString(), lowDetail = low == 1, graphicsMeanMilliseconds = graphicsMean, graphicsP95Milliseconds = graphics.Count > 0 ? graphics[(int)Math.Ceiling(graphics.Count * .95) - 1] : 0, movingCamera = moving, everyoneActs = acting, framesWithMovement = movingIntervals.Count, p95MovingFrameMilliseconds = movingP95, fewestMarks, uploadsPerFrameAtMost = mostUploads, framesWithUpload = uploads.Count, width = GetTree().Root.Size.X, height = GetTree().Root.Size.Y, fullView = full, boardWidth = main.FullView.Size.X, boardHeight = main.FullView.Size.Y,
                drawnOrganisms = main.FullView.OrganismInstanceCount, lowBodies = main.FullView.LowBodyCount, middleBodies = main.FullView.MiddleBodyCount,
                nearBodies = main.FullView.NearBodyCount, organs = main.FullView.OrganInstanceCount, triangles = main.FullView.SubmittedTriangleCount,
                batches = main.FullView.DrawnBatchCount, frames = intervals.Count, averageFps = seconds > 0 ? intervals.Count / seconds : 0,
                p95FrameMilliseconds = intervals.Count > 0 ? p95 : (double?)null, maxFrameMilliseconds = intervals.Count > 0 ? intervals[^1] : (double?)null,
                p95UploadMilliseconds = uploads.Count > 0 ? uploads[(int)Math.Ceiling(uploads.Count * .95) - 1] : (double?)null,
                sampleSnapshotsReplayed = replayed, sampleSnapshotsSkipped = skipped, simulationCalculationIncluded = false,
                notes = "Frame rate capped at 60. Main-loop intervals, not hardware presentation timings." };
            measurements.Add(result); GD.Print(JsonSerializer.Serialize(result));
            string label = $"population {population} {(close ? "close" : preset)}{(low == 1 ? " low detail" : "")}{(moving ? " moving camera" : "")}{(acting ? " everyone acts" : "")}{(full ? " full view" : "")}";
            // A running organ movement is not started again. All begin together here, so the board can rest until the season after they end.
            if (acting) Check("Full 3D benchmark moves most of the time and keeps the frame budget while it does " + label, movingIntervals.Count > intervals.Count * .7 && movingP95 <= 33.3 && main.FullView.OrganInstanceCount > 0,
                $"frames with movement={movingIntervals.Count}/{intervals.Count}; p95 of those {movingP95:0.00}ms; fewest marks={fewestMarks}", false);
            Check("Full 3D benchmark uploads at most once per drawn frame " + label, uploads.Count > 0 && mostUploads == 1, $"most uploads in one frame={mostUploads}", false);
            Check("Full 3D benchmark sample coverage " + label, intervals.Count > 0 && seconds >= sampleSeconds, $"{seconds:0.000}s", false);
            Check("Full 3D benchmark replay coverage " + label, replayed == expectedSampleSnapshots && skipped == 0, $"{replayed}/{expectedSampleSnapshots}; skipped {skipped}", false);
            Check("Full 3D benchmark frame budget " + label, p95 <= 33.3, $"p95 {p95:0.00}ms", false);
            Check("Full 3D benchmark measures the graphics time " + label, graphicsMean > 0, $"mean {graphicsMean:0.00}ms", false);
        }
        ChooseDetail(0);
    }

    /// <summary>One frame of dragging and wheeling at once, through the real input path. It circles, so the view stays over the board.</summary>
    private static void MoveFull3DCamera(Full3DView view, int step)
    {
        Vector2 at = view.Size * new Vector2(.5f, .55f), to = at + new Vector2(MathF.Cos(step * .1f), MathF.Sin(step * .1f)) * 6;
        view._GuiInput(new InputEventMouseButton { ButtonIndex = MouseButton.Middle, Pressed = true, Position = at });
        view._GuiInput(new InputEventMouseMotion { Position = to, Relative = to - at, ButtonMask = MouseButtonMask.Middle });
        view._GuiInput(new InputEventMouseButton { ButtonIndex = MouseButton.Middle, Pressed = false, Position = to });
        view._GuiInput(new InputEventMouseButton { ButtonIndex = step / 3 % 2 == 0 ? MouseButton.WheelDown : MouseButton.WheelUp, Pressed = true, Position = to });
    }
}
