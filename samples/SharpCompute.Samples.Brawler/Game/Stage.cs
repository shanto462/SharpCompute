// Original SharpCompute sample (MIT).
using SharpCompute.Samples.Shared;

namespace SharpCompute.Samples.Brawler.Game;

/// <summary>An enemy that walks in from a side of the screen (−1 left, +1 right) after a delay.</summary>
public sealed record EnemySpawn(FighterKind Kind, int Side, float Depth, float Delay = 0f);

/// <summary>
/// A fight that locks the screen: it starts when the player reaches <see cref="Trigger"/>, and each
/// wave comes when the one before is beaten.
/// </summary>
public sealed record Encounter(float Trigger, EnemySpawn[][] Waves, bool Boss = false);

public sealed record PropSpawn(PropKind Kind, float X, float Z, ItemKind Contents);

/// <summary>What the back wall shows along one <see cref="Tuning.SectionWidth"/> of the pier.</summary>
public enum Section
{
    /// <summary>A warehouse front with a rolling door, a neon sign and a lamp.</summary>
    Warehouse,

    /// <summary>An open railing with the harbor behind it.</summary>
    Railing,
}

/// <summary>Pier 9, the one stage: its length, its fights, its crates, and its back wall.</summary>
public static class Stage
{
    public const string Name = "PIER 9";
    public const float Length = 3400f;

    /// <summary>The words on the neon signs; the sign of a section is picked by its hash.</summary>
    public static readonly string[] Signs = ["FISH", "BAIT", "ICE", "EELS", "BAR", "DOCK 9", "ROPE", "TEA"];

    public static readonly Encounter[] Encounters =
    [
        new(360f,
        [
            [new(FighterKind.Grunt, 1, 200f), new(FighterKind.Grunt, 1, 240f, 0.6f), new(FighterKind.Grunt, -1, 220f, 1.4f)],
        ]),
        new(900f,
        [
            [new(FighterKind.Grunt, 1, 190f), new(FighterKind.Dasher, 1, 245f, 0.8f)],
            [new(FighterKind.Grunt, -1, 210f), new(FighterKind.Grunt, 1, 236f, 0.4f), new(FighterKind.Dasher, -1, 250f, 1.6f)],
        ]),
        new(1520f,
        [
            [new(FighterKind.Brute, 1, 220f), new(FighterKind.Grunt, -1, 196f, 0.8f)],
            [new(FighterKind.Dasher, 1, 200f), new(FighterKind.Dasher, -1, 246f, 0.5f), new(FighterKind.Grunt, 1, 228f, 1.5f)],
        ]),
        new(2180f,
        [
            [new(FighterKind.Grunt, 1, 190f), new(FighterKind.Grunt, -1, 250f, 0.3f), new(FighterKind.Dasher, 1, 230f, 1.2f)],
            [new(FighterKind.Brute, 1, 210f), new(FighterKind.Brute, -1, 244f, 1.4f)],
        ]),
        new(2960f,
        [
            [new(FighterKind.Boss, 1, 220f)],
        ], Boss: true),
    ];

    public static readonly PropSpawn[] Props =
    [
        new(PropKind.Crate, 560f, 196f, ItemKind.Fish),
        new(PropKind.Barrel, 760f, 248f, ItemKind.Coins),
        new(PropKind.Crate, 1180f, 200f, ItemKind.Pipe),
        new(PropKind.Barrel, 1340f, 244f, ItemKind.Fish),
        new(PropKind.Crate, 1880f, 240f, ItemKind.Coins),
        new(PropKind.Crate, 2060f, 192f, ItemKind.Fish),
        new(PropKind.Barrel, 2560f, 236f, ItemKind.Pipe),
        new(PropKind.Crate, 2740f, 198f, ItemKind.Fish),
        new(PropKind.Barrel, 2800f, 250f, ItemKind.Coins),
    ];

    /// <summary>
    /// The back wall at section <paramref name="index"/>. The first two are always warehouses; after
    /// that a hash of the index decides, the same hash the scene shader uses to draw it.
    /// </summary>
    public static Section SectionAt(int index) =>
        index < 2 || PixelShading.Hash(index, 0, 71u) < 0.62f ? Section.Warehouse : Section.Railing;

    /// <summary>The sign on a warehouse section.</summary>
    public static string SignAt(int index) => Signs[(int)(PixelShading.Hash(index, 1, 73u) * Signs.Length) % Signs.Length];

    /// <summary>The neon color of a warehouse section's sign: 0 pink, 1 cyan, 2 green, 3 amber.</summary>
    public static int SignColorAt(int index) => (int)(PixelShading.Hash(index, 2, 79u) * 4f) & 3;
}
