// Adapted from Moonholder Wuwa Mod Fixer v3.8.0.
// Original Author: Moonholder
// Original Project: https://github.com/Moonholder/Wuwa_Mod_Fixer
// Original License: GNU General Public License v3.0
// C# port for Woju MOD Fixer. Preserve this notice when redistributing.

using System.Buffers.Binary;

namespace WuWa_MOD_WojuFixer.Core.RoverFix.ShapeKey;

public sealed record TransplantedShapeKeyChannel(int Channel, uint[] VertexIds, ushort[] Values, int Matched, int ReferenceLength);

public sealed class ComponentPartition
{
    public List<uint> FaceCandidates { get; init; } = [];
    public List<uint> EyesCandidates { get; init; } = [];
    public List<uint> TeethCandidates { get; init; } = [];
    public List<uint> HairCandidates { get; init; } = [];
    public byte[] Texcoords { get; init; } = [];
    public Dictionary<uint, float[]> MouthMotion { get; } = [];

    public ComponentPartition WithMouthMotion(ReadOnlySpan<byte> ids, ReadOnlySpan<byte> values)
    {
        var result = new ComponentPartition { FaceCandidates = [.. FaceCandidates], EyesCandidates = [.. EyesCandidates], TeethCandidates = [.. TeethCandidates], HairCandidates = [.. HairCandidates], Texcoords = Texcoords };
        foreach (var item in MouthMotion) result.MouthMotion[item.Key] = item.Value;
        int count = Math.Min(ids.Length / 4, values.Length / 12);
        for (int i = 0; i < count; i++)
        {
            uint id = BinaryPrimitives.ReadUInt32LittleEndian(ids.Slice(i * 4, 4));
            int uvOffset = checked((int)id * 16);
            if (uvOffset + 4 > Texcoords.Length) continue;
            float u = Half(Texcoords.AsSpan(uvOffset, 2));
            float v = Half(Texcoords.AsSpan(uvOffset + 2, 2));
            if (u is > 0.4f and < 0.6f && ((v >= 0.90f && v < 0.93f) || (v >= 0.68f && v < 0.72f)))
            {
                var motion = new float[3];
                for (int axis = 0; axis < 3; axis++) motion[axis] = Half(values.Slice(i * 12 + axis * 2, 2));
                result.MouthMotion[id] = motion;
            }
        }
        return result;
    }

    private static float Half(ReadOnlySpan<byte> bytes) => (float)BitConverter.UInt16BitsToHalf(BinaryPrimitives.ReadUInt16LittleEndian(bytes));
}

public sealed class SurfaceTransfer
{
    public List<(uint ModVertex, int ReferenceVertex)> Correspondence { get; init; } = [];
    public List<uint> Vertices { get; init; } = [];
    public List<TransplantedShapeKeyChannel> Channels { get; init; } = [];
    public float[] HeadShift { get; init; } = [0, 0, 0];
    public float UvCoverage { get; init; }
    public bool UvUntrusted { get; init; }
    public HashSet<uint> UvMatched { get; init; } = [];
}

/// <summary>Position/UV based reference correspondence and expression transfer.</summary>
public static class ShapeKeyTransplant
{
    private sealed class Grid
    {
        private readonly float _cell;
        private readonly Dictionary<(int X,int Y,int Z), List<int>> _cells = [];
        public Grid(IReadOnlyList<float[]> points, float cell)
        {
            _cell = cell;
            for (int i = 0; i < points.Count; i++) { var k = Key(points[i]); if (!_cells.TryGetValue(k, out var list)) _cells[k] = list = []; list.Add(i); }
        }
        private (int,int,int) Key(float[] p) => ((int)MathF.Floor(p[0]/_cell),(int)MathF.Floor(p[1]/_cell),(int)MathF.Floor(p[2]/_cell));
        public IEnumerable<(int Index,float DistanceSquared)> Within(float[] p,float radius)
        {
            var (x,y,z)=Key(p); int d=(int)MathF.Ceiling(radius/_cell); float r2=radius*radius;
            for(int dx=-d;dx<=d;dx++) for(int dy=-d;dy<=d;dy++) for(int dz=-d;dz<=d;dz++)
                if(_cells.TryGetValue((x+dx,y+dy,z+dz),out var ids)) foreach(int i in ids) yield return (i,0); // exact distance is computed by caller
        }
    }

