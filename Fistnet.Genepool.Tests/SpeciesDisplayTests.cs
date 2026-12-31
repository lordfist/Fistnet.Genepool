using Fistnet.Genepool.Control;
using Fistnet.Genepool.Control.Gameboard;
using Fistnet.Genepool.Control.Presentation;
using Fistnet.Genepool.Dna;
using static Fistnet.Genepool.Tests.PaletteTests;

namespace Fistnet.Genepool.Tests;

// The ID and the display colour of a species. How well the colours can be told apart is held by PaletteTests.
internal static class SpeciesDisplayTests
{
    public static IEnumerable<TestCase> Cases()
    {
        yield return new("palette: the ID names all eight actions in their order, also leading zeros", "palette", Ids);
        yield return new("palette: a key that is not exactly eight actions gives no species", "palette", Refused);
        yield return new("palette: known species keep their colours from one run and version to the next", "palette", Known);
        yield return new("palette: signals beside a highlighted species are darkened but never recoloured as species", "palette", Signals);
        yield return new("palette: the swatch, the board and the pattern list of a living world agree on every species", "palette", World);
    }

    private static void Ids()
    {
        foreach (var (key, code, id) in new[]
        {
            ("1,4,2,1,1,4,2,5", 0x311315, "S-14211425"), ("1,4,2,1,2,4,2,4", 0x311514, "S-14212424"), ("1,4,2,1,2,4,2,1", 0x311511, "S-14212421"),
            ("0,0,0,0,0,0,0,0", 0, "S-00000000"), ("0,0,0,0,0,0,0,7", 7, "S-00000007"), ("0,1,2,3,4,5,6,7", 0x053977, "S-01234567"), ("7,7,7,7,7,7,7,7", 0xffffff, "S-77777777")
        })
        {
            Check.True(SpeciesDisplay.TryCode(key, out int read), key + " was refused");
            Check.Equal((code, id), (read, SpeciesDisplay.Id(code)), key);
        }
        foreach (int code in Samples)
        {
            Check.True(SpeciesDisplay.TryCode(Key(code), out int read) && read == code, Key(code) + " gives another species");
            string id = "S-" + Key(code).Replace(",", "");
            Check.Equal((id, id), (SpeciesDisplay.Id(code), SpeciesDisplay.Id(code | 0xff << 24)), "ID, also from the colour field of a cell");
        }
    }

    private static void Refused()
    {
        foreach (string key in new[] { null, "", "A", ",", ",,,,,,,", "14211425", "S-14211425", "1,4,2,1,1,4,2", "1,4,2,1,1,4,2,", "1,4,2,1,1,4,2,5,", "1,4,2,1,1,4,2,5,0", ",1,4,2,1,1,4,2",
            "1,4,2,1,1,4,2,8", "9,4,2,1,1,4,2,5", "1,4,2,1,1,4,2,-", "1,4,2,1,1,4,2,x", "1, 4,2,1,1,4,2,5", " 1,4,2,1,1,4,2,5", "1,4,2,1,1,4,2,5 ", "01,4,2,1,1,4,2,5", "1,4,2,1,1,4,2,+5", "1,4,2,1,1,4,25", "1;4;2;1;1;4;2;5", "1,4,2,1,1,4,2,\u0665" })
            Check.True(!SpeciesDisplay.TryCode(key, out _), $"\"{key}\" was read as a species");
    }

    // From a second implementation of the palette's rules (Records/SpeciesDisplay/palette_check.py), one species or more of each
    // of the eight families. Whoever changes the palette on purpose changes these too; people know their species by colour.
    private static void Known()
    {
        foreach (var (code, colour) in new[]
        {
            (0x311315, 0xf46ec6), (0x311514, 0x157cf8), (0x311511, 0xf1f518), (0, 0xbf52fa), (0xffffff, 0xbe45ec), (0xfffffe, 0xde1421),
            (0x053977, 0xb44ef1), (0xfac688, 0xb649ed), (2, 0x19e6ec), (5, 0x22c718), (0xe00000, 0xf57f09), (0x1c0000, 0xfb780a)
        })
            Check.Equal(colour.ToString("x6"), (SpeciesDisplay.Argb(code) & 0xffffff).ToString("x6"), "Colour of " + SpeciesDisplay.Id(code));
    }

