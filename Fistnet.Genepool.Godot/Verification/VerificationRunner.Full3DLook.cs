using Fistnet.Genepool.Control;
using Fistnet.Genepool.Control.Presentation;
using Godot;

namespace Fistnet.Genepool.GodotViewer.Verification;

/// <summary>Light, colours and ground of the Full 3D view, measured on real pixels.</summary>
public partial class VerificationRunner
{
    /// <summary>The test colours of the image checks: pure channels, grey, white, black and two mixtures.</summary>
    private static readonly int[] LookColors = { 0xFF0000, 0x00FF00, 0x0000FF, 0x808080, 0xFFFFFF, 0x000000, 0xFF8000, 0x3399AA };
    /// <summary>Colours of medium brightness, from which white and black are both not far: sky blue, grey-green, mid grey and others.</summary>
    private static readonly int[] MediumColors = { 0x87CEEB, 0x2090FF, 0x60A060, 0x9AA878, 0xCC8040, 0xB0A0D0, 0x909090, 0x00C0A0 };

    private static ViewFrame WithFood(ViewFrame frame, Func<int, int, int> food) => frame with
    {
        Cells = System.Array.AsReadOnly(frame.Cells.Select(cell => cell with { Food = (byte)food(cell.X, cell.Y) }).ToArray())
    };

    /// <summary>The eight colours as single organisms, two cells apart, around the middle of the board.</summary>
    private static ViewFrame ColorSpecimens(ViewFrame board, int[]? colors = null) =>
        WithOrganisms(board, (colors ?? LookColors).Select((rgb, i) => (46 + i % 4 * 2, 48 + i / 4 * 2, rgb)).ToArray());

    private const string MaskShader = """
        shader_type spatial;
        render_mode unshaded, cull_disabled;
        uniform vec3 shown = vec3(0.0);
        void fragment() { ALBEDO = shown; }
        """;

    /// <summary>Which pixels show tissue, whatever its colour. The camera and the frame stay as they are.</summary>
    private async Task<bool[]> TissueMask()
    {
        Full3DView view = viewer!.FullView; Viewport.Msaa smoothing = view.BoardViewport.Msaa3D;
        using var tissue = new ShaderMaterial { Shader = new Shader { Code = MaskShader } }; using var ground = new ShaderMaterial { Shader = new Shader { Code = MaskShader } };
        tissue.SetShaderParameter("shown", Vector3.One);
        GeometryInstance3D[] nodes = view.BoardViewport.FindChildren("*", nameof(GeometryInstance3D), true, false).OfType<GeometryInstance3D>().ToArray();
        Material[] materials = nodes.Select(node => node.MaterialOverride).ToArray();
        try
        {
            view.BoardViewport.Msaa3D = Viewport.Msaa.Disabled;
            foreach (GeometryInstance3D node in nodes) node.MaterialOverride = node is MultiMeshInstance3D && !IsGrass(node) ? tissue : ground;
            await Frames(3); using Image image = BoardImage(); byte[] data = image.GetData();
            return Enumerable.Range(0, data.Length / 3).Select(i => data[i * 3] > 128 && data[i * 3 + 2] > 128).ToArray();
        }
        finally
        {
            for (int i = 0; i < nodes.Length; i++) nodes[i].MaterialOverride = materials[i];
            view.BoardViewport.Msaa3D = smoothing; await Frames(2); tissue.Shader.Dispose(); ground.Shader.Dispose();
        }
    }

    private static bool Inside(bool[] mask, int i, int width) =>
        i >= width && i < mask.Length - width && mask[i] && mask[i - 1] && mask[i + 1] && mask[i - width] && mask[i + width];

    /// <summary>The average over all pixels of each specimen's body and organs at level 4.</summary>
    private async Task<Color[]> WholeBodyColors()
    {
        Full3DView view = viewer!.FullView;
        viewer.DisplayFrame(ColorSpecimens(Full3DFixture(0, 1)) with { RunId = motionRun++ }, true);
        view.SetPreset(Full3DPreset.Oblique); view.SetDetailLevel(4); view.CenterOn(49.5f, 49.5f); await Frames(4);
        using Image lit = BoardImage(); bool[] tissue = await TissueMask(); byte[] data = lit.GetData(); int width = lit.GetWidth();
        Vector2[] centres = Enumerable.Range(0, 8).Select(i => view.BoardCamera.UnprojectPosition(new Vector3(46.5f + i % 4 * 2, .05f, 48.5f + i / 4 * 2))).ToArray();
        var sums = new Vector3[8]; var counts = new int[8];
        for (int i = 0; i < tissue.Length; i++)
        {
            if (!Inside(tissue, i, width)) continue;
            var pixel = new Vector2(i % width, i / width); int owner = Enumerable.Range(0, 8).MinBy(c => centres[c].DistanceSquaredTo(pixel));
            sums[owner] += new Vector3(data[i * 3], data[i * 3 + 1], data[i * 3 + 2]) / 255; counts[owner]++;
        }
        return Enumerable.Range(0, 8).Select(i => { Vector3 mean = sums[i] / Math.Max(1, counts[i]); return new Color(mean.X, mean.Y, mean.Z); }).ToArray();
    }