    public static SurfaceTransfer? TransferLegacySurface(ShapeKeyReferenceAsset asset, ReadOnlySpan<byte> modPositions, ComponentPartition partition, uint faceComponent, uint eyeComponent)
    {
        if (asset.Surface.Length != asset.Positions.Length || partition.Texcoords.Length == 0 || modPositions.Length % 12 != 0) return null;
        int modCount=modPositions.Length/12;
        var faceRefs=Enumerable.Range(0,asset.Surface.Length).Where(i=>asset.Surface[i].Component==faceComponent).ToArray();
        var eyeRefs=Enumerable.Range(0,asset.Surface.Length).Where(i=>asset.Surface[i].Component==eyeComponent).ToArray();
        var teethRefs=faceRefs.Where(i=>IsTooth(asset.Surface[i].U,asset.Surface[i].V)).ToArray();
        var skinRefs=faceRefs.Except(teethRefs).ToArray();
        var mapping=new List<(uint ModVertex,int ReferenceVertex)>(); var uvMatched=new HashSet<uint>();
        var shifts=new List<float[]>(); int uvHits=0, faceCount=0;
        foreach(var (candidates,refs,isFace) in new[]{(partition.FaceCandidates,skinRefs.Length>0?skinRefs:faceRefs,true),(partition.TeethCandidates,teethRefs.Length>0?teethRefs:faceRefs,false),(partition.EyesCandidates,eyeRefs,false)})
        {
            if(candidates.Count==0||refs.Length==0) continue;
            foreach(uint id in candidates)
            {
                if(id>=modCount) continue;
                float[] p=ReadPosition(modPositions,(int)id); int uvOff=checked((int)id*16); if(uvOff+4>partition.Texcoords.Length) continue;
                float u=Half(partition.Texcoords.AsSpan(uvOff,2)),v=Half(partition.Texcoords.AsSpan(uvOff+2,2)); if(!float.IsFinite(u)||!float.IsFinite(v)||p.Any(x=>!float.IsFinite(x))) continue;
                if(isFace) faceCount++;
                int best=-1; float bestScore=float.MaxValue; bool exactUv=false;
                foreach(int ri in refs)
                {
                    var rp=asset.Positions[ri]; float d=Dist2(p,rp); var ruv=asset.Surface[ri]; float ud=(ruv.U-u)*(ruv.U-u)+(ruv.V-v)*(ruv.V-v);
                    if(ud<1e-6f && d<4f && d<bestScore){best=ri;bestScore=d;exactUv=true;}
                }
                if(best<0) foreach(int ri in refs) { float d=Dist2(p,asset.Positions[ri]); if(d<0.35f*0.35f && d<bestScore){best=ri;bestScore=d;} }
                if(best>=0){mapping.Add((id,best));if(exactUv){uvHits++;uvMatched.Add(id);} if(isFace) shifts.Add(Enumerable.Range(0,3).Select(a=>asset.Positions[best][a]-p[a]).ToArray());}
            }
        }
        mapping=mapping.OrderBy(x=>x.ModVertex).GroupBy(x=>x.ModVertex).Select(g=>g.First()).ToList();
        if(mapping.Count==0) return null;
        float[] shift=new float[3]; if(shifts.Count>0) for(int a=0;a<3;a++){var vals=shifts.Select(x=>x[a]).Order().ToArray();shift[a]=vals[vals.Length/2];}
        if(shift.Sum(x=>x*x)<=0.0001f) Array.Clear(shift);
        float coverage=faceCount==0?1f:(float)uvHits/faceCount;
        var channels=new List<TransplantedShapeKeyChannel>();
        foreach(var ch in asset.Channels)
        {
            var lookup=new Dictionary<uint,int>(); for(int i=0;i<ch.VertexIds.Length;i++) lookup[ch.VertexIds[i]]=i;
            var ids=new List<uint>(); var values=new List<ushort>();
            foreach(var (modId,refId) in mapping) if(lookup.TryGetValue((uint)refId,out int vi)) { ids.Add(modId); values.AddRange(ch.Values.AsSpan(vi*6,6).ToArray()); }
            // Moonholder's shared-surface transfer reports the mapped reference subset as its denominator.
            channels.Add(new(ch.Channel,ids.ToArray(),values.ToArray(),ids.Count,ids.Count));
        }
        return new SurfaceTransfer{Correspondence=mapping,Vertices=mapping.Select(x=>x.ModVertex).ToList(),Channels=channels,HeadShift=shift,UvCoverage=coverage,UvUntrusted=coverage<0.90f,UvMatched=uvMatched};
    }

