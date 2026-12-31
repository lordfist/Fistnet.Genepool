using Fistnet.Genepool.Control;
using Fistnet.Genepool.Control.Presentation;
using Godot;

namespace Fistnet.Genepool.GodotViewer.Verification;

/// <summary>Grass, distant bodies and the Detail setting of the Full 3D view.</summary>
public partial class VerificationRunner
{
    /// <summary>Names the cell of a tuft in the same colour code as the organisms of the picking images.</summary>
    private const string GrassIdentityShader = """
        shader_type spatial;
        render_mode unshaded, cull_disabled;
        varying flat vec3 name;
        void vertex() {
            int index = int(floor(MODEL_MATRIX[3].z)) * 100 + int(floor(MODEL_MATRIX[3].x));
            name = vec3(float(index % 25), float(index / 25 % 25), float(index / 625)) * 8.0 / 255.0 + 50.0 / 255.0;
        }
        void fragment() { ALBEDO = name; }
        """;

    private static bool IsGrass(GeometryInstance3D node) => node is MultiMeshInstance3D && node.HasMeta("grass");

    private async Task Full3DCoverChecks()
    {
        Main main = viewer!; Full3DView view = main.FullView; GetTree().Root.Size = new Vector2I(1920, 1080); main.SetViewMode(ViewMode.Full3D); SelectLayerThroughUi(main, 0);
        GrassShapeCheck();
        JoinedBorderCheck();
        await GrassPlaceChecks();
        await DistantBodyCheck();
        await DetailSettingChecks();
        if (!gpu) return;
        await GrassColorCheck();
        await GrassTravelCheck();
        await ClosedBoardCheck();
        await WithFull3DTestColors(LowDetailImageChecks);
    }

    /// <summary>Every baked tuft: more with more food, low, inside its own cell, few and short beside a mat.</summary>
    private void GrassShapeCheck()
    {
        Full3DShapes shapes = Full3DShapes.Shared; float highest = 0, widest = 0, highestBeside = 0, nearest = 1; var blades = new int[11]; int most = 0, sides = 0;
        void Measure(Full3DShapes.Shape shape, ref float height) { foreach (Vector3 vertex in shape.Vertices) { height = MathF.Max(height, vertex.Y); widest = MathF.Max(widest, MathF.Max(MathF.Abs(vertex.X), MathF.Abs(vertex.Z))); } }
        for (int food = 1; food <= 10; food++)
        {
            for (int variant = 0; variant < Full3DShapes.GrassVariants; variant++) { Full3DShapes.Shape shape = shapes.Grass(food, variant); Measure(shape, ref highest); blades[food] += shape.TriangleCount; }
            for (int mask = 0; mask < 16; mask++)
            {
                if (shapes.GrassAround(food, mask) is not { } shape) continue;
                Measure(shape, ref highestBeside); most = Math.Max(most, shape.TriangleCount * Full3DShapes.GrassVariants * 3 - blades[food] * 2); sides |= 1 << mask;
                // A joined side carries tissue up to the edge of the cell.
                foreach (Vector3 vertex in shape.Vertices)
                    nearest = MathF.Min(nearest, MathF.Min((mask & (vertex.X > 0 ? Full3DShapes.East : Full3DShapes.West)) != 0 ? 0 : 1, (mask & (vertex.Z > 0 ? Full3DShapes.South : Full3DShapes.North)) != 0 ? 0 : 1));
            }
        }
        Check("grass is low, stays in its own cell and gets denser with every bit of food", highest <= .10f && widest < .5f && Enumerable.Range(1, 10).All(food => blades[food] > blades[food - 1]),
            $"highest={highest:0.000}; widest={widest:0.000}; blades of all tufts by food={string.Join('/', blades)}");
        Check("beside an organism grass is few and short, and there is none towards its neighbours", highestBeside <= .05f && most <= 0 && nearest == 1 && (sides & 1) != 0 && sides >> 15 == 0,
            $"highest={highestBeside:0.000}; masks with grass={Convert.ToString(sides, 2)}");
    }

