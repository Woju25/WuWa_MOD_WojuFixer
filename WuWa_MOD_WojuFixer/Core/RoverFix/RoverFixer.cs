// Adapted from Moonholder Wuwa Mod Fixer v3.8.0.
// Original Author: Moonholder
// Original Project: https://github.com/Moonholder/Wuwa_Mod_Fixer
// Original License: GNU General Public License v3.0
// C# port for Woju MOD Fixer. Preserve this notice when redistributing.

using System.Text.RegularExpressions;
using WuWa_MOD_WojuFixer.Core.RoverFix.Configuration;
using WuWa_MOD_WojuFixer.Core.RoverFix.ShapeKey;

namespace WuWa_MOD_WojuFixer.Core.RoverFix;

public sealed class RoverFixRequest
{
    public required RoverProfileDefinition Profile { get; init; }
    public required byte[] OffsetBuffer { get; init; }
    public required byte[] VertexIdBuffer { get; init; }
    public required byte[] VertexOffsetBuffer { get; init; }
    public required byte[] PositionBuffer { get; init; }
    public byte[] TexcoordBuffer { get; init; }=[];
    public byte[] IndexBuffer { get; init; }=[];
    public byte[] ColorBuffer { get; init; }=[];
    public byte[] VectorBuffer { get; init; }=[];
    public IReadOnlyList<ComponentDrawRange> DrawRanges { get; init; }=[];
    public required byte[] ReferenceAssetBytes { get; init; }
    public IReadOnlyList<int> TransplantChannels { get; init; }=[];
    public IReadOnlySet<int> ForceTransplantChannels { get; init; }=new HashSet<int>();
    public IReadOnlySet<int> CustomChannelIds { get; init; }=new HashSet<int>();
    public IReadOnlyDictionary<int,IReadOnlyList<ShapeKeyRemapTarget>> ExpressionRemap { get; init; }=new Dictionary<int,IReadOnlyList<ShapeKeyRemapTarget>>();
    public string IniText { get; init; }="";
    public RoverHairSplitOptions? HairSplitOptions { get; init; }
}
public sealed record RoverFixResult(byte[] OffsetBuffer,byte[] VertexIdBuffer,byte[] VertexOffsetBuffer,byte[] PositionBuffer,byte[] ColorBuffer,byte[] VectorBuffer,string IniText,bool Changed,IReadOnlyList<string> Diagnostics);

