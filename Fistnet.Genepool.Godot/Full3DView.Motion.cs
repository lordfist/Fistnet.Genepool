using System.Diagnostics;
using Fistnet.Genepool.Control;
using Fistnet.Genepool.Control.Presentation;
using Godot;

namespace Fistnet.Genepool.GodotViewer;

/// <summary>
/// Movement of the displayed season's recorded outcomes. It is drawn by the vertex shaders alone: the normal upload
/// carries what every organism does, and while something moves only two shader values change per drawn frame.
/// Picking never sees it: a click always tests the resting shapes at the organism's own cell.
/// </summary>
public partial class Full3DView
{
    /// <summary>Length of one organ movement, and the longest glide or growth.</summary>
    internal const double OrganSeconds = .4, TravelSeconds = .25;
    /// <summary>A glide may use this much of the time between seasons, so it ends before the next one is expected.</summary>
    private const double TravelShare = .8;
    /// <summary>An action without a recorded effect moves its organ this much.</summary>
    internal const float WeakStrength = 1 / 3f;
    /// <summary>Farthest and highest that a moving organ gets, measured from its organism's cell centre and the ground.</summary>
    internal const float MovingReach = 1.30f, MovingHeight = .78f;
    /// <summary>Where cells are smaller than this many pixels an acting organ also grows, and then needs more room.</summary>
    internal const float GrowingPixels = 80, OrganGrowth = .35f, GrownReach = 1.60f, GrownHeight = 1f;

    /// <summary>What one organism does in the displayed season. The default value does nothing.</summary>
    internal readonly record struct Motion
    {
        /// <summary>From the present cell back to the recorded source, in cells.</summary>
        internal Vector2 Glide { get; init; }
        internal bool Grows { get; init; }
        internal bool Acts { get; init; }
        internal int Slot { get; init; }
        internal int Type { get; init; }
        /// <summary>Unit direction to the recorded target on the ground, or zero for the organism's own cell.</summary>
        internal Vector2 Toward { get; init; }
        internal float Strength { get; init; }
        internal double Start { get; init; }
    }

    /// <summary>Seconds on the view's own clock. Checks replace it to look at an exact moment.</summary>
    internal Func<double> MotionClock { get; set; } = () => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
    private Motion[] motions = System.Array.Empty<Motion>();
    /// <summary>What a glide or birth does to the grass of a cell: a body comes to stand on it, or leaves it free.</summary>
    private enum GrassChange : byte { None, Covered, Uncovered }
    private GrassChange[] grassChanges = System.Array.Empty<GrassChange>();
    private bool showMarkers = true, motionSettled = true;
    private int playedSeason;
    private double seasonShownAt, runningInterval, travelStart, travelLength, motionEnd = double.NegativeInfinity, uploadedAt;

    /// <summary>The Actions switch: marks, organ movements, glide and growth together.</summary>
    public bool ShowMarkers
    {
        get => showMarkers;
        set { if (showMarkers == value) return; showMarkers = value; if (!value) Rest(); overlay?.QueueRedraw(); }
    }
    /// <summary>True while anything on the board is still moving.</summary>
    public bool IsMoving => MotionClock() < motionEnd;
    internal double TravelLength => travelLength;
    /// <summary>When the displayed season's movements began, on the view's own clock.</summary>
    internal double TravelStart => travelStart;
    /// <summary>What still moves in a cell at this moment.</summary>
    internal Motion MotionAt(int x, int y)
    {
        if (frame == null || motions.Length == 0) return default;
        double time = MotionClock(); Motion motion = motions[y * frame.Width + x];
        if (time >= travelStart + travelLength) motion = motion with { Glide = default, Grows = false };
        return motion.Acts && time >= motion.Start + OrganSeconds ? new Motion { Glide = motion.Glide, Grows = motion.Grows } : motion;
    }

    /// <summary>Everything stands still at once: another world, another view, or movement switched off.</summary>
    private void Rest()
    {
        System.Array.Clear(motions); motionEnd = double.NegativeInfinity;
        Invalidate();
    }

