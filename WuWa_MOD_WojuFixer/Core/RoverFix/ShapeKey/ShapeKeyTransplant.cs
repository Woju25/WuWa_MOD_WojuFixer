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
        if (asset.Surface.Length != asset.Positions.Length || partition.Texcoords.Length == 0 || modPositions.Length % 12 != 0)
            return null;

        // Port of Moonholder v3.8.0 transfer_legacy_surface:
        // determine a robust head translation independently for each partition,
        // then match by aligned position and UV with dedicated seam/lip rules.
        var faceAll = Enumerable.Range(0, asset.Surface.Length).Where(i => asset.Surface[i].Component == faceComponent).ToArray();
        bool Tooth(float u, float v) => u >= 0.35f && u <= 0.65f && v >= 0.93f && v <= 1.05f;
        var faceSkin = faceAll.Where(i => !Tooth(asset.Surface[i].U, asset.Surface[i].V)).ToArray();
        var teeth = faceAll.Where(i => Tooth(asset.Surface[i].U, asset.Surface[i].V)).ToArray();
        var eyes = Enumerable.Range(0, asset.Surface.Length).Where(i => asset.Surface[i].Component == eyeComponent).ToArray();
        var mapping = new List<(uint ModVertex, int ReferenceVertex)>();
        var uvMatched = new HashSet<uint>();
        var mouth = new Dictionary<uint, float[]>();
        foreach (var item in partition.MouthMotion) mouth[item.Key] = item.Value;
        if (asset.FindChannel(44) is { } mouthChannel)
            for (int i = 0; i < mouthChannel.VertexIds.Length; i++)
                mouth[mouthChannel.VertexIds[i]] = Enumerable.Range(0, 3)
                    .Select(a => (float)BitConverter.UInt16BitsToHalf(mouthChannel.Values[i * 6 + a])).ToArray();

        float[] faceShift = [0, 0, 0];
        float faceCoverage = 1f;
        bool faceUntrusted = false;
        var parts = new[]
        {
            (IsFace: true, Candidates: partition.FaceCandidates, Refs: faceSkin.Length == 0 ? faceAll : faceSkin),
            (IsFace: false, Candidates: partition.TeethCandidates, Refs: teeth.Length == 0 ? faceAll : teeth),
            (IsFace: false, Candidates: partition.EyesCandidates, Refs: eyes)
        };

        foreach (var part in parts)
        {
            if (part.Candidates.Count == 0 || part.Refs.Length == 0) continue;
            var refs = part.Refs;
            var spatialCells = new Dictionary<(int X, int Y, int Z), List<int>>();
            var uvCells = new Dictionary<(int X, int Y), List<int>>();
            static int Cell(float x, float size) => (int)MathF.Floor(x / size);
            for (int i = 0; i < refs.Length; i++)
            {
                var p = asset.Positions[refs[i]];
                var uv = asset.Surface[refs[i]];
                var sk = (Cell(p[0], .35f), Cell(p[1], .35f), Cell(p[2], .35f));
                if (!spatialCells.TryGetValue(sk, out var sl)) spatialCells[sk] = sl = [];
                sl.Add(i);
                var uk = (Cell(uv.U, .001f), Cell(uv.V, .001f));
                if (!uvCells.TryGetValue(uk, out var ul)) uvCells[uk] = ul = [];
                ul.Add(i);
            }
            IEnumerable<int> Nearby(Dictionary<(int X, int Y, int Z), List<int>> cells, float[] p, float radius)
            {
                int d = (int)MathF.Ceiling(radius / .35f);
                int x = Cell(p[0], .35f), y = Cell(p[1], .35f), z = Cell(p[2], .35f);
                for (int dx = -d; dx <= d; dx++)
                    for (int dy = -d; dy <= d; dy++)
                        for (int dz = -d; dz <= d; dz++)
                            if (cells.TryGetValue((x + dx, y + dy, z + dz), out var found))
                                foreach (int i in found)
                                    if (Dist2(asset.Positions[refs[i]], p) <= radius * radius) yield return i;
            }
            IEnumerable<int> NearbyUv(float u, float v)
            {
                int x = Cell(u, .001f), y = Cell(v, .001f);
                for (int dx = -1; dx <= 1; dx++)
                    for (int dy = -1; dy <= 1; dy++)
                        if (uvCells.TryGetValue((x + dx, y + dy), out var found))
                            foreach (int i in found)
                            {
                                var ruv = asset.Surface[refs[i]];
                                if ((ruv.U-u)*(ruv.U-u)+(ruv.V-v)*(ruv.V-v) <= .001f*.001f) yield return i;
                            }
            }

            var parsed = new List<(uint Id, float[] P, float U, float V)>();
            var spatialDeltas = new[] { new List<float>(), new List<float>(), new List<float>() };
            var uvDeltas = new[] { new List<float>(), new List<float>(), new List<float>() };
            int uvHits = 0;
            foreach (uint id in part.Candidates)
            {
                if (id >= modPositions.Length / 12 || (long)id * 16 + 4 > partition.Texcoords.Length) continue;
                float[] p = ReadPosition(modPositions, (int)id);
                int uo = checked((int)id * 16);
                float u = Half(partition.Texcoords.AsSpan(uo, 2)), v = Half(partition.Texcoords.AsSpan(uo + 2, 2));
                if (!p.All(float.IsFinite) || !float.IsFinite(u) || !float.IsFinite(v)) continue;
                parsed.Add((id, p, u, v));

                int? spatialBest = null; float spatialBestD = float.MaxValue;
                foreach (int j in Nearby(spatialCells, p, .35f))
                {
                    float d = Dist2(asset.Positions[refs[j]], p);
                    if (d < spatialBestD) { spatialBest = refs[j]; spatialBestD = d; }
                }
                if (spatialBest.HasValue)
                    for (int a = 0; a < 3; a++) spatialDeltas[a].Add(asset.Positions[spatialBest.Value][a] - p[a]);

                int? uvBest = null; float uvBestD = float.MaxValue;
                foreach (int j in NearbyUv(u, v))
                {
                    int ri = refs[j]; var ruv = asset.Surface[ri];
                    float ud = (ruv.U-u)*(ruv.U-u)+(ruv.V-v)*(ruv.V-v);
                    float d = Dist2(asset.Positions[ri], p);
                    if (ud < 1e-8f && d < 4f && d < uvBestD) { uvBest = ri; uvBestD = d; }
                }
                if (uvBest.HasValue)
                {
                    uvHits++;
                    for (int a = 0; a < 3; a++) uvDeltas[a].Add(asset.Positions[uvBest.Value][a] - p[a]);
                }
            }

            int minSamples = Math.Max(parsed.Count / 4, 1);
            var deltaSource = spatialDeltas[0].Count >= minSamples ? spatialDeltas :
                uvDeltas[0].Count >= minSamples ? uvDeltas : null;
            float[] shift = [0, 0, 0];
            if (deltaSource is not null)
                for (int a = 0; a < 3; a++)
                {
                    var sorted = deltaSource[a].Order().ToArray();
                    // Match Moonholder median_f32 exactly: for an even sample count,
                    // select the upper middle element (len / 2), do not average the pair.
                    shift[a] = sorted[sorted.Length / 2];
                }
            if (shift.Sum(x => x*x) <= .0001f) Array.Clear(shift);
            float coverage = (float)uvHits / Math.Max(parsed.Count, 1);
            bool uvUntrusted = coverage < .90f;
            if (part.IsFace) { faceShift = shift; faceCoverage = coverage; faceUntrusted = uvUntrusted; }

            foreach (var item in parsed)
            {
                float[] aligned = [item.P[0]+shift[0], item.P[1]+shift[1], item.P[2]+shift[2]];
                var nearby = Nearby(spatialCells, aligned, .35f).Concat(NearbyUv(item.U, item.V)).Distinct().Order().ToArray();
                (int Ref, float Motion, float Distance)? anatomical = null;
                (int Ref, float Uv, float Distance)? exact = null;
                (int Ref, float Distance)? tightUv = null, tightNearest = null, uvMatch = null, nearest = null;
                foreach (int j in nearby)
                {
                    int ri = refs[j]; float d = Dist2(asset.Positions[ri], aligned);
                    var ruv = asset.Surface[ri]; float u = (ruv.U-item.U)*(ruv.U-item.U)+(ruv.V-item.V)*(ruv.V-item.V);
                    if (d < .35f*.35f && u < 1e-6f && mouth.TryGetValue(item.Id, out var hint))
                    {
                        var refMotion = new float[3];
                        // Channel 44 is sparse; absent reference vertices are neutral.
                        var source44 = asset.FindChannel(44);
                        if (source44 is not null)
                        {
                            int ix = Array.IndexOf(source44.VertexIds, (uint)ri);
                            if (ix >= 0) for (int a=0;a<3;a++) refMotion[a]=(float)BitConverter.UInt16BitsToHalf(source44.Values[ix*6+a]);
                        }
                        float me = Enumerable.Range(0,3).Sum(a => (hint[a]-refMotion[a])*(hint[a]-refMotion[a]));
                        if (!anatomical.HasValue || (me,d).CompareTo((anatomical.Value.Motion, anatomical.Value.Distance)) < 0)
                            anatomical = (ri,me,d);
                    }
                    if (d < 1e-6f && (!exact.HasValue || (u,d).CompareTo((exact.Value.Uv, exact.Value.Distance)) < 0)) exact=(ri,u,d);
                    if (u < 1e-8f && d < .06f*.06f && (!tightUv.HasValue || d < tightUv.Value.Distance)) tightUv=(ri,d);
                    if (d < .05f*.05f && (!tightNearest.HasValue || d < tightNearest.Value.Distance)) tightNearest=(ri,d);
                    if (u < 1e-8f && d < 4f && (!uvMatch.HasValue || d < uvMatch.Value.Distance)) uvMatch=(ri,d);
                    if (d < .35f*.35f && (!nearest.HasValue || d < nearest.Value.Distance)) nearest=(ri,d);
                }
                if (anatomical.HasValue || (exact.HasValue && exact.Value.Uv < 1e-6f) || tightUv.HasValue || (!part.IsFace && uvMatch.HasValue))
                    uvMatched.Add(item.Id);
                var picked = !uvUntrusted
                    ? anatomical?.Ref ?? exact?.Ref ?? uvMatch?.Ref ?? nearest?.Ref
                    : anatomical?.Ref ?? exact?.Ref ?? tightUv?.Ref ?? tightNearest?.Ref ?? uvMatch?.Ref ?? nearest?.Ref;
                if (picked.HasValue) mapping.Add((item.Id,picked.Value));
            }
        }

        mapping = mapping.OrderBy(x => x.ModVertex).GroupBy(x => x.ModVertex).Select(g => g.First()).ToList();
        if (mapping.Count == 0) return null;
        var channels = new List<TransplantedShapeKeyChannel>();
        int maxChannel = asset.Channels.Length == 0 ? 146 : asset.Channels.Max(x => x.Channel);
        var channelLookups = asset.Channels.ToDictionary(ch => ch.Channel, ch =>
        {
            var d = new Dictionary<uint, int>();
            for (int i=0;i<ch.VertexIds.Length;i++) d[ch.VertexIds[i]]=i;
            return (Channel:ch, Lookup:d);
        });
        for (int channel=0; channel<=maxChannel; channel++)
        {
            channelLookups.TryGetValue(channel, out var entry);
            var ids = new List<uint>(); var values = new List<ushort>();
            foreach (var (modId, refId) in mapping)
            {
                if (entry.Channel is null || !entry.Lookup.TryGetValue((uint)refId, out int vi)) continue;
                var chunk = entry.Channel.Values.AsSpan(vi*6,6);
                if (chunk.ToArray().Any(v => (v & 0x7fff) != 0)) { ids.Add(modId); values.AddRange(chunk.ToArray()); }
            }
            channels.Add(new(channel,ids.ToArray(),values.ToArray(),ids.Count,ids.Count));
        }
        return new SurfaceTransfer
        {
            Correspondence=mapping, Vertices=mapping.Select(x=>x.ModVertex).ToList(), Channels=channels,
            HeadShift=faceShift, UvCoverage=faceCoverage, UvUntrusted=faceUntrusted, UvMatched=uvMatched
        };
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
