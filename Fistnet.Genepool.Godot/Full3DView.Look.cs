using Fistnet.Genepool.Control;
using Fistnet.Genepool.Control.Presentation;
using Godot;
using BoardLayer = Fistnet.Genepool.Control.Presentation.BoardLayer;

namespace Fistnet.Genepool.GodotViewer;

/// <summary>
/// Soil, contact shade and tissue surface. All of it only multiplies the food and species colours, so no hue ever shifts;
/// the neutral exceptions are the acting organ, a faint sheen on raised strands and the white ring of a highlighted species. Everything fades out towards
/// 12 pixels per cell, where the board shows plain colours.
/// </summary>
public partial class Full3DView
{
    /// <summary>
    /// What the ground shader reads from the alpha channel of a cell: one of these, plus four times the variant, plus the turn
    /// of the body, which tell the outline of its mat. A travelling body takes its shade along. An organism of the highlighted
    /// species adds the one value between them that is still free.
    /// </summary>
    private const byte FreeCell = 0, LeavingCell = 64, ArrivingCell = 128, OccupiedCell = 192, HighlightedCell = 32;
    private ImageTexture? grainTexture, matShadeTexture;

    /// <summary>Marks where organisms touch the ground. The Food layer draws none, so nothing shades it.</summary>
    private void MarkContacts(byte[] pixels, bool travelling)
    {
        if (layer == BoardLayer.Food) return;
        for (int i = 0; i < occupied.Length; i++)
            if (occupied[i]) pixels[i * 4 + 3] = (byte)((travelling && (motions[i].Grows || motions[i].Glide != default) ? ArrivingCell : OccupiedCell) + ShapeOf(i) +
                (BoardPresentation.IsHighlighted(frame!.Cells[i].PatternKey, highlightedPattern) ? HighlightedCell : 0));
        for (int i = 0; travelling && i < occupied.Length; i++)
        {
            if (!occupied[i] || motions[i].Glide == default) continue;
            int source = i + (int)motions[i].Glide.Y * frame!.Width + (int)motions[i].Glide.X;
            if (pixels[source * 4 + 3] == FreeCell) pixels[source * 4 + 3] = (byte)(LeavingCell + ShapeOf(i));
        }
        int ShapeOf(int index)
        {
            ViewCell cell = frame!.Cells[index];
            if (outlineOwners[index] == cell.OrganismId!.Value) return outlines[index];
            var (variant, turn) = Build(SeedOf(cell)); outlineOwners[index] = cell.OrganismId.Value;
            return outlines[index] = (byte)(variant * 4 + turn);
        }
    }

    /// <summary>The shade maps of all lone mats, side by side.</summary>
    private static ImageTexture CreateMatShades()
    {
        const int side = Full3DShapes.ShadeSide, width = side * Full3DShapes.Variants; var pixels = new byte[width * side];
        for (int variant = 0; variant < Full3DShapes.Variants; variant++)
            for (int i = 0; i < side * side; i++)
                pixels[i / side * width + variant * side + i % side] = (byte)MathF.Round(Full3DShapes.Shared.MatShade(variant)[i] * 255);
        using var image = Image.CreateFromData(width, side, false, Image.Format.R8, pixels);
        return ImageTexture.CreateFromImage(image);
    }
    /// <summary>
    /// A small repeating texture of decoration: two channels that make borders uneven, soil grain, and fibres that run along V.
    /// It has its own fixed random sequence and averages to one half, so its mipmaps fade to no effect at all.
    /// </summary>
    private static ImageTexture CreateGrain()
    {
        const int side = 512; var random = new Random(20261226);
        // Smooth noise on a repeating lattice of columns by rows.
        float[] Noise(int columns, int rows)
        {
            var lattice = new float[columns * rows]; var result = new float[side * side];
            for (int i = 0; i < lattice.Length; i++) lattice[i] = (float)random.NextDouble();
            for (int y = 0; y < side; y++)
            {
                float v = y * rows / (float)side; int top = (int)v, below = (top + 1) % rows; v -= top; v = v * v * (3 - 2 * v);
                for (int x = 0; x < side; x++)
                {
                    float u = x * columns / (float)side; int left = (int)u, right = (left + 1) % columns; u -= left; u = u * u * (3 - 2 * u);
                    result[y * side + x] = Mathf.Lerp(Mathf.Lerp(lattice[top * columns + left], lattice[top * columns + right], u),
                        Mathf.Lerp(lattice[below * columns + left], lattice[below * columns + right], u), v);
                }
            }
            return result;
        }
        float[] Mix(params (float Share, float[] Layer)[] layers)
        {
            var result = new float[side * side];
            foreach (var (share, one) in layers) for (int i = 0; i < result.Length; i++) result[i] += share * one[i];
            float mean = result.Average(), spread = MathF.Sqrt(result.Average(value => (value - mean) * (value - mean)));
            // Two standard deviations fill the range; the mean stays at one half.
            for (int i = 0; i < result.Length; i++) result[i] = Math.Clamp(.5f + (result[i] - mean) / (spread * 4), 0, 1);
            return result;
        }
        float[][] channels =
        {
            Mix((.65f, Noise(14, 14)), (.35f, Noise(34, 34))), Mix((.65f, Noise(14, 14)), (.35f, Noise(34, 34))),
            Mix((.30f, Noise(18, 18)), (.35f, Noise(64, 64)), (.35f, Noise(170, 170))),
            Mix((.45f, Noise(64, 5)), (.35f, Noise(128, 9)), (.20f, Noise(26, 14)))
        };
        var pixels = new byte[side * side * 4];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = (byte)MathF.Round(channels[i % 4][i / 4] * 255);
        using var image = Image.CreateFromData(side, side, false, Image.Format.Rgba8, pixels); image.GenerateMipmaps();
        return ImageTexture.CreateFromImage(image);
    }

