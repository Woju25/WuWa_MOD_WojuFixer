// Adapted from Moonholder Wuwa Mod Fixer v3.8.0 config.yml.
// Original Author: Moonholder
// Original Project: https://github.com/Moonholder/Wuwa_Mod_Fixer
// Original License: GNU General Public License v3.0
// Profile data ported for Woju MOD Fixer. Preserve this notice when redistributing.

using WuWa_MOD_WojuFixer.Core.RoverFix.ShapeKey;

namespace WuWa_MOD_WojuFixer.Core.RoverFix.Configuration;

public enum RoverProfileId
{
    RoverMale,
    MRoverSkin1,
    RoverFemale,
    FRoverSkin1
}

public sealed record RoverProfileDefinition(
    RoverProfileId Id,
    string CharacterName,
    string ReferenceAssetFile,
    RoverRigKind RigKind,
    uint FaceComponent,
    uint EyeComponent,
    int OffsetStride,
    int CustomValuesArray,
    float TransplantTolerance,
    float TransplantDiffusion,
    IReadOnlySet<string> TriggerHashes,\n    IReadOnlyList<int> TransplantChannels,\n    IReadOnlySet<int> ForceTransplantChannels,\n    IReadOnlySet<int> LegacyForceTransplantChannels);

/// <summary>
/// Explicit four-profile registry. Values are sourced from Moonholder v3.8.0
/// config.yml; profile-specific trigger hashes and assets must not be merged.
/// </summary>
public static class RoverProfiles
{
    public static IReadOnlyDictionary<RoverProfileId, RoverProfileDefinition> All { get; } =
        new Dictionary<RoverProfileId, RoverProfileDefinition>
        {
            [RoverProfileId.RoverMale] = new(
                RoverProfileId.RoverMale, "RoverMale", "RoverMale.skref",
                RoverRigKind.Male, 1, 4, 12, 64, 0.35f, 0.0f,
                Set("3ab7c4d1", "f8375eb4", "ec747460", "67650e1c", "b8b24b6c", "b4d222d6"),\n                [], Set(111, 113, 114, 115, 116), RangeSet((103,116),(127,146))),

            [RoverProfileId.MRoverSkin1] = new(
                RoverProfileId.MRoverSkin1, "MRoverSkin1", "MRoverSkin1.skref",
                RoverRigKind.Male, 1, 4, 12, 64, 0.35f, 0.0f,
                Set("5c3a5000", "c698c02f", "c8bde3d3", "a93b8d36"),\n                [], Set(111, 113, 114, 115, 116), RangeSet((103,116),(127,146))),

            [RoverProfileId.RoverFemale] = new(
                RoverProfileId.RoverFemale, "RoverFemale", "RoverFemale.skref",
                RoverRigKind.Female, 2, 5, 12, 64, 0.35f, 0.0f,
                Set("ac681fc1", "a0a808af", "3877f0da", "2330a489", "a38211d3", "cfd1b528"),\n                [22,23,87,88,103,104,105,106,110,126,131,132,146], Set(111,113,114,115,116), new HashSet<int>()),

            [RoverProfileId.FRoverSkin1] = new(
                RoverProfileId.FRoverSkin1, "FRoverSkin1", "FRoverSkin1.skref",
                RoverRigKind.Female, 2, 5, 12, 64, 0.35f, 0.0f,
                Set("82ed6a64", "55089a35", "aa9d9edb", "5ad6ac5d", "c2dc3697"),\n                [22,23,87,88,103,104,106,110,126,131,132,146], Set(111,113,114,115,116), new HashSet<int>())
        };

    public static bool TryGet(RoverProfileId id, out RoverProfileDefinition profile) =>
        All.TryGetValue(id, out profile!);

    private static IReadOnlySet<int> Set(params int[] values) => new HashSet<int>(values);\n\n    private static IReadOnlySet<int> RangeSet(params (int Start,int End)[] ranges) =>\n        new HashSet<int>(ranges.SelectMany(r => Enumerable.Range(r.Start, r.End-r.Start+1)));\n\n    private static IReadOnlySet<string> Set(params string[] hashes) =>
        new HashSet<string>(hashes, StringComparer.OrdinalIgnoreCase);
}