    /// <summary>Where joined films of one colour meet, the light on them is nearly the same, whichever two shapes they have.</summary>
    private void JoinedBorderCheck()
    {
        // The light of the board: the sun and what comes from all around.
        Vector3 sun = -new Vector3(.55f, -1, -.35f).Normalized(); float darkest = float.MaxValue, brightest = 0, least = float.MaxValue, most = 0; int places = 0;
        for (int variant = 0; variant < Full3DShapes.Variants; variant++)
            for (int turn = 0; turn < 4; turn++)
            {
                Full3DShapes.Shape mat = Full3DShapes.Shared.Near(variant, 15); var place = new Basis(Vector3.Up, turn * MathF.PI / 2);
                for (int i = 0; i < mat.Vertices.Length; i++)
                {
                    // Films only: strands keep their form.
                    Vector3 vertex = mat.Vertices[i]; float out_ = MathF.Max(MathF.Abs(vertex.X), MathF.Abs(vertex.Z)); if (vertex.Y <= 0 || i >= FilmVertices(mat)) continue;
                    float light = mat.Shades[i].X * (.36f + .78f * MathF.Max(0, (place * mat.Normals[i]).Dot(sun)));
                    if (out_ >= .5f) { darkest = MathF.Min(darkest, light); brightest = MathF.Max(brightest, light); places++; } else { least = MathF.Min(least, light); most = MathF.Max(most, light); }
                }
            }
        Check("joined films meet in the same light", places > 1000 && brightest / darkest <= 1.02f && most / least > 1.2f, $"past the border from {darkest:0.000} to {brightest:0.000}; inside from {least:0.000} to {most:0.000}; places={places}");
        // The film is baked first, on a grid; the first strand begins with a vertex off that grid.
        static int FilmVertices(Full3DShapes.Shape mat)
        {
            const float step = Full3DShapes.Reach * 2 / 28;
            bool OnGrid(float value) { float at = (value + Full3DShapes.Reach) / step; return MathF.Abs(at - MathF.Round(at)) < .001f; }
            return Enumerable.Range(0, mat.Vertices.Length).First(i => !OnGrid(mat.Vertices[i].X) || !OnGrid(mat.Vertices[i].Z));
        }
    }

    /// <summary>Real pixels of the blades alone: they sink where a body arrives and rise where it left, in step with it and without an upload.</summary>
    private async Task GrassTravelCheck()
    {
        Main main = viewer!; Full3DView view = main.FullView; Func<double> real = view.MotionClock; motionTime = 3000; view.MotionClock = () => motionTime;
        try
        {
            ViewFrame bare = WithFood(Full3DFixture(0, 1), (_, _) => 10); var none = System.Array.Empty<ViewObservedAction>(); int[] owners = System.Array.Empty<int>(); string detail = ""; bool right = true;
            void Look() { view.SetPreset(Full3DPreset.Oblique); view.SetDetailLevel(4); view.ZoomBy(1.5f); view.CenterOn(50, 50.5f); }
            // Pixels with blades in the cells 49,50 and 50,50.
            async Task<int[]> Blades()
            {
                await Frames(2); MultiMeshInstance3D[] nodes = view.BoardViewport.FindChildren("*", nameof(MultiMeshInstance3D), true, false).OfType<MultiMeshInstance3D>().Where(node => node.Visible).ToArray();
                foreach (MultiMeshInstance3D node in nodes) node.Visible = IsGrass(node); await Frames(2); using Image with = BoardImage();
                foreach (MultiMeshInstance3D node in nodes) node.Visible = false; await Frames(2); using Image without = BoardImage();
                foreach (MultiMeshInstance3D node in nodes) node.Visible = true;
                bool[] blades = new Difference(with, without, 6).Pixels; return new[] { 49, 50 }.Select(x => Enumerable.Range(0, blades.Length).Count(i => blades[i] && owners[i] == x)).ToArray();
            }
            foreach (bool grows in new[] { false, true })
            {
                main.DisplayFrame((grows ? WithOrganisms(bare) : WithOrganisms(bare, (49, 50, 0x05A3C7))) with { RunId = motionRun++, Season = 70, SeasonActions = none }, true); motionTime += 1; Look(); ViewFrame start = main.DisplayedFrame!;
                int width = view.BoardViewport.Size.X;
                owners = Enumerable.Range(0, width * view.BoardViewport.Size.Y).Select(i => view.GroundAt(new Vector2(i % width + .5f, i / width + .5f) * view.Size / (Vector2)view.BoardViewport.Size) is { } place && (int)MathF.Floor(place.Y) == 50 ? (int)MathF.Floor(place.X) : -1).ToArray();
                int[] before = await Blades();
                ViewAction action = grows ? Recorded(4, 1) with { SourceX = 51, BirthX = 50, BirthY = 50, BirthOrganismId = 5051 } : Recorded(1, 1) with { SourceX = 49 };
                main.DisplayFrame(WithActions(Named(start with { Cells = WithOrganisms(start, (50, 50, 0x05A3C7)).Cells }, 5051), 71, (grows ? 1 : 5051, action)), true); double began = motionTime;
                bool travels = view.MotionAt(50, 50) is var motion && (grows ? motion.Grows : motion.Glide != default); int[] first = await Blades(); int uploads = view.UploadCount;
                motionTime = began + .08; int[] half = await Blades(); motionTime = began + 1; int[] end = await Blades(); bool quiet = view.UploadCount == uploads;
                Look(); int[] rest = await Blades();
                right &= travels && quiet && first[1] == before[1] && half[1] < first[1] * .9f && half[1] > end[1] * 1.1f && end.SequenceEqual(rest) && end[1] < before[1] / 2;
                if (!grows) right &= first[0] < end[0] / 2 && half[0] > first[0] * 1.1f && half[0] < end[0] * .9f;
                detail += $" {(grows ? "birth" : "glide")}: destination {before[1]}, {first[1]}, {half[1]}, {end[1]}, source {before[0]}, {first[0]}, {half[0]}, {end[0]} pixels; at rest {rest[1]}, {rest[0]}; no upload={quiet};";
            }
            Check("grass sinks under an arriving body and rises behind a leaving one, together with it", right, detail);
        }
        finally { view.MotionClock = real; }
    }

