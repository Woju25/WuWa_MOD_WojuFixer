// Adapted from Moonholder Wuwa Mod Fixer v3.5.0 RoverFixer.
// Original Author: Moonholder
// Original Project: https://github.com/Moonholder/Wuwa_Mod_Fixer
// Original License: GNU General Public License v3.0

using System.Drawing;
using System.Drawing.Imaging;
using System.Buffers.Binary;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Pfim;
using WuWa_MOD_WojuFixer.Core.RoverFix.Configuration;

namespace WuWa_MOD_WojuFixer.Core.RoverFix;

/// <summary>
/// Restores the Rover material map derived from the old component lightmap and
/// applies Moonholder's BC7 hair-alpha correction when the legacy hair hash is present.
/// </summary>
public static class RoverTextureRestorer
{
    private static readonly Regex Section = new(
        @"(?ims)^\[(?<name>[^\]\r\n]+)\]\s*\r?\n(?<body>.*?)(?=^\s*\[[^\]\r\n]+\]\s*(?:\r?$)|\z)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex Hash = new(
        @"(?im)^\s*hash\s*=\s*(?<hash>[0-9a-f]{8})\s*(?:;.*)?$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex This = new(
        @"(?im)^\s*this\s*=\s*(?:ref\s+)?(?<resource>[^;\r\n]+)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex Filename = new(
        @"(?im)^\s*filename\s*=\s*[""]?(?<file>[^"";\r\n]+?)[""]?\s*(?:;.*)?$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public sealed record Result(string Text, bool Changed, IReadOnlyList<string> Changes);

    public static Result Apply(string ini, string baseDirectory, RoverProfileDefinition profile, Action<string>? log = null)
    {
        ArgumentNullException.ThrowIfNull(ini);
        ArgumentException.ThrowIfNullOrWhiteSpace(baseDirectory);
        ArgumentNullException.ThrowIfNull(profile);

        string text = ini;
        var changes = new List<string>();

        // RoverMale legacy materialmap adaptation is profile-specific.
        if (profile.Id == RoverProfileId.RoverMale)
        {
        // Moonholder v3.5 RoverMale: Component 2 lightmap -> generated R8 materialmap.
        bool hasSourceLightmap = Regex.IsMatch(text, @"(?im)^\s*hash\s*=\s*(?:21993deb|5422dac8)\s*(?:;.*)?$");
        const string materialHash = "faf5e483";
        if (hasSourceLightmap &&
            !Regex.IsMatch(text, @"(?im)^\[TextureOverride_Replace_faf5e483\]\s*$"))
        {
            var sections = Section.Matches(text).Cast<Match>().ToArray();
            Match? sourceOverride = null;
            string? sourceResource = null;
            foreach (var section in sections)
            {
                if (!section.Groups["name"].Value.StartsWith("TextureOverride", StringComparison.OrdinalIgnoreCase))
                    continue;
                var hash = Hash.Match(section.Groups["body"].Value);
                var resource = This.Match(section.Groups["body"].Value);
                if (hash.Success && resource.Success &&
                    (hash.Groups["hash"].Value.Equals("21993deb", StringComparison.OrdinalIgnoreCase) ||
                     hash.Groups["hash"].Value.Equals("5422dac8", StringComparison.OrdinalIgnoreCase)))
                {
                    sourceOverride = section;
                    sourceResource = resource.Groups["resource"].Value.Trim().Trim('"');
                    break;
                }
            }

            if (sourceOverride is not null && !string.IsNullOrWhiteSpace(sourceResource))
            {
                var resourceSection = sections.FirstOrDefault(s =>
                    s.Groups["name"].Value.Equals(sourceResource, StringComparison.OrdinalIgnoreCase));
                var fileMatch = resourceSection is null
                    ? Match.Empty
                    : Filename.Match(resourceSection.Groups["body"].Value);

                if (fileMatch.Success)
                {
                    string sourceRelative = fileMatch.Groups["file"].Value.Trim().Trim('"');
                    string sourcePath = Path.GetFullPath(Path.Combine(baseDirectory, sourceRelative));
                    if (File.Exists(sourcePath))
                    {
                        string stem = Path.GetFileNameWithoutExtension(sourceRelative);
                        string outputRelative = "Textures/" + stem + "_r8.png";
                        string outputPath = Path.Combine(baseDirectory, outputRelative.Replace('/', Path.DirectorySeparatorChar));
                        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);

                        if (!File.Exists(outputPath))
                            ExportDiscreteMaterialMap(sourcePath, outputPath, skinValue: 0, clothingValue: 4);

                        string resourceName = "ResourceTexture_Replace_" + materialHash;
                        string overrideName = "TextureOverride_Replace_" + materialHash;
                        string insertion = Environment.NewLine +
                            "[" + resourceName + "]" + Environment.NewLine +
                            "filename = " + outputRelative.Replace('\\', '/') + Environment.NewLine +
                            Environment.NewLine +
                            "[" + overrideName + "]" + Environment.NewLine +
                            "hash = " + materialHash + Environment.NewLine +
                            "match_priority = 0" + Environment.NewLine +
                            "this = " + resourceName + Environment.NewLine;

                        int insertAt = sourceOverride.Index + sourceOverride.Length;
                        text = text.Insert(insertAt, insertion);
                        changes.Add("Generated RoverMale Component 2 R8 materialmap from its original lightmap.");
                        log?.Invoke("Rover texture restoration: generated Component 2 materialmap (faf5e483).");
                    }
                    else
                    {
                        log?.Invoke($"Rover texture restoration skipped: source lightmap file not found ({sourceRelative}).");
                    }
                }
            }
        }

        }

        // Female Regular uses two independent discrete materialmap adaptations.
        if (profile.Id == RoverProfileId.RoverFemale &&
            RoverProfileRules.MaterialMaps.TryGetValue(profile.Id, out var materialRules))
        {
            foreach (var rule in materialRules)
            {
                string overrideName = "TextureOverride_Replace_" + rule.MaterialHash;
                if (Regex.IsMatch(text, @"(?im)^\[" + Regex.Escape(overrideName) + @"\]\s*$"))
                    continue;

                var sections = Section.Matches(text).Cast<Match>().ToArray();
                Match? sourceOverride = null;
                string? sourceResource = null;
                foreach (var section in sections)
                {
                    if (!section.Groups["name"].Value.StartsWith("TextureOverride", StringComparison.OrdinalIgnoreCase) ||
                        section.Groups["name"].Value.StartsWith("TextureOverrideComponent", StringComparison.OrdinalIgnoreCase))
                        continue;
                    var hash = Hash.Match(section.Groups["body"].Value);
                    var resource = This.Match(section.Groups["body"].Value);
                    if (hash.Success && resource.Success &&
                        hash.Groups["hash"].Value.Equals(rule.SourceLightmapHash, StringComparison.OrdinalIgnoreCase))
                    {
                        sourceOverride = section;
                        sourceResource = resource.Groups["resource"].Value.Trim().Trim('"');
                        break;
                    }
                }
                if (sourceOverride is null || string.IsNullOrWhiteSpace(sourceResource))
                    continue;

                var resourceSection = sections.FirstOrDefault(s =>
                    s.Groups["name"].Value.Equals(sourceResource, StringComparison.OrdinalIgnoreCase));
                if (resourceSection is null) continue;
                var fileMatch = Filename.Match(resourceSection.Groups["body"].Value);
                if (!fileMatch.Success) continue;

                string sourceRelative = fileMatch.Groups["file"].Value.Trim().Trim('"');
                string sourcePath = Path.GetFullPath(Path.Combine(baseDirectory, sourceRelative));
                if (!File.Exists(sourcePath))
                {
                    log?.Invoke($"Rover materialmap skipped: source lightmap missing ({sourceRelative}).");
                    continue;
                }

                string stem = Path.GetFileNameWithoutExtension(sourceRelative);
                string outputRelative = $"Textures/{stem}_c{rule.ComponentId}_r8.png";
                string outputPath = Path.Combine(baseDirectory, outputRelative.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
                if (!File.Exists(outputPath))
                    ExportDiscreteMaterialMap(sourcePath, outputPath, rule.SkinValue ?? 0, rule.ClothingValue ?? 0);

                string resourceName = "ResourceTexture_Replace_" + rule.MaterialHash;
                string insertion = Environment.NewLine +
                    "[" + resourceName + "]" + Environment.NewLine +
                    "filename = " + outputRelative + Environment.NewLine + Environment.NewLine +
                    "[" + overrideName + "]" + Environment.NewLine +
                    "hash = " + rule.MaterialHash + Environment.NewLine +
                    "match_priority = 0" + Environment.NewLine +
                    "this = " + resourceName + Environment.NewLine;
                int insertAt = sourceOverride.Index + sourceOverride.Length;
                text = text.Insert(insertAt, insertion);
                changes.Add($"Generated Female Regular Component {rule.ComponentId} materialmap ({rule.MaterialHash}).");
                log?.Invoke($"Rover materialmap: generated Component {rule.ComponentId} R8 map ({rule.MaterialHash}).");
            }
        }

        if (profile.HairTextureTriggerHashes.Count > 0)
        {
            // Moonholder's Female Regular hair_fix has texture-alpha triggers
            // but no component-split indices. Keep texture correction independent
            // from the optional Component6 split configuration.
            var hairHashes = new HashSet<string>(profile.HairTextureTriggerHashes, StringComparer.OrdinalIgnoreCase);
            var sections = Section.Matches(text).Cast<Match>().ToArray();
            var texturePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var section in sections)
            {
                if (!section.Groups["name"].Value.StartsWith("TextureOverride", StringComparison.OrdinalIgnoreCase) ||
                    section.Groups["name"].Value.StartsWith("TextureOverrideComponent", StringComparison.OrdinalIgnoreCase))
                    continue;

                var hash = Hash.Match(section.Groups["body"].Value);
                if (!hash.Success || !hairHashes.Contains(hash.Groups["hash"].Value))
                    continue;

                foreach (Match resource in This.Matches(section.Groups["body"].Value))
                {
                    string resourceName = resource.Groups["resource"].Value.Trim().Trim('"');
                    var resourceSection = sections.FirstOrDefault(s =>
                        s.Groups["name"].Value.Equals(resourceName, StringComparison.OrdinalIgnoreCase));
                    if (resourceSection is null) continue;
                    var file = Filename.Match(resourceSection.Groups["body"].Value);
                    if (!file.Success) continue;
                    string relative = file.Groups["file"].Value.Trim().Trim('"');
                    texturePaths.Add(Path.GetFullPath(Path.Combine(baseDirectory, relative)));
                }
            }

            foreach (string texturePath in texturePaths)
            {
                if (!File.Exists(texturePath)) continue;
                if (MakeBc7Opaque(texturePath))
                {
                    changes.Add("Applied BC7 opaque-alpha correction to " + Path.GetFileName(texturePath));
                    log?.Invoke("Rover hair texture: corrected BC7 alpha in " + Path.GetFileName(texturePath));
                }
            }
        }

        return new Result(text, changes.Count > 0, changes);
    }

