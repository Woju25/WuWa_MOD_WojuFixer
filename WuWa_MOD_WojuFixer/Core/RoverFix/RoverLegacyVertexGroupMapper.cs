// Adapted from Moonholder Wuwa Mod Fixer v3.5.0 VertexRemapFixer and config.yml.
// Original Author: Moonholder
// Original Project: https://github.com/Moonholder/Wuwa_Mod_Fixer
// Original License: GNU General Public License v3.0

using System.Text.RegularExpressions;
using WuWa_MOD_WojuFixer.Core.RoverFix.Configuration;

namespace WuWa_MOD_WojuFixer.Core.RoverFix;

public static class RoverLegacyVertexGroupMapper
{
    private const string TriggerHash = "67650e1c";
    private const int BlendIndexBytesPerVertex = 8;
    private const int ForwardBlockEntries = 512;

    // Exact RoverMale v3.5 mapping selected by the legacy ShapeKey hash 67650e1c.
    private const string MappingText = "13:19,14:15,15:14,16:13,17:16,18:17,19:18,21:79,22:140,23:144,24:141,25:142,26:143,27:145,28:149,29:148,30:146,31:147,32:150,33:21,34:22,35:152,36:153,37:154,38:155,39:156,40:157,41:158,42:161,43:162,44:159,45:160,21:79,47:24,48:25,49:26,50:27,51:28,52:29,53:30,54:31,55:32,56:33,57:34,58:35,59:36,60:37,61:38,62:39,63:40,64:41,65:42,66:43,67:44,68:45,70:46,71:47,72:48,73:49,74:51,75:52,76:62,77:67,78:53,79:54,80:55,81:56,82:57,83:58,84:59,85:60,86:61,87:63,88:64,89:65,90:66,91:68,92:69,93:70,94:71,95:72,96:73,97:74,98:75,99:76,100:77,101:78,103:80,104:81,105:82,106:83,107:84,108:85,109:86,110:87,111:88,112:89,113:90,114:91,115:92,116:93,117:94,118:95,119:96,120:97,121:98,122:99,123:100,84:59,103:80,126:103,127:104,128:105,129:106,130:107,131:108,132:109,133:110,134:111,135:112,136:113,137:114,138:115,139:116,140:117,141:118,142:119,143:120,144:121,145:122,146:123,147:124,148:125,149:126,150:127,151:128,152:129,153:130,154:131,155:132,156:133,157:134";

    private static readonly IReadOnlyDictionary<byte, byte> Mapping = ParseMapping();