    private async Task GrassPlaceChecks()
    {
        Main main = viewer!; Full3DView view = main.FullView; ViewFrame world = Full3DFixture(1000, motionRun++) with { Selected = null! }; main.DisplayFrame(world, true);
        view.SetPreset(Full3DPreset.Oblique); view.SetDetailLevel(3); view.CenterOn(50, 50); await Frames(2); int wrong = 0, wanted = 0, beside = 0, counted = 0;
        foreach (ViewCell cell in world.Cells)
        {
            var centre = new Vector3(cell.X + .5f, 0, cell.Y + .5f); bool grass = view.DrawnGrass(cell.X, cell.Y) != null; if (grass) counted++;
            if (view.BoardCamera.IsPositionBehind(centre) || !InNativeImage(view, centre)) continue;
            // Around the limit the blades are still lying on the ground.
            float pixels = view.CellPixelsAt(centre); bool sure = pixels > 35 && cell.Food > 0, never = pixels < 32 || cell.Food == 0;
            if (cell.OrganismId.HasValue) { if (sure && grass) beside++; if (never && grass) wrong++; continue; }
            if (sure) wanted++; if (sure && !grass || never && grass) wrong++;
        }
        int combined = view.GrassInstanceCount;
        Check("grass grows in every near cell with food, and only there", wrong == 0 && wanted > 200 && combined == counted, $"free cells that need grass={wanted}; wrong={wrong}; drawn={combined}; beside organisms={beside}");
        SelectLayerThroughUi(main, 1); await Frames(2); int organisms = view.GrassInstanceCount;
        SelectLayerThroughUi(main, 2); await Frames(2); int food = view.GrassInstanceCount; SelectLayerThroughUi(main, 0);
        main.DisplayFrame(WithFood(world, (_, _) => 0) with { RunId = motionRun++ }, true); view.SetPreset(Full3DPreset.Oblique); await Frames(2); int dirt = view.GrassInstanceCount;
        main.DisplayFrame(world with { RunId = motionRun++ }, true); view.Fit(); await Frames(2); int far = view.GrassInstanceCount;
        Check("no grass in the Organisms layer, on bare dirt or on the whole board", organisms == 0 && dirt == 0 && far == 0 && food > combined / 2, $"organisms={organisms}; dirt={dirt}; whole board={far}; Food layer={food}");
        ViewFrame excess = WithFood(world, (x, _) => x % 2 == 0 ? 14 : -3) with { RunId = motionRun++ }; main.DisplayFrame(excess, true); view.SetPreset(Full3DPreset.Oblique); view.SetDetailLevel(3); view.CenterOn(50, 50); await Frames(2);
        Full3DView.Part?[] beyond = excess.Cells.Select(cell => view.DrawnGrass(cell.X, cell.Y)).ToArray(); main.DisplayFrame(WithFood(world, (x, _) => x % 2 == 0 ? 10 : 0) with { RunId = motionRun++ }, true); view.SetPreset(Full3DPreset.Oblique); view.SetDetailLevel(3); view.CenterOn(50, 50); await Frames(2);
        Check("food beyond 0 to 10 has the grass of the nearest value", beyond.Count(part => part != null) > 100 && beyond.SequenceEqual(excess.Cells.Select(cell => view.DrawnGrass(cell.X, cell.Y))),
            $"cells with grass={beyond.Count(part => part != null)}/{excess.Cells.Count(cell => view.DrawnGrass(cell.X, cell.Y) != null)}");
        main.DisplayFrame(world with { RunId = motionRun++ }, true);
        // A season that changes neither food nor place leaves every blade where it was.
        view.SetPreset(Full3DPreset.Oblique); await Frames(2); Full3DView.Part?[] before = world.Cells.Select(cell => view.DrawnGrass(cell.X, cell.Y)).ToArray();
        main.DisplayFrame(main.DisplayedFrame! with { Season = main.DisplayedFrame.Season + 1, SeasonActions = System.Array.Empty<ViewObservedAction>() }, true); await Frames(2);
        Check("grass stays as it is while food and organisms do", before.Any(part => part != null) && before.SequenceEqual(world.Cells.Select(cell => view.DrawnGrass(cell.X, cell.Y))));
    }

