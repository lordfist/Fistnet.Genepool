using System.Diagnostics;
using Fistnet.Genepool.Control;
using Fistnet.Genepool.Control.Presentation;
using Godot;
using BoardLayer = Fistnet.Genepool.Control.Presentation.BoardLayer;

namespace Fistnet.Genepool.GodotViewer;

/// <summary>A completed snapshot drawn as raised organisms on the food ground, seen by a perspective camera.</summary>
public partial class Full3DView : global::Godot.Control
{
    private const int Stride = 20;
    private ViewFrame? frame;
    private SubViewport? viewport;
    private Node3D? world;
    private Camera3D? camera;
    private MeshInstance3D? ground;
    private ShaderMaterial? groundMaterial, bodyMaterial, organMaterial, grassMaterial;
    private ShaderMaterial[] materials = System.Array.Empty<ShaderMaterial>();
    private ImageTexture? groundTexture;
    private Node2D? overlay;
    private readonly Dictionary<Full3DShapes.Shape, Batch> batches = new();
    private readonly List<Part> parts = new(9);
    private bool[] occupied = System.Array.Empty<bool>();
    // The outline of the mat in every cell, and the organism it was worked out for. It never changes during a life.
    private byte[] outlines = System.Array.Empty<byte>();
    private long[] outlineOwners = System.Array.Empty<long>();
    private static readonly Color[] foodColors = Enumerable.Range(0, 11).Select(BoardView3D.FoodColor).ToArray();
    private static Color FoodColor(ViewCell cell) => foodColors[Math.Clamp((int)cell.Food, 0, 10)];
    private byte[] drawnTiers = System.Array.Empty<byte>();
    // What changed since the last upload. The camera itself is always current; only the GPU data waits for the next drawn frame.
    private bool cameraStale = true, groundStale = true, organismsStale = true;
    private BoardLayer layer;
    private Full3DDetail detail;
    private string? highlightedPattern;
    private long? selectedOrganismId;
    private (int X, int Y)? selectedCell;

    public event Action<int, int>? CellPicked;
    public event Action? ViewChanged;
    public ViewFrame? Frame => frame;
    public SubViewport BoardViewport => viewport ?? throw new InvalidOperationException("Board is not ready.");
    public Camera3D BoardCamera => camera ?? throw new InvalidOperationException("Board is not ready.");
    /// <summary>Organisms submitted in the last upload, in total and by detail tier.</summary>
    public int OrganismInstanceCount { get; private set; }
    public int LowBodyCount { get; private set; }
    public int MiddleBodyCount { get; private set; }
    public int NearBodyCount { get; private set; }
    public int OrganInstanceCount { get; private set; }
    /// <summary>Cells drawn with grass in the last upload.</summary>
    public int GrassInstanceCount { get; private set; }
    public long SubmittedTriangleCount { get; private set; }
    public int DrawnBatchCount { get; private set; }
    public double LastUploadMilliseconds { get; private set; }
    /// <summary>Running totals, so checks and benchmarks can see how often and how long a drawn frame uploads.</summary>
    public int UploadCount { get; private set; }
    public int GroundUploadCount { get; private set; }
    public double TotalUploadMilliseconds { get; private set; }
    public BoardLayer Layer
    {
        get => layer;
        set { if (layer == value) return; if (!Enum.IsDefined(value)) throw new ArgumentOutOfRangeException(nameof(value)); layer = value; groundStale = true; Invalidate(); }
    }
    /// <summary>Low leaves out the surface and soil patterns and the grass, and smooths edges less, for weak graphics cards.</summary>
    public Full3DDetail Detail
    {
        get => detail;
        set { if (detail == value) return; if (!Enum.IsDefined(value)) throw new ArgumentOutOfRangeException(nameof(value)); detail = value; groundStale = true; ApplyDetail(); Invalidate(); }
    }
    private void ApplyDetail()
    {
        if (viewport == null) return;
        viewport.Msaa3D = detail == Full3DDetail.Low ? Viewport.Msaa.Msaa2X : Viewport.Msaa.Msaa4X;
        bodyMaterial!.SetShaderParameter("surface", detail == Full3DDetail.Normal); organMaterial!.SetShaderParameter("surface", detail == Full3DDetail.Normal);
    }
    public string? HighlightedPattern
    {
        get => highlightedPattern;
        // The ground shows the rings around highlighted organisms where no tissue covers it.
        set { if (highlightedPattern == value) return; highlightedPattern = value; groundStale = true; Invalidate(); }
    }
    private Func<ViewCell, Color>? instanceColorOverride;
    /// <summary>
    /// For controlled rendering checks only: exact colours instead of species colours. It replaces the plain colour of an organism;
    /// a highlight still darkens and surrounds as usual. Null, the default, is the only value outside those checks.
    /// </summary>
    internal Func<ViewCell, Color>? InstanceColorOverride
    {
        get => instanceColorOverride;
        set { if (instanceColorOverride == value) return; instanceColorOverride = value; Invalidate(); }
    }
    public long? SelectedOrganismId
    {
        get => selectedOrganismId;
        set { if (selectedOrganismId == value) return; selectedOrganismId = value; overlay?.QueueRedraw(); }
    }
    public (int X, int Y)? SelectedCell
    {
        get => selectedCell;
        set { if (selectedCell == value) return; selectedCell = value; overlay?.QueueRedraw(); }
    }

