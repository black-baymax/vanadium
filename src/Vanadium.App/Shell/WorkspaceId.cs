namespace Vanadium.App.Shell;

public enum WorkspaceId
{
    Servers = 0,
    Connections = 1,
    Routing = 2,
    Subscriptions = 3,
    Logs = 4,
    Cores = 5,
    Settings = 6,
}

public enum ServerStatusFilter
{
    All = 0,
    Active = 1,
    Fast = 2,
    Untested = 3,
    Failed = 4,
}