    private async Task DistantBodyCheck()
    {
        Main main = viewer!; Full3DView view = main.FullView; string detail = ""; bool right = true;
        foreach (int population in new[] { 1000, 5000, 10_000 })
        {
            main.DisplayFrame(Full3DFixture(population, motionRun++), true); view.Fit(); await Frames(2);
            int shapes = main.DisplayedFrame!.Cells.Where(cell => cell.OrganismId.HasValue).Select(cell => view.DrawnParts(cell.X, cell.Y)[0].Shape).Distinct().Count();
            double each = view.SubmittedTriangleCount / (double)view.OrganismInstanceCount; right &= view.LowBodyCount == population && each <= 40 && shapes >= 4;
            detail += $" {population}: {each:0.0} triangles each, {shapes} shapes;";
        }
        Check("a whole board needs at most 40 triangles per organism in at least four shapes", right, detail);
    }

    private async Task DetailSettingChecks()
    {
        Main main = viewer!; Full3DView view = main.FullView; bool hidden = true, first = main.DetailBox.Selected == 0 && view.Detail == Full3DDetail.Normal && main.DetailBox.GetItemText(0) == "Detail: Normal" && main.DetailBox.GetItemText(1) == "Detail: Low" && main.DetailBox.ItemCount == 2;
        foreach (ViewMode mode in new[] { ViewMode.HabitatAngled, ViewMode.HabitatTopDown, ViewMode.Original2D }) { main.SetViewMode(mode); await Frames(1); hidden &= !main.DetailBox.Visible; }
        main.SetViewMode(ViewMode.Full3D); await Frames(1);
        Check("the Detail setting starts at Normal and is shown only in Full 3D", first && hidden && main.DetailBox.IsVisibleInTree() && main.DetailBox.GetGlobalRect().End.X <= GetTree().Root.Size.X);
        main.DisplayFrame(Full3DFixture(3000, motionRun++) with { Selected = null! }, true); view.SetPreset(Full3DPreset.Oblique); view.CenterOn(50, 50); await Frames(2);
        int grass = view.GrassInstanceCount, organs = view.OrganInstanceCount, bodies = view.OrganismInstanceCount; long triangles = view.SubmittedTriangleCount;
        var parts = main.DisplayedFrame!.Cells.SelectMany(cell => view.DrawnParts(cell.X, cell.Y)).ToArray();
        ChooseDetail(1); await Frames(2); bool same = parts.SequenceEqual(main.DisplayedFrame.Cells.SelectMany(cell => view.DrawnParts(cell.X, cell.Y)));
        bool low = view.Detail == Full3DDetail.Low && view.GrassInstanceCount == 0 && view.OrganInstanceCount == organs && view.OrganismInstanceCount == bodies && view.SubmittedTriangleCount < triangles;
        main.SetViewMode(ViewMode.HabitatAngled); main.SetViewMode(ViewMode.Full3D); await Frames(2); bool kept = view.Detail == Full3DDetail.Low && main.DetailBox.Selected == 1;
        ChooseDetail(0); await Frames(2);
        Check("Low removes the grass, keeps every organism and organ, and stays chosen in other views", grass > 0 && same && low && kept && view.GrassInstanceCount == grass, $"grass={grass}; organs={organs}; same shapes={same}; triangles {triangles}");
    }

