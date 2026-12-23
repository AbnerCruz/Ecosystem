using Lunet.Core;

namespace Lunet.Client;

/// <summary>
/// Single package-path toolchain identity shared by <c>ApkView</c> and
/// <c>MainActivity.GameBuild</c> (LUN-R16). Heads must not persist a second
/// <see cref="BuildRecord"/> with a different toolchain for the same build.
/// </summary>
public static class GamePackageToolchain
{
    /// <summary>
    /// Canonical identity: Core (always via <see cref="GameBuildPipeline.PackageToolchainIdentity"/>)
    /// plus Compiler and Game assemblies — the same string on the shell and legacy Android paths.
    /// </summary>
    public static string Identity() =>
        GameBuildPipeline.PackageToolchainIdentity(
            typeof(Lunet.Compiler.GameCompiler).Assembly,
            typeof(Lunet.Game).Assembly);
}
