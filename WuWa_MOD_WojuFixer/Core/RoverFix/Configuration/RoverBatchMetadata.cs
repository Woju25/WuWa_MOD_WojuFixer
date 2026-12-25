// Exact batch rewrite metadata from Moonholder Wuwa Mod Fixer v3.8.0 config.yml.
using System.Text.RegularExpressions;

namespace WuWa_MOD_WojuFixer.Core.RoverFix.Configuration;

public sealed record RoverBatchMetadata(int Checksum0,int Checksum1,int VertexOffset1,int DispatchY0,int DispatchY1);

public static class RoverBatchMetadataRegistry
{
    public static RoverBatchMetadata Get(RoverProfileId id, string? sourceIni = null)
    {
        // The 4.0 Rover Female mesh has its own original ShapeKey batch sizes.
        // Detect it from the original component mesh hash before hash migration;
        // otherwise the v3.8 constants would silently overwrite correct 4.0 values.
        if (id == RoverProfileId.RoverFemale &&
            !string.IsNullOrWhiteSpace(sourceIni) &&
            Regex.IsMatch(sourceIni, @"(?im)^\s*hash\s*=\s*06fb2903\s*(?:;.*)?$"))
            return new RoverBatchMetadata(1398, 705, 53918, 1685, 554);

        // Rover Male Regular 4.0 mesh metadata (vb0 hash 15397a17).
        // Do not reuse Moonholder v3.8's 50255 / 1571 values for this layout.
        if (id == RoverProfileId.RoverMale &&
            !string.IsNullOrWhiteSpace(sourceIni) &&
            Regex.IsMatch(sourceIni, @"(?im)^\s*hash\s*=\s*(?:15397a17|52c1090e|3b64306a|b4d222d6|e7fdfccc)\s*(?:;.*)?$"))
            return new RoverBatchMetadata(882, 1341, 51763, 1618, 731);

        return id switch
        {
            RoverProfileId.RoverMale => new(882,1341,50255,1571,731),
            RoverProfileId.MRoverSkin1 => new(873,1341,49247,1539,777),
            RoverProfileId.RoverFemale => new(1398,705,55177,1725,555),
            RoverProfileId.FRoverSkin1 => new(1398,705,53882,1684,498),
            _ => throw new ArgumentOutOfRangeException(nameof(id))
        };
    }
}