    /// <summary>Picks from the Detail selector as a user does.</summary>
    private void ChooseDetail(int index) { viewer!.DetailBox.Select(index); viewer.DetailBox.EmitSignal(OptionButton.SignalName.ItemSelected, (long)index); }

    /// <summary>Real pixels of the blades: a lighter or darker form of the colour of the food, and nothing else.</summary>
    private async Task GrassColorCheck()
    {
        Main main = viewer!; Full3DView view = main.FullView; float worst = 0, turn = 0, spread = 0; int fewest = int.MaxValue; string detail = ""; Viewport.Msaa smoothing = view.BoardViewport.Msaa3D;
        try
        {
            foreach (int food in new[] { 2, 5, 10 })
            {
                main.DisplayFrame(WithFood(Full3DFixture(0, 1), (_, _) => food) with { RunId = motionRun++ }, true); view.SetPreset(Full3DPreset.Oblique); view.SetDetailLevel(4); view.ZoomBy(1.6f); view.CenterOn(50, 50);
                view.BoardViewport.Msaa3D = Viewport.Msaa.Disabled; await Frames(3); using Image with = BoardImage(); using Image without = await GroundImage(); var blades = new Difference(with, without, 6); byte[] data = with.GetData();
                Color source = BoardView3D.FoodColor(food); Vector3 sum = Vector3.Zero; float darkest = 1, brightest = 0;
                for (int i = 0; i < blades.Pixels.Length; i++)
                {
                    if (!blades.Pixels[i]) continue;
                    var color = new Color(data[i * 3] / 255f, data[i * 3 + 1] / 255f, data[i * 3 + 2] / 255f); sum += new Vector3(color.R, color.G, color.B); turn = MathF.Max(turn, HueTurn(color, source)); darkest = MathF.Min(darkest, color.V); brightest = MathF.Max(brightest, color.V);
                }
                sum /= Math.Max(1, blades.Count); float error = ChannelError(new Color(sum.X, sum.Y, sum.Z), source); worst = MathF.Max(worst, error); fewest = Math.Min(fewest, blades.Count); spread = MathF.Max(spread, brightest - darkest);
                detail += $" food {food}: {blades.Count} pixels, {error:0.000};";
            }
        }
        finally { view.BoardViewport.Msaa3D = smoothing; }
        Check("grass has the colour of its food, only lighter and darker", worst <= .08f && turn <= 4 && fewest > 300 && spread > .1f, $"average off by at most {worst:0.000}; hue turned at most {turn:0.0} degrees;{detail}");
    }