    private static Color Rgb(int rgb) => Color.Color8((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    private static float ChannelError(Color a, Color b) => MathF.Max(MathF.Abs(a.R - b.R), MathF.Max(MathF.Abs(a.G - b.G), MathF.Abs(a.B - b.B)));
    /// <summary>Angle between two hues in degrees; grey has none.</summary>
    private static float HueTurn(Color seen, Color source) => source.S < .05f ? 0 : MathF.Abs(Mathf.Wrap(seen.H - source.H, -.5f, .5f)) * 360;

    /// <summary>Channel errors of whole bodies in commit 9c38809, before the tissue had a surface, in the order of the test colours.</summary>
    private static readonly float[] PlainBodyErrors = { .161f, .160f, .149f, .072f, .160f, 0, .141f, .084f };

    private static double Mean(byte[] data, Func<int, bool>? wanted = null)
    {
        double sum = 0; int count = 0;
        for (int i = 0; i < data.Length / 3; i++) if (wanted == null || wanted(i)) { sum += data[i * 3] + data[i * 3 + 1] + data[i * 3 + 2]; count++; }
        return sum / Math.Max(1, count) / 765;
    }

    private async Task Full3DLookChecks()
    {
        Main main = viewer!; Full3DView view = main.FullView; Func<double> real = view.MotionClock;
        GetTree().Root.Size = new Vector2I(1920, 1080); main.SetViewMode(ViewMode.Full3D); SelectLayerThroughUi(main, 0);
        await PausedPictureCheck();
        motionTime = 1000; view.MotionClock = () => motionTime;
        try
        {
            await BodyColorCheck();
            await SheenCheck();
            await OwnSurfaceCheck();
            await FoodGroundChecks();
            await ContactShadeChecks();
            await ActingOrganChecks(LookColors, "all eight colours"); await ActingOrganChecks(MediumColors, "eight colours of medium brightness");
            await NoFlashingCheck();
        }
        finally { view.MotionClock = real; SelectLayerThroughUi(main, 0); }
    }

    /// <summary>On the view's own running clock: a paused world is one picture.</summary>
    private async Task PausedPictureCheck()
    {
        Main main = viewer!; Full3DView view = main.FullView; bool same = true; int pictures = 0;
        main.DisplayFrame(Full3DFixture(5000, 1) with { RunId = motionRun++, Selected = null! }, true);
        foreach (int level in new[] { 1, 2, 3, 4, -3, -4 })
        {
            // Negative numbers stand for the Low setting.
            ChooseDetail(level < 0 ? 1 : 0); view.SetPreset(Full3DPreset.Oblique); view.SetDetailLevel(Math.Abs(level)); await Frames(4); using Image first = BoardImage();
            for (int i = 0; i < 4; i++) { await Frames(9); using Image later = BoardImage(); pictures++; same &= later.GetData().AsSpan().SequenceEqual(first.GetData()); }
        }
        ChooseDetail(0);
        Check("a paused picture stays exactly the same in both Detail settings", same && pictures == 24, $"pictures={pictures}");
    }

    private async Task BodyColorCheck()
    {
        Color[] bodies = await WholeBodyColors(); float worst = -1, turn = 0; string detail = "";
        for (int i = 0; i < LookColors.Length; i++)
        {
            Color source = Rgb(LookColors[i]); float error = ChannelError(bodies[i], source), hue = HueTurn(bodies[i], source);
            worst = MathF.Max(worst, error - PlainBodyErrors[i]); turn = MathF.Max(turn, hue); detail += $" {LookColors[i]:X6}->{bodies[i].ToHtml(false)} {PlainBodyErrors[i]:0.000}>{error:0.000}";
        }
        Check("the surface keeps whole bodies close to their DNA colour and never turns the hue", worst <= .08f && turn <= 1, $"farther than before by at most {worst:0.000}; hue turned {turn:0.0} degrees;{detail}");
    }

    /// <summary>A black body shows its strands by a faint neutral sheen, and no pure colour gets any of it.</summary>
    private async Task SheenCheck()
    {
        Full3DView view = viewer!.FullView; ShowRestingWorld((50, 50, 0x000000), (52, 50, 0xFF0000)); view.SetPreset(Full3DPreset.Oblique); view.SetDetailLevel(4); view.CenterOn(51.5f, 50.5f);
        // Without smoothing no pixel mixes tissue and ground.
        Viewport.Msaa smoothing = view.BoardViewport.Msaa3D; view.BoardViewport.Msaa3D = Viewport.Msaa.Disabled; await Frames(4);
        using Image image = BoardImage(); view.BoardViewport.Msaa3D = smoothing; byte[] data = image.GetData(); bool[] tissue = await TissueMask(); int width = image.GetWidth(), brightest = 0, foreign = 0, shown = 0, black = 0, red = 0;
        float border = view.BoardCamera.UnprojectPosition(new Vector3(51.5f, 0, 50.5f)).X;
        for (int i = 0; i < tissue.Length; i++)
        {
            if (!Inside(tissue, i, width)) continue;
            int r = data[i * 3], g = data[i * 3 + 1], b = data[i * 3 + 2];
            if (i % width < border) { black++; brightest = Math.Max(brightest, Math.Max(r, Math.Max(g, b))); if (r >= 8 && r == g && g == b) shown++; }
            else { red++; foreign = Math.Max(foreign, Math.Max(g, b)); }
        }
        Check("a black body shows its form by at most .06 of neutral light, and a pure colour stays pure", brightest is >= 10 and <= 16 && shown > black / 5 && shown < black * 4 / 5 && black > 1000 && red > 1000 && foreign <= 2,
            $"brightest={brightest}/255; pixels with sheen={shown}/{black}; most green or blue in red={foreign}/255 of {red} pixels");
    }

    /// <summary>Fibres, shade and brightness belong to the organism: the same one looks the same in another cell.</summary>
    private async Task OwnSurfaceCheck()
    {
        Main main = viewer!; Full3DView view = main.FullView; SelectLayerThroughUi(main, 1); var pictures = new List<byte[]>(); int width = 0;
        foreach (var (x, y) in new[] { (20, 30), (71, 64) })
        {
            main.DisplayFrame(Named(WithOrganisms(Full3DFixture(0, 1), (x, y, 0x5A3C71)), 4711) with { RunId = motionRun++ }, true);
            view.SetPreset(Full3DPreset.Oblique); view.SetDetailLevel(4); view.ZoomBy(2); view.CenterOn(x + .5f, y + .5f); await Frames(4);
            using Image image = BoardImage(); pictures.Add(image.GetData()); width = image.GetWidth();
        }
        bool[] tissue = await TissueMask(); int pixels = 0, differ = 0; double spread = 0, mean = Mean(pictures[1], i => Inside(tissue, i, width));
        for (int i = 0; i < tissue.Length; i++)
        {
            if (!Inside(tissue, i, width)) continue;
            pixels++; int one = 0, other = 0;
            for (int c = 0; c < 3; c++) { one += pictures[0][i * 3 + c]; other += pictures[1][i * 3 + c]; }
            if (Math.Abs(one - other) > 12) differ++;
            spread += Math.Abs(other / 765.0 - mean);
        }
        SelectLayerThroughUi(main, 0);
        Check("the surface moves with the organism and has visible form", pixels > 3000 && differ <= pixels / 100 && spread / pixels > .02,
            $"tissue pixels={pixels}; different in another cell={differ}; mean contrast={spread / Math.Max(1, pixels):0.000}");
    }

    private async Task FoodGroundChecks()
    {
        Main main = viewer!; Full3DView view = main.FullView; ViewFrame bare = Full3DFixture(0, 1);
        // Every food value beside every other one somewhere, without organisms.
        main.DisplayFrame(WithFood(bare, (x, y) => (x * 7 + y * y * 3 + x * y) % 11) with { RunId = motionRun++ }, true);
        foreach (int level in new[] { 1, 2, 3, 4 })
        {
            view.SetPreset(level == 1 ? Full3DPreset.Fit : Full3DPreset.Oblique); view.SetDetailLevel(level); if (level > 1) view.CenterOn(50, 50); await Frames(4);
            using Image image = await GroundImage(); var seen = new int[11]; double worst = 0; string first = "";
            foreach (ViewCell cell in main.DisplayedFrame!.Cells)
            {
                var middle = new Vector3(cell.X + .5f, 0, cell.Y + .5f);
                if (view.BoardCamera.IsPositionBehind(middle) || !InNativeImage(view, middle, -20) || view.CellPixelsAt(middle) < 7) continue;
                Color food = BoardView3D.FoodColor(cell.Food), color = AveragePatch(image, view.BoardCamera.UnprojectPosition(middle), (int)(view.CellPixelsAt(middle) * .1f));
                double error = ColorDistance(color, food); seen[cell.Food]++;
                if (error > worst) { worst = error; first = $"; worst at {cell.X},{cell.Y} food {cell.Food}: {color.ToHtml(false)} for {food.ToHtml(false)}"; }
            }
            Check($"the middle of a free cell shows its food colour: level {level}", worst < .03 && seen.All(count => count >= 3), $"largest error={worst:0.000}; cells for food 0 to 10={string.Join('/', seen)}{first}");
        }
        foreach (int food in new[] { 0, 10 })
        {
            main.DisplayFrame(WithFood(bare, (_, _) => food) with { RunId = motionRun++ }, true); Color source = BoardView3D.FoodColor(food);
            view.SetPreset(Full3DPreset.Oblique); view.SetDetailLevel(4); view.CenterOn(50, 50); await Frames(4); using Image image = await GroundImage(); byte[] data = image.GetData(); int width = image.GetWidth();
            // Brightness close to the cell borders and in the middle of the cells, for the last trace of the grid.
            double plain = (source.R + source.G + source.B) / 3, border = 0, middle = 0, strongest = 0; int borders = 0, middles = 0;
            for (int i = 0; i < data.Length / 3; i += 3)
            {
                double value = (data[i * 3] + data[i * 3 + 1] + data[i * 3 + 2]) / 765.0 / plain - 1; strongest = Math.Max(strongest, Math.Abs(value));
                if (view.GroundAt(new Vector2(i % width + .5f, i / width + .5f) * view.Size / (Vector2)view.BoardViewport.Size) is not { } place) continue;
                float across = MathF.Min(MathF.Abs(place.X - MathF.Round(place.X)), MathF.Abs(place.Y - MathF.Round(place.Y)));
                if (across < .03f) { border += value; borders++; } else if (across > .2f) { middle += value; middles++; }
            }
            double mean = Mean(data) / plain - 1; border /= borders; middle /= middles;
            Check($"soil stays fine, averages to its food colour and shows no cell lines: food {food}", Math.Abs(mean) <= .01 && strongest <= .07 && strongest > .02 && Math.Abs(border - middle) <= .01,
                $"average={mean:P1}; strongest={strongest:P1}; at borders {border:P1}, in the middle {middle:P1}");
        }
        // One long border, followed from the far end of the picture to the near one.
        main.DisplayFrame(WithFood(bare, (x, _) => x < 50 ? 0 : 10) with { RunId = motionRun++ }, true); view.SetPreset(Full3DPreset.Oblique); view.SetDetailLevel(4); view.CenterOn(50, 50); await Frames(4);
        using (Image image = await GroundImage())
        {
            Color dirt = BoardView3D.FoodColor(0), green = BoardView3D.FoodColor(10); var line = new Vector3(green.R - dirt.R, green.G - dirt.G, green.B - dirt.B); var bends = new List<Vector2>();
            for (int row = 4; row < image.GetHeight() - 4; row += 4)
                for (int column = 1; column < image.GetWidth(); column++)
                {
                    Color color = image.GetPixel(column, row); if (new Vector3(color.R - dirt.R, color.G - dirt.G, color.B - dirt.B).Dot(line) < line.LengthSquared() / 2) continue;
                    bends.Add(view.GroundAt(new Vector2(column + .5f, row + .5f) * view.Size / (Vector2)view.BoardViewport.Size)!.Value - new Vector2(50, 0)); break;
                }
            float length = bends[0].Y - bends[^1].Y, most = bends.Max(place => MathF.Abs(place.X)), wide = bends.Max(place => place.X) - bends.Min(place => place.X), mean = bends.Average(place => place.X); int crossings = Enumerable.Range(1, bends.Count - 1).Count(i => bends[i].X > mean != bends[i - 1].X > mean);
            Check("the border between two foods wanders in large waves and stays away from the middle of a cell", MathF.Abs(length) > 7 && most <= .4f && wide >= .25f && crossings >= 3,
                $"over {MathF.Abs(length):0.0} cells: farthest from the cell edge={most:0.00}; from side to side={wide:0.00}; crossings of its mean={crossings}");
        }
        SelectLayerThroughUi(main, 1); bool grey = true;
        foreach (int level in new[] { 1, 4 })
        {
            view.SetDetailLevel(level); if (level > 1) view.CenterOn(50, 50); await Frames(4); using Image image = BoardImage(); byte[] data = image.GetData();
            if (level > 1) grey &= data.All(value => Math.Abs(value - 0xC1) <= 1);
        }
        Check("the empty Organisms layer is one plain light grey", grey);
        SelectLayerThroughUi(main, 0);
    }

    /// <summary>The ground alone, with whatever stands on it hidden.</summary>
    private async Task<Image> GroundImage() { await Frames(1); ShowOnly(null); await Frames(2); Image image = BoardImage(); viewer!.FullView.CenterOn(viewer.FullView.Focus.X, viewer.FullView.Focus.Y); await Frames(1); return image; }

    private async Task ContactShadeChecks()
    {
        Main main = viewer!; Full3DView view = main.FullView; ViewFrame bare = WithFood(Full3DFixture(0, 1), (_, _) => 8), lone = WithOrganisms(bare, (50, 50, 0x3399AA));
        void Look(int level) { view.SetPreset(level == 1 ? Full3DPreset.Fit : Full3DPreset.Oblique); view.SetDetailLevel(level); if (level > 1) view.CenterOn(50.5f, 50.5f); }
        // How much darker the ground is at a place, compared with the same ground without organisms.
        float Darker(Image image, Image plain, float x, float y)
        {
            Vector2 pixel = view.BoardCamera.UnprojectPosition(new Vector3(x, 0, y)); Color a = AveragePatch(image, pixel, 1), b = AveragePatch(plain, pixel, 1);
            return 1 - (a.R + a.G + a.B) / (b.R + b.G + b.B);
        }
        main.DisplayFrame(bare with { RunId = motionRun++ }, true); Look(4); await Frames(3); using Image empty = await GroundImage();
        main.DisplayFrame(lone with { RunId = motionRun++ }, true); Look(4); await Frames(3); using Image shaded = await GroundImage();
        Color under = AveragePatch(shaded, view.BoardCamera.UnprojectPosition(new Vector3(50.5f, 0, 50.5f)), 1), food = BoardView3D.FoodColor(8);
        float centre = Darker(shaded, empty, 50.5f, 50.5f), outside = 0, least = 1;
        for (int i = 0; i < 24; i++)
        {
            float angle = i * Mathf.Tau / 24, x = MathF.Cos(angle), y = MathF.Sin(angle);
            outside = MathF.Max(outside, MathF.Abs(Darker(shaded, empty, 50.5f + x * .62f, 50.5f + y * .62f))); least = MathF.Min(least, Darker(shaded, empty, 50.5f + x * .3f, 50.5f + y * .3f));
        }
        Check("the ground is darker under an organism, keeps its food hue and is clear again beside it", centre is > .3f and <= .5f && least > .25f && outside < .01f && HueTurn(under, food) <= 4,
            $"under the middle={centre:P0}; least at .3 cell={least:P0}; at .62 cell={outside:P1}; hue turned {HueTurn(under, food):0.0} degrees");

        // White mats of many shapes: the shade follows the outline of each one and leaves no rim beside it.
        var lone15 = Enumerable.Range(0, 15).Select(i => (46 + i % 5 * 2, 48 + i / 5 * 2, 0xFFFFFF)).ToArray();
        main.DisplayFrame(WithOrganisms(bare, lone15) with { RunId = motionRun++ }, true); Look(4); await Frames(3); using Image many = await GroundImage();
        float shallowest = 1, rim = 0, shift = 0; var shapes = new HashSet<Full3DShapes.Shape>();
        foreach (var (x, y, _) in lone15)
        {
            Full3DView.Part body = view.DrawnParts(x, y)[0]; shapes.Add(body.Shape); Vector2 mat = Vector2.Zero, shade = Vector2.Zero; float covered = 0, dark = 0;
            Vector2[] film = body.Shape.Vertices.Select(vertex => body.Transform * vertex).Where(point => point.Y > 0).Select(point => new Vector2(point.X, point.Z)).ToArray();
            for (int i = 0; i < 27 * 27; i++)
            {
                var place = new Vector2(x + .5f + (i % 27 - 13) * .06f, y + .5f + (i / 27 - 13) * .06f); float away = film.Min(point => point.DistanceTo(place)), depth = MathF.Max(0, Darker(many, empty, place.X, place.Y));
                // Least under the tips of single strands.
                if (away < .03f) shallowest = MathF.Min(shallowest, depth);
                if (away < .04f) { mat += place; covered++; }
                if (away > .22f) rim = MathF.Max(rim, depth);
                shade += place * depth; dark += depth;
            }
            shift = MathF.Max(shift, (mat / covered).DistanceTo(shade / dark));
        }
        Check("the shade of a lone mat lies in the middle under it, whatever its shape", shapes.Count >= 6 && shallowest > .12f && rim < .02f && shift < .05f,
            $"shapes={shapes.Count}; least under tissue={shallowest:P0}; most beyond .22 cell={rim:P1}; middle of shade and mat apart by at most {shift:0.000} cell");

        // A full block leaves no light spots, whatever the distance to the next crown.
        main.DisplayFrame(WithOrganisms(bare, Enumerable.Range(0, 49).Select(i => (47 + i % 7, 47 + i / 7, 0x3399AA)).ToArray()) with { RunId = motionRun++ }, true); Look(4); await Frames(3); using Image block = await GroundImage();
        float lightest = 1; for (int i = 0; i < 400; i++) lightest = MathF.Min(lightest, Darker(block, empty, 49 + i % 20 * .15f, 49.6f + i / 20 * .09f));
        Check("gaps inside a full block are dark hollows", lightest > .3f, $"least shade between the crowns={lightest:P0}");

        // The whole block is far enough from the picture border at the smallest size at which cells still show no detail.
        bool Same(Image a, Image b) => a.GetData().AsSpan().SequenceEqual(b.GetData());
        main.DisplayFrame(bare with { RunId = motionRun++ }, true); Look(1); await Frames(3); using Image farEmpty = await GroundImage(); float largest = view.CellPixelsAt(new Vector3(50, 0, 100));
        main.DisplayFrame(WithFood(Full3DFixture(10_000, 1), (_, _) => 8) with { RunId = motionRun++, Selected = null! }, true); Look(1); await Frames(3); using Image farShaded = await GroundImage();
        Check("below 12 pixels the ground has neither shade nor pattern", largest < 12 && Same(farEmpty, farShaded) && Enumerable.Range(20, 60).All(i => ColorDistance(AveragePatch(farShaded, view.BoardCamera.UnprojectPosition(new Vector3(i, 0, 50.5f)), 0), food) < .012f),
            $"largest cell={largest:0.0}px");
        SelectLayerThroughUi(main, 2); main.DisplayFrame(bare with { RunId = motionRun++ }, true); Look(4); await Frames(4); using Image foodOnly = BoardImage();
        main.DisplayFrame(lone with { RunId = motionRun++ }, true); Look(4); await Frames(4); using Image foodLayer = BoardImage();
        Check("the Food layer has no contact shade", view.OrganismInstanceCount == 0 && Same(foodOnly, foodLayer)); SelectLayerThroughUi(main, 0);

        // The shade travels with the body: from the source to the destination, and it grows with a child.
        ViewFrame start = WithOrganisms(bare, (49, 50, 0x05A3C7)) with { RunId = motionRun++, Season = 70, SeasonActions = System.Array.Empty<ViewObservedAction>() };
        main.DisplayFrame(start, true); Look(4); motionTime += 1; await Frames(2);
        ViewFrame arrived = Named(start with { Cells = WithOrganisms(start, (50, 50, 0x05A3C7)).Cells }, 5051);
        main.DisplayFrame(WithActions(arrived, 71, (5051, Recorded(1, 1) with { SourceX = 49 })), true); double began = motionTime; bool glides = view.MotionAt(50, 50).Glide != default;
        using Image early = await GroundImage(); motionTime = began + .05; using Image half = await GroundImage(); motionTime = began + 1; using Image late = await GroundImage();
        float[] here = new[] { early, half, late }.Select(image => Darker(image, empty, 50.62f, 50.5f)).ToArray(), there = new[] { early, half, late }.Select(image => Darker(image, empty, 49.38f, 50.5f)).ToArray();
        Check("no shade waits at the destination of a glide, and none stays at its source", glides && here[0] < .02f && here[1] is > .1f and < .4f && here[2] > .3f && there[0] > .3f && there[2] < .02f,
            $"destination={string.Join('/', here.Select(value => value.ToString("P0")))}; source={string.Join('/', there.Select(value => value.ToString("P0")))}");
        main.DisplayFrame(bare with { RunId = motionRun++, Season = 70, SeasonActions = System.Array.Empty<ViewObservedAction>() }, true); motionTime += 1; Look(4); await Frames(2); start = main.DisplayedFrame!;
        main.DisplayFrame(WithActions(start with { Cells = WithOrganisms(start, (50, 50, 0x05A3C7)).Cells }, 71, (1, Recorded(4, 1) with { SourceX = 51, BirthX = 50, BirthY = 50, BirthOrganismId = 5051 })), true);
        bool grows = view.MotionAt(50, 50).Grows; using Image born = await GroundImage();
        Check("no shade waits for a child that has not grown yet", grows && Darker(born, empty, 50.5f, 50.5f) < .02f, $"shade={Darker(born, empty, 50.5f, 50.5f):P0}");
    }

    private static readonly int[] PlainSlots = { 0, 1, 2, 3, 4, 5, 6, 7 };
    /// <summary>The recorded action of the first slot that is not Move, for a specimen in its cell.</summary>
    private static (long, ViewAction) FirstAction(ViewCell cell, int season, bool effect = true)
    {
        int slot = PlainSlots.First(i => Full3DView.SlotType(cell.ColorArgb, i) != 1);
        return (cell.OrganismId!.Value, Recorded(Full3DView.SlotType(cell.ColorArgb, slot), slot, cell.X + 1, cell.Y, effect, season) with { SourceX = cell.X, SourceY = cell.Y, DestinationX = cell.X, DestinationY = cell.Y });
    }

    /// <summary>At level 3 an acting organ stands out from its own body in every colour, and then the picture is the old one again.</summary>
    private async Task ActingOrganChecks(int[] colors, string set)
    {
        Main main = viewer!; Full3DView view = main.FullView; ViewFrame world = ColorSpecimens(Full3DFixture(0, 1), colors) with { RunId = motionRun++, Season = 70, SeasonActions = System.Array.Empty<ViewObservedAction>() };
        main.DisplayFrame(world, true); motionTime += 1; view.SetPreset(Full3DPreset.Oblique); view.SetDetailLevel(3); view.CenterOn(49.5f, 49.5f); main.MarkersToggle.ButtonPressed = true;
        view.BoardViewport.GetNode<Node2D>("Full3DSelection").Visible = false;
        try
        {
            await Frames(4); using Image rest = BoardImage(); int width = rest.GetWidth(); byte[] before = rest.GetData(); Color[] bodies = await BodyMeans(before, width);
            var results = new Dictionary<bool, float[]>(); bool returned = true; float[] brighter = System.Array.Empty<float>(); string detail = "";
            foreach (bool effect in new[] { true, false })
            {
                int season = effect ? 71 : 72; main.DisplayFrame(WithActions(world, season, world.Cells.Where(cell => cell.OrganismId.HasValue).Select(cell => FirstAction(cell, season, effect)).ToArray()), true);
                double start = motionTime; motionTime = start + PeakSeconds; await Frames(3); using Image peak = BoardImage(); byte[] now = peak.GetData();
                motionTime = start + Full3DView.OrganSeconds + .01; await Frames(3); using Image after = BoardImage(); returned &= after.GetData().AsSpan().SequenceEqual(before); motionTime += 1;
                var sums = new Vector3[8]; var counts = new int[8]; Vector2[] centres = SpecimenCentres();
                for (int i = 0; i < before.Length / 3; i++)
                {
                    int change = Math.Abs(now[i * 3] - before[i * 3]) + Math.Abs(now[i * 3 + 1] - before[i * 3 + 1]) + Math.Abs(now[i * 3 + 2] - before[i * 3 + 2]); if (change < 24) continue;
                    var pixel = new Vector2(i % width, i / width); int owner = Enumerable.Range(0, 8).MinBy(c => centres[c].DistanceSquaredTo(pixel)); Color old = bodies[owner];
                    // Only what the organ covers now; where it stood before, body or ground appears.
                    var color = new Color(now[i * 3] / 255f, now[i * 3 + 1] / 255f, now[i * 3 + 2] / 255f);
                    if (!IsNeutralMix(color, Rgb(colors[owner]))) continue;
                    sums[owner] += new Vector3(color.R, color.G, color.B); counts[owner]++;
                }
                results[effect] = Enumerable.Range(0, 8).Select(i => { Vector3 mean = sums[i] / Math.Max(1, counts[i]); return counts[i] < 12 ? 0 : ChannelError(new Color(mean.X, mean.Y, mean.Z), bodies[i]); }).ToArray();
                if (effect) brighter = Enumerable.Range(0, 8).Select(i => (sums[i] / Math.Max(1, counts[i])).Dot(Weights) - new Vector3(bodies[i].R, bodies[i].G, bodies[i].B).Dot(Weights)).ToArray();
                detail += $" {(effect ? "full" : "weak")}: {string.Join(' ', results[effect].Select((value, i) => $"{colors[i]:X6} {value:0.00} ({counts[i]}px)"))};";
            }
            Check("an acting organ stands out from its own body at level 3: " + set, results[true].All(value => value >= .2f), detail);
            // Towards the farther one of white and black.
            Check("an acting organ is much lighter or darker than its body: " + set, Enumerable.Range(0, 8).All(i => MathF.Abs(brighter[i]) >= .2f && brighter[i] > 0 == new Vector3(Rgb(colors[i]).R, Rgb(colors[i]).G, Rgb(colors[i]).B).Dot(Weights) < .53f),
                string.Join(" ", brighter.Select((value, i) => $"{colors[i]:X6} {value:+0.00;-0.00}")));
            Check("a weak movement stands out less than a full one: " + set, Enumerable.Range(0, 8).All(i => results[false][i] < results[true][i]));
            Check("after acting, the organs have their exact resting pixels again: " + set, returned);
        }
        finally { view.BoardViewport.GetNode<Node2D>("Full3DSelection").Visible = true; }
        Vector2[] SpecimenCentres() => Enumerable.Range(0, 8).Select(i => view.BoardCamera.UnprojectPosition(new Vector3(46.5f + i % 4 * 2, .05f, 48.5f + i / 4 * 2))).ToArray();
        async Task<Color[]> BodyMeans(byte[] data, int width)
        {
            bool[] tissue = await TissueMask(); Vector2[] centres = SpecimenCentres(); var sums = new Vector3[8]; var counts = new int[8];
            for (int i = 0; i < tissue.Length; i++)
            {
                if (!Inside(tissue, i, width)) continue;
                var pixel = new Vector2(i % width, i / width); int owner = Enumerable.Range(0, 8).MinBy(c => centres[c].DistanceSquaredTo(pixel));
                sums[owner] += new Vector3(data[i * 3], data[i * 3 + 1], data[i * 3 + 2]) / 255; counts[owner]++;
            }
            return Enumerable.Range(0, 8).Select(i => { Vector3 mean = sums[i] / Math.Max(1, counts[i]); return new Color(mean.X, mean.Y, mean.Z); }).ToArray();
        }
    }

    private static readonly Vector3 Weights = new(.299f, .587f, .114f);
    /// <summary>Whether a colour can be the DNA colour with light, shade and a share of white or black, and nothing else.</summary>
    private static bool IsNeutralMix(Color color, Color dna)
    {
        // Removing the grey part leaves a multiple of the DNA colour without its own grey part.
        float low = MathF.Min(color.R, MathF.Min(color.G, color.B)), own = MathF.Min(dna.R, MathF.Min(dna.G, dna.B));
        var rest = new Vector3(color.R - low, color.G - low, color.B - low); var pure = new Vector3(dna.R - own, dna.G - own, dna.B - own);
        return pure.Length() < .02f ? rest.Length() < .03f : (rest - pure * (rest.Dot(pure) / pure.LengthSquared())).Length() < .03f;
    }

    /// <summary>Ten thousand organs that start together change the light of a one-colour board only slowly.</summary>
    private async Task NoFlashingCheck()
    {
        Main main = viewer!; Full3DView view = main.FullView; ViewFrame full = Full3DFixture(10_000, 1);
        ViewFrame world = full with { RunId = motionRun++, Season = 70, Selected = null!, SeasonActions = System.Array.Empty<ViewObservedAction>(),
            Cells = System.Array.AsReadOnly(full.Cells.Select(cell => cell with { ColorArgb = unchecked((int)0xFFFF0000) }).ToArray()) };
        foreach (int level in new[] { 3, 4 })
        {
            int season = 68 + level; main.DisplayFrame(world with { RunId = motionRun++, Season = season - 1 }, true); view.SetPreset(Full3DPreset.Oblique); view.SetDetailLevel(level); view.CenterOn(50, 50); motionTime += 1; await Frames(3);
            using Image still = BoardImage(); double last = Mean(still.GetData()), first = last, step = 0, whole = 0;
            main.DisplayFrame(WithActions(main.DisplayedFrame!, season, EveryoneActs(world, season)), true); double start = motionTime; bool acts = view.IsMoving;
            for (int i = 1; i <= 26; i++)
            {
                motionTime = start + i / 60.0; await Frames(2); using Image image = BoardImage(); double now = Mean(image.GetData());
                step = Math.Max(step, Math.Abs(now - last)); whole = Math.Max(whole, Math.Abs(now - first)); last = now;
            }
            Check($"no flashing when ten thousand organisms act at once: level {level}", acts && whole > 0 && step <= .05, $"largest change between two frames={step:0.0000}; over the whole movement={whole:0.0000}");
        }
    }

    /// <summary>The colour sheets and a crowded one-colour board at the height of its movements, for the owner's review.</summary>
    private async Task Full3DLookSheets()
    {
        Main main = viewer!; Full3DView view = main.FullView; Func<double> real = view.MotionClock; GetTree().Root.Size = new Vector2I(1920, 1080);
        main.SetViewMode(ViewMode.Full3D); motionTime = 5000; view.MotionClock = () => motionTime;
        foreach (var (food, layer, name) in new[] { (0, 0, "food0"), (10, 0, "food10"), (5, 1, "grey") })
        {
            SelectLayerThroughUi(main, layer); main.DisplayFrame(WithFood(ColorSpecimens(Full3DFixture(0, 1)), (_, _) => food) with { RunId = motionRun++ }, true);
            view.SetPreset(Full3DPreset.Oblique); view.SetDetailLevel(4); view.CenterOn(49.5f, 49.5f); view.ZoomBy(1.35f); await Frames(5);
            using Image image = GetViewport().GetTexture().GetImage(); string path = Path.Combine(Path.GetDirectoryName(output)!, $"r04_look_colors_{name}.png");
            Check($"capture of the eight test colours: {name}", image.SavePng(path) == Error.Ok, path);
        }
        SelectLayerThroughUi(main, 0); view.MotionClock = real;
    }
}