    private static readonly Regex Section = new(
        @"(?ims)^\[(?<name>[^\]\r\n]+)\]\s*\r?\n(?<body>.*?)(?=^\s*\[[^\]\r\n]+\]\s*(?:\r?$)|\z)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex Filename = new(
        @"(?im)^\s*filename\s*=\s*[""]?(?<file>[^"";\r\n]+?)[""]?\s*(?:;.*)?$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex Stride = new(
        @"(?im)^\s*stride\s*=\s*(?<stride>\d+)\s*(?:;.*)?$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static int Apply(string baseDirectory, string ini, RoverProfileDefinition profile, Action<string>? log = null)
    {
        if (profile.Id != RoverProfileId.RoverMale ||
            !Regex.IsMatch(ini, @"(?im)^\s*hash\s*=\s*67650e1c\s*(?:;.*)?$"))
            return 0;

        if (!Regex.IsMatch(ini, @"(?im)^\[ResourceMergedSkeleton\]\s*$"))
        {
            log?.Invoke("Rover VG mapping: legacy 67650e1c mapping is configured for merged skeletons; per-component file left untouched.");
            return 0;
        }

        int changedEntries = 0;
        foreach (var section in Section.Matches(ini).Cast<Match>())
        {
            if (!section.Groups["name"].Value.StartsWith("ResourceBlendBuffer", StringComparison.OrdinalIgnoreCase) ||
                section.Groups["name"].Value.Contains("Override", StringComparison.OrdinalIgnoreCase) ||
                section.Groups["name"].Value.EndsWith("RW", StringComparison.OrdinalIgnoreCase))
                continue;

            var file = Filename.Match(section.Groups["body"].Value);
            var strideMatch = Stride.Match(section.Groups["body"].Value);
            if (!file.Success || !strideMatch.Success ||
                !int.TryParse(strideMatch.Groups["stride"].Value, out int stride) ||
                stride < 8 || stride % 2 != 0)
                continue;

            string relative = file.Groups["file"].Value.Trim().Trim('"');
            string blendPath = Path.GetFullPath(Path.Combine(baseDirectory, relative));
            if (!File.Exists(blendPath)) continue;

            byte[] blend = File.ReadAllBytes(blendPath);
            if (blend.Length % stride != 0)
            {
                log?.Invoke($"Rover VG mapping skipped: invalid Blend.buf size for stride {stride} ({blend.Length} bytes).");
                continue;
            }

            int changed = RemapBlend(blend, stride);
            if (changed > 0)
            {
                string backup = BackupManager.CreateBackupPath(blendPath, BackupType.VertexGroupFix);
                BackupManager.CreateBackupAndRegister(blendPath, backup);
                File.WriteAllBytes(blendPath, blend);
                changedEntries += changed;
                log?.Invoke($"Rover VG mapping: {Path.GetFileName(blendPath)} changed {changed:N0} index byte(s).");
            }

            string forwardPath = Path.Combine(Path.GetDirectoryName(blendPath)!, "BlendRemapForward" +
                (Path.GetFileNameWithoutExtension(blendPath).Contains('_')
                    ? "_" + Path.GetFileNameWithoutExtension(blendPath).Split('_').Last()
                    : string.Empty) + ".buf");
            if (File.Exists(forwardPath))
            {
                byte[] forward = File.ReadAllBytes(forwardPath);
                int forwardChanges = RemapForward(forward);
                if (forwardChanges > 0)
                {
                    string backup = BackupManager.CreateBackupPath(forwardPath, BackupType.VertexGroupFix);
                    BackupManager.CreateBackupAndRegister(forwardPath, backup);
                    File.WriteAllBytes(forwardPath, forward);
                    changedEntries += forwardChanges;
                    log?.Invoke($"Rover VG mapping: {Path.GetFileName(forwardPath)} changed {forwardChanges:N0} entry/entries.");
                }
            }
        }

        return changedEntries;
    }

    private static int RemapBlend(byte[] data, int stride)
    {
        int changed = 0;
        int indexBytes = Math.Min(BlendIndexBytesPerVertex, stride / 2);
        for (int vertex = 0; vertex < data.Length / stride; vertex++)
        {
            int start = vertex * stride;
            for (int i = 0; i < indexBytes; i++)
            {
                byte oldValue = data[start + i];
                if (!Mapping.TryGetValue(oldValue, out byte newValue) || newValue == oldValue) continue;
                data[start + i] = newValue;
                changed++;
            }
        }
        return changed;
    }

    private static int RemapForward(byte[] data)
    {
        int changed = 0;
        int blockSize = ForwardBlockEntries * 2;
        int blocks = data.Length / blockSize;
        for (int block = 0; block < blocks; block++)
        {
            int start = block * blockSize;
            for (int i = 0; i < ForwardBlockEntries; i++)
            {
                int offset = start + i * 2;
                ushort oldValue = BitConverter.ToUInt16(data, offset);
                if (oldValue > byte.MaxValue || !Mapping.TryGetValue((byte)oldValue, out byte newValue) || newValue == oldValue)
                    continue;
                data[offset] = newValue;
                data[offset + 1] = 0;
                changed++;
            }
        }
        return changed;
    }

    private static IReadOnlyDictionary<byte, byte> ParseMapping()
    {
        var result = new Dictionary<byte, byte>();
        foreach (string pair in MappingText.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string[] values = pair.Split(':', 2);
            if (values.Length == 2 &&
                byte.TryParse(values[0], out byte oldValue) &&
                byte.TryParse(values[1], out byte newValue))
                result[oldValue] = newValue;
        }
        return result;
    }
}
