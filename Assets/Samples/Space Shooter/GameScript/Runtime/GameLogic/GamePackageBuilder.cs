using System;
using NextAsset.FileAccess;
using NextAsset.Loading;
using NextAsset.Manifest;

/// <summary>
/// Sample host: builds the NextAsset resource package for each play mode.
/// Editor simulation is delegated to a builder registered by the editor-only script (runtime scripts cannot
/// reference editor assemblies); offline reads the built manifest from the builtin source; online assembles
/// the builtin + sandbox sources and drives the remote version/manifest/download primitives.
/// </summary>
public static class GamePackageBuilder
{
    public const string PackageVersion = "1.0.0";

    /// <summary>Editor simulation build result: the created package or the failure description.</summary>
    public sealed class EditorSimulationBuildResult
    {
        public ResourcePackage Package;

        public string Error = string.Empty;
    }

    /// <summary>Registered by the editor-only simulation builder; null in player builds.</summary>
    public static Func<string, EditorSimulationBuildResult> EditorSimulationFactory;

    public static bool TryCreateEditorSimulationPackage(string packageName, out ResourcePackage package, out string error)
    {
        package = null;
        error = string.Empty;
        Func<string, EditorSimulationBuildResult> factory = EditorSimulationFactory;
        if (factory == null)
        {
            error = "编辑器模拟构建器未注册";
            return false;
        }

        EditorSimulationBuildResult result = factory(packageName);
        if (result == null || result.Package == null)
        {
            error = string.IsNullOrEmpty(result != null ? result.Error : null) ? "编辑器模拟构建失败" : result.Error;
            return false;
        }

        package = result.Package;
        return true;
    }

    public static bool TryCreateOfflinePackage(string packageName, out ResourcePackage package, out string error)
    {
        package = null;
        error = string.Empty;
        FileAccessSet set = FileAccessFactory.Create(EFileAccessMode.Offline, packageName);
        if (!TryReadBuiltinManifest(set.ReadOnly, packageName, out PackageManifest manifest, out error))
        {
            return false;
        }

        package = NextAssetSystem.CreatePackage(
            packageName, EPackageMode.Offline, manifest, set.ReadOnly, null, null, LoadingSettings.Default);
        return true;
    }

    public static FileAccessSet CreateOnlineFileAccess(string packageName)
    {
        return FileAccessFactory.Create(EFileAccessMode.Online, packageName, null, null);
    }

    public static ResourcePackage CreateOnlinePackage(string packageName, PackageManifest manifest, FileAccessSet set)
    {
        return NextAssetSystem.CreatePackage(
            packageName, EPackageMode.Online, manifest, set.ReadOnly, set.Writable, null, LoadingSettings.Default);
    }

    /// <summary>
    /// 读内置清单：先读 `{包名}.version` 拿到版本号，再读 `{包名}_{版本}.bytes`。
    /// 版本记录缺失时回落到示例自带的固定版本号，兼容只有一份手写清单的旧样例目录。
    /// </summary>
    private static bool TryReadBuiltinManifest(IFileAccess access, string packageName, out PackageManifest manifest, out string error)
    {
        manifest = null;
        string version = PackageVersion;
        FileAccessResult<byte[]> versionRead = access.ReadAllBytes(PackageFileNaming.GetPackageVersionFileName(packageName));
        if (versionRead.Success && versionRead.Value != null && versionRead.Value.Length > 0)
        {
            version = System.Text.Encoding.UTF8.GetString(versionRead.Value).Trim();
        }

        FileAccessResult<byte[]> read = access.ReadAllBytes(
            PackageFileNaming.GetManifestBinaryFileName(packageName, version));
        if (!read.Success)
        {
            error = "内置清单缺失: " + read.Error;
            return false;
        }

        if (!ManifestDeserializer.TryRead(read.Value, ManifestReadOptions.Default, out manifest, out error))
        {
            return false;
        }

        return true;
    }
}
