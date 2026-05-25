namespace Community.PowerToys.Run.Plugin.ProjectJumper;

public sealed class ProjectJumperSettings
{
    public string ProjectsBasePath { get; set; } = string.Empty;

    public string CurrentProject { get; set; } = string.Empty;

    public VirtualDriveSettings VirtualDrive { get; set; } = new();

    public List<string> RecentBasePaths { get; set; } = [];

    public List<QueryHistoryEntry> RecentQueries { get; set; } = [];
}

public sealed class VirtualDriveSettings
{
    public string Letter { get; set; } = string.Empty;

    public string TargetPath { get; set; } = string.Empty;

    public bool UseForOpenedPaths { get; set; } = true;

    public bool AutoMapOnProjectSelect { get; set; }
}

public sealed class QueryHistoryEntry
{
    public string ProjectsBasePath { get; set; } = string.Empty;

    public string CurrentProject { get; set; } = string.Empty;

    public string QueryText { get; set; } = string.Empty;

    public string ResultTitle { get; set; } = string.Empty;

    public string TargetPath { get; set; } = string.Empty;
}