    /// <summary>One mesh and every visible instance of it.</summary>
    private sealed class Batch
    {
        internal required MultiMesh Instances { get; init; }
        internal required MultiMeshInstance3D Node { get; init; }
        internal float[] Buffer = System.Array.Empty<float>();
        internal int Count;
    }

    /// <summary>A placed shape. Upload and picking both take their geometry from here.</summary>
    internal readonly record struct Part(Full3DShapes.Shape Shape, Transform3D Transform);

    /// <summary>The geometry last drawn for one cell, for checks that compare it with the camera image and picking.</summary>
    internal IReadOnlyList<Part> DrawnParts(int x, int y)
    {
        byte tier = (byte)DrawnTier(x, y);
        return tier == 0 ? System.Array.Empty<Part>() : RestingParts(x, y, tier);
    }

    internal IReadOnlyList<Part> RestingParts(int x, int y, byte tier)
    {
        PlaceOrganism(frame!.Cells[y * frame.Width + x], tier);
        return parts.ToArray();
    }

    /// <summary>The node that draws every instance of one shape, so checks can look at a single organ type.</summary>
    internal MultiMeshInstance3D? NodeOf(Full3DShapes.Shape shape) => batches.TryGetValue(shape, out Batch? batch) ? batch.Node : null;

    public override void _Ready()
    {
        ClipContents = true; MouseFilter = MouseFilterEnum.Stop; FocusMode = FocusModeEnum.Click;
        MouseDefaultCursorShape = CursorShape.Drag; CustomMinimumSize = new Vector2(240, 240);
        SizeFlagsHorizontal = SizeFlags.ExpandFill; SizeFlagsVertical = SizeFlags.ExpandFill;
        TooltipText = "Wheel to zoom at the cursor. Right or middle drag to pan. Click an organism to select it.";
        var container = new SubViewportContainer { Name = "Full3DViewportContainer", Stretch = true, StretchShrink = 1,
            MouseFilter = MouseFilterEnum.Ignore, MouseTarget = false };
        AddChild(container); container.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        viewport = new SubViewport { Name = "Full3DViewport", OwnWorld3D = true, Msaa3D = Viewport.Msaa.Msaa4X,
            Size = new Vector2I(Math.Max(2, (int)Size.X), Math.Max(2, (int)Size.Y)),
            RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled };
        container.AddChild(viewport);
        world = new Node3D { Name = "Full3DBoard" }; viewport.AddChild(world);
        groundMaterial = new ShaderMaterial { Shader = new Shader { Code = GroundShader } };
        bodyMaterial = new ShaderMaterial { Shader = new Shader { Code = BodyShader } };
        organMaterial = new ShaderMaterial { Shader = new Shader { Code = OrganShader } };
        grassMaterial = new ShaderMaterial { Shader = new Shader { Code = GrassShader } };
        materials = new[] { groundMaterial, bodyMaterial, organMaterial, grassMaterial };
        ground = new MeshInstance3D { Name = "FoodGround", Mesh = new PlaneMesh { Size = Vector2.One }, MaterialOverride = groundMaterial, Visible = false };
        world.AddChild(ground);
        // From the upper left and slightly in front, so the visible flanks of tall tissue stay readable.
        world.AddChild(new DirectionalLight3D { Name = "Sun", LightEnergy = .78f, ShadowEnabled = false,
            Basis = Basis.LookingAt(new Vector3(.55f, -1, -.35f)) });
        camera = new Camera3D
        {
            Name = "Full3DCamera", Projection = Camera3D.ProjectionType.Perspective, KeepAspect = Camera3D.KeepAspectEnum.Height, Current = true,
            Environment = new global::Godot.Environment
            {
                BackgroundMode = global::Godot.Environment.BGMode.Color, BackgroundColor = new Color("11191d"),
                AmbientLightSource = global::Godot.Environment.AmbientSource.Color,
                AmbientLightColor = Colors.White, AmbientLightEnergy = .36f
            }
        };
        world.AddChild(camera);
        overlay = new Node2D { Name = "Full3DSelection" }; viewport.AddChild(overlay); overlay.Draw += DrawOverlay;
        ApplyDetail();
        Resized += UpdateCamera; viewport.SizeChanged += UpdateCamera; VisibilityChanged += () => { if (cameraStale) UpdateCamera(); };
        UpdateCamera();
    }