    public static IReadOnlyList<TransplantedShapeKeyChannel> Transplant(ShapeKeyReferenceAsset asset, ReadOnlySpan<byte> modPositions, IReadOnlyList<uint> candidates, IReadOnlyList<int> channels, float tolerance, ComponentPartition? partition=null)
    {
        if(modPositions.Length%12!=0) throw new InvalidDataException("Position buffer must use a 12-byte stride.");
        var output=new List<TransplantedShapeKeyChannel>(); int count=modPositions.Length/12;
        var candidateIds=candidates.Where(x=>x<count).Distinct().ToArray(); var positions=new float[candidateIds.Length][]; for(int i=0;i<candidateIds.Length;i++) positions[i]=ReadPosition(modPositions,(int)candidateIds[i]);
        var grid=positions.Length==0?null:new Grid(positions,Math.Max(tolerance,0.5f));
        foreach(int channelId in channels)
        {
            var source=asset.FindChannel(channelId); if(source is null) continue;
            var ids=new SortedDictionary<uint,ushort[]>();
            for(int i=0;i<source.VertexIds.Length;i++)
            {
                uint refId=source.VertexIds[i]; if(refId>=asset.Positions.Length) continue;
                float[] rp=asset.Positions[refId]; int best=-1; float bestD=tolerance*tolerance;
                if(grid is not null) foreach(var (j,_) in grid.Within(rp,tolerance)) {float d=Dist2(rp,positions[j]); if(d<bestD){best=j;bestD=d;}}
                if(best>=0){uint id=candidateIds[best]; ids[id]=source.Values.AsSpan(i*6,6).ToArray();}
            }
            var outIds=ids.Keys.ToArray(); output.Add(new(channelId,outIds,outIds.SelectMany(id=>ids[id]).ToArray(),outIds.Length,source.VertexIds.Length));
        }
        return output;
    }

    public static bool ShouldReplaceChannel(ShapeKeyChannelData existing, TransplantedShapeKeyChannel incoming, bool force)
    {
        if(force) return true;
        if(incoming.Matched==0 || incoming.ReferenceLength==0 || (float)incoming.Matched/incoming.ReferenceLength<0.50f) return false;
        if(existing.VertexCount<=2) return true;
        var a=existing.Vertices.Select(v=>v.VertexId).ToHashSet(); var b=incoming.VertexIds.ToHashSet();
        int intersection=a.Intersect(b).Count(); int union=a.Union(b).Count();
        return union==0 || (float)intersection/union<0.30f;
    }

    private static bool IsTooth(float u,float v)=>u>=0.35f&&u<=0.65f&&v>=0.93f&&v<=1.05f;
    internal static float[] ReadPosition(ReadOnlySpan<byte> bytes,int id)=>[BitConverter.ToSingle(bytes.Slice(id*12,4)),BitConverter.ToSingle(bytes.Slice(id*12+4,4)),BitConverter.ToSingle(bytes.Slice(id*12+8,4))];
    internal static float Dist2(float[] a,float[] b)=>(a[0]-b[0])*(a[0]-b[0])+(a[1]-b[1])*(a[1]-b[1])+(a[2]-b[2])*(a[2]-b[2]);
    private static float Half(ReadOnlySpan<byte> b)=>(float)BitConverter.UInt16BitsToHalf(BinaryPrimitives.ReadUInt16LittleEndian(b));
}