    /// <summary>Width of a cell in pixels at a view depth, and how much detail that size carries: none at 12, all at 20.</summary>
    private const string DetailCode = """
        float cell_pixels(mat4 projection, float height, float depth) { return abs(projection[1][1]) * height * 0.5 / max(depth, 0.01); }
        float detail_at(float pixels) { return smoothstep(12.0, 20.0, pixels); }

        """;

    /// <summary>
    /// The white ring with dark edges in the cell of a highlighted organism. Its body and the ground both draw it at the same distance
    /// from the middle of the cell, so it is closed whether the mat stands alone or is joined to neighbours. From far away the white
    /// fills the cell around the body, and the edges are left out.
    /// </summary>
    private const string HighlightCode = """
        // Returns how much of the ring lies here: x white, y white and dark edges together.
        vec2 highlight_ring(vec2 offset, float pixels, float detail) {
            float around = length(offset), soft = max(0.012, 0.5 / pixels), edge = 0.035;
            float inner = mix(0.30, 0.36, detail), outer = mix(0.80, 0.465, detail);
            float white = smoothstep(inner - soft, inner + soft, around) * (1.0 - smoothstep(outer - soft, outer + soft, around));
            float both = smoothstep(inner - edge - soft, inner - edge + soft, around) * (1.0 - smoothstep(outer + edge - soft, outer + edge + soft, around));
            return vec2(white, both * detail);
        }
        vec3 with_ring(vec3 color, vec2 ring) { return mix(mix(color, vec3(0.04), ring.y), vec3(1.0), ring.x); }

        """;

