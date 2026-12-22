using System;
using System.IO;
using System.Linq;

namespace WuWa_MOD_WojuFixer.Core;

/// <summary>
/// Keeps all external runtime resources under the single Assets directory.
/// Migrates legacy loose files and the former "Assets JSON" directory safely.
/// </summary>
public static class ResourceAssetsLayout
{
    public static void Ensure(string applicationBaseDirectory, Action<string>? log = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationBaseDirectory);

        string root = Path.GetFullPath(applicationBaseDirectory);
        string assets = Path.Combine(root, "Assets");
        string shapeKey = Path.Combine(assets, "RoverFix", "ShapeKey");
        string legacyJson = Path.Combine(root, "Assets JSON");

        Directory.CreateDirectory(assets);
        Directory.CreateDirectory(shapeKey);

        // Migrate JSON files from the old sibling folder into Assets.
        if (Directory.Exists(legacyJson))
        {
            foreach (string source in Directory.EnumerateFiles(legacyJson, "*.json", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(legacyJson, source);
                string destination = Path.Combine(assets, relative);
                MoveOrValidateDuplicate(source, destination, log);
            }

            // Remove only directories that became empty; leave unrelated files untouched.
            foreach (string directory in Directory.GetDirectories(legacyJson, "*", SearchOption.AllDirectories)
                         .OrderByDescending(x => x.Length))
            {
                if (!Directory.EnumerateFileSystemEntries(directory).Any())
                    Directory.Delete(directory);
            }

            if (!Directory.EnumerateFileSystemEntries(legacyJson).Any())
            {
                Directory.Delete(legacyJson);
                log?.Invoke("Migrated legacy folder: Assets JSON -> Assets.");
            }
            else
            {
                log?.Invoke("Legacy Assets JSON folder contains non-JSON files; they were left untouched.");
            }
        }

        // Recover JSON files accidentally placed beside the EXE.
        foreach (string source in Directory.EnumerateFiles(root, "*.json", SearchOption.TopDirectoryOnly))
        {
            string destination = Path.Combine(assets, Path.GetFileName(source));
            MoveOrValidateDuplicate(source, destination, log);
        }

        // Recover SKREF files accidentally placed beside the EXE.
        foreach (string source in Directory.EnumerateFiles(root, "*.skref", SearchOption.TopDirectoryOnly))
        {
            string destination = Path.Combine(shapeKey, Path.GetFileName(source));
            MoveOrValidateDuplicate(source, destination, log);
        }
    }

    private static void MoveOrValidateDuplicate(string source, string destination, Action<string>? log)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);

        if (File.Exists(destination))
        {
            if (!FilesEqual(source, destination))
            {
                throw new IOException(
                    $"Resource name collision: '{Path.GetFileName(source)}' exists both outside and inside Assets, but the contents differ. " +
                    "No file was overwritten; resolve the duplicate manually.");
            }

            File.Delete(source);
            log?.Invoke($"Removed duplicate resource: {Path.GetFileName(source)} (identical copy already exists in Assets).");
            return;
        }

        File.Move(source, destination);
        log?.Invoke($"Moved resource: {Path.GetFileName(source)} -> {Path.GetRelativePath(Path.GetDirectoryName(Path.GetFullPath(source))!, destination)}");
    }

    private static bool FilesEqual(string first, string second)
    {
        var a = new FileInfo(first);
        var b = new FileInfo(second);
        if (a.Length != b.Length) return false;

        using var left = File.OpenRead(first);
        using var right = File.OpenRead(second);
        byte[] leftBuffer = new byte[81920];
        byte[] rightBuffer = new byte[81920];

        while (true)
        {
            int readLeft = left.Read(leftBuffer, 0, leftBuffer.Length);
            int readRight = right.Read(rightBuffer, 0, rightBuffer.Length);
            if (readLeft != readRight) return false;
            if (readLeft == 0) return true;

            for (int i = 0; i < readLeft; i++)
                if (leftBuffer[i] != rightBuffer[i]) return false;
        }
    }
}