    private static void ExportShadingMask(string inputPath, string outputPath, byte backgroundGray)
    {
        using var image = Pfimage.FromFile(inputPath);
        int bytesPerPixel = image.BitsPerPixel / 8;
        if (bytesPerPixel < 3)
            throw new InvalidDataException($"Unsupported decoded DDS pixel format ({image.BitsPerPixel} bpp).");

        var pixels = new byte[image.Width * image.Height * 3];
        for (int y = 0; y < image.Height; y++)
        {
            int sourceRow = y * image.Stride;
            int targetRow = y * image.Width * 3;
            for (int x = 0; x < image.Width; x++)
            {
                int source = sourceRow + x * bytesPerPixel;
                byte red = image.Data[source];
                byte green = image.Data[source + 1];
                byte gray = red < 50 ? backgroundGray : green;
                int target = targetRow + x * 3;
                pixels[target] = gray;
                pixels[target + 1] = gray;
                pixels[target + 2] = gray;
            }
        }

        using var bitmap = new Bitmap(image.Width, image.Height, PixelFormat.Format24bppRgb);
        var rect = new Rectangle(0, 0, bitmap.Width, bitmap.Height);
        var data = bitmap.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
        try
        {
            int rowBytes = bitmap.Width * 3;
            var padded = new byte[Math.Abs(data.Stride) * bitmap.Height];
            for (int y = 0; y < bitmap.Height; y++)
                Buffer.BlockCopy(pixels, y * rowBytes, padded, y * Math.Abs(data.Stride), rowBytes);
            Marshal.Copy(padded, 0, data.Scan0, padded.Length);
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
        bitmap.Save(outputPath, System.Drawing.Imaging.ImageFormat.Jpeg);
    }

    
    private static void ExportDiscreteMaterialMap(string inputPath, string outputPath, byte skinValue, byte clothingValue)
    {
        using var image = Pfimage.FromFile(inputPath);
        int bytesPerPixel = image.BitsPerPixel / 8;
        if (bytesPerPixel < 3)
            throw new InvalidDataException($"Unsupported decoded DDS pixel format ({image.BitsPerPixel} bpp).");

        int width = image.Width, height = image.Height;
        bool hasStandardSkin = false;
        for (int y = 0; y < height && !hasStandardSkin; y++)
        for (int x = 0; x < width; x++)
        {
            int p = y * image.Stride + x * bytesPerPixel;
            if (IsLightmapSkin(image.Data[p], image.Data[p + 1], image.Data[p + 2]))
            { hasStandardSkin = true; break; }
        }

        var gray = new byte[checked(width * height)];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int source = y * image.Stride + x * bytesPerPixel;
            byte red = image.Data[source], green = image.Data[source + 1], blue = image.Data[source + 2];
            bool skin = hasStandardSkin ? IsLightmapSkin(red, green, blue) : IsFallbackSkin(red, green, blue);
            gray[y * width + x] = skin ? skinValue :
                (red > 20 || green > 20 || blue > 20 ? clothingValue : (byte)0);
        }

        SaveGrayscalePng(outputPath, width, height, gray);
    }