    /// <summary>
    /// How much of the ground at a place lies in the shade of tissue. It follows the same rule as the film: the outline of
    /// its own mat when alone, joined between side neighbours, closed in a full block.
    /// </summary>
    private const string ContactCode = """
        uniform float travel_left = 0.0;
        uniform sampler2D mats : filter_linear, repeat_disable;
        // How much stands in a cell: free, leaving, arriving or occupied. The offset is that of the place from the cell centre.
        float stands(vec2 index, vec2 offset, inout float alone) {
            if (index.x < 0.0 || index.y < 0.0 || index.x >= board.x || index.y >= board.y) { return 0.0; }
            int mark = int(cell_at(index).a * 255.0 + 0.5), turn = mark & 3, state = mark >> 6;
            if (state == 0) { return 0.0; }
            float share = state == 3 ? 1.0 : state == 2 ? 1.0 - travel_left : travel_left;
            offset = (turn == 0 ? offset : turn == 1 ? vec2(-offset.y, offset.x) : turn == 2 ? -offset : vec2(offset.y, -offset.x)) / 1.4 + 0.5;
            if (min(offset.x, offset.y) > 0.02 && max(offset.x, offset.y) < 0.98) {
                alone = max(alone, share * textureLod(mats, vec2((float((mark >> 2) & 7) + offset.x) / 8.0, offset.y), 0.0).r);
            }
            return share;
        }
        float touch(float distance, float edge) { return 1.0 - smoothstep(edge, edge + 0.19, distance); }
        float contact(vec2 place, float uneven) {
            vec2 home = floor(place), offset = place - home - 0.5, side = vec2(offset.x < 0.0 ? -1.0 : 1.0, offset.y < 0.0 ? -1.0 : 1.0);
            vec2 beside = vec2(side.x, 0.0), before = vec2(0.0, side.y); float shade = 0.0, edge = 0.31 + uneven;
            float a = stands(home, offset, shade), b = stands(home + beside, offset - beside, shade);
            float c = stands(home + before, offset - before, shade), d = stands(home + side, offset - side, shade);
            offset = abs(offset);
            shade = max(shade, max(min(a, b) * touch(offset.y, edge), min(a, c) * touch(offset.x, edge)));
            shade = max(shade, max(min(b, d) * touch(1.0 - offset.x, edge), min(c, d) * touch(1.0 - offset.y, edge)));
            return max(shade, min(min(a, b), min(c, d)));
        }

        """;
    /// <summary>
    /// Food colours that meet in an uneven border, fine soil, and the shade of whatever stands on the ground.
    /// The shade follows the same rule as the film: round when alone, joined between side neighbours, closed in a full block.
    /// </summary>
    private const string GroundShader = """
        shader_type spatial;
        render_mode unshaded, cull_disabled;
        uniform sampler2D cells : filter_nearest, repeat_disable;
        uniform sampler2D grain : filter_linear_mipmap, repeat_enable;
        uniform vec2 board = vec2(100.0);
        uniform float soil = 0.06;

        """ + DetailCode + """
        vec4 cell_at(vec2 index) { return texelFetch(cells, ivec2(clamp(index, vec2(0.0), board - 1.0)), 0); }
        """ + ContactCode + HighlightCode + """
        void fragment() {
            vec2 place = UV * board;
            float pixels = cell_pixels(PROJECTION_MATRIX, VIEWPORT_SIZE.y, -VERTEX.z), detail = detail_at(pixels);
            vec2 uneven = texture(grain, place * 0.25).rg - 0.5;

            // Borders wander in waves of one to two cells with small teeth on them, but never as far as the middle of a cell.
            vec2 away = abs(fract(place) - 0.5), wander = (texture(grain, place * 0.0537).rg - 0.5) * 0.62 + uneven * 0.16;
            vec2 at = place + wander * smoothstep(0.17, 0.37, max(away.x, away.y)) * detail, home = floor(at), offset = at - home - 0.5;
            vec2 side = vec2(offset.x < 0.0 ? -1.0 : 1.0, offset.y < 0.0 ? -1.0 : 1.0);
            float width = max(0.125 * detail, min(0.4, 0.5 / pixels));
            vec2 over = smoothstep(vec2(0.5 - width), vec2(0.5 + width), abs(offset));
            vec3 color = mix(mix(cell_at(home).rgb, cell_at(home + vec2(side.x, 0.0)).rgb, over.x),
                mix(cell_at(home + vec2(0.0, side.y)).rgb, cell_at(home + side).rgb, over.x), over.y);
            // A second, turned sample hides the repetition.
            float fine = texture(grain, place * 0.25).b * 0.6 + texture(grain, mat2(vec2(0.31, 0.22), vec2(-0.22, 0.31)) * place).b * 0.4;
            color *= 1.0 + (fine * 2.0 - 1.0) * soil * detail;

            if (detail > 0.0) {
                float shade = contact(place, uneven.x * 0.10);
                color *= 1.0 - 0.45 * shade * detail;
            }
            int here = int(cell_at(floor(place)).a * 255.0 + 0.5);
            if ((here & 32) != 0) {
                // The ring on the ground waits for a travelling body, which brings its own.
                color = with_ring(color, highlight_ring(fract(place) - 0.5, pixels, detail) * ((here >> 6) == 3 ? 1.0 : 1.0 - travel_left));
            }
            ALBEDO = color;
        }
        """;

    /// <summary>
    /// Blades have the colour of their cell's food, a little darker at the root and lighter at the tip, and lie in the same shade
    /// as the ground they stand on. COLOR.a is how far they have risen; flat ones have the colour of the ground.
    /// INSTANCE_CUSTOM.x is 1 where they rise and -1 where they sink while a body travels.
    /// </summary>
    private const string GrassShader = """
        shader_type spatial;
        render_mode unshaded, cull_disabled;
        uniform sampler2D cells : filter_nearest, repeat_disable;
        uniform vec2 board = vec2(100.0);
        varying float light;
        vec4 cell_at(vec2 index) { return texelFetch(cells, ivec2(clamp(index, vec2(0.0), board - 1.0)), 0); }
        """ + ContactCode + """
        void vertex() {
            float risen = INSTANCE_CUSTOM.x == 0.0 ? 1.0 : INSTANCE_CUSTOM.x > 0.0 ? 1.0 - travel_left : travel_left;
            VERTEX.y *= VERTEX.y > 0.0 ? risen : 1.0;
            // What has sunk completely must not lie on the ground.
            if (risen <= 0.0) { VERTEX = vec3(0.0); }
            vec3 place = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
            light = mix(1.0, UV.x, COLOR.a * risen) * (1.0 - 0.45 * contact(place.xz, 0.0));
        }
        void fragment() { ALBEDO = COLOR.rgb * light; }
        """;