    /// <summary>Starts what the new season recorded. Each season of a run gets here once, so nothing can play twice.</summary>
    private void StartMotions(ViewFrame before, ViewFrame now)
    {
        double time = MotionClock();
        // A running world shows its seasons at uneven intervals, so the shorter of the last two is the safer guess for the next one.
        double interval = time - seasonShownAt, expected = interval;
        if (now.IsRunning) { if (runningInterval > 0) expected = Math.Min(interval, runningInterval); runningInterval = interval; }
        travelStart = time; travelLength = Math.Min(TravelSeconds, TravelShare * expected);
        seasonShownAt = time; playedSeason = now.Season; motionEnd = double.NegativeInfinity;
        System.Array.Clear(grassChanges);
        if (!showMarkers) return;
        void Cover(int cell) { if (!before.Cells[cell].OrganismId.HasValue) grassChanges[cell] = GrassChange.Covered; }
        // An organ movement goes on only in the same organism, in the same cell, in a slot that still has the same type.
        for (int i = 0; i < motions.Length; i++)
        {
            Motion running = motions[i];
            bool goesOn = running.Acts && time < running.Start + OrganSeconds && before.Cells[i].OrganismId == now.Cells[i].OrganismId &&
                SlotType(now.Cells[i].ColorArgb, running.Slot) == running.Type;
            motions[i] = goesOn ? running with { Glide = default, Grows = false } : default;
            if (goesOn) motionEnd = Math.Max(motionEnd, running.Start + OrganSeconds);
        }
        foreach (ViewObservedAction observation in now.SeasonActions)
        {
            ViewAction action = observation.Action;
            if (action.Season != now.Season) continue;
            if (action.BirthPlaced && action.BirthOrganismId > 0 && CellOf(now, action.BirthX, action.BirthY, action.BirthOrganismId) is { } child)
            { motions[child] = motions[child] with { Grows = true }; Cover(child); motionEnd = Math.Max(motionEnd, travelStart + travelLength); }
            // The actor acted once, so it is alive at this place or nowhere.
            int? actor = action.Moved ? CellOf(now, action.DestinationX, action.DestinationY, observation.OrganismId) :
                CellOf(now, action.SourceX, action.SourceY, observation.OrganismId);
            if (actor is not { } index) continue;
            var source = new Vector2(action.SourceX, action.SourceY);
            if (action.Moved)
            {
                if (!BoardPresentation.ContainsCell(action.SourceX, action.SourceY, now.Width, now.Height)) continue;
                motions[index] = new Motion { Glide = source - new Vector2(action.DestinationX, action.DestinationY) };
                motionEnd = Math.Max(motionEnd, travelStart + travelLength); Cover(index);
                if (action.SourceY * now.Width + action.SourceX is var left && !occupied[left]) grassChanges[left] = GrassChange.Uncovered;
                continue;
            }
            int type = ActionType(action.Action);
            if (type < 0 || action.Slot is < 0 or > 7 || SlotType(now.Cells[index].ColorArgb, action.Slot) != type || motions[index].Acts) continue;
            bool aimed = BoardPresentation.ContainsCell(action.TargetX, action.TargetY, now.Width, now.Height);
            motions[index] = motions[index] with
            {
                Acts = true, Slot = action.Slot, Type = type, Start = time, Strength = HasEffect(type, action) ? 1 : WeakStrength,
                Toward = aimed ? (new Vector2(action.TargetX, action.TargetY) - source).Normalized() : default
            };
            motionEnd = Math.Max(motionEnd, time + OrganSeconds);
        }
    }

    private static int? CellOf(ViewFrame shown, int x, int y, long organism) =>
        BoardPresentation.ContainsCell(x, y, shown.Width, shown.Height) && shown.Cells[y * shown.Width + x].OrganismId == organism ? y * shown.Width + x : null;

    /// <summary>The DNA type behind a recorded action name, or -1 for a wait. The names come from the view collector.</summary>
    internal static int ActionType(string name) => (name.IndexOf(' ') is > 0 and var end ? name.AsSpan(0, end) : name.AsSpan()) switch
    {
        "Eat" => 0, "Move" => 1, "Gather" => 2, "Attack" => 3, "Reproduce" => 4, "Mutate" => 5, "Heal" => 6, "Infect" => 7, _ => -1
    };

    /// <summary>Whether the season recorded the result that this action exists for. Choosing it proves nothing.</summary>
    private static bool HasEffect(int type, ViewAction action) => type switch
    {
        0 => action.FoodSpent > 0, 1 => action.Moved, 2 => action.FoodGathered > 0, 3 => action.Damage > 0,
        4 => action.BirthPlaced, 6 => action.Healing > 0, _ => action.Mutations > 0
    };

    /// <summary>One value for the shader: the kind of movement times eight, plus the angle to the target.</summary>
    private static float PackAction(Motion motion)
    {
        int kind = (motion.Strength < 1 ? 2 : 1) + (motion.Toward == Vector2.Zero ? 2 : 0);
        float angle = MathF.Atan2(motion.Toward.Y, motion.Toward.X);
        return kind * 8 + (angle < 0 ? angle + Mathf.Tau : angle);
    }

    /// <summary>The share of a glide or growth that is still to come: quick at first, then settling.</summary>
    private float TravelLeft(double time)
    {
        if (time >= travelStart + travelLength) return 0;
        float left = 1 - (float)((time - travelStart) / travelLength);
        return left * left;
    }

    /// <summary>Moves everything to this moment. This is all that a running movement costs the processor.</summary>
    private void ShowMotions(double time, bool uploaded)
    {
        if (motionSettled && !uploaded) return;
        motionSettled = time >= motionEnd;
        float travelLeft = motionSettled ? 0 : TravelLeft(time), elapsed = motionSettled ? 1000 : (float)(time - uploadedAt);
        foreach (ShaderMaterial material in materials) material.SetShaderParameter("travel_left", travelLeft);
        organMaterial!.SetShaderParameter("elapsed", elapsed);
    }

