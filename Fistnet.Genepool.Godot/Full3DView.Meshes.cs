using Godot;

namespace Fistnet.Genepool.GodotViewer;

/// <summary>
/// CPU-baked organism shapes, in cell units with the cell centre at the origin and the ground at Y=0.
/// The same arrays feed the GPU meshes and picking, so a click tests exactly the triangles that are drawn.
/// </summary>
internal sealed class Full3DShapes
{
    internal const int Variants = 8, Masks = 16, OrganTypes = 8;
    /// <summary>Occupied side neighbours, clockwise from the far side (-Z).</summary>
    internal const int North = 1, East = 2, South = 4, West = 8;
    /// <summary>No tissue of an organism reaches farther than this from its cell centre, horizontally.</summary>
    internal const float Reach = .78f;
    /// <summary>Height above the ground that no drawn tissue exceeds; the visibility and picking bound.</summary>
    internal const float MaximumHeight = .62f;

    internal sealed class Shape
    {
        internal required Vector3[] Vertices { get; init; }
        internal required Vector3[] Normals { get; init; }
        /// <summary>Baked shade in U: 1 keeps the DNA colour, lower darkens hollows and organ bases. V is 0 on the film and 1 on the back of a strand.</summary>
        internal required Vector2[] Shades { get; init; }
        /// <summary>Mats only: where the vertex lies, counted from the crown.</summary>
        internal Vector2[]? Spread { get; init; }
        internal required int[] Indices { get; init; }
        /// <summary>Organs only: position and tilt, then normal and reach, at the height of the organ's movement. Four values per vertex.</summary>
        internal (float[] Positions, float[] Normals)? Peaks { get; init; }
        /// <summary>Drawn in the colour of the food, not of an organism.</summary>
        internal bool IsGrass { get; init; }
        internal Aabb Bounds { get; init; }
        internal int TriangleCount => Indices.Length / 3;

