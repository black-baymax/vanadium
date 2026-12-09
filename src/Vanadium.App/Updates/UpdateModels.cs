namespace Vanadium.App.Updates;

public enum UpdatePhase
{
    Idle = 0,
    Checking = 1,
    UpToDate = 2,
    Available = 3,
    Downloading = 4,
    Verifying = 5,
    ReadyToInstall = 6,
    ManualRequired = 7,
    Failed = 8,
}

public enum UpdateManualReason
{
    None = 0,
    ManagedPackage = 1,
    ReadOnlyLocation = 2,
    NoAsset = 3,
    UnofficialBuild = 4,
}

public enum UpdateFailure
{
    None = 0,
    Network = 1,
    Verify = 2,
    Storage = 3,
    Install = 4,
}

public sealed record ReleaseAssetInfo(
    string Name,
    string DownloadUrl,
    long SizeBytes);

public sealed record ReleaseInfo(
    string TagName,
    string Name,
    string BodyMarkdown,
    bool IsPreRelease,
    string HtmlUrl,
    IReadOnlyList<ReleaseAssetInfo> Assets);

public sealed record UpdateStatus(
    UpdatePhase Phase,
    string CurrentVersion,
    string? TargetVersion = null,
    string? ReleaseNotes = null,
    string? ReleasePageUrl = null,
    ReleaseAssetInfo? SelectedAsset = null,
    UpdateManualReason ManualReason = UpdateManualReason.None,
    UpdateFailure Failure = UpdateFailure.None,
    string? DetailMessage = null,
    float Progress = 0f,
    string? ChecksumsAssetUrl = null);