    /// <summary>
    /// Shared by bodies and organs. INSTANCE_CUSTOM.xy is the way back to the source cell, or x = 9 for a growing child.
    /// A resting vertex is left untouched, so the picture after a movement is exactly the picture without one.
    /// </summary>
    private const string TravelCode = """
        shader_type spatial;
        render_mode cull_disabled, diffuse_lambert, specular_disabled;
        uniform float travel_left = 0.0;
        vec3 travel(vec3 vertex, mat4 model, vec2 way) {
            if (travel_left <= 0.0 || way == vec2(0.0)) { return vertex; }
            vec3 right = model[0].xyz / dot(model[0].xyz, model[0].xyz), back = model[2].xyz / dot(model[2].xyz, model[2].xyz);
            if (way.x > 4.0) {
                // Everything grows out of the middle of the cell. Roots lie within it, so rounding down finds the cell.
                vec3 middle = vec3(floor(model[3].x) + 0.5, 0.0, floor(model[3].z) + 0.5) - model[3].xyz;
                middle = vec3(dot(middle, right), middle.y / model[1].y, dot(middle, back));
                return middle + (vertex - middle) * mix(1.0, 0.12, travel_left);
            }
            vec3 offset = vec3(way.x, 0.0, way.y) * travel_left;
            return vertex + vec3(dot(offset, right), 0.0, dot(offset, back));
        }

        """ + SurfaceCode;

    /// <summary>INSTANCE_CUSTOM.z is 1 for a body of the highlighted species, otherwise 0. Bodies have no action, so w stays 0.</summary>
    private const string BodyShader = TravelCode + """
        void vertex() {
            seed = COLOR.a; excited = 0.0; marked = INSTANCE_CUSTOM.z; in_cell = VERTEX.xz;
            spread = (MODEL_MATRIX * vec4(UV2.x, 0.0, UV2.y, 0.0)).xz;
            VERTEX = travel(VERTEX, MODEL_MATRIX, INSTANCE_CUSTOM.xy);
        }
        """;

    /// <summary>
    /// CUSTOM0 and CUSTOM1 hold the baked pose and normal at the height of the movement, with the tilt and the reach
    /// towards the target in their fourth values. INSTANCE_CUSTOM.zw is the start and the packed kind and angle.
    /// </summary>
    private const string OrganShader = TravelCode + """
        uniform float elapsed = 1000.0;
        void vertex() {
            // Organs stand inside the ring of a highlighted organism, so they never show it.
            seed = COLOR.a; excited = 0.0; spread = vec2(0.0); marked = 0.0; in_cell = vec2(0.0);
            float progress = (elapsed - INSTANCE_CUSTOM.z) / 0.4;
            if (INSTANCE_CUSTOM.w > 4.0 && progress > 0.0 && progress < 1.0) {
                float kind = floor(INSTANCE_CUSTOM.w / 8.0), angle = INSTANCE_CUSTOM.w - kind * 8.0;
                float amount = progress < 0.3 ? smoothstep(0.0, 0.3, progress) : 1.0 - smoothstep(0.3, 1.0, progress);
                if (kind == 2.0 || kind == 4.0) { amount /= 3.0; }
                excited = amount;
                // Small on the screen, an acting organ also grows, so it can be seen among its neighbours.
                float pixels = cell_pixels(PROJECTION_MATRIX, VIEWPORT_SIZE.y, -(MODELVIEW_MATRIX * vec4(0.0, 0.0, 0.0, 1.0)).z);
                VERTEX = mix(VERTEX, CUSTOM0.xyz, amount) * (1.0 + 0.35 * amount * (1.0 - smoothstep(64.0, 80.0, pixels)));
                NORMAL = normalize(mix(NORMAL, CUSTOM1.xyz, amount));
                if (kind < 2.5) {
                    vec3 target = vec3(cos(angle), 0.0, sin(angle));
                    vec3 toward = normalize(vec3(dot(target, MODEL_MATRIX[0].xyz), 0.0, dot(target, MODEL_MATRIX[2].xyz)));
                    float tilt = CUSTOM0.w * amount, less = cos(tilt) - 1.0, over = sin(tilt);
                    float along = dot(VERTEX, toward), facing = dot(NORMAL, toward);
                    VERTEX += toward * (along * less + VERTEX.y * over + CUSTOM1.w * amount) + vec3(0.0, VERTEX.y * less - along * over, 0.0);
                    NORMAL += toward * (facing * less + NORMAL.y * over) + vec3(0.0, NORMAL.y * less - facing * over, 0.0);
                }
            }
            VERTEX = travel(VERTEX, MODEL_MATRIX, INSTANCE_CUSTOM.xy);
        }
        """;
}