        internal ArrayMesh CreateMesh()
        {
            using var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = Vertices;
            arrays[(int)Mesh.ArrayType.Normal] = Normals;
            arrays[(int)Mesh.ArrayType.TexUV] = Shades;
            arrays[(int)Mesh.ArrayType.Index] = Indices;
            if (Spread != null) arrays[(int)Mesh.ArrayType.TexUV2] = Spread;
            Mesh.ArrayFormat format = 0;
            if (Peaks is { } peaks)
            {
                arrays[(int)Mesh.ArrayType.Custom0] = peaks.Positions; arrays[(int)Mesh.ArrayType.Custom1] = peaks.Normals;
                format = (Mesh.ArrayFormat)((long)Mesh.ArrayCustomFormat.RgbaFloat << (int)Mesh.ArrayFormat.FormatCustom0Shift |
                    (long)Mesh.ArrayCustomFormat.RgbaFloat << (int)Mesh.ArrayFormat.FormatCustom1Shift);
            }
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, null, null, format);
            return mesh;
        }
    }

    private static readonly Lazy<Full3DShapes> shared = new(() => new Full3DShapes());
    internal static Full3DShapes Shared => shared.Value;
    internal static bool AreBaked => shared.IsValueCreated;

    private readonly Shape[] low = new Shape[Masks * Variants], middle = new Shape[Masks * Variants], near = new Shape[Masks * Variants];
    private readonly Shape[] organs = new Shape[OrganTypes], openGrass = new Shape[10 * GrassVariants];
    private readonly Shape?[] coveredGrass = new Shape?[3 * Masks];
    /// <summary>Different tufts for one food level, and the height that no blade exceeds.</summary>
    internal const int GrassVariants = 4; internal const float GrassHeight = .10f;
    private readonly float[][] nearHeights = new float[Masks * Variants][];
    private readonly Vector2[] crowns = new Vector2[Variants];
    private readonly float[][] matShades = new float[Variants][];
    /// <summary>The shade map of a lone mat: this many samples across, over this many cells.</summary>
    internal const int ShadeSide = 40; internal const float ShadeWidth = 1.4f;
    private const int NearCells = 28, MiddleCells = 14, FarEdges = 16;
    /// <summary>Between these distances from its centre a joined film fades to this one shade.</summary>
    internal const float SeamStart = .28f, SeamEnd = .46f, SeamShade = .84f;

    private Full3DShapes()
    {
        for (int variant = 0; variant < Variants; variant++)
        for (int mask = 0; mask < Masks; mask++)
        {
            int index = variant * Masks + mask;
            var field = new MatField(variant, mask);
            crowns[variant] = field.Crown; if (mask == 0) matShades[variant] = field.GroundShade(); near[index] = BakeMat(field, NearCells, 1, out nearHeights[index]);
            middle[index] = BakeMat(field, MiddleCells, 2, out _);
            low[index] = BakeFar(field);
        }
        for (int type = 0; type < OrganTypes; type++) organs[type] = WithPeak(BakeOrgan(type, false), BakeOrgan(type, true), type);
        for (int i = 0; i < openGrass.Length; i++) openGrass[i] = BakeGrass(i / GrassVariants + 1, i % GrassVariants, null)!;
        for (int i = 0; i < coveredGrass.Length; i++) coveredGrass[i] = BakeGrass(i / Masks * 3 + 3, i / Masks, i % Masks);
    }

    internal Shape Low(int variant, int mask) => low[variant * Masks + mask];
    internal Shape Middle(int variant, int mask) => middle[variant * Masks + mask];
    internal Shape Near(int variant, int mask) => near[variant * Masks + mask];
    internal Shape Organ(int type) => organs[type];
    /// <summary>The grass of a free cell with some food; more than 10 looks like 10.</summary>
    internal Shape Grass(int food, int variant) => openGrass[(Math.Clamp(food, 1, 10) - 1) * GrassVariants + variant];
    /// <summary>The few short blades around a mat, or null where neighbours leave no room for any. The mask is not turned with the mat.</summary>
    internal Shape? GrassAround(int food, int mask) => coveredGrass[(Math.Clamp(food, 1, 10) - 1) * 3 / 10 * Masks + mask];
    /// <summary>Where the crown stands and the strands begin, from the cell centre. It is the same for every neighbour mask.</summary>
    internal Vector2 Crown(int variant) => crowns[variant];

    /// <summary>How deep the ground under and around a lone mat lies in its shade: 1 under it, 0 a little way beyond its edge.</summary>
    internal float[] MatShade(int variant) => matShades[variant];

    /// <summary>Height of the near mat at a local point, read from the baked grid that is drawn.</summary>
    internal float MatHeight(int variant, int mask, float x, float z)
    {
        float[] heights = nearHeights[variant * Masks + mask];
        float column = Math.Clamp((x + Reach) / (Reach * 2) * NearCells, 0, NearCells - .001f);
        float row = Math.Clamp((z + Reach) / (Reach * 2) * NearCells, 0, NearCells - .001f);
        int left = (int)column, top = (int)row, side = NearCells + 1;
        float far = Mathf.Lerp(heights[top * side + left], heights[top * side + left + 1], column - left);
        float close = Mathf.Lerp(heights[(top + 1) * side + left], heights[(top + 1) * side + left + 1], column - left);
        return Mathf.Lerp(far, close, row - top);
    }

    /// <summary>
    /// One mat: a thin lobed film with pores, and branching filaments that run over it and past its edge.
    /// Film height below zero lies under the opaque ground, so edges and pores need no outline geometry.
    /// </summary>
    private sealed class MatField
    {
        internal readonly record struct Node(Vector2 Position, float Radius);
        /// <summary>Branches in drawing order: every arm is a stem followed by its two forks.</summary>
        internal readonly List<Node[]> Filaments = new();
        private readonly List<(Vector2 Center, float Radius)> pores = new();
        private readonly int mask;
        private readonly float phase, crownWidth, crownHeight;
        internal readonly Vector2 Crown;

        internal MatField(int variant, int mask)
        {
            this.mask = mask; phase = 1.7f + variant * 2.39f;
            // Off the centre, or the crowns of a full board stand in rows.
            Crown = Direction(variant * 2.4f + .9f) * (.075f + .065f * (variant * 5 % 8) / 7f);
            crownWidth = .20f + .07f * (variant * 3 % 8) / 7f; crownHeight = .046f + .022f * (variant * 7 % 8) / 7f;
            // One random sequence per variant, consumed identically for every mask: a changing neighbour
            // moves only the edge that faces it, and the rest of the mat keeps its shape.
            var random = new Random(7919 * (variant + 1));
            float Next(float low, float high) => low + (high - low) * (float)random.NextDouble();
            const int arms = 13;
            for (int i = 0; i < arms; i++)
            {
                float angle = (i + Next(-.32f, .32f)) * Mathf.Tau / arms + phase;
                float bend = Next(-.35f, .35f), fork = Next(.40f, .62f), split = Next(.16f, .34f);
                float leftLength = Next(.86f, 1.04f), rightLength = Next(.70f, .98f), wiggle = Next(-.030f, .030f), thick = Next(.024f, .034f);
                Vector2 joint = Crown * (1 - fork) + Direction(angle + bend * .3f) * Tip(angle) * fork;
                Vector2 left = Limit(Direction(angle - split) * Tip(angle - split) * leftLength);
                Vector2 right = Limit(Direction(angle + split) * Tip(angle + split) * rightLength);
                Filaments.Add(Branch(Crown + Direction(angle) * .05f, joint, wiggle, thick, thick * .80f, 3));
                Filaments.Add(Branch(joint, left, -wiggle, thick * .78f, .005f, 4));
                Filaments.Add(Branch(joint, right, wiggle * 1.4f, thick * .66f, .004f, 4));
            }
            for (int i = 0; i < 7; i++)
                pores.Add((Direction(Next(0, Mathf.Tau)) * Next(.22f, .52f), Next(.050f, .095f)));
        }

        private static Vector2 Direction(float angle) => new(MathF.Cos(angle), MathF.Sin(angle));
        private float Lobes(float angle) => .5f * MathF.Sin(angle * 5 + phase) + .3f * MathF.Sin(angle * 8 - phase * 1.7f) +
            .2f * MathF.Sin(angle * 13 + phase * .6f);

        private static Node[] Branch(Vector2 from, Vector2 to, float wiggle, float startRadius, float endRadius, int segments)
        {
            Vector2 line = to - from, side = new Vector2(-line.Y, line.X).Normalized();
            var nodes = new Node[segments + 1];
            for (int i = 0; i <= segments; i++)
            {
                float t = i / (float)segments;
                nodes[i] = new Node(from + line * t + side * wiggle * MathF.Sin(t * MathF.PI * 1.6f), Mathf.Lerp(startRadius, endRadius, t));
            }
            return nodes;
        }

        private bool Joined(int side) => (mask & side) != 0;
        /// <summary>Filaments may cross only a border with an occupied neighbour.</summary>
        private Vector2 Limit(Vector2 point) => new(
            Math.Clamp(point.X, Joined(West) ? -Reach + .02f : -.455f, Joined(East) ? Reach - .02f : .455f),
            Math.Clamp(point.Y, Joined(North) ? -Reach + .02f : -.455f, Joined(South) ? Reach - .02f : .455f));
        /// <summary>Filaments run past the film, and at a joined side a little way over the neighbour.</summary>
        private float Tip(float angle) => Math.Clamp(Extent(angle) + .10f, .45f, .70f + .07f * Lobes(angle));
        /// <summary>Uneven reach of the whole patch, from about -1 to 1: long on some sides and short on others.</summary>
        private float Sprawl(float angle) => .40f * MathF.Sin(angle + phase * 2.3f) + .35f * MathF.Sin(angle * 2 - phase * 1.3f) +
            .25f * MathF.Sin(angle * 3 + phase * 3.1f);
        /// <summary>How strongly the film holds its ground in this direction: broad sides, and a few deep bays.</summary>
        private float Strength(float angle) => MathF.Max(.42f, .95f + .60f * Sprawl(angle) + .34f *
            (.45f * MathF.Sin(angle * 4 + phase * 1.9f) + .35f * MathF.Sin(angle * 7 - phase * 1.7f) + .20f * MathF.Sin(angle * 12 + phase * .6f)));

        /// <summary>Distance from the cell centre to the film edge in this direction.</summary>
        private float Extent(float angle)
        {
            Vector2 direction = Direction(angle);
            float lobes = Lobes(angle), free = .325f + .060f * lobes;
            float x = MathF.Abs(direction.X), z = MathF.Abs(direction.Y);
            bool sideX = Joined(direction.X >= 0 ? East : West), sideZ = Joined(direction.Y >= 0 ? South : North);
            // Joined films reach well into each other. The higher one shows, so the border follows both shapes, not the cell.
            float joined = MathF.Min(Strength(angle), (.71f + .05f * lobes) / MathF.Max(x, z));
            if (sideX && sideZ) return joined;
            if (!sideX && !sideZ) return free;
            float across = sideX ? z : x;
            float neck = MathF.Min(joined, (.355f + .055f * lobes) / MathF.Max(.001f, across));
            return MathF.Max(free, neck);
        }

        /// <summary>
        /// One of the corners that outline this mat from far away. Joined sides reach past the cell edge and past the corner between
        /// them, so no ground shows where neighbours meet.
        /// </summary>
        internal Vector2 FarEdge(int index, int count)
        {
            float angle = index * Mathf.Tau / count; Vector2 direction = Direction(angle);
            float x = MathF.Abs(direction.X), z = MathF.Abs(direction.Y), uneven = MathF.Sin(index * 2.4f + phase * 3);
            bool sideX = x < .01f || Joined(direction.X > 0 ? East : West), sideZ = z < .01f || Joined(direction.Y > 0 ? South : North);
            float reach = sideX && sideZ ? (.66f + .08f * uneven) / MathF.Max(x, z) : sideX || sideZ ? Extent(angle) * 1.10f : Extent(angle) * (1.10f + .17f * uneven);
            return Limit(direction * reach);
        }

        /// <summary>Height of a distant mat halfway out in one of eight directions.</summary>
        internal float FarHeight(int index) => .035f + .023f * MathF.Sin(index * 2.1f + phase * 5);

        /// <summary>
        /// Seen from some way off, joined mats close the gaps between them with a thin low film, or those would be specks of ground.
        /// It slopes outward, so that the one in whose cell a place lies covers the other.
        /// </summary>
        internal float ClosingFilm(float x, float z)
        {
            bool sideX = Joined(x >= 0 ? East : West), sideZ = Joined(z >= 0 ? South : North); float across = MathF.Abs(x), along = MathF.Abs(z), far = MathF.Max(across, along);
            bool closed = sideX && sideZ ? far <= .56f : sideX ? across <= .56f && along <= .27f : sideZ && along <= .56f && across <= .27f;
            return closed ? .013f - .017f * far : -1;
        }

        /// <summary>
        /// 1 where the film crosses the border to a joined neighbour, 0 well inside. The higher film shows there, and its rim may face
        /// the light where the other one slopes away, so towards this place all films take on the same light and shade.
        /// </summary>
        internal float Seam(float x, float z) => Mathf.SmoothStep(SeamStart, SeamEnd, MathF.Max(
            Joined(x >= 0 ? East : West) ? MathF.Abs(x) : 0, Joined(z >= 0 ? South : North) ? MathF.Abs(z) : 0));

        /// <summary>Where a filament lies: on its own film, or on the neighbour's film once it has crossed over.</summary>
        internal float FilamentGround(Vector2 point)
        {
            float own = MathF.Max(0, Height(point.X, point.Y));
            bool crossing = MathF.Abs(point.X) >= MathF.Abs(point.Y) ? Joined(point.X >= 0 ? East : West) : Joined(point.Y >= 0 ? South : North);
            return crossing ? MathF.Max(own, .019f * Math.Clamp((point.Length() - .32f) / .10f, 0, 1)) : own;
        }

        internal float Height(float x, float z)
        {
            var point = new Vector2(x, z);
            float distance = point.Length(), angle = MathF.Atan2(z, x), extent = Extent(angle);
            // A free edge is a thin film with a short rim. A joined film slopes all the way out, which decides who covers whom.
            float rim = .026f * Math.Clamp((extent - distance) / .13f, -1.5f, 1);
            // Its top lies off centre, so neighbours do not meet halfway.
            float summit = point.DistanceTo(Direction(phase * 5.1f) * .18f);
            float slope = .046f * Math.Clamp(MathF.Min(1 - summit / Strength(angle), (extent - distance) / .10f), -1, 1);
            float film = Mathf.Lerp(rim, slope, Math.Clamp((extent - .40f) / .20f, 0, 1)) +
                .004f * MathF.Sin(x * 23 + phase) * MathF.Sin(z * 21 - phase);
            foreach (var pore in pores)
            {
                float inside = 1 - point.DistanceTo(pore.Center) / pore.Radius;
                if (inside > 0) film -= .075f * MathF.Min(1, inside * 1.5f);
            }
            // A low swelling, not a ball: the crown stands on it.
            float swell = Math.Clamp(1 - point.DistanceTo(Crown) / crownWidth, 0, 1);
            return film + crownHeight * swell * swell * (3 - 2 * swell);
        }

        internal float[] GroundShade()
        {
            Vector2 At(int i) => new Vector2(i % ShadeSide + .5f, i / ShadeSide + .5f) * (ShadeWidth / ShadeSide) - Vector2.One * (ShadeWidth / 2);
            int[] all = Enumerable.Range(0, ShadeSide * ShadeSide).ToArray();
            // Thin strands beyond the film shade less ground than the film itself.
            var covered = all.Where(i => Height(At(i).X, At(i).Y) > 0).Select(i => (Place: At(i), Less: 0f))
                .Concat(all.Where(i => Hollow(At(i)) > .75f).Select(i => (Place: At(i), Less: .06f))).ToArray();
            return all.Select(i => 1 - Mathf.SmoothStep(.01f, .17f, covered.Min(item => item.Place.DistanceTo(At(i)) + item.Less))).ToArray();
        }
        /// <summary>How deep a place on the film lies between or beside strands: 1 right next to one, 0 far from all.</summary>
        internal float Hollow(Vector2 point)
        {
            float nearest = 1;
            foreach (Node[] branch in Filaments)
                for (int i = 1; i < branch.Length; i++)
                {
                    Vector2 from = branch[i - 1].Position, line = branch[i].Position - from;
                    float t = Math.Clamp((point - from).Dot(line) / line.LengthSquared(), 0, 1);
                    nearest = MathF.Min(nearest, (from + line * t).DistanceSquaredTo(point));
                }
            return MathF.Exp(-nearest / (.055f * .055f));
        }
    }
    /// <param name="everyArm">1 bakes every filament arm, 2 every second one with stiffer curves, for bodies at some distance.</param>
    private static Shape BakeMat(MatField field, int cells, int everyArm, out float[] grid)
    {
        int side = cells + 1;
        float step = Reach * 2 / cells;
        var heights = new float[side * side];
        for (int z = 0; z < side; z++)
        for (int x = 0; x < side; x++)
            // Never reach the bake limit above ground: the outer row always closes the mat.
            heights[z * side + x] = x == 0 || z == 0 || x == cells || z == cells ? -.05f :
                MathF.Max(field.Height(-Reach + x * step, -Reach + z * step), everyArm == 2 ? field.ClosingFilm(-Reach + x * step, -Reach + z * step) : -1);
        grid = heights;
        float At(int x, int z) => heights[Math.Clamp(z, 0, cells) * side + Math.Clamp(x, 0, cells)];
        var remap = new int[side * side]; System.Array.Fill(remap, -1);
        var vertices = new List<Vector3>(); var normals = new List<Vector3>(); var shades = new List<Vector2>(); var spread = new List<Vector2>(); var indices = new List<int>();
        int Vertex(int x, int z)
        {
            int source = z * side + x;
            if (remap[source] >= 0) return remap[source];
            float height = heights[source];
            float around = (At(x - 1, z) + At(x + 1, z) + At(x, z - 1) + At(x, z + 1)) / 4;
            vertices.Add(new Vector3(-Reach + x * step, height, -Reach + z * step));
            // The film is a little darker than the filaments on it, so branching shows in one DNA colour.
            var place = new Vector2(-Reach + x * step, -Reach + z * step); float seam = field.Seam(place.X, place.Y);
            normals.Add(new Vector3(At(x - 1, z) - At(x + 1, z), step * 2, At(x, z - 1) - At(x, z + 1)).Normalized().Lerp(Vector3.Up, seam).Normalized());
            float shade = .85f + Math.Clamp(height, 0, .08f) * 1.8f + Math.Clamp((height - around) * 5, -.12f, .06f) - .16f * field.Hollow(place);
            shade = Mathf.Lerp(shade, SeamShade, seam);
            // What closes a gap is as dark as the ground in the gaps of closer mats.
            if (everyArm == 2 && height == field.ClosingFilm(place.X, place.Y)) shade = 0;
            shades.Add(new Vector2(Math.Clamp(shade, .56f, 1), 0)); spread.Add(place - field.Crown);
            return remap[source] = vertices.Count - 1;
        }
        void Triangle((int X, int Z) a, (int X, int Z) b, (int X, int Z) c)
        {
            // Triangles completely under the ground can never be seen or clicked.
            if (At(a.X, a.Z) <= 0 && At(b.X, b.Z) <= 0 && At(c.X, c.Z) <= 0) return;
            indices.Add(Vertex(a.X, a.Z)); indices.Add(Vertex(b.X, b.Z)); indices.Add(Vertex(c.X, c.Z));
        }
        for (int z = 0; z < cells; z++)
        for (int x = 0; x < cells; x++)
        {
            // Split along the flatter diagonal, which follows strands instead of cutting across them.
            if (MathF.Abs(At(x, z) - At(x + 1, z + 1)) < MathF.Abs(At(x + 1, z) - At(x, z + 1)))
            { Triangle((x, z), (x + 1, z), (x + 1, z + 1)); Triangle((x, z), (x + 1, z + 1), (x, z + 1)); }
            else
            { Triangle((x, z), (x + 1, z), (x, z + 1)); Triangle((x + 1, z), (x + 1, z + 1), (x, z + 1)); }
        }
        for (int i = 0; i < field.Filaments.Count; i++)
            if (i / 3 % everyArm == 0) AddFilament(field, field.Filaments[i], everyArm, vertices, normals, shades, spread, indices);
        return Finish(vertices, normals, shades, indices, spread);
    }

    /// <summary>A rounded ridge lying on the film, or on the ground beyond the film's edge.</summary>
    private static void AddFilament(MatField field, MatField.Node[] nodes, int step, List<Vector3> vertices, List<Vector3> normals,
        List<Vector2> shades, List<Vector2> spread, List<int> indices)
    {
        int previous = -1;
        for (int i = 0; i < nodes.Length; i = i + step >= nodes.Length && i < nodes.Length - 1 ? nodes.Length - 1 : i + step)
        {
            Vector2 along = (nodes[Math.Min(i + 1, nodes.Length - 1)].Position - nodes[Math.Max(i - 1, 0)].Position).Normalized();
            var side = new Vector3(-along.Y, 0, along.X); var center = new Vector3(nodes[i].Position.X, 0, nodes[i].Position.Y);
            float radius = nodes[i].Radius, ground = field.FilamentGround(nodes[i].Position); int ring = vertices.Count;
            vertices.Add(center - side * radius * 1.15f + Vector3.Up * (ground - .006f)); normals.Add((Vector3.Up * .45f - side).Normalized()); shades.Add(new Vector2(.84f, 0));
            vertices.Add(center + Vector3.Up * (ground + radius * 1.25f)); normals.Add(Vector3.Up); shades.Add(Vector2.One);
            vertices.Add(center + side * radius * 1.15f + Vector3.Up * (ground - .006f)); normals.Add((Vector3.Up * .45f + side).Normalized()); shades.Add(new Vector2(.84f, 0));
            for (int corner = ring; corner < ring + 3; corner++) spread.Add(new Vector2(vertices[corner].X, vertices[corner].Z) - field.Crown);
            if (previous >= 0)
                foreach (int column in new[] { 0, 1 })
                {
                    int a = previous + column, b = ring + column;
                    indices.Add(a); indices.Add(b); indices.Add(b + 1); indices.Add(a); indices.Add(b + 1); indices.Add(a + 1);
                }
            previous = ring;
        }
    }

    /// <summary>
    /// A distant body: a low uneven cone whose rim lies under the ground. It shows plain DNA colour, because shaded rims
    /// would read as an outline around every organism.
    /// </summary>
    private static Shape BakeFar(MatField field)
    {
        var vertices = new List<Vector3> { new(field.Crown.X, .075f, field.Crown.Y) }; var indices = new List<int>(); const int half = FarEdges / 2;
        // Halfway out the height differs from side to side. Between neighbours the higher one shows, so their border is uneven.
        for (int i = 0; i < half; i++) { Vector2 place = field.FarEdge(i * 2, FarEdges) * .55f; vertices.Add(new Vector3(place.X, field.FarHeight(i), place.Y)); }
        for (int i = 0; i < FarEdges; i++) { Vector2 edge = field.FarEdge(i, FarEdges); vertices.Add(new Vector3(edge.X, -.002f, edge.Y)); }
        void Triangle(int a, int b, int c) { indices.Add(a); indices.Add(b); indices.Add(c); }
        for (int i = 0; i < half; i++)
        {
            int inner = 1 + i, next = 1 + (i + 1) % half, rim = 1 + half + i * 2, last = 1 + half + (i * 2 + 2) % FarEdges;
            Triangle(0, inner, next); Triangle(inner, rim, rim + 1); Triangle(inner, rim + 1, next); Triangle(next, rim + 1, last);
        }
        return Finish(vertices, vertices.Select(_ => Vector3.Up).ToList(), vertices.Select(_ => Vector2.One).ToList(), indices);
    }
    /// <summary>
    /// Low tufts of single-triangle blades that stay inside their own cell, more and higher with more food. Beside a mat they
    /// are few and short, and grow only in corners between two free sides.
    /// </summary>
    private static Shape? BakeGrass(int food, int variant, int? mask)
    {
        var random = new Random(4801 * (food + 11 * variant) + 131 * (mask ?? -1)); float Next(float low, float high) => low + (high - low) * (float)random.NextDouble();
        var vertices = new List<Vector3>(); var shades = new List<Vector2>(); var indices = new List<int>();
        void Blade(Vector2 root, float height, float lean, float turn)
        {
            float tone = Next(-.08f, .08f); var toward = new Vector2(MathF.Cos(turn), MathF.Sin(turn)); Vector2 side = new Vector2(-toward.Y, toward.X) * Next(.013f, .020f);
            Vector2 tip = (root + toward * lean).Clamp(Vector2.One * -.48f, Vector2.One * .48f);
            indices.Add(vertices.Count); indices.Add(vertices.Count + 1); indices.Add(vertices.Count + 2);
            vertices.Add(new Vector3(root.X - side.X, -.001f, root.Y - side.Y)); vertices.Add(new Vector3(root.X + side.X, -.001f, root.Y + side.Y)); vertices.Add(new Vector3(tip.X, height, tip.Y));
            shades.Add(new Vector2(.78f + tone, 0)); shades.Add(new Vector2(.78f + tone, 0)); shades.Add(new Vector2(1.30f + tone, 0));
        }
        if (mask is { } joined)
            foreach (var (x, z, sides) in new[] { (1, 1, East | South), (-1, 1, West | South), (-1, -1, West | North), (1, -1, East | North) })
                for (int i = 0; i < food / 3 && (joined & sides) == 0; i++) Blade(new Vector2(x * Next(.37f, .45f), z * Next(.37f, .45f)), Next(.030f, .048f), .02f, Next(0, Mathf.Tau));
        else
            for (int tuft = 0; tuft < 1 + food * 13 / 10; tuft++)
            {
                // Blades fan out from the middle of their tuft.
                var root = new Vector2(Next(-.41f, .41f), Next(-.41f, .41f)); int blades = 3 + food * 3 / 10; float turn = Next(0, Mathf.Tau);
                for (int i = 0; i < blades; i++)
                {
                    float way = turn + (i + Next(-.3f, .3f)) * Mathf.Tau / blades;
                    Blade(root + new Vector2(MathF.Cos(way), MathF.Sin(way)) * .012f, Math.Min(GrassHeight, (.055f + .0045f * food) * Next(.7f, 1.1f)), Next(.02f, .065f), way);
                }
            }
        if (vertices.Count == 0) return null;
        Vector3 low = vertices.Aggregate((a, b) => a.Min(b)), high = vertices.Aggregate((a, b) => a.Max(b));
        return new Shape { Vertices = vertices.ToArray(), Normals = vertices.Select(_ => Vector3.Up).ToArray(), Shades = shades.ToArray(), Indices = indices.ToArray(), Bounds = new Aabb(low, high - low), IsGrass = true };
    }

    private static Shape Finish(List<Vector3> vertices, List<Vector3> normals, List<Vector2> shades, List<int> indices, List<Vector2>? spread = null)
    {
        Vector3 low = vertices[0], high = vertices[0];
        foreach (Vector3 vertex in vertices) { low = low.Min(vertex); high = high.Max(vertex); }
        for (int i = 0; i < indices.Count; i += 3)
        {
            // Godot draws clockwise faces as fronts and flips the normals of backs, so wind each face by its own normals.
            int a = indices[i], b = indices[i + 1], c = indices[i + 2];
            Vector3 face = (vertices[c] - vertices[a]).Cross(vertices[b] - vertices[a]);
            if (face.Dot(normals[a] + normals[b] + normals[c]) < 0) (indices[i + 1], indices[i + 2]) = (c, b);
        }
        return new Shape { Vertices = vertices.ToArray(), Normals = normals.ToArray(), Shades = shades.ToArray(), Spread = spread?.ToArray(),
            Indices = indices.ToArray(), Bounds = new Aabb(low, high - low) };
    }

    /// <summary>
    /// How far each organ leans over (radians), how much farther its tip bends, and how far it reaches out (cells) when it acts on
    /// another cell. Numbered as DnaTypes. The thorn strikes like a sting: it rises over the mat and its tip comes down on the target.
    /// </summary>
    private static readonly (float Tilt, float Bend, float Reach)[] aims =
        { (0, 0, 0), (0, 0, .25f), (0, 0, .24f), (.30f, 1f, .38f), (0, 0, 0), (0, 0, 0), (.55f, 0, .06f), (.60f, 0, .08f) };

    /// <summary>Joins an organ to its pose at the height of its movement. Both have the same vertices in the same order.</summary>
    private static Shape WithPeak(Shape rest, Shape peak, int type)
    {
        var positions = new float[rest.Vertices.Length * 4]; var normals = new float[positions.Length];
        float longest = rest.Vertices.Max(vertex => vertex.Length());
        for (int i = 0; i < rest.Vertices.Length; i++)
        {
            Vector3 position = peak.Vertices[i], normal = peak.Normals[i];
            positions[i * 4] = position.X; positions[i * 4 + 1] = position.Y; positions[i * 4 + 2] = position.Z;
            normals[i * 4] = normal.X; normals[i * 4 + 1] = normal.Y; normals[i * 4 + 2] = normal.Z;
            // The root stays in the mat and the tip goes all the way.
            float along = rest.Vertices[i].Length() / longest;
            positions[i * 4 + 3] = aims[type].Tilt + aims[type].Bend * along * along; normals[i * 4 + 3] = aims[type].Reach * along;
        }
        return new Shape { Vertices = rest.Vertices, Normals = rest.Normals, Shades = rest.Shades, Indices = rest.Indices, Bounds = rest.Bounds, Peaks = (positions, normals) };
    }

    /// <summary>One organ rooted at the origin, growing up +Y and outward along +X. Numbered as DnaTypes.</summary>
    /// <param name="peak">Bakes the pose at the height of the organ's movement instead of the resting one.</param>
    private static Shape BakeOrgan(int type, bool peak)
    {
        var build = new OrganBuilder();
        float Pose(float rest, float moved) => peak ? moved : rest;
        switch (type)
        {
            case 0: // Eat reserves: a sac on a short stalk, with a bud.
                build.Tube(6, (0, -.02f, 0, .028f), (.02f, .05f, 0, .024f));
                // Contracts as its stored food is spent.
                build.Ball(new Vector3(.03f, Pose(.105f, .072f), 0), Pose(.068f, .038f), 8, 6);
                build.Ball(new Vector3(Pose(.088f, .066f), Pose(.055f, .044f), Pose(.035f, .026f)), Pose(.034f, .022f), 6, 4);
                break;
            case 1: // Move: a creeping runner with a raised, curled tip.
                // Stretches and unrolls its tip.
                build.Tube(6, (-.02f, .01f, 0, .026f), (.07f, Pose(.032f, .050f), Pose(.022f, .008f), .025f), (.15f, Pose(.026f, .060f), Pose(-.020f, -.008f), .023f),
                    (Pose(.215f, .225f), Pose(.040f, .066f), Pose(.010f, .004f), .021f), (Pose(.245f, .285f), Pose(.082f, .070f), Pose(.018f, .008f), .019f),
                    (Pose(.222f, .335f), Pose(.108f, .064f), Pose(.012f, .006f), .016f), (Pose(.200f, .370f), Pose(.090f, .052f), .004f, .010f));
                break;
            case 2: // Gather: a fan of rootlets on the ground.
                for (int i = -2; i <= 2; i++)
                {
                    float angle = i * .42f, x = MathF.Cos(angle), z = MathF.Sin(angle);
                    // Arches up and dips its tips.
                    float far = Pose(.19f, .23f);
                    build.Tube(5, (0, .018f, 0, .021f), (.09f * x, Pose(.034f, .105f), .09f * z, .016f), (far * x, Pose(.010f, .004f), far * z + i * .008f, .008f));
                }
                break;
            case 3: // Attack: a slender barbed thorn.
            {
                // Swells as it strikes, so that the stretched tip stays visible.
                float length = Pose(1, 1.3f);
                build.Tube(6, (0, -.02f, 0, .036f), (.008f, .12f * length, 0, Pose(.026f, .034f)), (.022f, .27f * length, 0, Pose(.013f, .027f)), (.036f, .40f * length, 0, Pose(.001f, .003f)));
                build.Tube(4, (.012f, .15f * length, 0, .014f), (.065f, .215f * length, .02f, .001f));
                build.Tube(4, (.015f, .21f * length, 0, .012f), (-.030f, .275f * length, -.02f, .001f));
                break;
            }
            case 4: // Reproduce: a half-open bloom.
                build.Tube(5, (0, -.02f, 0, .020f), (.022f, .11f, 0, .016f), (.030f, .235f, 0, .018f));
                for (int i = 0; i < 5; i++)
                    build.Petal(new Vector3(.030f, .225f, 0), i * Mathf.Tau / 5, Pose(.062f, .155f), Pose(.115f, .050f), Pose(.046f, .062f));
                break;
            case 5: // Mutate: a curled fiddlehead.
            {
                var points = new List<(float, float, float, float)> { (0, -.02f, 0, .024f), (.004f, .10f, 0, .021f), (.010f, .19f, 0, .019f) };
                for (int i = 0; i <= 10; i++)
                {
                    // Curled up, or unrolled into a nearly straight frond of about the same length.
                    float turn = MathF.PI - i * .62f, radius = .056f * (1 - i * .078f), bend = i * .085f;
                    points.Add((Pose(.066f + radius * MathF.Cos(turn), .010f + i * .022f * MathF.Sin(bend / 2)),
                        Pose(.235f + radius * MathF.Sin(turn), .235f + i * .021f * MathF.Cos(bend / 2)), i * .002f, .018f - i * .0011f));
                }
                build.Tube(5, points.ToArray());
                break;
            }
            case 6: // Heal: a round pad tilted outward.
                build.Tube(5, (0, -.02f, 0, .022f), (.02f, Pose(.075f, .205f), 0, .018f));
                build.Disc(new Vector3(.045f, Pose(.100f, .235f), 0), new Vector3(Pose(.32f, .10f), 1, 0).Normalized(), Pose(.092f, .105f), .020f, 9);
                break;
            default: // Infect: a cluster of spores on a stalk.
                build.Tube(5, (0, -.02f, 0, .020f), (-.006f, .10f, 0, .016f), (.012f, .205f, 0, .014f));
                // Swells.
                build.Ball(new Vector3(.012f, Pose(.250f, .275f), 0), Pose(.036f, .060f), 6, 4);
                for (int i = 0; i < 4; i++)
                {
                    float angle = i * Mathf.Tau / 4 + .4f;
                    build.Ball(new Vector3(.012f + Pose(.046f, .078f) * MathF.Cos(angle), .222f + (i & 1) * .022f, Pose(.046f, .078f) * MathF.Sin(angle)), Pose(.029f, .050f), 6, 4);
                }
                break;
        }
        return build.Finish();
    }

    private sealed class OrganBuilder
    {
        private readonly List<Vector3> vertices = new(), normals = new();
        private readonly List<Vector2> shades = new();
        private readonly List<int> indices = new();

        internal Shape Finish() => Full3DShapes.Finish(vertices, normals, shades, indices);
        private int Add(Vector3 position, Vector3 normal, float shade = 0)
        {
            vertices.Add(position); normals.Add(normal.Normalized());
            // Darker at the root, so a crown reads against its own mat even in one flat DNA colour.
            shades.Add(new Vector2(shade > 0 ? shade : Math.Clamp(.80f + position.Y * 2.4f, .80f, 1), .7f));
            return vertices.Count - 1;
        }
        private void Quad(int a, int b, int c, int d)
        { indices.Add(a); indices.Add(b); indices.Add(c); indices.Add(a); indices.Add(c); indices.Add(d); }

        internal void Tube(int sides, params (float X, float Y, float Z, float Radius)[] path)
        {
            int previous = -1;
            Vector3 Point(int i) => new(path[i].X, path[i].Y, path[i].Z);
            Vector3 across = Vector3.Back;
            for (int i = 0; i < path.Length; i++)
            {
                Vector3 along = (Point(Math.Min(i + 1, path.Length - 1)) - Point(Math.Max(i - 1, 0))).Normalized();
                // Carry the frame along the path so the tube never twists where it curls.
                across = (across - along * across.Dot(along)).Normalized();
                Vector3 other = along.Cross(across);
                int ring = vertices.Count;
                for (int side = 0; side < sides; side++)
                {
                    float angle = side * Mathf.Tau / sides;
                    Vector3 outward = across * MathF.Cos(angle) + other * MathF.Sin(angle);
                    Add(Point(i) + outward * path[i].Radius, outward);
                }
                if (previous >= 0)
                    for (int side = 0; side < sides; side++)
                        Quad(previous + side, ring + side, ring + (side + 1) % sides, previous + (side + 1) % sides);
                previous = ring;
            }
            Vector3 end = Point(path.Length - 1), tip = (end - Point(path.Length - 2)).Normalized();
            int cap = Add(end + tip * path[^1].Radius * .7f, tip);
            for (int side = 0; side < sides; side++)
            { indices.Add(previous + side); indices.Add(cap); indices.Add(previous + (side + 1) % sides); }
        }

        internal void Ball(Vector3 center, float radius, int sides, int rings)
        {
            int start = vertices.Count;
            for (int ring = 0; ring <= rings; ring++)
            for (int side = 0; side < sides; side++)
            {
                float down = ring * MathF.PI / rings, angle = side * Mathf.Tau / sides;
                var outward = new Vector3(MathF.Sin(down) * MathF.Cos(angle), MathF.Cos(down), MathF.Sin(down) * MathF.Sin(angle));
                Add(center + outward * radius, outward, .86f + .14f * outward.Y);
            }
            for (int ring = 0; ring < rings; ring++)
            for (int side = 0; side < sides; side++)
            {
                int next = (side + 1) % sides, a = start + ring * sides, b = a + sides;
                Quad(a + side, a + next, b + next, b + side);
            }
        }

        internal void Disc(Vector3 center, Vector3 up, float radius, float thickness, int sides)
        {
            Vector3 across = up.Cross(Vector3.Back).Normalized(), other = up.Cross(across);
            int top = Add(center + up * thickness, up, 1), bottom = Add(center - up * thickness, -up, .7f), rim = vertices.Count;
            for (int side = 0; side < sides; side++)
            {
                float angle = side * Mathf.Tau / sides;
                Vector3 outward = across * MathF.Cos(angle) + other * MathF.Sin(angle);
                Add(center + outward * radius, outward + up, .9f);
            }
            for (int side = 0; side < sides; side++)
            {
                int a = rim + side, b = rim + (side + 1) % sides;
                indices.Add(top); indices.Add(a); indices.Add(b); indices.Add(bottom); indices.Add(b); indices.Add(a);
            }
        }

        internal void Petal(Vector3 root, float angle, float spread, float height, float width)
        {
            var outward = new Vector3(MathF.Cos(angle), 0, MathF.Sin(angle)); var side = new Vector3(-outward.Z, 0, outward.X);
            Vector3 waist = root + outward * spread * .8f + Vector3.Up * height * .5f;
            Vector3 normal = (Vector3.Up * spread - outward * height).Normalized();
            int bottom = Add(root, normal, .7f), left = Add(waist - side * width, normal - side * .5f, .92f);
            int right = Add(waist + side * width, normal + side * .5f, .92f), tip = Add(root + outward * spread + Vector3.Up * height, normal, 1);
            Quad(bottom, left, tip, right);
        }
    }
}
