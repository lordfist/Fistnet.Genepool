using Godot;

namespace Fistnet.Genepool.GodotViewer;

/// <summary>
/// CPU-baked organism shapes, in cell units with the cell centre at the origin and the ground at Y=0.
/// The same arrays feed the GPU meshes and picking, so a click tests exactly the triangles that are drawn.
/// </summary>
internal sealed class Full3DShapes
{
    internal const int Variants = 4, Masks = 16, OrganTypes = 8;
    /// <summary>Occupied side neighbours, clockwise from the far side (-Z).</summary>
    internal const int North = 1, East = 2, South = 4, West = 8;
    /// <summary>No tissue of an organism reaches farther than this from its cell centre, horizontally.</summary>
    internal const float Reach = .64f;
    /// <summary>Height above the ground that no drawn tissue exceeds; the visibility and picking bound.</summary>
    internal const float MaximumHeight = .66f;

    internal sealed class Shape
    {
        internal required Vector3[] Vertices { get; init; }
        internal required Vector3[] Normals { get; init; }
        /// <summary>Baked shade in U: 1 keeps the DNA colour, lower darkens hollows and organ bases.</summary>
        internal required Vector2[] Shades { get; init; }
        internal required int[] Indices { get; init; }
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
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            return mesh;
        }
    }

    private static readonly Lazy<Full3DShapes> shared = new(() => new Full3DShapes());
    internal static Full3DShapes Shared => shared.Value;

    private readonly Shape[] low = new Shape[Masks], middle = new Shape[Masks * Variants], near = new Shape[Masks * Variants];
    private readonly Shape[] organs = new Shape[OrganTypes];
    private readonly float[][] nearHeights = new float[Masks * Variants][];
    private const int NearCells = 26, MiddleCells = 13, LowCells = 7;

    private Full3DShapes()
    {
        for (int variant = 0; variant < Variants; variant++)
        for (int mask = 0; mask < Masks; mask++)
        {
            int index = variant * Masks + mask;
            var field = new MatField(variant, mask);
            near[index] = BakeMat(field, NearCells, out nearHeights[index]);
            middle[index] = BakeMat(field, MiddleCells, out _);
            if (variant == 0) low[mask] = Flatten(BakeMat(field, LowCells, out _));
        }
        for (int type = 0; type < OrganTypes; type++) organs[type] = BakeOrgan(type);
    }

    internal Shape Low(int mask) => low[mask];
    internal Shape Middle(int variant, int mask) => middle[variant * Masks + mask];
    internal Shape Near(int variant, int mask) => near[variant * Masks + mask];
    internal Shape Organ(int type) => organs[type];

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
    /// The height of one mat: a thin lobed film with branching strands and pores on it. Height below zero
    /// lies under the opaque ground, so film edges and pores need no separate outline geometry.
    /// </summary>
    private sealed class MatField
    {
        private readonly record struct Strand(Vector2 From, Vector2 To, float StartRadius, float EndRadius);
        private readonly List<Strand> strands = new();
        private readonly List<(Vector2 Center, float Radius)> pores = new();
        private readonly int mask;
        private readonly float phase;

        internal MatField(int variant, int mask)
        {
            this.mask = mask; phase = 1.7f + variant * 2.39f;
            // One random sequence per variant, consumed identically for every mask: a changing neighbour
            // moves only the edge that faces it, and the rest of the mat keeps its shape.
            var random = new Random(7919 * (variant + 1));
            float Next(float low, float high) => low + (high - low) * (float)random.NextDouble();
            const int arms = 12;
            for (int i = 0; i < arms; i++)
            {
                float angle = (i + Next(-.28f, .28f)) * Mathf.Tau / arms + phase;
                float bend = Next(-.5f, .5f), fork = Next(.42f, .62f), split = Next(.24f, .5f), length = Next(.86f, 1);
                float reach = Extent(angle) * length;
                Vector2 middle = Direction(angle + bend * .25f) * reach * fork;
                Vector2 left = Direction(angle - split * .6f), right = Direction(angle + split * .6f);
                strands.Add(new Strand(Vector2.Zero, middle, .062f, .047f));
                strands.Add(new Strand(middle, left * Extent(angle - split * .6f) * length, .044f, .020f));
                strands.Add(new Strand(middle, right * Extent(angle + split * .6f) * length * .94f, .040f, .018f));
            }
            for (int i = 0; i < 9; i++)
                pores.Add((Direction(Next(0, Mathf.Tau)) * Next(.24f, .44f), Next(.030f, .058f)));
        }

        private static Vector2 Direction(float angle) => new(MathF.Cos(angle), MathF.Sin(angle));
        private float Lobes(float angle) => .5f * MathF.Sin(angle * 5 + phase) + .3f * MathF.Sin(angle * 9 - phase * 1.7f) +
            .2f * MathF.Sin(angle * 14 + phase * .6f);

        /// <summary>Distance from the cell centre to the film edge in this direction.</summary>
        private float Extent(float angle)
        {
            Vector2 direction = Direction(angle);
            float free = .385f + .045f * Lobes(angle);
            float x = MathF.Abs(direction.X), z = MathF.Abs(direction.Y);
            bool sideX = (mask & (direction.X >= 0 ? East : West)) != 0, sideZ = (mask & (direction.Y >= 0 ? South : North)) != 0;
            // Past the shared border, so neighbouring films cross on their slopes along a lobed line.
            float border = .555f + .035f * Lobes(angle);
            if (sideX && sideZ) return MathF.Min(border / MathF.Max(x, z), .66f + .04f * Lobes(angle));
            if (!sideX && !sideZ) return free;
            float along = sideX ? x : z, across = sideX ? z : x;
            float neck = MathF.Min(border / MathF.Max(.001f, along), (.40f + .035f * Lobes(angle)) / MathF.Max(.001f, across));
            return MathF.Max(free, neck);
        }

        internal float Height(float x, float z)
        {
            var point = new Vector2(x, z);
            float distance = point.Length(), extent = Extent(MathF.Atan2(z, x));
            // Film: flat inside, falling through the ground at its edge.
            float film = .040f * Math.Clamp((extent - distance) / .11f, -1.5f, 1) +
                .005f * MathF.Sin(x * 23 + phase) * MathF.Sin(z * 21 - phase);
            foreach (var pore in pores)
            {
                float inside = 1 - point.DistanceTo(pore.Center) / pore.Radius;
                if (inside > 0) film -= .11f * MathF.Min(1, inside * 1.6f);
            }
            float height = film;
            foreach (Strand strand in strands)
            {
                Vector2 line = strand.To - strand.From;
                float t = Math.Clamp((point - strand.From).Dot(line) / MathF.Max(.0001f, line.LengthSquared()), 0, 1);
                float radius = Mathf.Lerp(strand.StartRadius, strand.EndRadius, t);
                float across = point.DistanceTo(strand.From + line * t) / radius;
                if (across >= 1.6f) continue;
                // A round tube resting on the film; continuing below zero keeps its foot smooth.
                float tube = across < 1 ? .012f + radius * 1.35f * MathF.Sqrt(1 - across * across) : .012f - (across - 1) * .12f;
                height = MathF.Max(height, tube);
            }
            float core = distance / .19f;
            if (core < 1) height = MathF.Max(height, .035f + .105f * MathF.Sqrt(1 - core * core));
            return height;
        }
    }

    private static Shape BakeMat(MatField field, int cells, out float[] grid)
    {
        int side = cells + 1;
        float step = Reach * 2 / cells;
        var heights = new float[side * side];
        for (int z = 0; z < side; z++)
        for (int x = 0; x < side; x++)
            // Never reach the bake limit above ground: the outer row always closes the mat.
            heights[z * side + x] = x == 0 || z == 0 || x == cells || z == cells ? -.05f :
                field.Height(-Reach + x * step, -Reach + z * step);
        grid = heights;
        float At(int x, int z) => heights[Math.Clamp(z, 0, cells) * side + Math.Clamp(x, 0, cells)];
        var remap = new int[side * side]; System.Array.Fill(remap, -1);
        var vertices = new List<Vector3>(); var normals = new List<Vector3>(); var shades = new List<Vector2>(); var indices = new List<int>();
        int Vertex(int x, int z)
        {
            int source = z * side + x;
            if (remap[source] >= 0) return remap[source];
            float height = heights[source];
            float around = (At(x - 1, z) + At(x + 1, z) + At(x, z - 1) + At(x, z + 1)) / 4;
            vertices.Add(new Vector3(-Reach + x * step, height, -Reach + z * step));
            normals.Add(new Vector3(At(x - 1, z) - At(x + 1, z), step * 2, At(x, z - 1) - At(x, z + 1)).Normalized());
            float shade = .80f + Math.Clamp(height, 0, .10f) * 2 + Math.Clamp((height - around) * 5, -.16f, .08f);
            shades.Add(new Vector2(Math.Clamp(shade, .60f, 1), 0));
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
        return Finish(vertices, normals, shades, indices);
    }

    /// <summary>The far tier shows plain DNA colour: shaded rims would read as an outline around every organism.</summary>
    private static Shape Flatten(Shape shape)
    {
        System.Array.Fill(shape.Normals, Vector3.Up); System.Array.Fill(shape.Shades, Vector2.One);
        return shape;
    }

    private static Shape Finish(List<Vector3> vertices, List<Vector3> normals, List<Vector2> shades, List<int> indices)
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
        return new Shape { Vertices = vertices.ToArray(), Normals = normals.ToArray(), Shades = shades.ToArray(),
            Indices = indices.ToArray(), Bounds = new Aabb(low, high - low) };
    }

    /// <summary>One organ rooted at the origin, growing up +Y and outward along +X. Numbered as DnaTypes.</summary>
    private static Shape BakeOrgan(int type)
    {
        var build = new OrganBuilder();
        switch (type)
        {
            case 0: // Eat reserves: a sac on a short stalk, with a bud.
                build.Tube(6, (0, -.02f, 0, .028f), (.02f, .05f, 0, .024f));
                build.Ball(new Vector3(.03f, .105f, 0), .068f, 8, 6);
                build.Ball(new Vector3(.088f, .055f, .035f), .034f, 6, 4);
                break;
            case 1: // Move: a creeping runner with a raised, curled tip.
                build.Tube(6, (-.02f, .01f, 0, .026f), (.07f, .032f, .022f, .025f), (.15f, .026f, -.020f, .023f),
                    (.215f, .040f, .010f, .021f), (.245f, .082f, .018f, .019f), (.222f, .108f, .012f, .016f), (.200f, .090f, .004f, .010f));
                break;
            case 2: // Gather: a fan of rootlets on the ground.
                for (int i = -2; i <= 2; i++)
                {
                    float angle = i * .42f, x = MathF.Cos(angle), z = MathF.Sin(angle);
                    build.Tube(5, (0, .018f, 0, .021f), (.09f * x, .034f, .09f * z, .016f), (.19f * x, .010f, .19f * z + i * .008f, .008f));
                }
                break;
            case 3: // Attack: a slender barbed thorn.
                build.Tube(6, (0, -.02f, 0, .036f), (.008f, .12f, 0, .026f), (.022f, .27f, 0, .013f), (.036f, .40f, 0, .001f));
                build.Tube(4, (.012f, .15f, 0, .014f), (.065f, .215f, .02f, .001f));
                build.Tube(4, (.015f, .21f, 0, .012f), (-.030f, .275f, -.02f, .001f));
                break;
            case 4: // Reproduce: a half-open bloom.
                build.Tube(5, (0, -.02f, 0, .020f), (.022f, .11f, 0, .016f), (.030f, .235f, 0, .018f));
                for (int i = 0; i < 5; i++)
                    build.Petal(new Vector3(.030f, .225f, 0), i * Mathf.Tau / 5, .062f, .115f, .046f);
                break;
            case 5: // Mutate: a curled fiddlehead.
            {
                var points = new List<(float, float, float, float)> { (0, -.02f, 0, .024f), (.004f, .10f, 0, .021f), (.010f, .19f, 0, .019f) };
                for (int i = 0; i <= 10; i++)
                {
                    float turn = MathF.PI - i * .62f, radius = .056f * (1 - i * .078f);
                    points.Add((.066f + radius * MathF.Cos(turn), .235f + radius * MathF.Sin(turn), i * .002f, .018f - i * .0011f));
                }
                build.Tube(5, points.ToArray());
                break;
            }
            case 6: // Heal: a round pad tilted outward.
                build.Tube(5, (0, -.02f, 0, .022f), (.02f, .075f, 0, .018f));
                build.Disc(new Vector3(.045f, .100f, 0), new Vector3(.32f, 1, 0).Normalized(), .092f, .020f, 9);
                break;
            default: // Infect: a cluster of spores on a stalk.
                build.Tube(5, (0, -.02f, 0, .020f), (-.006f, .10f, 0, .016f), (.012f, .205f, 0, .014f));
                build.Ball(new Vector3(.012f, .250f, 0), .036f, 6, 4);
                for (int i = 0; i < 4; i++)
                {
                    float angle = i * Mathf.Tau / 4 + .4f;
                    build.Ball(new Vector3(.012f + .046f * MathF.Cos(angle), .222f + (i & 1) * .022f, .046f * MathF.Sin(angle)), .029f, 6, 4);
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
            shades.Add(new Vector2(shade > 0 ? shade : Math.Clamp(.62f + position.Y * 3.2f, .62f, 1), 0));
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