    // Right before drawing, after every input, snapshot and layout change of the frame.
    public override void _EnterTree() => RenderingServer.FramePreDraw += UploadChanges;

    /// <param name="atRest">Shows the season without its movements, for a view that was not watching when they began.</param>
    public void SetFrame(ViewFrame? value, bool atRest = false)
    {
        if (atRest) { Rest(); seasonShownAt = MotionClock(); }
        if (ReferenceEquals(frame, value)) return;
        if (value != null && (value.Width <= 0 || value.Height <= 0 || (long)value.Width * value.Height > 1_000_000 ||
            value.Cells.Count != value.Width * value.Height))
            throw new ArgumentException("Invalid board dimensions.", nameof(value));
        bool newWorld = frame == null || value == null || frame.RunId != value.RunId;
        bool resized = frame?.Width != value?.Width || frame?.Height != value?.Height;
        ViewFrame? before = frame; frame = value; groundStale = true;
        if (value != null)
        {
            if (resized)
            {
                occupied = new bool[value.Cells.Count]; drawnTiers = new byte[value.Cells.Count]; motions = new Motion[value.Cells.Count]; grassChanges = new GrassChange[value.Cells.Count];
                outlines = new byte[value.Cells.Count]; outlineOwners = new long[value.Cells.Count]; System.Array.Fill(outlineOwners, long.MinValue);
                foreach (Batch batch in batches.Values) SetBounds(batch);
            }
            for (int i = 0; i < occupied.Length; i++) occupied[i] = value.Cells[i].OrganismId.HasValue;
        }
        if (newWorld) { selectedCell = null; selectedOrganismId = null; }
        if (newWorld || resized || atRest) { Rest(); playedSeason = value?.Season ?? 0; seasonShownAt = MotionClock(); }
        else if (value!.Season > playedSeason) StartMotions(before!, value);
        else if (value.Season != before!.Season) Rest();
        if (newWorld || resized) Fit(); else Invalidate();
    }

    /// <summary>However many changes a frame brings, they are uploaded once, just before it is drawn.</summary>
    private void Invalidate() { organismsStale = true; overlay?.QueueRedraw(); }

    /// <summary>A hidden view only remembers that it is out of date; it uploads when it is shown again.</summary>
    private void UploadChanges()
    {
        if (camera == null || !IsVisibleInTree()) return;
        // Layout may settle after this node was processed. Transforms are normally passed on earlier in the frame than this.
        if (cameraStale || lastViewportSize != viewport!.Size) { UpdateCamera(); camera.ForceUpdateTransform(); }
        double time = MotionClock(); bool stale = organismsStale;
        if (stale) Upload(time);
        ShowMotions(time, stale);
    }

    /// <summary>Baking the shapes and textures takes a while, so it waits until this view is drawn for the first time.</summary>
    internal bool HasTextures => grainTexture != null;
    private void CreateTextures()
    {
        grainTexture = CreateGrain(); matShadeTexture = CreateMatShades();
        groundMaterial!.SetShaderParameter("mats", matShadeTexture); grassMaterial!.SetShaderParameter("mats", matShadeTexture);
        foreach (ShaderMaterial material in materials) material.SetShaderParameter("grain", grainTexture);
    }