    // Writes PNG color type 0 (8-bit grayscale), matching Moonholder's L8 output.
    private static void SaveGrayscalePng(string path, int width, int height, byte[] pixels)
    {
        using var output = File.Create(path);
        output.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var ihdr = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(0, 4), (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(4, 4), (uint)height);
        ihdr[8] = 8; // bit depth
        ihdr[9] = 0; // grayscale
        WritePngChunk(output, "IHDR", ihdr);

        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            var row = new byte[width + 1];
            for (int y = 0; y < height; y++)
            {
                row[0] = 0; // PNG filter: None
                Buffer.BlockCopy(pixels, y * width, row, 1, width);
                zlib.Write(row);
            }
        }
        WritePngChunk(output, "IDAT", compressed.ToArray());
        WritePngChunk(output, "IEND", Array.Empty<byte>());
    }

    private static void WritePngChunk(Stream output, string type, byte[] data)
    {
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(length, (uint)data.Length);
        output.Write(length);
        byte[] typeBytes = Encoding.ASCII.GetBytes(type);
        output.Write(typeBytes);
        output.Write(data);
        uint crc = 0xFFFFFFFF;
        foreach (byte value in typeBytes.Concat(data))
        {
            crc ^= value;
            for (int bit = 0; bit < 8; bit++)
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
        }
        Span<byte> crcBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBytes, ~crc);
        output.Write(crcBytes);
    }

    private static bool IsLightmapSkin(byte r, byte g, byte b) =>
        r >= 225 && g * 100 >= r * 26 && g * 100 <= r * 43 && b <= 35 && r >= b + 30;

    private static bool IsFallbackSkin(byte r, byte g, byte b) =>
        r >= 220 && g >= 80 && b >= 40 && g >= b && r >= b + 50 && r >= g + 25 && r + b >= 2 * g;

    private static bool MakeBc7Opaque(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        if (bytes.Length < 148 || !bytes.AsSpan(0, 4).SequenceEqual("DDS "u8))
            return false;

        int dataOffset = bytes.AsSpan(84, 4).SequenceEqual("DX10"u8) ? 148 : 128;
        if (bytes.Length <= dataOffset || (bytes.Length - dataOffset) % 16 != 0)
            return false;

        bool changed = false;
        for (int offset = dataOffset; offset + 16 <= bytes.Length; offset += 16)
        {
            UInt128 bits = 0;
            for (int i = 0; i < 16; i++)
                bits |= (UInt128)bytes[offset + i] << (i * 8);

            int mode = TrailingZeroCount(bits);
            UInt128 mask = mode switch
            {
                4 => (int)((bits >> 5) & 0x03) switch
                {
                    0 => (UInt128)0xFFF << 38,
                    1 => (UInt128)0x3FF << 8,
                    2 => (UInt128)0x3FF << 18,
                    3 => (UInt128)0x3FF << 28,
                    _ => 0
                },
                5 => (int)((bits >> 6) & 0x03) switch
                {
                    0 => (UInt128)0xFFFF << 50,
                    1 => (UInt128)0x3FFF << 8,
                    2 => (UInt128)0x3FFF << 22,
                    3 => (UInt128)0x3FFF << 36,
                    _ => 0
                },
                6 => (UInt128)0x3FFF << 49,
                7 => (UInt128)0xFFFFF << 74,
                _ => 0
            };

            UInt128 updated = bits | mask;
            if (updated == bits) continue;
            changed = true;
            for (int i = 0; i < 16; i++)
                bytes[offset + i] = (byte)(updated >> (i * 8));
        }

        if (!changed) return false;
        string backup = BackupManager.CreateBackupPath(path, BackupType.VertexGroupFix);
        BackupManager.CreateBackupAndRegister(path, backup);
        File.WriteAllBytes(path, bytes);
        return true;
    }

    private static int TrailingZeroCount(UInt128 value)
    {
        ulong low = (ulong)value;
        if (low != 0) return System.Numerics.BitOperations.TrailingZeroCount(low);
        ulong high = (ulong)(value >> 64);
        return high == 0 ? 128 : 64 + System.Numerics.BitOperations.TrailingZeroCount(high);
    }
}
