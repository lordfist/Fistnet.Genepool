using Fistnet.Genepool.Control.Presentation;

namespace Fistnet.Genepool.Tests;

// The colours of species as the board shows them. A species is its eight ordered actions, packed into 24 bits. Colours are
// compared here with OKLab distances, where about 0.02 is just visible, and with contrast ratios of their luminance.
// These cases use only what the board offered before species had display colours of their own, so they also run against
// that older code and fail there. IDs and the new type are held by SpeciesDisplayTests.
internal static class PaletteTests
{
    private const double Clear = .1;

    // S-14211425, S-14212424 and S-14212421: three species of one real world that looked alike (#311315, #311514, #311511).
    internal static readonly int[] Lookalikes = { 0x311315, 0x311514, 0x311511 };

    /// <summary>The lookalikes, the eight species of a single action, one beside the last of them, and 500 drawn ones.</summary>
    internal static readonly int[] Samples = Lookalikes.Concat(Enumerable.Range(0, 8).Select(action => action * 0x249249)).Append(0xfffffe).Concat(Drawn(500)).Distinct().ToArray();

    public static IEnumerable<TestCase> Cases()
    {
        yield return new("palette: three species that looked alike have clearly different colours", "palette", ThreeLookalikes);
        yield return new("palette: another action in any one of the eight slots changes the colour clearly", "palette", OneAction);
        yield return new("palette: every species stands out from the empty board and from food", "palette", Visible);
        yield return new("palette: a highlighted species keeps its colour and is far brighter than all others", "palette", Highlight);
        yield return new("palette: a colour depends on the species alone, and only the exact key is highlighted", "palette", Stable);
    }

    private static IEnumerable<int> Drawn(int count)
    {
        var random = new Random(189);
        for (int i = 0; i < count; i++) yield return random.Next(1 << 24);
    }

    /// <summary>The key of a species in a frame, for example "1,4,2,1,1,4,2,5".</summary>
    internal static string Key(int code) => string.Join(",", Enumerable.Range(0, 8).Select(slot => code >> (7 - slot) * 3 & 7));

    private static int Shown(int code) => BoardPresentation.OrganismArgb(code, Key(code), null);
    private static string Hex(int argb) => "#" + argb.ToString("x8");

    #region Measuring colours.

    private static double Linear(int argb, int shift)
    {
        double value = (argb >> shift & 255) / 255.0;
        return value <= .04045 ? value / 12.92 : Math.Pow((value + .055) / 1.055, 2.4);
    }

    private static double Luminance(int argb) => .2126 * Linear(argb, 16) + .7152 * Linear(argb, 8) + .0722 * Linear(argb, 0);

    private static (double L, double A, double B) Lab(int argb)
    {
        double red = Linear(argb, 16), green = Linear(argb, 8), blue = Linear(argb, 0);
        double l = Math.Cbrt(.4122214708 * red + .5363325363 * green + .0514459929 * blue);
        double m = Math.Cbrt(.2119034982 * red + .6806995451 * green + .1073969566 * blue);
        double s = Math.Cbrt(.0883024619 * red + .2817188376 * green + .6299787005 * blue);
        return (.2104542553 * l + .7936177850 * m - .0040720468 * s, 1.9779984951 * l - 2.4285922050 * m + .4505937099 * s, .0259040371 * l + .7827717662 * m - .8086757660 * s);
    }

    private static double Distance(int one, int other)
    {
        var (l1, a1, b1) = Lab(one);
        var (l2, a2, b2) = Lab(other);
        return Math.Sqrt((l1 - l2) * (l1 - l2) + (a1 - a2) * (a1 - a2) + (b1 - b2) * (b1 - b2));
    }

    #endregion Measuring colours.

    private static void ThreeLookalikes()
    {
        Check.Equal((0d, 1d), (Math.Round(Distance(0x123456, 0x123456), 3), Math.Round(Distance(0, 0xffffff), 3)), "The measure itself");
        foreach (var (one, other) in new[] { (0, 1), (0, 2), (1, 2) })
        {
            int first = Shown(Lookalikes[one]), second = Shown(Lookalikes[other]);
            double distance = Distance(first, second);
            Check.True(distance >= Clear, $"{Key(Lookalikes[one])} and {Key(Lookalikes[other])} look alike: {Hex(first)}, {Hex(second)}, distance {distance:0.000}");
        }
    }

    // Each slot by itself: a mapping that hides changes in the last genes must not pass because of the first ones.
    private static void OneAction()
    {
        for (int slot = 0; slot < 8; slot++)
        {
            foreach (int code in Samples)
                for (int change = 1; change < 8; change++)
                {
                    int other = code ^ change << (7 - slot) * 3;
                    double distance = Distance(Shown(code), Shown(other));
                    Check.True(distance >= Clear, $"Slot {slot}: {Key(code)} and {Key(other)} look alike: {Hex(Shown(code))}, {Hex(Shown(other))}, distance {distance:0.000}");
                }
        }
    }

    private static void Visible()
    {
        foreach (int code in Samples)
        {
            int shown = Shown(code);
            Check.Equal(255, shown >> 24 & 255, "Opacity of " + Key(code));
            double empty = Distance(shown, BoardPresentation.OrganismsBackgroundArgb);
            Check.True(empty >= 2 * Clear, $"{Key(code)} vanishes on the empty board: {Hex(shown)}, distance {empty:0.000}");
            for (int food = 0; food <= 10; food++)
                Check.True(Distance(shown, BoardPresentation.FoodArgb(food)) >= Clear, $"{Key(code)} looks like food {food}: {Hex(shown)}");
        }
    }

    private static void Highlight()
    {
        double darkest = double.MaxValue, brightest = 0;
        string match = null, other = null;
        foreach (int code in Samples)
        {
            string key = Key(code);
            int lit = BoardPresentation.OrganismArgb(code, key, key), rest = BoardPresentation.OrganismArgb(code, key, Key(code ^ 1));
            Check.Equal((255, 255), (lit >> 24 & 255, rest >> 24 & 255), "Opacity while highlighting " + key);
            Check.Equal(Hex(Shown(code)), Hex(lit), "Highlighting changes the colour of " + key);
            if (Luminance(lit) < darkest) { darkest = Luminance(lit); match = key + " " + Hex(lit); }
            if (Luminance(rest) > brightest) { brightest = Luminance(rest); other = key + " " + Hex(rest); }
        }
        double contrast = (darkest + .05) / (brightest + .05);
        Check.True(contrast >= 2, $"The highlighted {match} does not stand out from {other}: contrast {contrast:0.00}");
    }

    private static void Stable()
    {
        var first = Samples.ToDictionary(code => code, Shown);
        foreach (int code in Samples.Reverse())
        {
            foreach (int top in new[] { 0, 0x22, 0x80, 0xff })
                Check.Equal(first[code], BoardPresentation.OrganismArgb(code | top << 24, null, null), $"{Key(code)} with the top byte {top}, without its key");
            // Old fixtures have keys such as "A". Equal text is a match, anything else is not, and a missing key never is.
            int lit = BoardPresentation.OrganismArgb(code, "A", "A"), rest = BoardPresentation.OrganismArgb(code, "B", "A");
            Check.Equal((lit, rest, rest), (BoardPresentation.OrganismArgb(code, Key(code), Key(code)), BoardPresentation.OrganismArgb(code, null, "A"), BoardPresentation.OrganismArgb(code, Key(code), Key(code) + ",")), "Highlighting " + Key(code));
            Check.True(lit != rest, "A highlighted organism is drawn like the others: " + Key(code));
        }
    }
}