    /// <summary>Between joined neighbours no ground shows from afar: a full board leaves no specks at any distance without organs.</summary>
    private async Task ClosedBoardCheck()
    {
        Main main = viewer!; Full3DView view = main.FullView; main.DisplayFrame(Full3DFixture(10_000, motionRun++) with { Selected = null! }, true); string detail = ""; bool closed = true;
        foreach (int level in new[] { 1, 2 })
        {
            view.SetPreset(level == 1 ? Full3DPreset.Fit : Full3DPreset.Oblique); view.SetDetailLevel(level); if (level > 1) view.CenterOn(50, 50); await Frames(3);
            bool[] tissue = await TissueMask(); int width = view.BoardViewport.Size.X, ground = 0, seen = 0;
            for (int i = 0; i < tissue.Length; i++)
            {
                if (view.GroundAt(new Vector2(i % width + .5f, i / width + .5f) * view.Size / (Vector2)view.BoardViewport.Size) is not { } place || place.X is < 1 or > 99 || place.Y is < 1 or > 99 || view.CellPixelsAt(new Vector3(place.X, 0, place.Y)) > 31) continue;
                seen++; if (!tissue[i]) ground++;
            }
            closed &= ground == 0 && seen > 100_000; detail += $" level {level}: {ground} of {seen} pixels show ground;";
        }
        Check("no ground shows between joined distant bodies", closed, detail);
    }

    private async Task LowDetailImageChecks()
    {
        Main main = viewer!; Full3DView view = main.FullView; Func<double> real = view.MotionClock; motionTime = 2000; view.MotionClock = () => motionTime;
        try
        {
            // Soil: one food colour all over, and the shade under an organism.
            ViewFrame bare = WithFood(Full3DFixture(0, 1), (_, _) => 8), lone = WithOrganisms(bare, (50, 50, 0x9030C0)); Color food = BoardView3D.FoodColor(8); var ground = new double[2]; var shades = new float[2]; var surface = new double[2]; var organ = new float[2];
            foreach (int index in new[] { 0, 1 })
            {
                ChooseDetail(index); main.DisplayFrame(bare with { RunId = motionRun++ }, true); view.SetPreset(Full3DPreset.Oblique); view.SetDetailLevel(4); view.CenterOn(50.5f, 50.5f); await Frames(3);
                using (Image soil = await GroundImage()) { byte[] data = soil.GetData(); ground[index] = Enumerable.Range(0, data.Length / 3).Max(i => Math.Abs(data[i * 3 + 1] / 255.0 - food.G)); }
                main.DisplayFrame(lone with { RunId = motionRun++, Season = 70, SeasonActions = System.Array.Empty<ViewObservedAction>() }, true); motionTime += 1; view.SetDetailLevel(4); view.ZoomBy(2); view.CenterOn(50.5f, 50.5f); await Frames(3);
                using (Image shaded = await GroundImage()) shades[index] = 1 - AveragePatch(shaded, view.BoardCamera.UnprojectPosition(new Vector3(50.5f, 0, 50.5f)), 1).G / food.G;
                using Image rest = BoardImage(); bool[] tissue = await TissueMask(); byte[] body = rest.GetData(); int width = rest.GetWidth(); double rough = 0; int count = 0;
                // Fine differences between neighbouring pixels are the pattern; the shapes themselves are the same in both settings.
                for (int i = 0; i < tissue.Length; i++) if (Inside(tissue, i, width)) { rough += Math.Abs(body[i * 3 + 2] * 2 - body[i * 3 - 1] - body[i * 3 + 5]); count++; }
                surface[index] = rough / count;
                main.DisplayFrame(WithActions(main.DisplayedFrame!, 71, FirstAction(main.DisplayedFrame!.Cells[5050], 71)), true); motionTime += PeakSeconds; await Frames(3); using Image acting = BoardImage(); byte[] now = acting.GetData();
                organ[index] = Enumerable.Range(0, tissue.Length).Count(i => now[i * 3 + 1] - body[i * 3 + 1] > 90) / 1000f; motionTime += 1;
            }
            Check("Low leaves out the soil and tissue patterns", ground[0] > .01 && ground[1] < .003 && surface[1] < surface[0] * .88, $"largest soil deviation={ground[0]:0.000}/{ground[1]:0.000}; roughness of tissue={surface[0]:0.00}/{surface[1]:0.00}");
            Check("Low keeps the contact shade and the acting organs", shades.All(value => value is > .3f and <= .5f) && organ.All(value => value > .1f), $"shade={shades[0]:P0}/{shades[1]:P0}; thousands of brightened pixels={organ[0]:0.00}/{organ[1]:0.00}");
        }
        finally { ChooseDetail(0); view.MotionClock = real; }
    }
}