    private void Upload(double time)
    {
        long started = Stopwatch.GetTimestamp();
        if (!HasTextures) CreateTextures();
        organismsStale = false; uploadedAt = time;
        foreach (Batch batch in batches.Values) batch.Count = 0;
        OrganismInstanceCount = LowBodyCount = MiddleBodyCount = NearBodyCount = OrganInstanceCount = GrassInstanceCount = DrawnBatchCount = 0;
        SubmittedTriangleCount = 0;
        ground!.Visible = frame != null;
        if (frame != null)
        {
            bool moving = time < motionEnd, travelling = moving && time < travelStart + travelLength;
            if (groundStale) { UploadGround(frame, travelling); groundStale = false; GroundUploadCount++; }
            bool grassRow = false;
            for (int i = 0; i < drawnTiers.Length; i++)
            {
                if (i % frame.Width == 0 && !RowInView(i / frame.Width)) { System.Array.Clear(drawnTiers, i, frame.Width); i += frame.Width - 1; continue; }
                // All cells of a row are equally far away.
                if (i % frame.Width == 0) grassRow = HasGrass && CellPixelsAt(GroundCentre(0, i / frame.Width)) >= NearPixels;
                Motion motion = moving ? motions[i] : default;
                if (!travelling) motion = motion with { Glide = default, Grows = false };
                if ((drawnTiers[i] = CurrentTier(i, motion)) != 0) AddOrganism(frame.Cells[i], drawnTiers[i], motion);
                if (!grassRow) continue;
                GrassChange change = travelling && layer != BoardLayer.Food ? grassChanges[i] : GrassChange.None;
                if (GrassAt(i, drawnTiers[i]) is { } grass) { AddGrass(i, grass, change == GrassChange.None ? 0 : 1); GrassInstanceCount++; }
                // The tufts that a body comes to stand on sink while it arrives.
                if (change == GrassChange.Covered && OpenGrass(i) is { } sinking) AddGrass(i, sinking, -1);
            }
        }
        foreach (var (shape, batch) in batches)
        {
            batch.Node.Visible = batch.Count > 0;
            batch.Instances.VisibleInstanceCount = batch.Count;
            if (batch.Count == 0) continue;
            RenderingServer.MultimeshSetBuffer(batch.Instances.GetRid(), batch.Buffer);
            SubmittedTriangleCount += (long)shape.TriangleCount * batch.Count; DrawnBatchCount++;
        }
        LastUploadMilliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        UploadCount++; TotalUploadMilliseconds += LastUploadMilliseconds;
    }

    private void UploadGround(ViewFrame shown, bool travelling)
    {
        var pixels = new byte[shown.Width * shown.Height * 4];
        for (int i = 0; i < shown.Cells.Count; i++)
        {
            Color color = layer == BoardLayer.Organisms ? BoardView3D.OrganismsGroundColor : FoodColor(shown.Cells[i]);
            pixels[i * 4] = (byte)color.R8; pixels[i * 4 + 1] = (byte)color.G8; pixels[i * 4 + 2] = (byte)color.B8;
        }
        MarkContacts(pixels, travelling);
        groundMaterial!.SetShaderParameter("soil", layer == BoardLayer.Organisms || detail == Full3DDetail.Low ? 0 : .06f);
        using var image = Image.CreateFromData(shown.Width, shown.Height, false, Image.Format.Rgba8, pixels);
        if (groundTexture == null || groundTexture.GetWidth() != shown.Width || groundTexture.GetHeight() != shown.Height)
        {
            groundTexture?.Dispose(); groundTexture = ImageTexture.CreateFromImage(image);
            foreach (ShaderMaterial material in new[] { groundMaterial!, grassMaterial! })
            { material.SetShaderParameter("cells", groundTexture); material.SetShaderParameter("board", new Vector2(shown.Width, shown.Height)); }
            ground!.Position = new Vector3(shown.Width / 2f, 0, shown.Height / 2f);
            ground.Scale = new Vector3(shown.Width, 1, shown.Height);
            // Moves are normally passed on earlier in the frame than this.
            ground.ForceUpdateTransform();
        }
        else groundTexture.Update(image);
    }

