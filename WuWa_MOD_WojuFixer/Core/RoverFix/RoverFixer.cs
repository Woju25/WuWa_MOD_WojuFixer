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
    public RoverModernChannelShift? ModernChannelShift { get; init; }
    public int MouthOpenChannel { get; init; } = 44;
    public string IniText { get; init; }="";
    public RoverHairSplitOptions? HairSplitOptions { get; init; }
}
public sealed record RoverFixResult(byte[] OffsetBuffer,byte[] VertexIdBuffer,byte[] VertexOffsetBuffer,byte[] PositionBuffer,byte[] ColorBuffer,byte[] VectorBuffer,string IniText,bool Changed,IReadOnlyList<string> Diagnostics);

/// <summary>In-memory Rover ShapeKey pipeline. Callers own backup and atomic file writes.</summary>
public static class RoverFixer
{
    private static ShapeKeyChannelData CloneChannel(ShapeKeyChannelData source, int channelId)
    {
        var clone = new ShapeKeyChannelData { ChannelIndex = channelId };
        foreach (var vertex in source.Vertices)
            clone.Vertices.Add(new ShapeKeyVertexPayload(vertex.VertexId, vertex.Displacement.ToArray()));
        return clone;
    }

    private static int HealModernFacialChannels(
        Dictionary<int, ShapeKeyChannelData> slots,
        SurfaceTransfer surface,
        IReadOnlySet<int> customChannels,
        List<string> log)
    {
        // These channels are weak/ambiguous anchors by design; the secondary
        // morph set is used to recognize facial batches converted from old layouts.
        int[] mouthAnchors = [44, 45, 48, 63, 75, 103, 104, 105, 106, 131, 132];
        int[] secondaryMorphs = [22, 23, 87, 88, 103, 104, 105, 106, 110, 111, 113, 114, 115, 116, 126, 131, 132, 146];
        var missingStubs = new HashSet<int>();
        var incompatible = new HashSet<int>();

        foreach (var reference in surface.Channels)
        {
            int ch = reference.Channel;
            if (customChannels.Contains(ch)) continue;
            slots.TryGetValue(ch, out var slot);
            if (slot is null)
            {
                if (reference.VertexIds.Length > 0 && (secondaryMorphs.Contains(ch) || !mouthAnchors.Contains(ch)))
                    missingStubs.Add(ch);
                continue;
            }
            if (slot.VertexCount == 0)
            {
                if (reference.VertexIds.Length > 0 && (secondaryMorphs.Contains(ch) || !mouthAnchors.Contains(ch)))
                    missingStubs.Add(ch);
                continue;
            }

            var actual = new Dictionary<uint, float[]>();
            foreach (var vertex in slot.Vertices)
            {
                var bytes = vertex.Displacement;
                if (bytes.Length < 6) continue;
                actual[vertex.VertexId] = [
                    (float)BitConverter.UInt16BitsToHalf(BitConverter.ToUInt16(bytes, 0)),
                    (float)BitConverter.UInt16BitsToHalf(BitConverter.ToUInt16(bytes, 2)),
                    (float)BitConverter.UInt16BitsToHalf(BitConverter.ToUInt16(bytes, 4))
                ];
            }
            if (!actual.Values.Any(v => v.Any(x => Math.Abs(x) > 0.01f)))
                continue;

            var wanted = new Dictionary<uint, float[]>();
            for (int i = 0; i < reference.VertexIds.Length; i++)
            {
                int o = i * 6;
                if (o + 6 > reference.Values.Length) break;
                wanted[reference.VertexIds[i]] = [
                    (float)BitConverter.UInt16BitsToHalf(reference.Values[o]),
                    (float)BitConverter.UInt16BitsToHalf(reference.Values[o + 1]),
                    (float)BitConverter.UInt16BitsToHalf(reference.Values[o + 2])
                ];
            }

            int active = 0, bad = 0;
            IEnumerable<uint> checkIds = surface.UvUntrusted && surface.UvMatched.Count > 0
                ? surface.Vertices.Where(surface.UvMatched.Contains)
                : surface.Vertices;
            foreach (uint id in checkIds)
            {
                actual.TryGetValue(id, out var a);
                wanted.TryGetValue(id, out var b);
                a ??= [0f, 0f, 0f];
                b ??= [0f, 0f, 0f];
                float amplitude = a.Concat(b).Sum(x => x * x);
                float error = Enumerable.Range(0, 3).Sum(i => (a[i] - b[i]) * (a[i] - b[i]));
                if (amplitude > 0.0001f)
                {
                    active++;
                    if (error > 0.0025f && error > 0.04f * amplitude) bad++;
                }
            }
            if (active > 0 && (float)bad / active > 0.15f)
                incompatible.Add(ch);
        }

        if (surface.UvUntrusted && surface.UvCoverage < 0.50f)
        {
            log.Add($"Modern facial self-healing skipped: custom UV coverage {surface.UvCoverage:P1} is below 50%.");
            return 0;
        }
        if (missingStubs.Count == 0 && incompatible.Count == 0)
            return 0;

        if (missingStubs.Count > 0)
            log.Add($"Detected {missingStubs.Count} missing facial stub channel(s).");
        if (incompatible.Count > 0)
            log.Add($"Detected {incompatible.Count} divergent facial anchor channel(s): {string.Join(", ", incompatible.Order())}.");

        var mapped = surface.Vertices.ToHashSet();
        int refreshed = 0;
        foreach (var reference in surface.Channels)
        {
            int ch = reference.Channel;
            if (customChannels.Contains(ch)) continue;
            if (incompatible.Count == 0 && !missingStubs.Contains(ch)) continue;

            slots.TryGetValue(ch, out var old);
            var replacement = new ShapeKeyChannelData { ChannelIndex = ch };
            if (old is not null)
                foreach (var vertex in old.Vertices)
                    if (!mapped.Contains(vertex.VertexId))
                        replacement.Vertices.Add(vertex);

            for (int i = 0; i < reference.VertexIds.Length; i++)
            {
                int o = i * 12;
                if (o + 12 > reference.Values.Length * 2) break;
                var payload = new byte[12];
                Buffer.BlockCopy(reference.Values, i * 12, payload, 0, 12);
                replacement.Vertices.Add(new ShapeKeyVertexPayload(reference.VertexIds[i], payload));
            }
            slots[ch] = replacement;
            refreshed++;
        }
        return refreshed;
    }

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
        // Keep the extracted legacy source channels intact: Moonholder derives
        // mouth-side evidence from original channel 22 before remapping it to 44.
        var extractedLegacyChannels = channelMap.ToDictionary(
            pair => pair.Key,
            pair => CloneChannel(pair.Value, pair.Key));
        // Moonholder v4.0.3: selected modern Rover Male exports were produced
        // before the new channel 16 insertion. Shift only the configured range,
        // preserve custom channels, and never apply this to legacy layouts.
        if (layout == ShapeKeyBufferLayout.Modern && request.ModernChannelShift is { Delta: not 0 } shift)
        {
            var shifted = new Dictionary<int, ShapeKeyChannelData>();
            foreach (var pair in channelMap)
            {
                int channel = pair.Key;
                if (channel >= shift.FromChannel && channel <= shift.ToChannel &&
                    !request.CustomChannelIds.Contains(channel))
                {
                    int destination = channel + shift.Delta;
                    if (destination >= 0 && !request.CustomChannelIds.Contains(destination))
                        shifted[destination] = CloneChannel(pair.Value, destination);
                }
                else
                    shifted[channel] = CloneChannel(pair.Value, channel);
            }
            channelMap = shifted;
            log.Add($"Applied modern ShapeKey channel shift: {shift.FromChannel}..={shift.ToChannel} by {shift.Delta:+#;-#;0}.");
        }
        // Moonholder applies expression remapping to legacy layouts only.
        // Modern multi-batch layouts already carry authoritative channel placement.
        if(layout==ShapeKeyBufferLayout.Legacy && request.ExpressionRemap.Count>0)
        {
            channelMap=ShapeKeyExpressionRemapper.Apply(channelMap,request.ExpressionRemap,request.PositionBuffer,request.CustomChannelIds).ToDictionary(x=>x.Key,x=>x.Value);
            log.Add($"Applied legacy expression remapping; highest channel: {channelMap.Keys.DefaultIfEmpty(0).Max()}.");
        }
        var partition=ShapeKeyPartition.Extract(request.IndexBuffer,request.TexcoordBuffer,request.DrawRanges,request.Profile);
        // Moonholder derives AA mouth evidence from the pre-remap source channel 22
        // when the expression table maps 22 -> 44. If unavailable, its older fallback
        // uses channel 44 only when source channel 86 exists.
        if (partition is not null && request.Profile.OffsetStride == 12)
        {
            ShapeKeyChannelData? mouthChannel = null;
            if (layout == ShapeKeyBufferLayout.Legacy)
            {
                bool hasAaRemap = request.ExpressionRemap.TryGetValue(22, out var aaTargets) &&
                    aaTargets.Any(t => t.TargetChannel == 44);
                if (hasAaRemap)
                {
                    mouthChannel = extractedLegacyChannels.GetValueOrDefault(22);
                    if (mouthChannel is null && extractedLegacyChannels.ContainsKey(86))
                        mouthChannel = extractedLegacyChannels.GetValueOrDefault(44);
                }
            }
            else
            {
                // Current Moonholder config declares AA at channel 45 for Rover Male
                // after the v4.0 insertion; other profiles retain channel 44.
                mouthChannel = channelMap.GetValueOrDefault(request.MouthOpenChannel);
            }
            if (mouthChannel is not null)
            {
                var mouthIds = mouthChannel.Vertices.SelectMany(v => BitConverter.GetBytes(v.VertexId)).ToArray();
                var mouthValues = mouthChannel.Vertices.SelectMany(v => v.Displacement).ToArray();
                partition = partition.WithMouthMotion(mouthIds, mouthValues);
            }
        }
        var candidates=channelMap.Values.SelectMany(c=>c.Vertices).Select(v=>v.VertexId).Distinct().ToArray();
        // Moonholder's legacy conversion repairs the complete official face/eye
        // surface before any per-channel transplant or substitute pass. A successful
        // surface repair is authoritative for ALL reference facial channels, not only
        // the configured transplant subset. Preserve mod-authored vertices outside
        // the mapped face/eye surface exactly as the Rust rebuilder does.
        bool legacySurfaceRepaired = false;
        SurfaceTransfer? sharedSurface = null;
        if (layout == ShapeKeyBufferLayout.Legacy && partition is not null && request.Profile.OffsetStride == 12)
        {
            var legacySurface = ShapeKeyTransplant.TransferLegacySurface(
                asset, request.PositionBuffer, partition,
                request.Profile.FaceComponent, request.Profile.EyeComponent);
            if (legacySurface is not null)
            {
                sharedSurface = legacySurface;
                var mappedSurfaceVertices = legacySurface.Vertices.ToHashSet();
                foreach (var referenceChannel in legacySurface.Channels)
                {
                    if (request.CustomChannelIds.Contains(referenceChannel.Channel))
                        continue;
                    var replacement = new ShapeKeyChannelData { ChannelIndex = referenceChannel.Channel };
                    if (channelMap.TryGetValue(referenceChannel.Channel, out var oldChannel))
                        foreach (var vertex in oldChannel.Vertices)
                            if (!mappedSurfaceVertices.Contains(vertex.VertexId))
                                replacement.Vertices.Add(new ShapeKeyVertexPayload(vertex.VertexId, vertex.Displacement.ToArray()));

                    for (int i = 0; i < referenceChannel.VertexIds.Length; i++)
                    {
                        var payload = new byte[12];
                        Buffer.BlockCopy(referenceChannel.Values, i * 12, payload, 0, 12);
                        replacement.Vertices.Add(new ShapeKeyVertexPayload(referenceChannel.VertexIds[i], payload));
                    }
                    channelMap[referenceChannel.Channel] = replacement;
                }
                legacySurfaceRepaired = true;
                log.Add($"Legacy facial surface repair: refreshed {legacySurface.Channels.Count} reference channels across {legacySurface.Vertices.Count} mapped face/eye vertices.");
            }
        }

