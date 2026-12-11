// Original SharpCompute sample (MIT).
using System;
using System.Collections.Generic;

namespace SharpCompute.Samples.Brawler.Rendering;

/// <summary>A 16 × 16 cell of the props atlas.</summary>
public enum Frame
{
    Crate,
    Barrel,
    Fish,
    Coins,
    Pipe,
}

/// <summary>
/// The props and pickups, drawn as rows of palette characters and packed into one atlas (the
/// fighters are not sprites: they are built from capsules, see <see cref="Rig"/>). A packed pixel's
/// alpha says how the renderer treats it: 0 transparent, 255 lit, 128 glowing by itself.
/// </summary>
public static class Art
{
    public const int Cell = 16;
    public const int Columns = 8;
    public const int Width = Cell * Columns;
    public const int Height = Cell;

    private static readonly Dictionary<char, (uint Rgb, bool Glows)> s_palette = new()
    {
        ['k'] = (0x1A1418, false), // outline
        ['w'] = (0x8A5A34, false), // crate wood
        ['W'] = (0xB07A48, false), // crate wood, light
        ['d'] = (0x5A3820, false), // crate wood, dark
        ['i'] = (0x5A5E68, false), // iron
        ['I'] = (0x9AA0AA, false), // iron, light
        ['b'] = (0x8A2E22, false), // barrel paint
        ['B'] = (0xB04A30, false), // barrel paint, light
        ['o'] = (0xD87838, false), // grilled fish
        ['O'] = (0xF0B070, false), // fish, light
        ['r'] = (0x6A3010, false), // grill marks
        ['e'] = (0x101010, false), // eye
        ['n'] = (0x7A5030, false), // pouch
        ['N'] = (0xA07040, false), // pouch, light
        ['g'] = (0xE8B830, true),  // gold
        ['G'] = (0xFFE680, true),  // gold, bright
    };

    private static readonly Dictionary<Frame, string[]> s_sprites = new()
    {
        [Frame.Crate] =
        [
            "kkkkkkkkkkkkkkkk",
            "kWWWWWWWWWWWWWWk",
            "kWddddddddddddWk",
            "kWdWwwwwwwwwWdWk",
            "kWdwWwwwwwwWwdWk",
            "kWdwwWwwwwWwwdWk",
            "kWdwwwWwwWwwwdWk",
            "kWdwwwwWWwwwwdWk",
            "kWdwwwwWWwwwwdWk",
            "kWdwwwWwwWwwwdWk",
            "kWdwwWwwwwWwwdWk",
            "kWdwWwwwwwwWwdWk",
            "kWdWwwwwwwwwWdWk",
            "kWddddddddddddWk",
            "kWWWWWWWWWWWWWWk",
            "kkkkkkkkkkkkkkkk",
        ],
        [Frame.Barrel] =
        [
            "....kkkkkkkk....",
            "..kkBBBBBBBBkk..",
            ".kBbbbbbbbbbbBk.",
            ".kiIiiiiiiiiIik.",
            "kBbbbbbbbbbbbbBk",
            "kBbbbbbbbbbbbbBk",
            "kBbbbbbbbbbbbbBk",
            "kiIiiiiiiiiiiIik",
            "kBbbbbbbbbbbbbBk",
            "kBbbbbbbbbbbbbBk",
            "kBbbbbbbbbbbbbBk",
            "kBbbbbbbbbbbbbBk",
            ".kiIiiiiiiiiIik.",
            ".kBbbbbbbbbbbBk.",
            "..kkbbbbbbbbkk..",
            "....kkkkkkkk....",
        ],
        [Frame.Fish] =
        [
            "................",
            "................",
            "................",
            "................",
            "................",
            "................",
            "................",
            ".......kkkk.....",
            "..k..kkOOOOkk...",
            "..kkkOoroorOOk..",
            "..kOkoOooroOeOk.",
            "..kkkOoroorOOk..",
            "..k..kkOOOOkk...",
            ".......kkkk.....",
            "................",
            "................",
        ],
        [Frame.Coins] =
        [
            "................",
            "................",
            "................",
            "................",
            "................",
            "......kkkk......",
            ".......kk.......",
            "......kNNk......",
            ".....kNnnNk.....",
            "....kNnnnnNk....",
            "...kNnngGnnNk...",
            "...kNngGGgnNk...",
            "...kNnngGnnNk...",
            "....kNnnnnNk....",
            ".....kkkkkk.....",
            "................",
        ],
        [Frame.Pipe] =
        [
            "................",
            "................",
            "................",
            "................",
            "................",
            "................",
            "................",
            "................",
            "................",
            "................",
            "................",
            ".kkkkkkkkkkkkkk.",
            "kIIIIIIIIIIIIIIk",
            "kiiiiiiiiiiiiiik",
            ".kkkkkkkkkkkkkk.",
            "................",
        ],
    };

    /// <summary>Packs every sprite into a <see cref="Width"/> × <see cref="Height"/> RGBA atlas (red in the low byte).</summary>
    public static uint[] BuildAtlas()
    {
        uint[] atlas = new uint[Width * Height];

        foreach ((Frame frame, string[] rows) in s_sprites)
        {
            if (rows.Length != Cell)
            {
                throw new InvalidOperationException($"{frame} has {rows.Length} rows, not {Cell}.");
            }

            int ox = ((int)frame % Columns) * Cell;
            int oy = ((int)frame / Columns) * Cell;

            for (int y = 0; y < Cell; y++)
            {
                if (rows[y].Length != Cell)
                {
                    throw new InvalidOperationException($"{frame} row {y} is {rows[y].Length} wide, not {Cell}.");
                }

                for (int x = 0; x < Cell; x++)
                {
                    char c = rows[y][x];

                    if (c == '.')
                    {
                        continue;
                    }

                    (uint rgb, bool glows) = s_palette[c];
                    atlas[((oy + y) * Width) + ox + x] = (Rig.Pack(rgb) & 0x00FFFFFFu) | (glows ? 0x80000000u : 0xFF000000u);
                }
            }
        }

        return atlas;
    }
}