    /// <summary>
    /// The surface of bodies and organs. UV is the baked shade and how much of a strand this is; UV2 is the place on the film,
    /// counted from the crown. COLOR.a varies brightness between organisms and turns their fibres.
    /// The ring of a highlighted species is drawn where marked is 1, by the place within the cell.
    /// </summary>
    private const string SurfaceCode = """
        uniform sampler2D grain : filter_linear_mipmap, repeat_enable;
        uniform bool surface = true;
        varying vec2 spread;
        varying flat float seed;
        varying float excited;
        varying flat float marked;
        varying vec2 in_cell;

        """ + DetailCode + HighlightCode + """
        void fragment() {
            float pixels = cell_pixels(PROJECTION_MATRIX, VIEWPORT_SIZE.y, -VERTEX.z), detail = detail_at(pixels);
            float shade = 1.0;
            if (detail > 0.0) {
                float around = length(spread), relief = 0.0, fibre = 0.5;
                if (surface && around > 0.001) {
                    // Fibres run outward from the crown. The gradients are written out, because the angle jumps once around.
                    vec2 place = vec2(atan(spread.y, spread.x) / TAU * 2.0 + seed * 7.0, around * 0.9 + seed * 3.0);
                    vec2 right = dFdx(spread), down = dFdy(spread); float turn = 2.0 / (TAU * around * around);
                    vec2 right_by = vec2((spread.x * right.y - spread.y * right.x) * turn, dot(spread, right) / around * 0.9);
                    vec2 down_by = vec2((spread.x * down.y - spread.y * down.x) * turn, dot(spread, down) / around * 0.9);
                    float one = textureGrad(grain, place + vec2(0.004, 0.0), right_by, down_by).a, other = textureGrad(grain, place - vec2(0.004, 0.0), right_by, down_by).a;
                    fibre = (one + other) * 0.5;
                    // The light falls across the fibres, so each has a bright and a dark side.
                    relief = (other - one) * dot(vec2(-spread.y, spread.x) / around, vec2(-0.84, 0.54));
                }
                float film = 1.0 - UV.y;
                // The film never gets brighter than the strands on it.
                shade = min(UV.x * (1.0 + film * ((fibre - 0.5) * 0.34 + relief * 0.55)), 1.0 - 0.06 * film) * (1.0 + (seed - 0.5) * 0.12);
                shade = mix(1.0, shade, detail);
            }
            // Where the detail ends, bodies are lit like the flat ones beyond.
            NORMAL = normalize(mix((VIEW_MATRIX * vec4(0.0, 1.0, 0.0, 0.0)).xyz, NORMAL, detail));
            // An acting organ turns towards white or black, whichever is farther from its body, and most in mid-bright colours,
            // where both are near. Meanwhile it loses its own shade, or white would look grey.
            float light = dot(COLOR.rgb, vec3(0.299, 0.587, 0.114)), pale = step(0.53, light);
            float turned = clamp(0.44 / max(light, 1.0 - light), 0.55, 0.88) * excited;
            ALBEDO = mix(COLOR.rgb * mix(shade, 1.0, excited), vec3(1.0 - pale), turned);
            NORMAL = normalize(mix(NORMAL, (VIEW_MATRIX * vec4(-0.46, 0.84, 0.29, 0.0)).xyz, 0.6 * excited * (1.0 - pale)));
            float up = max(0.0, dot(NORMAL, (VIEW_MATRIX * vec4(-0.46, 0.84, 0.29, 0.0)).xyz));
            // Shading cannot show the form of a black body, so dark ones get a faint neutral sheen. Bright colours stay pure.
            float dark = 1.0 - smoothstep(0.12, 0.45, max(COLOR.r, max(COLOR.g, COLOR.b)));
            EMISSION = vec3(min(0.075, 0.16 * UV.y * smoothstep(0.35, 0.95, up)) * dark * detail);
            if (marked > 0.5) {
                vec2 ring = highlight_ring(in_cell, pixels, detail);
                ALBEDO = with_ring(ALBEDO, ring); EMISSION += vec3(0.3 * ring.x);
            }
            ROUGHNESS = 1.0;
        }

        """;
}