        var configuredChannels=request.TransplantChannels.Count>0?request.TransplantChannels:request.Profile.TransplantChannels;
        var forceChannels=request.ForceTransplantChannels.Count>0?request.ForceTransplantChannels:request.Profile.ForceTransplantChannels;
        var legacyForce=request.Profile.LegacyForceTransplantChannels;
        var activeForce=layout==ShapeKeyBufferLayout.Legacy&&legacyForce.Count>0?legacyForce:forceChannels;
        var transplantChannels=configuredChannels.Concat(activeForce).Distinct().ToArray();
        if(transplantChannels.Length>0 && !legacySurfaceRepaired)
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
        // Modern Rover exports already have the current batch layout, but older
        // converters can leave facial expressions partially populated or mapped
        // to the wrong face/eye vertices. Mirror Moonholder's heal_only pass:
        // compare independent facial anchors, then refresh official surface
        // channels only when missing stubs or a meaningful mismatch is detected.
        if (layout == ShapeKeyBufferLayout.Modern && partition is not null)
        {
            var healMap = ShapeKeyTransplant.TransferLegacySurface(
                asset, request.PositionBuffer, partition,
                request.Profile.FaceComponent, request.Profile.EyeComponent);
            if (healMap is not null)
            {
                sharedSurface ??= healMap;
                var healed = HealModernFacialChannels(
                    channelMap, healMap, request.CustomChannelIds, log);
                if (healed > 0)
                    log.Add($"Modern facial self-healing: refreshed {healed} channel(s) from the reference surface.");
            }
        }

