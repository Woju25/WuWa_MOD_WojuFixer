// Adapted from Moonholder Wuwa Mod Fixer v3.8.0.
// Original Author: Moonholder
// Original Project: https://github.com/Moonholder/Wuwa_Mod_Fixer
// Original License: GNU General Public License v3.0
// C# port for Woju MOD Fixer. Preserve this notice when redistributing.

using System.Buffers.Binary;
using WuWa_MOD_WojuFixer.Core.RoverFix.Configuration;

namespace WuWa_MOD_WojuFixer.Core.RoverFix.ShapeKey;

public sealed record ComponentDrawRange(int ComponentId, int IndexCount, int IndexOffset);

/// <summary>Extracts face, eye and tooth vertex sets from WWMI draw-component index ranges.</summary>
public static class ShapeKeyPartition
{
    public static ComponentPartition? Extract(
        ReadOnlySpan<byte> indexBuffer,
        ReadOnlySpan<byte> texcoordBuffer,
        IEnumerable<ComponentDrawRange> drawRanges,
        RoverProfileDefinition profile)
    {
        ArgumentNullException.ThrowIfNull(drawRanges);
        ArgumentNullException.ThrowIfNull(profile);
        var ranges=drawRanges.ToDictionary(x=>x.ComponentId);
        var indexBytes=indexBuffer.ToArray();
        List<uint> ReadComponent(uint component)
        {
            if(!ranges.TryGetValue((int)component,out var range)) return [];
            if(range.IndexCount<0||range.IndexOffset<0) return [];
            int start=checked(range.IndexOffset*4), length=checked(range.IndexCount*4);
            if(start>indexBytes.Length-length) return [];
            return indexBytes.AsSpan(start,length).ToArray().Chunk(4)
                .Where(x=>x.Length==4).Select(x=>BinaryPrimitives.ReadUInt32LittleEndian(x)).Distinct().Order().ToList();
        }
        var allFace=ReadComponent(profile.FaceComponent); var eyes=ReadComponent(profile.EyeComponent); var hair=ReadComponent(0);
        var face=new List<uint>(); var teeth=new List<uint>();
        foreach(uint id in allFace)
        {
            int offset=checked((int)id*16);
            if(offset+4<=texcoordBuffer.Length)
            {
                float u=Half(texcoordBuffer.Slice(offset,2)),v=Half(texcoordBuffer.Slice(offset+2,2));
                if(u>=0.35f&&u<=0.65f&&v>=0.93f&&v<=1.05f){teeth.Add(id);continue;}
            }
            face.Add(id);
        }
        if(face.Count==0&&teeth.Count==0&&eyes.Count==0)return null;
        return new ComponentPartition{FaceCandidates=face,EyesCandidates=eyes,TeethCandidates=teeth,HairCandidates=hair,Texcoords=texcoordBuffer.ToArray()};
    }
    private static float Half(ReadOnlySpan<byte> bytes)=>(float)BitConverter.UInt16BitsToHalf(BinaryPrimitives.ReadUInt16LittleEndian(bytes));
}
