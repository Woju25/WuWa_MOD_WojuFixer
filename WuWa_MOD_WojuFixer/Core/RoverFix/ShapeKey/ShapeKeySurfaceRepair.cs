// Adapted from Moonholder Wuwa Mod Fixer v3.8.0.
// Original Author: Moonholder
// Original Project: https://github.com/Moonholder/Wuwa_Mod_Fixer
// Original License: GNU General Public License v3.0
// C# port for Woju MOD Fixer. Preserve this notice when redistributing.

using System.Buffers.Binary;

namespace WuWa_MOD_WojuFixer.Core.RoverFix.ShapeKey;

/// <summary>Idempotent neutral-surface, color-mask and hair tangent restoration helpers.</summary>
public static class ShapeKeySurfaceRepair
{
    public static (int Lips,int RigidTeeth) RepairMouthRest(ShapeKeyReferenceAsset asset,SurfaceTransfer map,ComponentPartition partition,ReadOnlySpan<byte> indexBuffer,Span<byte> positions,uint faceComponent)
    {
        if(asset.Surface.Length!=asset.Positions.Length)return(0,0);
        var teethRef=Enumerable.Range(0,asset.Surface.Length).Where(i=>asset.Surface[i].Component==faceComponent&&IsTooth(asset.Surface[i].U,asset.Surface[i].V)).Select(i=>asset.Positions[i]).ToArray();
        if(teethRef.Length==0)return(0,0);
        float[] center=Enumerable.Range(0,3).Select(a=>teethRef.Average(p=>p[a])).ToArray(); var face=partition.FaceCandidates.ToHashSet(); int lips=0,rigid=0;
        if(!map.UvUntrusted||map.UvCoverage>=0.50f) foreach(var (id,ri) in map.Correspondence)
        {
            if(!face.Contains(id)||asset.Surface[ri].Component!=faceComponent||IsTooth(asset.Surface[ri].U,asset.Surface[ri].V))continue;
            float[] target=asset.Positions[ri]; if(Math.Abs(target[0]-center[0])>2.6f||Math.Abs(target[2]-center[2])>1.3f||target[1]<center[1]-0.4f)continue;
            float[] aligned=[target[0]-map.HeadShift[0],target[1]-map.HeadShift[1],target[2]-map.HeadShift[2]]; var old=ReadPosition(positions,id); float d=Dist2(old,aligned);
            if(d>1e-6f&&d<1f){WritePosition(positions,id,aligned);lips++;}
        }
        var correspondence=map.Correspondence.ToDictionary(x=>x.ModVertex,x=>x.ReferenceVertex);
        var candidates=partition.TeethCandidates.Where(id=>TryUv(partition.Texcoords,id,out var uv)&&IsTooth(uv[0],uv[1])).ToHashSet();
        var parent=candidates.ToDictionary(x=>x,x=>x);
        uint Root(uint id){while(parent[id]!=id)id=parent[id];return id;}
        for(int o=0;o+12<=indexBuffer.Length;o+=12){uint a=BinaryPrimitives.ReadUInt32LittleEndian(indexBuffer.Slice(o,4)),b=BinaryPrimitives.ReadUInt32LittleEndian(indexBuffer.Slice(o+4,4)),c=BinaryPrimitives.ReadUInt32LittleEndian(indexBuffer.Slice(o+8,4));if(!candidates.Contains(a)||!candidates.Contains(b)||!candidates.Contains(c))continue;uint root=Root(a);parent[Root(b)]=root;parent[Root(c)]=root;}
        foreach(var group in candidates.GroupBy(Root))
        {
            var ids=group.ToArray();if(ids.Length<20)continue;var deltas=new List<float[]>();
            foreach(uint id in ids){if(!correspondence.TryGetValue(id,out int ri)||asset.Surface[ri].Component!=faceComponent){deltas.Clear();break;}var p=ReadPosition(positions,id);deltas.Add(Enumerable.Range(0,3).Select(a=>asset.Positions[ri][a]-map.HeadShift[a]-p[a]).ToArray());}
            if(deltas.Count!=ids.Length)continue;float[] mean=Enumerable.Range(0,3).Select(a=>deltas.Average(d=>d[a])).ToArray();float variance=deltas.Average(d=>Dist2(d,mean));float mag=Dist2(mean,[0,0,0]);if(variance>1e-6f||mag<=1e-8f||mag>=0.15f*0.15f)continue;
            foreach(uint id in ids){var p=ReadPosition(positions,id);for(int a=0;a<3;a++)p[a]+=mean[a];WritePosition(positions,id,p);rigid++;}
        }
        return(lips,rigid);
    }

