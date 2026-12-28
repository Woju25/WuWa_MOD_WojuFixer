// Rover batch metadata updated from Moonholder Wuwa Mod Fixer v4.0.0 config.yml.
// Latest release checked: v4.0.4 (2026-12-27); no later Rover batch-layout changes were listed.
namespace WuWa_MOD_WojuFixer.Core.RoverFix.Configuration;

public sealed record RoverBatchMetadata(int Checksum0,int Checksum1,int VertexOffset1,int DispatchY0,int DispatchY1);

public static class RoverBatchMetadataRegistry
{
    public static RoverBatchMetadata Get(RoverProfileId id, string? sourceIni = null) => id switch
    {
        RoverProfileId.RoverMale => new(882, 1341, 51763, 1618, 731),
        RoverProfileId.MRoverSkin1 => new(873, 1341, 49247, 1539, 777),
        RoverProfileId.RoverFemale => new(1398, 705, 53918, 1685, 554),
        RoverProfileId.FRoverSkin1 => new(1398, 705, 52750, 1649, 497),
        _ => throw new ArgumentOutOfRangeException(nameof(id))
    };
}
