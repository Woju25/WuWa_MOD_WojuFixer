// Adapted from Moonholder Wuwa Mod Fixer v3.8.0 collector and ShapeKey pipeline.
// Original Author: Moonholder
// Original Project: https://github.com/Moonholder/Wuwa_Mod_Fixer
// Original License: GNU General Public License v3.0

using System.Text;
using System.Text.RegularExpressions;
using WuWa_MOD_WojuFixer.Core.RoverFix.Configuration;
using WuWa_MOD_WojuFixer.Core.RoverFix.ShapeKey;

namespace WuWa_MOD_WojuFixer.Core.RoverFix;

/// <summary>
/// File-system adapter that discovers WWMI resources, invokes the in-memory Rover
/// pipeline, and backs up every changed source file before writing any output.
/// </summary>
public static class RoverFixFolderProcessor
{
    private static readonly Regex Section = new(
        @"(?ims)^\[(?<name>[^\]\r\n]+)\]\s*\r?\n(?<body>.*?)(?=^\s*\[[^\]\r\n]+\]\s*(?:\r?$)|\z)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex Hash = new(
        @"(?im)^\s*hash\s*=\s*(?<hash>[0-9a-f]{8})\s*(?:;.*)?$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex Filename = new(
        @"(?im)^\s*filename\s*=\s*[""]?(?<file>[^"";\r\n]+?\.buf)[""]?\s*(?:;.*)?$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex DrawIndexed = new(
        @"(?i)\bdrawindexed\s*=\s*(?<count>\d+)\s*,\s*(?<offset>\d+)\s*,",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public sealed record Summary(int IniScanned, int RoverDetected, int Fixed, int Skipped, int Failed);

    public static Summary Apply(string folder, Action<string>? log = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        if (!Directory.Exists(folder))
            throw new DirectoryNotFoundException(folder);

        int scanned = 0, detected = 0, fixedCount = 0, skipped = 0, failed = 0;
        foreach (var iniPath in Directory.EnumerateFiles(folder, "*.ini", SearchOption.AllDirectories)
                     .Where(p => !Path.GetFileName(p).Contains("disabled", StringComparison.OrdinalIgnoreCase)))
        {
            scanned++;
            try
            {
                var ini = File.ReadAllText(iniPath, Encoding.UTF8);
                var componentHashes = GetComponentHashes(ini);
                var matches = RoverProfiles.All.Values
                    .Where(p => p.TriggerHashes.Overlaps(componentHashes) ||
                        p.MainHashReplacements.Any(rule =>
                            rule.OldHashes.Concat([rule.NewHash]).Any(componentHashes.Contains)))
                    .ToArray();
                if (matches.Length == 0)
                    continue;
                detected++;
                if (matches.Length > 1)
                {
                    skipped++;
                    log?.Invoke($"Rover skipped: ambiguous profile match in {Path.GetFileName(iniPath)} ({string.Join(", ", matches.Select(x => x.CharacterName))}).");
                    continue;
                }

                var profile = matches[0];
                var directTriggers = profile.TriggerHashes.Intersect(componentHashes, StringComparer.OrdinalIgnoreCase).ToArray();
                var legacyMeshTriggers = profile.MainHashReplacements
                    .SelectMany(rule => rule.OldHashes.Concat([rule.NewHash]))
                    .Intersect(componentHashes, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                var triggerDescription = directTriggers.Length > 0
                    ? string.Join(", ", directTriggers)
                    : "legacy mesh hash " + string.Join(", ", legacyMeshTriggers);
                log?.Invoke($"Rover detected: {profile.CharacterName} profile in {Path.GetFileName(iniPath)} (matched {triggerDescription}).");
                var baseDir = Path.GetDirectoryName(iniPath)!;
                var offsetPath = FindBuffer(ini, "ShapeKeyOffset", baseDir);
                var idPath = FindBuffer(ini, "ShapeKeyVertexId", baseDir);
                var valuePath = FindBuffer(ini, "ShapeKeyVertexOffset", baseDir);
                if (offsetPath is null || idPath is null || valuePath is null)
                {
                    skipped++;
                    log?.Invoke($"Rover skipped: ShapeKey buffers are incomplete in {Path.GetFileName(iniPath)}.");
                    continue;
                }

                var positionPath = FindBuffer(ini, "Position", baseDir);
                var indexPath = FindBuffer(ini, "Index", baseDir);
                var texcoordPath = FindBuffer(ini, "TexCoord", baseDir);
                var colorPath = FindBuffer(ini, "Color", baseDir);
                var vectorPath = FindBuffer(ini, "Vector", baseDir);
                if (positionPath is null || indexPath is null || texcoordPath is null)
                {
                    skipped++;
                    log?.Invoke($"Rover skipped: Position/Index/TexCoord resource missing in {Path.GetFileName(iniPath)}.");
                    continue;
                }

                var assetPath = RoverReferenceAssets.GetPath(AppContext.BaseDirectory, profile);
                if (!File.Exists(assetPath))
                {
                    skipped++;
                    log?.Invoke($"Rover skipped: reference asset not found ({profile.ReferenceAssetFile}).");
                    continue;
                }

                log?.Invoke($"Rover resources resolved: Offset={Path.GetFileName(offsetPath)}, VertexId={Path.GetFileName(idPath)}, VertexOffset={Path.GetFileName(valuePath)}, Position={Path.GetFileName(positionPath)}, Index={Path.GetFileName(indexPath)}, TexCoord={Path.GetFileName(texcoordPath)}.");
                log?.Invoke($"Rover reference asset: {profile.ReferenceAssetFile}.");

                // Mirror Moonholder's v3.5 order: restore required Rover textures,
                // then migrate mesh hash/index/VG metadata before collecting ShapeKey ranges.
                var texturePrepared = RoverTextureRestorer.Apply(ini, baseDir, profile, log);
                string textureIni = texturePrepared.Text;
                if (texturePrepared.Changed)
                {
                    log?.Invoke($"Rover texture restoration: {texturePrepared.Changes.Count} change(s).");
                    foreach (var change in texturePrepared.Changes)
                        log?.Invoke($"  {change}");
                }

                var meshPrepared = RoverHashIntegration.Apply(textureIni, profile);
                string processingIni = meshPrepared.Text;

                // Moonholder StrideFixer: expand legacy 8-byte Blend.buf records
                // only for the exact configured Rover profile/hash triggers.
                var strideResult = RoverStrideFixer.Apply(baseDir, textureIni, profile, log);
                if (strideResult.Changed)
                {
                    log?.Invoke($"Rover stride migration: {strideResult.BuffersExpanded} buffer(s), {strideResult.RecordsExpanded:N0} record(s).");
                    // Keep INI resource stride declarations in sync with expanded binary records.
                    processingIni = Regex.Replace(
                        processingIni,
                        @"(?ims)(\[Resource[^\]]*BlendBuffer[^\]]*\]\s*\r?\n(?:(?!\r?\n\s*\[).)*?^\s*stride\s*=\s*)8(\s*(?:;.*)?$)",
                        "${1}16${2}");
                }
                if (meshPrepared.Changed)
                {
                    log?.Invoke($"Rover mesh preparation: applied {meshPrepared.Changes.Count} INI migration(s) before ShapeKey processing.");
                    foreach (var change in meshPrepared.Changes)
                        log?.Invoke($"  {change}");
                }

                // Moonholder v3.5 runs VertexRemapFixer before ShapeKey repair.
                int vgChanges = RoverLegacyVertexGroupMapper.Apply(baseDir, textureIni, profile, log);
                if (vgChanges > 0)
                    log?.Invoke($"Rover VG mapping completed: {vgChanges:N0} binary index value(s) updated.");
                bool preprocessingChanged = texturePrepared.Changed || meshPrepared.Changed || vgChanges > 0;

                // Moonholder HairFixer: only profiles with their own configured split
                // options may create the dedicated hair component. Female Academy is
                // intentionally independent and has no inherited Male/Female split.
                if (RoverHairFixer.GetDefaultOptions(profile) is { } hairOptions &&
                    RoverHairFixer.HasHairSplitTrigger(profile, GetAllHashes(textureIni)))
                {
                    var hairSplit = RoverHairFixer.SplitComponent0(processingIni, hairOptions);
                    if (hairSplit.Changed)
                    {
                        processingIni = hairSplit.UpdatedIni;
                        preprocessingChanged = true;
                        log?.Invoke($"Rover hair component split applied for {profile.CharacterName}.");
                    }
                    else if (!string.IsNullOrWhiteSpace(hairSplit.Reason))
                    {
                        log?.Invoke($"Rover hair split skipped: {hairSplit.Reason}");
                    }
                }

                var request = new RoverFixRequest
                {
                    Profile = profile,
                    OffsetBuffer = File.ReadAllBytes(offsetPath),
                    VertexIdBuffer = File.ReadAllBytes(idPath),
                    VertexOffsetBuffer = File.ReadAllBytes(valuePath),
                    PositionBuffer = File.ReadAllBytes(positionPath),
                    TexcoordBuffer = File.ReadAllBytes(texcoordPath),
                    IndexBuffer = File.ReadAllBytes(indexPath),
                    ColorBuffer = colorPath is not null ? File.ReadAllBytes(colorPath) : [],
                    VectorBuffer = vectorPath is not null ? File.ReadAllBytes(vectorPath) : [],
                    DrawRanges = ParseDrawRanges(processingIni),
                    ReferenceAssetBytes = File.ReadAllBytes(assetPath),
                    ExpressionRemap = RoverExpressionMappings.Get(profile.Id),
                    ModernChannelShift = profile.Id == RoverProfileId.RoverMale &&
                        new[] { "52c1090e", "3b64306a", "b4d222d6", "e7fdfccc" }
                            .Any(componentHashes.Contains)
                        ? new RoverModernChannelShift(
                            new HashSet<string>(new[] { "52c1090e", "3b64306a", "b4d222d6", "e7fdfccc" }, StringComparer.OrdinalIgnoreCase),
                            16, 125, 1)
                        : null,
                    MouthOpenChannel = profile.Id == RoverProfileId.RoverMale ? 45 : 44,
                    IniText = processingIni
                };

                log?.Invoke($"Rover input sizes: Offset={request.OffsetBuffer.Length}, VertexId={request.VertexIdBuffer.Length}, VertexOffset={request.VertexOffsetBuffer.Length}, Position={request.PositionBuffer.Length}, Index={request.IndexBuffer.Length}, TexCoord={request.TexcoordBuffer.Length} bytes.");
                var result = RoverFixer.Run(request);
                log?.Invoke($"Rover pipeline completed: changed={result.Changed}, diagnostics={result.Diagnostics.Count}.");
                foreach (var item in result.Diagnostics)
                    log?.Invoke($"  {item}");

                if (!result.Changed && !preprocessingChanged &&
                    string.Equals(ini, result.IniText, StringComparison.Ordinal))
                {
                    skipped++;
                    log?.Invoke($"Rover: no changes required for {Path.GetFileName(iniPath)} ({profile.CharacterName}).");
                    continue;
                }

                var writes = new List<(string Path, byte[] Bytes)>
                {
                    (offsetPath, result.OffsetBuffer),
                    (idPath, result.VertexIdBuffer),
                    (valuePath, result.VertexOffsetBuffer),
                    (positionPath, result.PositionBuffer)
                };
                if (colorPath is not null) writes.Add((colorPath, result.ColorBuffer));
                if (vectorPath is not null) writes.Add((vectorPath, result.VectorBuffer));

                // Backup all affected files first. If backup creation fails, nothing is written.
                var changedWrites = writes.Where(x => !File.ReadAllBytes(x.Path).SequenceEqual(x.Bytes)).ToList();
                bool iniChanged = !string.Equals(ini, result.IniText, StringComparison.Ordinal);
                var targets = changedWrites.Select(x => x.Path).Concat(iniChanged ? [iniPath] : []).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                foreach (var target in targets)
                {
                    // ShapeKey buffers must carry the SK backup tag, not VG.
                    // VG is reserved for Blend.buf / vertex-group remapping.
                    var backupType = Path.GetFileName(target).StartsWith("ShapeKey", StringComparison.OrdinalIgnoreCase)
                        ? BackupType.ShapeKeyFix
                        : BackupType.VertexGroupFix;
                    var backup = BackupManager.CreateBackupPath(target, backupType);
                    BackupManager.CreateBackupAndRegister(target, backup);
                }

                foreach (var write in changedWrites)
                    File.WriteAllBytes(write.Path, write.Bytes);
                if (iniChanged)
                    File.WriteAllText(iniPath, result.IniText, new UTF8Encoding(false));

                fixedCount++;
                log?.Invoke($"Rover fixed: {Path.GetFileName(iniPath)} ({profile.CharacterName}); {result.Diagnostics.Count} diagnostic(s).");
            }
            catch (Exception ex)
            {
                failed++;
                log?.Invoke($"Rover ERROR: {Path.GetFileName(iniPath)} — {ex.Message}");
            }
        }

        return new Summary(scanned, detected, fixedCount, skipped, failed);
    }

    private static HashSet<string> GetAllHashes(string ini) =>
        Hash.Matches(ini).Select(match => match.Groups["hash"].Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static HashSet<string> GetComponentHashes(string ini)
    {
        var hashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match section in Section.Matches(ini))
        {
            if (!Regex.IsMatch(section.Groups["name"].Value.Trim(), @"^TextureOverrideComponent\d+$", RegexOptions.IgnoreCase))
                continue;
            foreach (Match hash in Hash.Matches(section.Groups["body"].Value))
                hashes.Add(hash.Groups["hash"].Value);
        }
        return hashes;
    }

    private static string? FindBuffer(string ini, string resourceType, string baseDir)
    {
        var prefix = "Resource" + resourceType + "Buffer";
        foreach (Match section in Section.Matches(ini))
        {
            var name = section.Groups["name"].Value.Trim();
            if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Override", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith("RW", StringComparison.OrdinalIgnoreCase))
                continue;

            var match = Filename.Match(section.Groups["body"].Value);
            if (!match.Success) continue;
            var relative = match.Groups["file"].Value.Trim().Trim('"');
            var candidate = Path.GetFullPath(Path.Combine(baseDir, relative));
            if (File.Exists(candidate)) return candidate;
        }

        // Some older templates omit explicit resource sections; only use a unique
        // conventional filename match to avoid accidentally selecting another mesh.
        var matches = Directory.EnumerateFiles(baseDir, resourceType + "*.buf", SearchOption.AllDirectories).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    private static IReadOnlyList<ComponentDrawRange> ParseDrawRanges(string ini)
    {
        var ranges = new List<ComponentDrawRange>();
        foreach (Match section in Section.Matches(ini))
        {
            var match = Regex.Match(section.Groups["name"].Value.Trim(), @"^TextureOverrideComponent(?<id>\d+)$", RegexOptions.IgnoreCase);
            if (!match.Success || !int.TryParse(match.Groups["id"].Value, out int id)) continue;

            var draws = DrawIndexed.Matches(section.Groups["body"].Value);
            if (draws.Count == 0) continue;
            int min = int.MaxValue, max = 0;
            foreach (Match draw in draws)
            {
                if (!int.TryParse(draw.Groups["count"].Value, out int count) ||
                    !int.TryParse(draw.Groups["offset"].Value, out int offset) || count < 0 || offset < 0)
                    continue;
                min = Math.Min(min, offset);
                max = Math.Max(max, checked(offset + count));
            }
            if (min != int.MaxValue && max > min)
                ranges.Add(new ComponentDrawRange(id, max - min, min));
        }
        return ranges;
    }
}