    public static int RepairFaceColorAligned(ShapeKeyReferenceAsset asset,ReadOnlySpan<byte> positions,ReadOnlySpan<byte> texcoords,IEnumerable<uint> candidates,uint faceComponent,float[] headShift,Span<byte> colors)
    {
        if(asset.Colors.Length!=asset.Positions.Length||asset.Surface.Length!=asset.Positions.Length||headShift.Length!=3)return 0;
        var refs=Enumerable.Range(0,asset.Surface.Length).Where(i=>asset.Surface[i].Component==faceComponent).ToArray();if(refs.Length==0)return 0;
        int changed=0;
        foreach(uint id in candidates){if(!TryUv(texcoords,id,out var uv)||!TryPosition(positions,id,out var p))continue;int colorOffset=checked((int)id*4);if(colorOffset+4>colors.Length)continue;
            int best=-1;float bestScore=float.MaxValue;foreach(int ri in refs){var ru=asset.Surface[ri];float ud=(uv[0]-ru.U)*(uv[0]-ru.U)+(uv[1]-ru.V)*(uv[1]-ru.V);var rp=asset.Positions[ri];float[] aligned=[p[0]+headShift[0],p[1]+headShift[1],p[2]+headShift[2]];float pd=Dist2(aligned,rp);float score=float.MaxValue;
                if(ud<=1e-6f&&pd<=1f)score=ud+pd*1e-8f;else if(ud<=2.25e-4f&&pd<=0.0625f)score=ud+0.01f*pd;if(score<bestScore){best=ri;bestScore=score;}}
            if(best<0&&uv[0]>0&&uv[0]<0.15f&&uv[1]>=0.45f&&uv[1]<=0.60f){foreach(int ri in refs){var ru=asset.Surface[ri];if(ru.U<=0||ru.U>=0.15f||ru.V<0.45f||ru.V>0.60f)continue;float pd=Dist2([p[0]+headShift[0],p[1]+headShift[1],p[2]+headShift[2]],asset.Positions[ri]);if(pd<=0.0025f&&pd<bestScore){best=ri;bestScore=pd;}}}
            if(best>=0){var color=asset.Colors[best];if(color.Length>=4&&!colors.Slice(colorOffset,4).SequenceEqual(color)){color.AsSpan(0,4).CopyTo(colors.Slice(colorOffset,4));changed++;}}
        }return changed;
    }

    public static int RepairHairFrame(ShapeKeyReferenceAsset asset,ReadOnlySpan<byte> positions,ReadOnlySpan<byte> texcoords,IEnumerable<uint> hairVertices,Span<byte> vectors)
    {
        if(asset.Vectors.Length!=asset.Positions.Length||asset.Surface.Length!=asset.Positions.Length)return 0;int changed=0;
        foreach(uint id in hairVertices){if(!TryPosition(positions,id,out var p)||!TryUv(texcoords,id,out var uv))continue;int o=checked((int)id*8);if(o+8>vectors.Length)continue;int best=-1;float bestD=1e-6f;
            for(int ri=0;ri<asset.Positions.Length;ri++){if(asset.Surface[ri].Component!=0)continue;var rp=asset.Positions[ri];float d=Dist2(p,rp);var ru=asset.Surface[ri];float ud=(uv[0]-ru.U)*(uv[0]-ru.U)+(uv[1]-ru.V)*(uv[1]-ru.V);if(d>=bestD||ud>=1e-8f)continue;var reference=asset.Vectors[ri];if(reference.Length<8)continue;bool normalClose=true;for(int a=4;a<=6;a++)if(Math.Abs(unchecked((sbyte)vectors[o+a])-unchecked((sbyte)reference[a]))>2)normalClose=false;if(normalClose){best=ri;bestD=d;}}
            if(best>=0){var reference=asset.Vectors[best];bool differs=false;foreach(int a in new[]{0,1,2,3,7})if(vectors[o+a]!=reference[a]){vectors[o+a]=reference[a];differs=true;}if(differs)changed++;}
        }return changed;
    }

    public static int RepairSkinToothRed(Span<byte> colors,ReadOnlySpan<byte> texcoords,IEnumerable<uint> teeth)
    {int changed=0;foreach(uint id in teeth){if(!TryUv(texcoords,id,out var uv)||!IsTooth(uv[0],uv[1]))continue;int o=checked((int)id*4);if(o+4<=colors.Length&&colors[o]!=255){colors[o]=255;changed++;}}return changed;}

    private static bool IsTooth(float u,float v)=>u>0.35f&&u<0.65f&&v>0.93f&&v<1f;
    private static bool TryPosition(ReadOnlySpan<byte>b,uint id,out float[] p){int o=checked((int)id*12);if(o<0||o>b.Length-12){p=[];return false;}p=ShapeKeyTransplant.ReadPosition(b,(int)id);return p.All(float.IsFinite);}
    private static float[] ReadPosition(ReadOnlySpan<byte>b,uint id)=>ShapeKeyTransplant.ReadPosition(b,(int)id);
    private static void WritePosition(Span<byte>b,uint id,float[]p){int o=checked((int)id*12);for(int a=0;a<3;a++)BinaryPrimitives.WriteInt32LittleEndian(b.Slice(o+a*4,4),BitConverter.SingleToInt32Bits(p[a]));}
    private static bool TryUv(ReadOnlySpan<byte>b,uint id,out float[] uv){int o=checked((int)id*16);if(o<0||o>b.Length-4){uv=[];return false;}uv=[(float)BitConverter.UInt16BitsToHalf(BinaryPrimitives.ReadUInt16LittleEndian(b.Slice(o,2))),(float)BitConverter.UInt16BitsToHalf(BinaryPrimitives.ReadUInt16LittleEndian(b.Slice(o+2,2)))];return uv.All(float.IsFinite);}
    private static float Dist2(float[]a,float[]b)=>(a[0]-b[0])*(a[0]-b[0])+(a[1]-b[1])*(a[1]-b[1])+(a[2]-b[2])*(a[2]-b[2]);
}
