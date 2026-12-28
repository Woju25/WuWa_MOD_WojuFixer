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

public sealed record RoverHashReplacement(IReadOnlyList<string> OldHashes, string NewHash);

// Moonholder v4.0.3 modern-layout channel shift configuration.
public sealed record RoverModernChannelShift(IReadOnlySet<string> TriggerHashes, int FromChannel, int ToChannel, int Delta);

public sealed record RoverHairProfile(
    IReadOnlySet<string> TriggerHashes,
    string MatchFirstIndex,
    string MatchIndexCount,
    int VertexGroupOffset,
    int VertexGroupCount);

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
    IReadOnlySet<string> TriggerHashes,
    IReadOnlyList<int> TransplantChannels,
    IReadOnlySet<int> ForceTransplantChannels,
    IReadOnlySet<int> LegacyForceTransplantChannels,
    IReadOnlyList<RoverHashReplacement> MainHashReplacements,
    string? ShapeKeyChecksum,
    RoverHairProfile? HairProfile,
    IReadOnlySet<string> HairTextureTriggerHashes);

/// <summary>
/// Four independent Rover profiles updated against Moonholder v4.0.4 config.yml.
/// Main mesh hashes, ShapeKey trigger hashes, and hair trigger hashes are kept
/// separate because they serve different fix stages.
/// </summary>
public static class RoverProfiles
{
    public static IReadOnlyDictionary<RoverProfileId, RoverProfileDefinition> All { get; } =
        new Dictionary<RoverProfileId, RoverProfileDefinition>
        {
            [RoverProfileId.RoverMale] = new(
                RoverProfileId.RoverMale, "RoverMale", "RoverMale.skref",
                RoverRigKind.Male, 1, 4, 12, 64, 0.35f, 0.0f,
                Set("3ab7c4d1", "f8375eb4", "ec747460", "67650e1c", "b8b24b6c", "b4d222d6", "15397a17", "862a4cf0", "27de4589", "52c1090e", "3b64306a", "e7fdfccc"),
                [], Set(111, 113, 114, 115, 116), RangeSet((103,116),(127,146)),
                [
                    Map(["d53c2cc7","c9db8418","e18ca2cc","b22dacf9","8b386efa","1e003b5a","101e8dbb","b8b24b6c","52c1090e","3b64306a"], "15397a17"),
                    Map(["3ab7c4d1","f8375eb4","ec747460","67650e1c","b4d222d6"], "862a4cf0"),
                    Map(["a4be44e5","6e2f48ba","89e3b104","49c00841","e7fdfccc"], "27de4589")
                ],
                "1718",
                new RoverHairProfile(Set("b4855e43","7de9f13a"), "144738", "32112", 139, 24),
                Set("b4855e43","7de9f13a")),

            [RoverProfileId.MRoverSkin1] = new(
                RoverProfileId.MRoverSkin1, "MRoverSkin1", "MRoverSkin1.skref",
                RoverRigKind.Male, 1, 4, 12, 64, 0.35f, 0.0f,
                Set("5c3a5000", "c698c02f", "c8bde3d3", "a93b8d36", "c6d7293e"),
                [], Set(111, 113, 114, 115, 116), RangeSet((103,116),(127,146)),
                [
                    Map(["f1f5aa2a","c698c02f","c8bde3d3"], "c6d7293e"),
                    Map(["5c3a5000"], "38840111"),
                    Map(["0e54d7d2"], "a93b8d36")
                ],
                null, null, new HashSet<string>(StringComparer.OrdinalIgnoreCase)),

            [RoverProfileId.RoverFemale] = new(
                RoverProfileId.RoverFemale, "RoverFemale", "RoverFemale.skref",
                RoverRigKind.Female, 2, 5, 12, 64, 0.35f, 0.0f,
                Set("ac681fc1", "a0a808af", "3877f0da", "2330a489", "a38211d3", "cfd1b528", "06fb2903"),
                [22,23,87,88,103,104,105,106,110,126,131,132,146], Set(111,113,114,115,116), new HashSet<int>(),
                [
                    Map(["be84b775","e8b5a730","3533a957","bd26f515","06482222","4d3d06a6","25a5716a","680c3e35","2330a489","a38211d3","b7b6abd9"], "06fb2903"),
                    Map(["ac681fc1","a0a808af","3877f0da"], "cfd1b528"),
                    Map(["972c1750","bb67ac16","feef1128"], "de97705a")
                ],
                "2742", null, Set("6aac203f", "04192868")),

            [RoverProfileId.FRoverSkin1] = new(
                RoverProfileId.FRoverSkin1, "FRoverSkin1", "FRoverSkin1.skref",
                RoverRigKind.Female, 2, 5, 12, 64, 0.35f, 0.0f,
                Set("82ed6a64", "55089a35", "aa9d9edb", "5ad6ac5d", "c2dc3697", "3b03a370"),
                [22,23,87,88,103,104,106,110,126,131,132,146], Set(111,113,114,115,116), new HashSet<int>(),
                [
                    Map(["e8b0d332","aa9d9edb","5ad6ac5d"], "3b03a370"),
                    Map(["82ed6a64"], "55089a35"),
                    Map(["02ff8fd2"], "c2dc3697")
                ],
                "2742", null, new HashSet<string>(StringComparer.OrdinalIgnoreCase))
        };

    public static bool TryGet(RoverProfileId id, out RoverProfileDefinition profile) =>
        All.TryGetValue(id, out profile!);

    /// <summary>Finds a profile only when one of its exact ShapeKey trigger hashes matches.</summary>
    public static IReadOnlyList<RoverProfileDefinition> FindProfilesByShapeKeyTrigger(IEnumerable<string> hashes)
    {
        var candidates = new HashSet<string>(hashes.Where(h => !string.IsNullOrWhiteSpace(h)), StringComparer.OrdinalIgnoreCase);
        return All.Values.Where(p => p.TriggerHashes.Overlaps(candidates)).ToArray();
    }

    /// <summary>Returns a profile only for an unambiguous exact trigger match.</summary>
    public static RoverProfileDefinition? FindByShapeKeyTrigger(IEnumerable<string> hashes)
    {
        var matches = FindProfilesByShapeKeyTrigger(hashes);
        return matches.Count == 1 ? matches[0] : null;
    }

    private static RoverHashReplacement Map(string[] oldHashes, string newHash) =>
        new(oldHashes, newHash);

    private static IReadOnlySet<int> Set(params int[] values) => new HashSet<int>(values);

    private static IReadOnlySet<int> RangeSet(params (int Start,int End)[] ranges) =>
        new HashSet<int>(ranges.SelectMany(r => Enumerable.Range(r.Start, r.End-r.Start+1)));

    private static IReadOnlySet<string> Set(params string[] hashes) =>
        new HashSet<string>(hashes, StringComparer.OrdinalIgnoreCase);
}