    private static void Signals()
    {
        const int opaque = unchecked((int)0xff000000);
        foreach (var (shown, darkened) in new[] { (0xc86420, 0x42291c), (0x000000, 0x101014), (0xffffff, 0x4f4f53) })
        {
            int signal = 0x22 << 24 | shown;
            Check.Equal((opaque | shown, opaque | shown), (BoardPresentation.TintArgb(signal, "A", null), BoardPresentation.TintArgb(signal, "A", "A")), "Signal colour");
            Check.Equal((opaque | darkened, opaque | darkened), (BoardPresentation.TintArgb(signal, "B", "A"), BoardPresentation.TintArgb(signal, null, "A")), "Signal colour beside a highlighted species");
        }
        // Without a highlight nothing is highlighted, not even an organism without a key.
        Check.Equal((true, false, false, false, false), (BoardPresentation.IsHighlighted("A", "A"), BoardPresentation.IsHighlighted("B", "A"),
            BoardPresentation.IsHighlighted(null, "A"), BoardPresentation.IsHighlighted("A", null), BoardPresentation.IsHighlighted(null, null)), "Highlighted");
    }

    // Rare species too, not only the twelve of the list; and later, when the ranking is another one.
    private static void World()
    {
        Board.Reset(new SimulationRunOptions { Mode = SimulationMode.DeterministicReference, Seed = 29, InitialPopulationPercent = 20 });
        using var collector = new ViewCollector();
        var colours = new Dictionary<string, int>();
        string[] ranking = null;
        foreach (int seasons in new[] { 0, 24 })
        {
            for (int season = 0; season < seasons; season++) { collector.BeginSeason(); Board.ExecuteSingleSeason(false); }
            var before = (SimulationSnapshot.Capture().Sha256, Common.RandomSource.DrawCount);
            Organism organism = Board.BoardElement.Cast<BoardSquare>().First(square => square.IsOccupied).Occupant;
            collector.Select(organism.Id);
            ViewFrame frame = collector.Capture(1, 0, "Paused", false, null, 0, 0, 20);
            foreach (ViewCell cell in frame.Cells.Where(cell => cell.OrganismId.HasValue))
            {
                // The packed identity stays in the cell: the 3D view finds the organ of each gene in it.
                int code = Board.BoardElement[cell.X, cell.Y].Occupant.SpeciesCode;
                Check.Equal((unchecked((int)0xff000000) | code, Key(code)), (cell.ColorArgb, cell.PatternKey), "Identity in the cell");
                Check.True(SpeciesDisplay.TryCode(cell.PatternKey, out int read) && read == code, cell.PatternKey + " gives another species");
                int swatch = SpeciesDisplay.Argb(read);
                Check.Equal((swatch, swatch), (SpeciesDisplay.Argb(cell.ColorArgb), BoardPresentation.OrganismArgb(cell.ColorArgb, cell.PatternKey, null)), "Swatch and board colour of " + cell.PatternKey);
                Check.True(colours.TryAdd(cell.PatternKey, swatch) || colours[cell.PatternKey] == swatch, cell.PatternKey + " changed its colour");
            }
            Check.True(colours.Count > 12 && frame.Patterns.Count == 12, "The world has no species outside the list");
            foreach (ViewPattern pattern in frame.Patterns)
                Check.True(SpeciesDisplay.TryCode(pattern.Key, out int listed) && SpeciesDisplay.Argb(listed) == colours[pattern.Key], pattern.Key + " has another swatch in the list");
            Check.True(SpeciesDisplay.TryCode(frame.Selected.Pattern, out int selected) && selected == organism.SpeciesCode, "The selected organism has another species");
            Check.Equal(before, (SimulationSnapshot.Capture().Sha256, Common.RandomSource.DrawCount), "Showing species changed the world");
            string[] now = frame.Patterns.Select(pattern => pattern.Key).ToArray();
            Check.True(ranking == null || !ranking.SequenceEqual(now), "The ranking did not change, so the case shows nothing about it");
            ranking = now;
        }
    }
}
