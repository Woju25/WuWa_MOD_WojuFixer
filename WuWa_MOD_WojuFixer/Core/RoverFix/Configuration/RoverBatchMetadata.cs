// Exact batch rewrite metadata from Moonholder Wuwa Mod Fixer v3.8.0 config.yml.
namespace WuWa_MOD_WojuFixer.Core.RoverFix.Configuration;

public sealed record RoverBatchMetadata(int Checksum0,int Checksum1,int VertexOffset1,int DispatchY0,int DispatchY1);

public static class RoverBatchMetadataRegistry
{
    public static RoverBatchMetadata Get(RoverProfileId id) => id switch
    {
        RoverProfileId.RoverMale => new(882,1341,50255,1571,731),
        RoverProfileId.MRoverSkin1 => new(873,1341,49247,1539,777),
        RoverProfileId.RoverFemale => new(1398,705,55177,1725,555),
        RoverProfileId.FRoverSkin1 => new(1398,705,53882,1684,498),
        _ => throw new ArgumentOutOfRangeException(nameof(id))
    };
}
