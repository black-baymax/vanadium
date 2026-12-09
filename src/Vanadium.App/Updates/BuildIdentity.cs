using System.Reflection;
using System.Runtime.InteropServices;

namespace Vanadium.App.Updates;

public sealed record BuildIdentity(
    string Version,
    string Commit,
    string BuildDate,
    string Rid,
    string Variant,
    string InstallKind,
    bool IsOfficialRelease)
{
    public bool IsFull => string.Equals(Variant, "full", StringComparison.OrdinalIgnoreCase);

    public static BuildIdentity Current { get; } = LoadFromAssembly(typeof(BuildIdentity).Assembly);

    public static BuildIdentity LoadFromAssembly(Assembly assembly)
    {
        var infoVer = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString(3)
            ?? "0.0.0-dev";

        // Strip +buildmetadata suffix added by SDK/MinVer for display version
        var plusIdx = infoVer.IndexOf('+');
        var cleanVersion = plusIdx >= 0 ? infoVer[..plusIdx] : infoVer;

        var meta = assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .ToDictionary(static a => a.Key, static a => a.Value ?? string.Empty, StringComparer.OrdinalIgnoreCase);

        var commit = meta.GetValueOrDefault("VanadiumCommit", "dev");
        var buildDate = meta.GetValueOrDefault("VanadiumBuildDate", "unknown");
        var rid = meta.GetValueOrDefault("VanadiumRid", RuntimeInformation.RuntimeIdentifier);
        var variant = meta.GetValueOrDefault("VanadiumVariant", "lite");
        var installKind = meta.GetValueOrDefault("VanadiumInstallKind", "portable");
        var isOfficial = !string.Equals(commit, "dev", StringComparison.OrdinalIgnoreCase) &&
                         !cleanVersion.Contains("alpha.0", StringComparison.OrdinalIgnoreCase);

        return new BuildIdentity(cleanVersion, commit, buildDate, rid, variant, installKind, isOfficial);
    }
}