        int outputBatchCount = layout==ShapeKeyBufferLayout.Legacy
            ? Math.Max(1, (channelMap.Keys.DefaultIfEmpty(0).Max() / ShapeKeyBatchData.ChannelSlotCount) + 1)
            : batches.Count;
        log.Add($"ShapeKey layout: {layout}; input batches: {batches.Count}; output batches: {outputBatchCount}; channels: {channelMap.Count}.");
        var rebuilt=ShapeKeyBufferBuilder.Build(channelMap,outputBatchCount,request.Profile.OffsetStride);
        byte[] positions=request.PositionBuffer.ToArray(),colors=request.ColorBuffer.ToArray(),vectors=request.VectorBuffer.ToArray();

        // Apply the remaining reference-surface restorations only when the
        // reference asset contains the corresponding payload and a reliable
        // face/eye correspondence was built. Each helper is idempotent.
        if (partition is not null && request.Profile.OffsetStride == 12)
        {
            sharedSurface ??= ShapeKeyTransplant.TransferLegacySurface(
                asset, request.PositionBuffer, partition,
                request.Profile.FaceComponent, request.Profile.EyeComponent);

            if (sharedSurface is not null)
            {
                var mouth = ShapeKeySurfaceRepair.RepairMouthRest(
                    asset, sharedSurface, partition, request.IndexBuffer,
                    positions, request.Profile.FaceComponent);
                if (mouth.Lips > 0 || mouth.RigidTeeth > 0)
                    log.Add($"Mouth rest repair: adjusted {mouth.Lips} lip vertex/vertices and {mouth.RigidTeeth} rigid tooth vertex/vertices.");

                if (colors.Length > 0 && asset.Colors.Length == asset.Positions.Length)
                {
                    int faceColors = ShapeKeySurfaceRepair.RepairFaceColorAligned(
                        asset, positions, request.TexcoordBuffer,
                        partition.FaceCandidates, request.Profile.FaceComponent,
                        sharedSurface.HeadShift, colors);
                    int toothRed = ShapeKeySurfaceRepair.RepairSkinToothRed(
                        colors, request.TexcoordBuffer, partition.TeethCandidates);
                    if (faceColors > 0 || toothRed > 0)
                        log.Add($"Reference color restoration: {faceColors} face vertex/vertices and {toothRed} tooth vertex/vertices.");
                }

                if (vectors.Length > 0 && asset.Vectors.Length == asset.Positions.Length)
                {
                    int hairFrames = ShapeKeySurfaceRepair.RepairHairFrame(
                        asset, positions, request.TexcoordBuffer,
                        partition.HairCandidates, vectors);
                    if (hairFrames > 0)
                        log.Add($"Hair tangent/frame restoration: {hairFrames} vertex/vertices.");
                }
            }
        }

        var hashUpdate=RoverHashIntegration.Apply(request.IniText,request.Profile);
        if(hashUpdate.Changed)log.AddRange(hashUpdate.Changes.Select(x=>$"Mesh hash: {x}."));
        var batchMetadata = RoverBatchMetadataRegistry.Get(request.Profile.Id, request.IniText);
        var ini=RoverIniIntegration.Apply(hashUpdate.Text,request.Profile,rebuilt.Batch0VertexCount,rebuilt.Batch1VertexCount,outputBatchCount>1,batchMetadata);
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
