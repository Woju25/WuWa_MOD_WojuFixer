// Adapted from Moonholder Wuwa Mod Fixer v3.8.0 config.yml (rules).
// Original Author: Moonholder
// Original Project: https://github.com/Moonholder/Wuwa_Mod_Fixer
// Original License: GNU General Public License v3.0
namespace WuWa_MOD_WojuFixer.Core.RoverFix.Configuration;

public sealed record RoverLineReplacement(IReadOnlyList<string> OldValues, string NewValue);
public sealed record RoverIniLineRule(string LinePrefix, IReadOnlyList<RoverLineReplacement> Replacements);
public static class RoverIniProfileRules
{
    public static IReadOnlyDictionary<RoverProfileId, IReadOnlyList<RoverIniLineRule>> All { get; } =
        new Dictionary<RoverProfileId, IReadOnlyList<RoverIniLineRule>>
        {
            [RoverProfileId.RoverMale] = new RoverIniLineRule[]
            {
                new("run", new RoverLineReplacement[]
                {
                    new(new[] { "CommandListSetupShapeKeys" }, "CommandListSetupShapeKeysBatch"),
                }),
                new("run", new RoverLineReplacement[]
                {
                    new(new[] { "CommandListLoadShapeKeys" }, "CommandListLoadShapeKeysBatch"),
                }),
                new("$\\WWMIv1\\shapekey_dispatch_size_y_original_batch0", new RoverLineReplacement[]
                {
                    new(Array.Empty<string>(), "1571"),
                }),
                new("$\\WWMIv1\\shapekey_vertex_offset_original_batch1", new RoverLineReplacement[]
                {
                    new(Array.Empty<string>(), "50255"),
                }),
                new("$\\WWMIv1\\shapekey_dispatch_size_y_original_batch1", new RoverLineReplacement[]
                {
                    new(Array.Empty<string>(), "731"),
                }),
                new("$\\WWMIv1\\shapekey_checksum_batch0", new RoverLineReplacement[]
                {
                    new(Array.Empty<string>(), "882"),
                }),
                new("$\\WWMIv1\\shapekey_checksum_batch1", new RoverLineReplacement[]
                {
                    new(Array.Empty<string>(), "1341"),
                }),
                new("match_first_index", new RoverLineReplacement[]
                {
                    new(new[] { "42495", "52713" }, "20601"),
                    new(new[] { "52533", "67467" }, "35355"),
                    new(new[] { "102237", "120789" }, "90684"),
                    new(new[] { "140157", "172107" }, "143136"),
                    new(new[] { "141693", "173643" }, "144672"),
                }),
                new("match_index_count", new RoverLineReplacement[]
                {
                    new(new[] { "42495", "52713" }, "20601"),
                    new(new[] { "10038" }, "14754"),
                    new(new[] { "49704", "53322" }, "55329"),
                    new(new[] { "37920", "51318" }, "52452"),
                }),
                new("$\\WWMIv1\\vg_offset", new RoverLineReplacement[]
                {
                    new(new[] { "46" }, "23"),
                    new(new[] { "47" }, "24"),
                    new(new[] { "124" }, "101"),
                    new(new[] { "158" }, "135"),
                    new(new[] { "159" }, "136"),
                }),
                new("$\\WWMIv1\\vg_count", new RoverLineReplacement[]
                {
                    new(new[] { "46" }, "23"),
                }),
            },
            [RoverProfileId.MRoverSkin1] = new RoverIniLineRule[]
            {
                new("run", new RoverLineReplacement[]
                {
                    new(new[] { "CommandListSetupShapeKeys" }, "CommandListSetupShapeKeysBatch"),
                }),
                new("run", new RoverLineReplacement[]
                {
                    new(new[] { "CommandListLoadShapeKeys" }, "CommandListLoadShapeKeysBatch"),
                }),
                new("$\\WWMIv1\\shapekey_dispatch_size_y_original_batch0", new RoverLineReplacement[]
                {
                    new(Array.Empty<string>(), "1539"),
                }),
                new("$\\WWMIv1\\shapekey_vertex_offset_original_batch1", new RoverLineReplacement[]
                {
                    new(Array.Empty<string>(), "49247"),
                }),
                new("$\\WWMIv1\\shapekey_dispatch_size_y_original_batch1", new RoverLineReplacement[]
                {
                    new(Array.Empty<string>(), "777"),
                }),
                new("$\\WWMIv1\\shapekey_checksum_batch0", new RoverLineReplacement[]
                {
                    new(Array.Empty<string>(), "873"),
                }),
                new("$\\WWMIv1\\shapekey_checksum_batch1", new RoverLineReplacement[]
                {
                    new(Array.Empty<string>(), "1341"),
                }),
                new("match_first_index", new RoverLineReplacement[]
                {
                    new(new[] { "68025" }, "68013"),
                    new(new[] { "119691" }, "119679"),
                    new(new[] { "185079" }, "185067"),
                }),
                new("match_index_count", new RoverLineReplacement[]
                {
                    new(new[] { "14766" }, "14754"),
                }),
            },
            [RoverProfileId.RoverFemale] = new RoverIniLineRule[]
            {
                new("run", new RoverLineReplacement[]
                {
                    new(new[] { "CommandListSetupShapeKeys" }, "CommandListSetupShapeKeysBatch"),
                }),
                new("run", new RoverLineReplacement[]
                {
                    new(new[] { "CommandListLoadShapeKeys" }, "CommandListLoadShapeKeysBatch"),
                }),
                new("$\\WWMIv1\\shapekey_dispatch_size_y_original_batch0", new RoverLineReplacement[]
                {
                    new(Array.Empty<string>(), "1725"),
                }),
                new("$\\WWMIv1\\shapekey_vertex_offset_original_batch1", new RoverLineReplacement[]
                {
                    new(Array.Empty<string>(), "55177"),
                }),
                new("$\\WWMIv1\\shapekey_dispatch_size_y_original_batch1", new RoverLineReplacement[]
                {
                    new(Array.Empty<string>(), "555"),
                }),
                new("$\\WWMIv1\\shapekey_checksum_batch0", new RoverLineReplacement[]
                {
                    new(Array.Empty<string>(), "1398"),
                }),
                new("$\\WWMIv1\\shapekey_checksum_batch1", new RoverLineReplacement[]
                {
                    new(Array.Empty<string>(), "705"),
                }),
                new("match_first_index", new RoverLineReplacement[]
                {
                    new(new[] { "13164" }, "18831"),
                    new(new[] { "30399" }, "41706"),
                    new(new[] { "40548" }, "56382"),
                    new(new[] { "83781", "120117" }, "120144"),
                    new(new[] { "113172", "172419" }, "172554"),
                    new(new[] { "114894", "173961" }, "174096"),
                }),
                new("match_index_count", new RoverLineReplacement[]
                {
                    new(new[] { "13164" }, "18831"),
                    new(new[] { "17235" }, "22875"),
                    new(new[] { "10149" }, "14676"),
                    new(new[] { "43233", "63735" }, "63762"),
                    new(new[] { "29391", "52302" }, "52410"),
                    new(new[] { "1722" }, "1542"),
                    new(new[] { "48" }, "129"),
                }),
            },
            [RoverProfileId.FRoverSkin1] = new RoverIniLineRule[]
            {
                new("run", new RoverLineReplacement[]
                {
                    new(new[] { "CommandListSetupShapeKeys" }, "CommandListSetupShapeKeysBatch"),
                }),
                new("run", new RoverLineReplacement[]
                {
                    new(new[] { "CommandListLoadShapeKeys" }, "CommandListLoadShapeKeysBatch"),
                }),
                new("$\\WWMIv1\\shapekey_dispatch_size_y_original_batch0", new RoverLineReplacement[]
                {
                    new(Array.Empty<string>(), "1684"),
                }),
                new("$\\WWMIv1\\shapekey_vertex_offset_original_batch1", new RoverLineReplacement[]
                {
                    new(Array.Empty<string>(), "53882"),
                }),
                new("$\\WWMIv1\\shapekey_dispatch_size_y_original_batch1", new RoverLineReplacement[]
                {
                    new(Array.Empty<string>(), "498"),
                }),
                new("$\\WWMIv1\\shapekey_checksum_batch0", new RoverLineReplacement[]
                {
                    new(Array.Empty<string>(), "1398"),
                }),
                new("$\\WWMIv1\\shapekey_checksum_batch1", new RoverLineReplacement[]
                {
                    new(Array.Empty<string>(), "705"),
                }),
            },
        };
}