    private void AddOrganism(ViewCell cell, byte tier, Motion motion)
    {
        // The bodies are opaque, so the alpha channel is free to carry what differs between organisms of one colour.
        Color plain = instanceColorOverride is { } chosen ? BoardView3D.Darkened(chosen(cell), cell, highlightedPattern) : BoardView3D.ColonyColor(cell, highlightedPattern);
        Color color = plain with { A = Vary(SeedOf(cell), 5) };
        // A body never acts, so in its row the place of the start tells whether its species is highlighted.
        float marked = BoardPresentation.IsHighlighted(cell.PatternKey, highlightedPattern) ? 1 : 0;
        PlaceOrganism(cell, tier);
        Vector2 way = motion.Grows ? new Vector2(9, 0) : motion.Glide;
        for (int i = 0; i < parts.Count; i++)
            // The shader keeps few digits, so the start is counted from this upload. Part 0 is the body, then come the slots.
            if (motion.Acts && i == motion.Slot + 1) AddInstance(parts[i], color, way, (float)(motion.Start - uploadedAt), PackAction(motion));
            else AddInstance(parts[i], color, way, i == 0 ? marked : 0, 0);
        OrganismInstanceCount++;
        if (tier == 1) LowBodyCount++; else if (tier == 2) MiddleBodyCount++; else NearBodyCount++;
        OrganInstanceCount += parts.Count - 1;
    }

