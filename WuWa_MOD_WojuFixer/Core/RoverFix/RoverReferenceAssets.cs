// Adapted from Moonholder Wuwa Mod Fixer v4.0.4 reference assets and resource loading.
// Original Author: Moonholder
// Original Project: https://github.com/Moonholder/Wuwa_Mod_Fixer
// Original License: GNU General Public License v3.0
// C# port for Woju MOD Fixer. Preserve this notice when redistributing.

using WuWa_MOD_WojuFixer.Core.RoverFix.Configuration;
using WuWa_MOD_WojuFixer.Core.RoverFix.ShapeKey;

namespace WuWa_MOD_WojuFixer.Core.RoverFix;

public static class RoverReferenceAssets
{
    public static string GetPath(string applicationBaseDirectory,RoverProfileDefinition profile)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationBaseDirectory);
        ArgumentNullException.ThrowIfNull(profile);
        return Path.Combine(applicationBaseDirectory,"Assets","RoverFix","ShapeKey",profile.ReferenceAssetFile);
    }
    public static ShapeKeyReferenceAsset Load(string applicationBaseDirectory,RoverProfileDefinition profile)
    {
        string path=GetPath(applicationBaseDirectory,profile);
        if(!File.Exists(path))throw new FileNotFoundException($"Rover reference asset '{profile.ReferenceAssetFile}' was not found.",path);
        var asset=SkRefParser.ParseFile(path);
        if(asset.RigKind!=RoverRigKind.Unspecified&&asset.RigKind!=profile.RigKind)throw new InvalidDataException("Rover reference asset rig does not match selected profile.");
        return asset;
    }
}
