#nullable enable
using System;

namespace Fistnet.Genepool.Control.Presentation;

/// <summary>
/// The name and the colour under which a species is shown. A species is its eight actions in order, three bits each, as in
/// <c>Organism.SpeciesCode</c> and the low 24 bits of <see cref="ViewCell.ColorArgb"/>. Both follow from that code alone, so they are
/// the same in every view, season and run. There are 16.7 million species and far fewer colours that differ to the eye: the name tells
/// species apart, the colour helps to find them.
/// </summary>
public static class SpeciesDisplay
{
    private const int Slots = 8, CodeMask = 0xffffff;

    /// <summary>Hue in 1536 steps around the circle, saturation and brightness of 255. Spaced for the eye, not evenly in hue.</summary>
    private readonly record struct Family(int Hue, int Saturation, int Value);
    private static readonly Family[] families =
    {
        new(1195, 185, 250), new(1510, 235, 235), new(788, 235, 250), new(245, 235, 255), // violet, red, cyan, yellow
        new(1365, 140, 255), new(500, 225, 215), new(900, 235, 255), new(128, 245, 255) // pink, green, blue, orange
    };
    private const int HueReach = 16, SaturationReach = 20, ValueReach = 16;

    /// <summary>Reads a pattern key such as "1,4,2,1,1,4,2,5": exactly eight digits from 0 to 7 with commas between them.</summary>
    public static bool TryCode(string? patternKey, out int code)
    {
        code = 0;
        if (patternKey == null || patternKey.Length != Slots * 2 - 1) return false;
        int read = 0;
        for (int i = 0; i < patternKey.Length; i++)
        {
            char letter = patternKey[i];
            if (i % 2 == 1) { if (letter != ',') return false; }
            else if (letter is < '0' or > '7') return false;
            else read = read << 3 | letter - '0';
        }
        code = read; return true;
    }

    /// <summary>The eight actions as digits, leading zeros included, such as "S-14211425". Bits above the low 24 do not count.</summary>
    public static string Id(int code) => string.Create(Slots + 2, code & CodeMask, static (text, species) =>
    {
        text[0] = 'S'; text[1] = '-';
        for (int slot = 0; slot < Slots; slot++) text[slot + 2] = (char)('0' + (species >> (Slots - 1 - slot) * 3 & 7));
    });

    /// <summary>
    /// The opaque display colour of a species. Bits above the low 24 do not count, so a cell's ColorArgb can be passed as it is.
    /// The exclusive or of all eight actions chooses one of eight families, so changing any single action always changes the family.
    /// Within its family a species gets a small variation of its own, which also depends on the order of the actions.
    /// </summary>
    public static int Argb(int code)
    {
        code &= CodeMask;
        int family = 0;
        for (int slot = 0; slot < Slots; slot++) family ^= code >> slot * 3 & 7;
        uint own = Mix((uint)code);
        Family colour = families[family];
        return Rgb(colour.Hue - HueReach + (int)((own & 0xffff) * (2 * HueReach + 1) >> 16),
            colour.Saturation - (int)((own >> 16 & 255) * (SaturationReach + 1) >> 8),
            colour.Value - (int)((own >> 24) * (ValueReach + 1) >> 8));
    }

    private static uint Mix(uint value)
    {
        value = unchecked((value + 1) * 2654435761);
        value ^= value >> 15; value = unchecked(value * 2246822519);
        value ^= value >> 13; value = unchecked(value * 3266489917);
        return value ^ value >> 16;
    }

    // Whole numbers only, so the result cannot depend on rounding.
    private static int Rgb(int hue, int saturation, int value)
    {
        const int sixth = 256;
        hue = (hue + 6 * sixth) % (6 * sixth);
        int part = hue % sixth;
        int low = value * (255 - saturation) / 255;
        int falling = value * (255 * sixth - saturation * part) / (255 * sixth);
        int rising = value * (255 * sixth - saturation * (sixth - part)) / (255 * sixth);
        var (red, green, blue) = (hue / sixth) switch
        {
            0 => (value, rising, low), 1 => (falling, value, low), 2 => (low, value, rising),
            3 => (low, falling, value), 4 => (rising, low, value), _ => (value, low, falling)
        };
        return unchecked((int)0xff000000) | red << 16 | green << 8 | blue;
    }
}