    private void AddInstance(Part part, Color color, Vector2 way, float start, float action)
    {
        if (!batches.TryGetValue(part.Shape, out Batch? batch))
        {
            var instances = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, UseCustomData = true, Mesh = part.Shape.CreateMesh() };
            batch = new Batch { Instances = instances, Node = new MultiMeshInstance3D { Multimesh = instances, MaterialOverride = part.Shape.IsGrass ? grassMaterial : part.Shape.Peaks == null ? bodyMaterial : organMaterial,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off } };
            if (part.Shape.IsGrass) batch.Node.SetMeta("grass", true);
            world!.AddChild(batch.Node); batches.Add(part.Shape, batch); SetBounds(batch);
        }
        if ((batch.Count + 1) * Stride > batch.Buffer.Length)
        {
            int capacity = Math.Max(32, batch.Count * 2);
            System.Array.Resize(ref batch.Buffer, capacity * Stride);
            batch.Instances.InstanceCount = capacity;
        }
        Span<float> row = batch.Buffer.AsSpan(batch.Count++ * Stride, Stride);
        Basis basis = part.Transform.Basis; Vector3 origin = part.Transform.Origin;
        row[0] = basis.X.X; row[1] = basis.Y.X; row[2] = basis.Z.X; row[3] = origin.X;
        row[4] = basis.X.Y; row[5] = basis.Y.Y; row[6] = basis.Z.Y; row[7] = origin.Y;
        row[8] = basis.X.Z; row[9] = basis.Y.Z; row[10] = basis.Z.Z; row[11] = origin.Z;
        row[12] = color.R; row[13] = color.G; row[14] = color.B; row[15] = color.A;
        row[16] = way.X; row[17] = way.Y; row[18] = start; row[19] = action;
    }

    /// <summary>Every batch may hold organisms anywhere on the board, so its bounds are the whole board.</summary>
    private void SetBounds(Batch batch) =>
        batch.Instances.CustomAabb = new Aabb(new Vector3(-2, -.1f, -2), new Vector3(frame!.Width + 4, GrownHeight + .2f, frame.Height + 4));

    /// <summary>Stable decoration derived from the organism's own seed; it never draws simulation randomness.</summary>
    private static float Vary(uint seed, uint salt)
    {
        uint value = (seed + 1) * 2654435761 ^ salt * 1597334677;
        value ^= value >> 15; value *= 2246822519; value ^= value >> 13; value *= 3266489917; value ^= value >> 16;
        return (value & 0xFFFFFF) / (float)0x1000000;
    }

    /// <summary>The shape of an organism and its quarter turns.</summary>
    private static (int Variant, int Turn) Build(uint seed) => ((int)(Vary(seed, 1) * Full3DShapes.Variants), (int)(Vary(seed, 2) * 4));

    private static uint SeedOf(ViewCell cell) => (uint)MathF.Round(BoardView3D.ColonySeed(cell) * 65535);

    /// <summary>The action type in one DNA slot, from the colour code packed by the view collector.</summary>
    internal static int SlotType(int colorArgb, int slot) => ((colorArgb & 0xFFFFFF) >> ((7 - slot) * 3)) & 7;

    private int NeighbourMask(int x, int y)
    {
        int width = frame!.Width, index = y * width + x, mask = 0;
        if (y > 0 && occupied[index - width]) mask |= Full3DShapes.North;
        if (x < width - 1 && occupied[index + 1]) mask |= Full3DShapes.East;
        if (y < frame.Height - 1 && occupied[index + width]) mask |= Full3DShapes.South;
        if (x > 0 && occupied[index - 1]) mask |= Full3DShapes.West;
        return mask;
    }

    /// <summary>Farthest that an organ stands from the centre of its cell.</summary>
    internal const float OrganReach = .31f;
    /// <summary>Largest size of the organ of slot 1, and of the other seven.</summary>
    internal const float CentralOrganScale = 1.25f, OrganScale = .81f;

    /// <summary>Fills <see cref="parts"/> with the body first and then its organs.</summary>
    private void PlaceOrganism(ViewCell cell, byte tier)
    {
        parts.Clear();
        uint seed = SeedOf(cell);
        var (variant, turn) = Build(seed);
        // A quarter turn moves local east to world north, so rotate the neighbour bits the other way.
        int mask = NeighbourMask(cell.X, cell.Y); mask = (mask << turn | mask >> (4 - turn)) & 15;
        float cos = turn == 0 ? 1 : turn == 2 ? -1 : 0, sin = turn == 1 ? 1 : turn == 3 ? -1 : 0;
        float thickness = .92f + .14f * Vary(seed, 3);
        var center = new Vector3(cell.X + .5f, 0, cell.Y + .5f);
        Full3DShapes shapes = Full3DShapes.Shared;
        Full3DShapes.Shape body = tier == 1 ? shapes.Low(variant, mask) : tier == 2 ? shapes.Middle(variant, mask) : shapes.Near(variant, mask);
        parts.Add(new Part(body, new Transform3D(new Basis(new Vector3(cos, 0, -sin), new Vector3(0, thickness, 0), new Vector3(sin, 0, cos)), center)));
        if (tier < 3) return;
        float start = Vary(seed, 4) * Mathf.Tau;
        Vector2 local = shapes.Crown(variant), crown = new(local.X * cos + local.Y * sin, local.Y * cos - local.X * sin);
        for (int slot = 0; slot < 8; slot++)
        {
            // Slot 1 of the DNA stands tallest in the middle of the crown; the other seven surround it in order.
            float angle = start + (slot + (Vary(seed, 10 + (uint)slot) - .5f) * .45f) * Mathf.Tau / 7;
            float distance = slot == 0 ? .03f : .185f + .055f * Vary(seed, 20 + (uint)slot);
            float scale = slot == 0 ? CentralOrganScale * (.80f + .20f * Vary(seed, 30)) : OrganScale * (.74f + .26f * Vary(seed, 30 + (uint)slot));
            float x = MathF.Cos(angle), z = MathF.Sin(angle);
            // A crown near the edge of a lone mat keeps its outer organs on the film.
            var (offsetX, offsetZ) = (crown + new Vector2(x, z) * distance).LimitLength(OrganReach);
            float height = shapes.MatHeight(variant, mask, offsetX * cos - offsetZ * sin, offsetX * sin + offsetZ * cos);
            var basis = new Basis(new Vector3(x, 0, z) * scale, Vector3.Up * scale, new Vector3(-z, 0, x) * scale);
            parts.Add(new Part(shapes.Organ(SlotType(cell.ColorArgb, slot)), new Transform3D(basis,
                center + new Vector3(offsetX, MathF.Max(.012f, height * thickness - .008f), offsetZ))));
        }
    }

    private bool HasGrass => layer != BoardLayer.Organisms && detail == Full3DDetail.Normal;

    /// <summary>
    /// The grass of a cell in the frame that this camera draws, or null. It stands only where near bodies are drawn, rises out of
    /// the ground between 32 and 44 pixels per cell, and depends on nothing but the food, the place and who occupies it.
    /// </summary>
    private Part? GrassAt(int index, byte tier)
    {
        if (!occupied[index] || layer == BoardLayer.Food) return OpenGrass(index);
        ViewCell cell = frame!.Cells[index];
        return cell.Food <= 0 || !HasGrass || tier != 3 ? null : Planted(cell, Full3DShapes.Shared.GrassAround(cell.Food, NeighbourMask(cell.X, cell.Y)), 0);
    }

    /// <summary>The tufts of a cell on which nothing stands.</summary>
    private Part? OpenGrass(int index)
    {
        ViewCell cell = frame!.Cells[index];
        return cell.Food <= 0 || !HasGrass || !OpenCellIsNear(cell.X, cell.Y) ? null :
            Planted(cell, Full3DShapes.Shared.Grass(cell.Food, (int)(Vary((uint)index, 40) * Full3DShapes.GrassVariants)), (int)(Vary((uint)index, 41) * 4));
    }

    private Part? Planted(ViewCell cell, Full3DShapes.Shape? shape, int turn)
    {
        var center = new Vector3(cell.X + .5f, 0, cell.Y + .5f); float height = Mathf.SmoothStep(NearPixels, NearPixels + 12, CellPixelsAt(center));
        if (shape == null || height < .02f) return null;
        float cos = turn == 0 ? 1 : turn == 2 ? -1 : 0, sin = turn == 1 ? 1 : turn == 3 ? -1 : 0;
        return new Part(shape, new Transform3D(new Basis(new Vector3(cos, 0, -sin), new Vector3(0, height, 0), new Vector3(sin, 0, cos)), center));
    }

    /// <param name="way">1 rises while something travels, -1 sinks, 0 stands still.</param>
    private void AddGrass(int index, Part grass, float way) =>
        AddInstance(grass, FoodColor(frame!.Cells[index]) with { A = grass.Transform.Basis.Y.Y }, new Vector2(way, 0), 0, 0);

    /// <summary>The grass last drawn in a cell, for checks.</summary>
    internal Part? DrawnGrass(int x, int y) => GrassAt(y * frame!.Width + x, (byte)DrawnTier(x, y));

    public override void _GuiInput(InputEvent input)
    {
        if (input is InputEventMouseButton button)
        {
            if (button.Pressed && button.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown)
            { if (button.Pressed) ZoomAt(button.ButtonIndex == MouseButton.WheelUp ? 1.2f : 1 / 1.2f, button.Position); AcceptEvent(); }
            else if (button.ButtonIndex is MouseButton.Right or MouseButton.Middle)
            {
                dragAnchor = button.Pressed ? GroundAt(button.Position) : null; dragging = button.Pressed;
                if (dragging) GrabFocus();
                MouseDefaultCursorShape = dragging ? CursorShape.Move : CursorShape.Drag; AcceptEvent();
            }
            else if (button.Pressed && button.ButtonIndex == MouseButton.Left)
            { GrabFocus(); if (CellAt(button.Position) is { } cell) CellPicked?.Invoke(cell.X, cell.Y); AcceptEvent(); }
        }
        else if (input is InputEventMouseMotion motion && dragging) { DragTo(motion.Position); AcceptEvent(); }
    }

    public override void _Process(double delta)
    {

        if (dragging && !Input.IsMouseButtonPressed(MouseButton.Right) && !Input.IsMouseButtonPressed(MouseButton.Middle))
        { dragging = false; dragAnchor = null; MouseDefaultCursorShape = CursorShape.Drag; }
        // Without a window nothing is ever drawn, so headless checks upload once per processed frame instead.
        if (headless) UploadChanges();
    }
    private static readonly bool headless = DisplayServer.GetName() == "headless";

    public override void _Draw() => DrawRect(new Rect2(Vector2.Zero, Size), new Color("11191d"));

    public override void _ExitTree()
    {
        RenderingServer.FramePreDraw -= UploadChanges;
        foreach (Batch batch in batches.Values)
        {
            batch.Node.Multimesh = null; batch.Instances.Mesh?.Dispose(); batch.Instances.Dispose();
        }
        batches.Clear();
        groundTexture?.Dispose(); grainTexture?.Dispose(); matShadeTexture?.Dispose(); foreach (ShaderMaterial material in materials) { material.Shader?.Dispose(); material.Dispose(); }
        camera?.Environment?.Dispose();
    }
}