/// <summary>In-memory Rover ShapeKey pipeline. Callers own backup and atomic file writes.</summary>
public static class RoverFixer
{
    public static RoverFixResult Run(RoverFixRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);var log=new List<string>();
        var layout=ShapeKeyBufferCodec.DetectLayout(request.OffsetBuffer);
        if(layout==ShapeKeyBufferLayout.Malformed)throw new InvalidDataException("Unsupported or malformed ShapeKeyOffset layout.");
        // A single 512-byte batch is the source tool's legacy batch layout, not a flat offset table.
        // It is still parseable and must be rebuilt into the same 128-slot batch structure.
        if(layout==ShapeKeyBufferLayout.Legacy)log.Add("Detected single-batch legacy ShapeKey layout; rebuilding its 127 channels.");
        var asset=SkRefParser.Parse(request.ReferenceAssetBytes);
        if(asset.RigKind!=RoverRigKind.Unspecified&&asset.RigKind!=request.Profile.RigKind)throw new InvalidDataException("Reference asset rig does not match the selected Rover profile.");
        var batches=ShapeKeyBufferCodec.ReadBatches(request.OffsetBuffer,request.VertexIdBuffer,request.VertexOffsetBuffer,request.Profile.OffsetStride);
        var channelMap=new Dictionary<int,ShapeKeyChannelData>();
        foreach(var batch in batches)foreach(var ch in batch.Channels)channelMap[ch.ChannelIndex]=ch;
        channelMap=LegacyShapeKeyNormalizer.RelocateLegacyChestChannels(channelMap,request.PositionBuffer).ToDictionary(x=>x.Key,x=>x.Value);
        LegacyShapeKeyNormalizer.NormalizeHorizontalGaze(channelMap);
        // Moonholder applies expression remapping to legacy layouts only.
        // Modern multi-batch layouts already carry authoritative channel placement.
        if(layout==ShapeKeyBufferLayout.Legacy && request.ExpressionRemap.Count>0)
        {
            channelMap=ShapeKeyExpressionRemapper.Apply(channelMap,request.ExpressionRemap,request.PositionBuffer,request.CustomChannelIds).ToDictionary(x=>x.Key,x=>x.Value);
            log.Add($"Applied legacy expression remapping; highest channel: {channelMap.Keys.DefaultIfEmpty(0).Max()}.");
        }
        var partition=ShapeKeyPartition.Extract(request.IndexBuffer,request.TexcoordBuffer,request.DrawRanges,request.Profile);
        // Moonholder's legacy reference path uses channel 44 as authored mouth-motion
        // evidence to disambiguate coincident upper/lower inner-lip vertices.
        if(partition is not null && channelMap.TryGetValue(44, out var mouthChannel) && request.Profile.OffsetStride == 12)
        {
            var mouthIds = mouthChannel.Vertices.SelectMany(v => BitConverter.GetBytes(v.VertexId)).ToArray();
            var mouthValues = mouthChannel.Vertices.SelectMany(v => v.Displacement).ToArray();
            partition = partition.WithMouthMotion(mouthIds, mouthValues);
        }
        var candidates=channelMap.Values.SelectMany(c=>c.Vertices).Select(v=>v.VertexId).Distinct().ToArray();
        var configuredChannels=request.TransplantChannels.Count>0?request.TransplantChannels:request.Profile.TransplantChannels;
        var forceChannels=request.ForceTransplantChannels.Count>0?request.ForceTransplantChannels:request.Profile.ForceTransplantChannels;
        var legacyForce=request.Profile.LegacyForceTransplantChannels;
        var activeForce=layout==ShapeKeyBufferLayout.Legacy&&legacyForce.Count>0?legacyForce:forceChannels;
        var transplantChannels=configuredChannels.Concat(activeForce).Distinct().ToArray();
        if(transplantChannels.Length>0)
        {
            // Match Moonholder reference_channels(): for UV-aware Rover assets,
            // transfer the entire neutral face/eye surface once and sample every
            // selected expression through that shared correspondence. Fall back
            // to partitioned positional matching only for channels not present
            // in the surface transfer or when no surface map can be built.
            var surfaceTransfer = partition is null ? null :
                ShapeKeyTransplant.TransferLegacySurface(asset, request.PositionBuffer, partition,
                    request.Profile.FaceComponent, request.Profile.EyeComponent);
            var surfaceChannels = surfaceTransfer?.Channels
                .Where(x => transplantChannels.Contains(x.Channel))
                .ToDictionary(x => x.Channel) ?? new Dictionary<int, TransplantedShapeKeyChannel>();
            var remainingChannels = transplantChannels.Where(x => !surfaceChannels.ContainsKey(x)).ToArray();
            var incoming = new List<TransplantedShapeKeyChannel>(surfaceChannels.Values);
            if(remainingChannels.Length>0)
                incoming.AddRange(ShapeKeyTransplant.Transplant(asset,request.PositionBuffer,candidates,remainingChannels,request.Profile.TransplantTolerance,partition));
            foreach(var item in incoming)
            {
                if(request.CustomChannelIds.Contains(item.Channel)) continue;
                // Moonholder accepts a reference channel only when at least half
                // of its reference vertices were transferred.
                if(item.ReferenceLength>0 && (float)item.Matched/item.ReferenceLength<0.50f) continue;
                var replacement=new ShapeKeyChannelData{ChannelIndex=item.Channel};
                for(int i=0;i<item.VertexIds.Length;i++)
                {
                    var payload=new byte[12];
                    Buffer.BlockCopy(item.Values,i*6*2,payload,0,12);
                    replacement.Vertices.Add(new ShapeKeyVertexPayload(item.VertexIds[i],payload));
                }
                channelMap[item.Channel]=replacement;
                log.Add($"Transplanted ShapeKey channel {item.Channel} ({item.Matched}/{item.ReferenceLength}) via {(surfaceChannels.ContainsKey(item.Channel)?"shared surface correspondence":"partitioned position matching")}.");
            }
        }
        // Legacy exports may map into channels above 126. Expand the output
        // batch count to hold the highest remapped/transplanted channel, matching
        // Moonholder's legacy rebuilder. Modern layouts retain their original batch count.
        int outputBatchCount = layout==ShapeKeyBufferLayout.Legacy
            ? Math.Max(1, (channelMap.Keys.DefaultIfEmpty(0).Max() / ShapeKeyBatchData.ChannelSlotCount) + 1)
            : batches.Count;
        log.Add($"ShapeKey layout: {layout}; input batches: {batches.Count}; output batches: {outputBatchCount}; channels: {channelMap.Count}.");
        var rebuilt=ShapeKeyBufferBuilder.Build(channelMap,outputBatchCount,request.Profile.OffsetStride);
        byte[] positions=request.PositionBuffer.ToArray(),colors=request.ColorBuffer.ToArray(),vectors=request.VectorBuffer.ToArray();
        if(partition is not null){var map=ShapeKeyTransplant.TransferLegacySurface(asset,positions,partition,request.Profile.FaceComponent,request.Profile.EyeComponent);if(map is not null){var mouth=ShapeKeySurfaceRepair.RepairMouthRest(asset,map,partition,request.IndexBuffer,positions,request.Profile.FaceComponent);if(mouth.Lips+mouth.RigidTeeth>0)log.Add($"Surface repair: {mouth.Lips} lip, {mouth.RigidTeeth} rigid tooth vertices.");if(colors.Length>0){int colorChanged=ShapeKeySurfaceRepair.RepairFaceColorAligned(asset,positions,partition.Texcoords,partition.FaceCandidates.Concat(partition.TeethCandidates),request.Profile.FaceComponent,map.HeadShift,colors);if(colorChanged>0)log.Add($"Restored face color on {colorChanged} vertices.");}if(vectors.Length>0&&partition.HairCandidates.Count>0){int vectorChanged=ShapeKeySurfaceRepair.RepairHairFrame(asset,positions,partition.Texcoords,partition.HairCandidates,vectors);if(vectorChanged>0)log.Add($"Restored tangent frame on {vectorChanged} vertices.");}}}
        var hashUpdate=RoverHashIntegration.Apply(request.IniText,request.Profile);
        if(hashUpdate.Changed)log.AddRange(hashUpdate.Changes.Select(x=>$"Mesh hash: {x}."));
        var ini=RoverIniIntegration.Apply(hashUpdate.Text,request.Profile,rebuilt.Batch0VertexCount,rebuilt.Batch1VertexCount,outputBatchCount>1);
        string iniText=ini.Text;
        if(ini.Changed)log.AddRange(ini.Changes);
        var componentHashes=Regex.Matches(request.IniText,@"(?im)^\s*hash\s*=\s*([0-9a-f]{8})")
            .Select(m=>m.Groups[1].Value).ToArray();
        var hairOptions=request.HairSplitOptions;
        if(hairOptions is null && RoverHairFixer.HasHairSplitTrigger(request.Profile,componentHashes))
            hairOptions=RoverHairFixer.GetDefaultOptions(request.Profile);
        if(hairOptions is not null){var hair=RoverHairFixer.SplitComponent0(iniText,hairOptions);iniText=hair.UpdatedIni;if(hair.Changed)log.Add("Split Rover hair into Component6.");else if(hair.Reason is not null)log.Add(hair.Reason);}
        bool changed=!rebuilt.OffsetBuffer.SequenceEqual(request.OffsetBuffer)||!rebuilt.VertexIdBuffer.SequenceEqual(request.VertexIdBuffer)||!rebuilt.VertexOffsetBuffer.SequenceEqual(request.VertexOffsetBuffer)||!positions.SequenceEqual(request.PositionBuffer)||!colors.SequenceEqual(request.ColorBuffer)||!vectors.SequenceEqual(request.VectorBuffer)||!string.Equals(iniText,request.IniText,StringComparison.Ordinal);
        return new(rebuilt.OffsetBuffer,rebuilt.VertexIdBuffer,rebuilt.VertexOffsetBuffer,positions,colors,vectors,iniText,changed,log);
    }
}
