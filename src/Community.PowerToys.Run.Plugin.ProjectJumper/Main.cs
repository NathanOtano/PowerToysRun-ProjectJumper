using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.Json;
using Wox.Plugin;

namespace Community.PowerToys.Run.Plugin.ProjectJumper;

public sealed class Main : IPlugin, IPluginI18n
{
    private const int MaxResults = 20;
    private const int MaxHistoryEntries = 8;
    private static readonly string[] ImageExtensions = [".bmp", ".exr", ".gif", ".jpeg", ".jpg", ".png", ".tga", ".tif", ".tiff", ".webp"];
    private static readonly string[] VideoExtensions = [".avi", ".mkv", ".mov", ".mp4", ".mxf", ".webm", ".wmv"];
    private static readonly string[] WorkfileExtensions = [".clip", ".psb", ".psd", ".tvp", ".tvpp"];
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private string _pluginDirectory = AppContext.BaseDirectory;
    private ProjectJumperSettings _settings = new();

    public string Name => "Project Jumper";

    public string Description => "Open project episode and shot folders from PowerToys Run.";

    public static string PluginID => "BA3AC0B8112F4FFFA45B20FA8BD3F6D4";

    public void Init(PluginInitContext context)
    {
        _pluginDirectory = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? AppContext.BaseDirectory;
        _settings = LoadSettings();
    }

    public List<Result> Query(Query query)
    {
        _settings = LoadSettings();
        EnsureBasePathHistory();

        var terms = SplitTerms(query.Search);
        if (terms.Count == 0)
        {
            return BuildHomeResults();
        }

        if (IsCommand(terms[0], "/set"))
        {
            return BuildSetResults(string.Join(' ', terms.Skip(1)));
        }

        if (IsCommand(terms[0], "/config"))
        {
            return BuildConfigResults("Open Project Jumper settings.");
        }

        if (IsCommand(terms[0], "/history"))
        {
            return BuildHistoryResults();
        }

        if (IsCommand(terms[0], "/clearhistory"))
        {
            return BuildClearHistoryResults();
        }

        if (IsCommand(terms[0], "/drive") || IsCommand(terms[0], "/map") || IsCommand(terms[0], "/subst"))
        {
            return BuildVirtualDriveResults(terms.Skip(1).ToList());
        }

        return BuildLookupResults(terms);
    }

    public string GetTranslatedPluginTitle()
    {
        return Name;
    }

    public string GetTranslatedPluginDescription()
    {
        return Description;
    }

    private List<Result> BuildHomeResults()
    {
        var results = new List<Result>();

        if (!HasBasePathConfigured())
        {
            results.AddRange(BuildRecentBasePathResults());
            results.AddRange(BuildRecentQueryResults());
            results.AddRange(BuildConfigResults("Configure `ProjectsBasePath` in settings.json before using `pr`."));
            return results;
        }

        var projectLabel = string.IsNullOrWhiteSpace(_settings.CurrentProject) ? "(not set)" : _settings.CurrentProject;
        var projectPath = GetCurrentProjectPath();

        results.Add(new Result
        {
            Title = $"Current project: {projectLabel}",
            SubTitle = projectPath is null
                ? "Use `pr /set` to choose the active project."
                : $"Open {projectPath}",
            IcoPath = "Images\\ProjectJumper.light.png",
            Score = 1000,
            Action = _ => projectPath is not null && OpenBasePath(projectPath),
        });

        results.Add(new Result
        {
            Title = "Choose active project",
            SubTitle = "Type `pr /set` to list project roots under the configured base folder.",
            IcoPath = "Images\\ProjectJumper.light.png",
            Score = 900,
            Action = _ => false,
        });

        results.AddRange(BuildRecentBasePathResults());
        results.AddRange(BuildRecentQueryResults());
        results.AddRange(BuildVirtualDriveSummaryResults());
        results.AddRange(BuildConfigResults("Open Project Jumper settings or plugin folder."));
        return results;
    }

    private List<Result> BuildSetResults(string filter)
    {
        if (!HasBasePathConfigured())
        {
            return BuildConfigResults("Configure `ProjectsBasePath` in settings.json before using `pr /set`.");
        }

        var basePath = _settings.ProjectsBasePath;
        try
        {
            var matches = Directory
                .EnumerateDirectories(basePath)
                .Select(path => new DirectoryInfo(path))
                .Select(directory => new
                {
                    Directory = directory,
                    Score = ComputeScore(directory.Name, filter),
                })
                .Where(x => string.IsNullOrWhiteSpace(filter) || x.Score > 0)
                .OrderByDescending(x => string.Equals(x.Directory.Name, _settings.CurrentProject, StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(x => x.Score)
                .ThenBy(x => x.Directory.Name, StringComparer.OrdinalIgnoreCase)
                .Take(MaxResults)
                .ToList();

            if (matches.Count == 0)
            {
                return new List<Result>
                {
                    new()
                    {
                        Title = "No project folders matched",
                        SubTitle = $"Nothing under {_settings.ProjectsBasePath} matches \"{filter}\".",
                        IcoPath = "Images\\ProjectJumper.light.png",
                        Score = 1000,
                        Action = _ => false,
                    },
                };
            }

            return matches.Select(x => new Result
            {
                Title = string.Equals(x.Directory.Name, _settings.CurrentProject, StringComparison.OrdinalIgnoreCase)
                    ? $"{x.Directory.Name} (current)"
                    : x.Directory.Name,
                SubTitle = $"Set active project to {x.Directory.Name} and open it.",
                IcoPath = "Images\\ProjectJumper.light.png",
                Score = 900 + x.Score,
                Action = _ =>
                {
                    _settings.CurrentProject = x.Directory.Name;
                    TryAutoMapVirtualDrive();
                    RememberCurrentBasePath();
                    SaveSettings(_settings);
                    return OpenPath(PreparePathForOpen(x.Directory.FullName));
                },
            }).ToList();
        }
        catch (Exception ex)
        {
            return BuildErrorResults($"Could not list projects in {_settings.ProjectsBasePath}.", ex.Message);
        }
    }

    private List<Result> BuildLookupResults(IReadOnlyList<string> terms)
    {
        if (!HasBasePathConfigured())
        {
            return BuildConfigResults("Configure `ProjectsBasePath` in settings.json before using `pr`.");
        }

        var projectPath = GetCurrentProjectPath();
        if (projectPath is null)
        {
            return new List<Result>
            {
                new()
                {
                    Title = "No active project selected",
                    SubTitle = "Use `pr /set` to choose the project root first.",
                    IcoPath = "Images\\ProjectJumper.light.png",
                    Score = 1000,
                    Action = _ => false,
                },
            };
        }

        if (terms.Count == 1 && IsCommand(terms[0], "suivi"))
        {
            return BuildTrackingResults(projectPath, terms[0]);
        }

        var lookup = ParseLookupTerms(terms);
        if (lookup is null)
        {
            return new List<Result>
            {
                new()
                {
                    Title = "Shot is required for media shortcuts",
                    SubTitle = "Use `pr [Episode] [Shot] img`, `vid`, or `wf`.",
                    IcoPath = "Images\\ProjectJumper.light.png",
                    Score = 1000,
                    Action = _ => false,
                },
            };
        }

        var queryText = string.Join(' ', terms);

        try
        {
            var episodeMatches = Directory
                .EnumerateDirectories(projectPath)
                .Select(path => new DirectoryInfo(path))
                .Select(directory => new
                {
                    Directory = directory,
                    Score = ComputeScore(directory.Name, lookup.EpisodeFilter),
                })
                .Where(x => x.Score > 0)
                .OrderByDescending(x => x.Score)
                .ThenBy(x => x.Directory.Name, StringComparer.OrdinalIgnoreCase)
                .Take(MaxResults)
                .ToList();

            if (episodeMatches.Count == 0)
            {
                return new List<Result>
                {
                    new()
                    {
                        Title = $"No episode matched \"{lookup.EpisodeFilter}\"",
                        SubTitle = $"Search root: {projectPath}",
                        IcoPath = "Images\\ProjectJumper.light.png",
                        Score = 1000,
                        Action = _ => false,
                    },
                };
            }

            if (string.IsNullOrWhiteSpace(lookup.ShotFilter))
            {
                return episodeMatches.Select(x => CreateFolderResult(
                    title: $"{_settings.CurrentProject} / {x.Directory.Name}",
                    subTitle: x.Directory.FullName,
                    path: x.Directory.FullName,
                    score: 800 + x.Score,
                    queryText: queryText)).ToList();
            }

            var shotMatches = episodeMatches
                .SelectMany(episode => Directory
                    .EnumerateDirectories(episode.Directory.FullName)
                    .Select(path => new DirectoryInfo(path))
                    .Select(directory => new ShotMatch(
                        episode.Directory,
                        directory,
                        ComputeScore(directory.Name, lookup.ShotFilter),
                        episode.Score)))
                .Where(x => x.ShotScore > 0)
                .OrderByDescending(x => x.EpisodeScore + x.ShotScore)
                .ThenBy(x => x.Episode.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(x => x.Directory.Name, StringComparer.OrdinalIgnoreCase)
                .Take(MaxResults)
                .ToList();

            if (shotMatches.Count == 0)
            {
                return new List<Result>
                {
                    new()
                    {
                        Title = $"No shot matched \"{lookup.ShotFilter}\" in {_settings.CurrentProject}",
                        SubTitle = $"Episode matches found for \"{lookup.EpisodeFilter}\", but not the shot.",
                        IcoPath = "Images\\ProjectJumper.light.png",
                        Score = 1000,
                        Action = _ => false,
                    },
                };
            }

            if (lookup.MediaMode != MediaMode.None)
            {
                return BuildMediaResults(shotMatches, lookup.MediaMode, queryText);
            }

            return shotMatches.Select(x => CreateFolderResult(
                title: $"{x.Episode.Name} / {x.Directory.Name}",
                subTitle: x.Directory.FullName,
                path: x.Directory.FullName,
                score: 800 + x.EpisodeScore + x.ShotScore,
                queryText: queryText)).ToList();
        }
        catch (Exception ex)
        {
            return BuildErrorResults("Could not search project folders.", ex.Message);
        }
    }

    private List<Result> BuildTrackingResults(string projectPath, string queryText)
    {
        try
        {
            var matches = GetTrackingCandidates(projectPath)
                .Select(candidate => new
                {
                    candidate.Path,
                    candidate.LocationLabel,
                    candidate.LocationScore,
                    Name = Path.GetFileName(candidate.Path),
                    MatchScore = ComputeScore(Path.GetFileName(candidate.Path), "suivi"),
                })
                .OrderByDescending(x => x.LocationScore)
                .ThenByDescending(x => x.MatchScore)
                .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                .Take(MaxResults)
                .ToList();

            if (matches.Count == 0)
            {
                return new List<Result>
                {
                    new()
                    {
                        Title = "No tracking board found",
                        SubTitle = $"No top-level file or folder containing \"Suivi\" was found in {projectPath} or next to it.",
                        IcoPath = "Images\\ProjectJumper.light.png",
                        Score = 1000,
                        Action = _ => false,
                    },
                };
            }

            return matches.Select((x, index) => CreateFileResult(
                title: $"Suivi: {x.Name}",
                subTitle: $"{x.LocationLabel} | {x.Path}",
                path: x.Path,
                score: 900 - index,
                queryText: queryText)).ToList();
        }
        catch (Exception ex)
        {
            return BuildErrorResults("Could not locate the tracking board.", ex.Message);
        }
    }

    private List<Result> BuildConfigResults(string subtitle)
    {
        EnsureSettingsFileExists();
        var settingsPath = GetSettingsPath();
        var pluginFolder = _pluginDirectory;

        return
        [
            new Result
            {
                Title = "Open settings.json",
                SubTitle = $"{subtitle} File: {settingsPath}",
                IcoPath = "Images\\ProjectJumper.light.png",
                Score = 640,
                Action = _ => OpenPath(settingsPath),
            },
            new Result
            {
                Title = "Open plugin folder",
                SubTitle = pluginFolder,
                IcoPath = "Images\\ProjectJumper.light.png",
                Score = 620,
                Action = _ => OpenPath(pluginFolder),
            },
        ];
    }

    private List<Result> BuildVirtualDriveSummaryResults()
    {
        var letter = VirtualDriveMapper.NormalizeLetter(_settings.VirtualDrive.Letter);
        if (letter is null)
        {
            return
            [
                new Result
                {
                    Title = "Virtual drive not configured",
                    SubTitle = "Use `pr /drive P: project` to map the active project to P:.",
                    IcoPath = "Images\\ProjectJumper.light.png",
                    Score = 720,
                    Action = _ => false,
                },
            ];
        }

        var targetPath = ResolveVirtualDriveTargetPath();
        var status = VirtualDriveMapper.GetStatus(letter);
        return
        [
            new Result
            {
                Title = status.IsMapped ? $"Virtual drive {letter} active" : $"Virtual drive {letter} not mapped",
                SubTitle = status.IsMapped
                    ? status.Message
                    : $"Target: {targetPath ?? "(not resolved)"}. Use `pr /drive` to map or unmap.",
                IcoPath = "Images\\ProjectJumper.light.png",
                Score = 715,
                Action = _ => false,
            },
        ];
    }

    private List<Result> BuildVirtualDriveResults(IReadOnlyList<string> terms)
    {
        if (terms.Count > 0 && (IsCommand(terms[0], "off") || IsCommand(terms[0], "unmap") || IsCommand(terms[0], "remove")))
        {
            return BuildVirtualDriveUnmapResult(clearSettings: true);
        }

        if (terms.Count > 0)
        {
            return BuildVirtualDriveSetResults(terms);
        }

        var results = new List<Result>();
        var letter = VirtualDriveMapper.NormalizeLetter(_settings.VirtualDrive.Letter);
        var targetPath = ResolveVirtualDriveTargetPath();
        var status = VirtualDriveMapper.GetStatus(letter);

        results.Add(new Result
        {
            Title = letter is null ? "Virtual drive not configured" : status.Message,
            SubTitle = "Examples: `pr /drive P: project`, `pr /drive P: base`, `pr /drive off`.",
            IcoPath = "Images\\ProjectJumper.light.png",
            Score = 1000,
            Action = _ => false,
        });

        if (letter is not null && targetPath is not null)
        {
            results.Add(new Result
            {
                Title = $"Map {letter} to {targetPath}",
                SubTitle = "Create or refresh the Windows subst mapping.",
                IcoPath = "Images\\ProjectJumper.light.png",
                Score = 950,
                Action = _ => ShowVirtualDriveResult(VirtualDriveMapper.Map(letter, targetPath)),
            });
        }

        if (letter is not null)
        {
            results.AddRange(BuildVirtualDriveUnmapResult(clearSettings: false));
        }

        results.AddRange(BuildConfigResults("Configure `VirtualDrive` in settings.json."));
        return results;
    }

    private List<Result> BuildVirtualDriveSetResults(IReadOnlyList<string> terms)
    {
        var letter = VirtualDriveMapper.NormalizeLetter(terms[0]);
        if (letter is null)
        {
            return BuildErrorResults("Invalid virtual drive letter", "Use a single letter, for example `pr /drive P: project`.");
        }

        var targetPath = ResolveVirtualDriveCommandTarget(terms.Skip(1).ToList());
        if (targetPath is null)
        {
            return BuildErrorResults("Virtual drive target is unavailable", "Choose a project first, configure `ProjectsBasePath`, or pass an absolute folder path.");
        }

        return
        [
            new Result
            {
                Title = $"Map {letter} to {targetPath}",
                SubTitle = "Save this virtual drive setting and create the Windows subst mapping.",
                IcoPath = "Images\\ProjectJumper.light.png",
                Score = 1000,
                Action = _ =>
                {
                    _settings.VirtualDrive.Letter = letter;
                    _settings.VirtualDrive.TargetPath = targetPath;
                    SaveSettings(_settings);
                    return ShowVirtualDriveResult(VirtualDriveMapper.Map(letter, targetPath));
                },
            },
        ];
    }

    private List<Result> BuildVirtualDriveUnmapResult(bool clearSettings)
    {
        var letter = VirtualDriveMapper.NormalizeLetter(_settings.VirtualDrive.Letter);
        if (letter is null)
        {
            return BuildErrorResults("No virtual drive configured", "There is no configured virtual drive letter to unmap.");
        }

        return
        [
            new Result
            {
                Title = clearSettings ? $"Unmap and clear {letter}" : $"Unmap {letter}",
                SubTitle = "Remove the Windows subst mapping.",
                IcoPath = "Images\\ProjectJumper.light.png",
                Score = clearSettings ? 900 : 850,
                Action = _ =>
                {
                    var result = VirtualDriveMapper.Unmap(letter);
                    if (clearSettings)
                    {
                        _settings.VirtualDrive = new VirtualDriveSettings();
                        SaveSettings(_settings);
                    }

                    return ShowVirtualDriveResult(result);
                },
            },
        ];
    }

    private List<Result> BuildHistoryResults()
    {
        var results = new List<Result>();

        if (_settings.RecentBasePaths.Count == 0 && _settings.RecentQueries.Count == 0)
        {
            results.Add(new Result
            {
                Title = "History is empty",
                SubTitle = "Use pj, pj /set, or a lookup query to populate recent base folders and recent queries.",
                IcoPath = "Images\\ProjectJumper.light.png",
                Score = 1000,
                Action = _ => false,
            });

            results.AddRange(BuildClearHistoryResults());
            return results;
        }

        results.AddRange(_settings.RecentBasePaths
            .Where(path => !string.IsNullOrWhiteSpace(path) && Directory.Exists(path))
            .Take(MaxHistoryEntries)
            .Select((path, index) => new Result
            {
                Title = $"Base folder: {path}",
                SubTitle = "Set this base folder as active and open it.",
                IcoPath = "Images\\ProjectJumper.light.png",
                Score = 1000 - index,
                Action = _ => ActivateBasePath(path),
            }));

        results.AddRange(_settings.RecentQueries
            .Where(entry => IsValidHistoryEntry(entry))
            .Take(MaxHistoryEntries)
            .Select((entry, index) => new Result
            {
                Title = $"Query: {entry.QueryText}",
                SubTitle = $"{entry.CurrentProject} | {entry.ResultTitle}",
                IcoPath = "Images\\ProjectJumper.light.png",
                Score = 900 - index,
                Action = _ => ReopenHistoryEntry(entry),
            }));

        results.AddRange(BuildClearHistoryResults());
        return results;
    }

    private List<Result> BuildClearHistoryResults()
    {
        return
        [
            new Result
            {
                Title = "Clear recent history",
                SubTitle = "Remove saved base folders and query history.",
                IcoPath = "Images\\ProjectJumper.light.png",
                Score = 500,
                Action = _ => ClearHistory(),
            },
        ];
    }

    private List<Result> BuildRecentBasePathResults()
    {
        return _settings.RecentBasePaths
            .Where(path => !string.IsNullOrWhiteSpace(path) && Directory.Exists(path))
            .Take(MaxHistoryEntries)
            .Select((path, index) => new Result
            {
                Title = string.Equals(path, _settings.ProjectsBasePath, StringComparison.OrdinalIgnoreCase)
                    ? $"Recent base folder: {path} (current)"
                    : $"Recent base folder: {path}",
                SubTitle = "Set this base folder as active and open it.",
                IcoPath = "Images\\ProjectJumper.light.png",
                Score = 880 - index,
                Action = _ => ActivateBasePath(path),
            })
            .ToList();
    }

    private List<Result> BuildRecentQueryResults()
    {
        return _settings.RecentQueries
            .Where(entry => IsValidHistoryEntry(entry))
            .Take(MaxHistoryEntries)
            .Select((entry, index) => new Result
            {
                Title = $"Recent query: {entry.QueryText}",
                SubTitle = $"{entry.CurrentProject} | {entry.ResultTitle}",
                IcoPath = "Images\\ProjectJumper.light.png",
                Score = 780 - index,
                Action = _ => ReopenHistoryEntry(entry),
            })
            .ToList();
    }

    private List<Result> BuildErrorResults(string title, string message)
    {
        return
        [
            new Result
            {
                Title = title,
                SubTitle = message,
                IcoPath = "Images\\ProjectJumper.light.png",
                Score = 1000,
                Action = _ => false,
            },
        ];
    }

    private Result CreateFolderResult(string title, string subTitle, string path, int score, string? queryText = null)
    {
        return new Result
        {
            Title = title,
            SubTitle = subTitle,
            IcoPath = "Images\\ProjectJumper.light.png",
            Score = score,
            Action = _ => OpenLookupResult(path, title, queryText),
        };
    }

    private Result CreateFileResult(string title, string subTitle, string path, int score, string? queryText = null)
    {
        return new Result
        {
            Title = title,
            SubTitle = subTitle,
            IcoPath = "Images\\ProjectJumper.light.png",
            Score = score,
            Action = _ => OpenLookupResult(path, title, queryText),
        };
    }

    private List<Result> BuildMediaResults(IReadOnlyList<ShotMatch> shotMatches, MediaMode mediaMode, string queryText)
    {
        var results = shotMatches
            .Select(x => new
            {
                x.Episode,
                x.Directory,
                x.EpisodeScore,
                x.ShotScore,
                File = GetLatestMediaFile(x.Directory.FullName, mediaMode),
            })
            .Where(x => x.File is not null)
            .Select(x => CreateFileResult(
                title: $"{x.Episode.Name} / {x.Directory.Name} / last {GetMediaLabel(mediaMode)}",
                subTitle: x.File!.FullName,
                path: x.File.FullName,
                score: 800 + x.EpisodeScore + x.ShotScore,
                queryText: queryText))
            .ToList();

        if (results.Count > 0)
        {
            return results;
        }

        return new List<Result>
        {
            new()
            {
                Title = $"No {GetMediaLabel(mediaMode)} found at shot root",
                SubTitle = "The shot folder matched, but no supported media file was found at its top level.",
                IcoPath = "Images\\ProjectJumper.light.png",
                Score = 1000,
                Action = _ => false,
            },
        };
    }

    private static LookupRequest? ParseLookupTerms(IReadOnlyList<string> terms)
    {
        if (terms.Count == 0)
        {
            return null;
        }

        var mediaMode = TryParseMediaMode(terms[^1]);
        var lookupTerms = mediaMode == MediaMode.None ? terms : terms.Take(terms.Count - 1).ToList();
        if (lookupTerms.Count == 0)
        {
            return null;
        }

        var shotFilter = lookupTerms.Count > 1 ? string.Join(' ', lookupTerms.Skip(1)) : string.Empty;
        if (mediaMode != MediaMode.None && string.IsNullOrWhiteSpace(shotFilter))
        {
            return null;
        }

        return new LookupRequest(lookupTerms[0], shotFilter, mediaMode);
    }

    private static MediaMode TryParseMediaMode(string value)
    {
        if (IsCommand(value, "img") || IsCommand(value, "image"))
        {
            return MediaMode.Image;
        }

        if (IsCommand(value, "vid") || IsCommand(value, "video"))
        {
            return MediaMode.Video;
        }

        if (IsCommand(value, "wf") || IsCommand(value, "workfile"))
        {
            return MediaMode.Workfile;
        }

        return MediaMode.None;
    }

    private static FileInfo? GetLatestMediaFile(string folderPath, MediaMode mediaMode)
    {
        var extensions = mediaMode switch
        {
            MediaMode.Image => ImageExtensions,
            MediaMode.Video => VideoExtensions,
            MediaMode.Workfile => WorkfileExtensions,
            _ => [],
        };

        return Directory
            .EnumerateFiles(folderPath)
            .Where(path => extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
            .Select(path => new FileInfo(path))
            .OrderByDescending(file => file.LastWriteTimeUtc)
            .ThenByDescending(file => file.Name, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
    }

    private static string GetMediaLabel(MediaMode mediaMode)
    {
        return mediaMode switch
        {
            MediaMode.Image => "image",
            MediaMode.Video => "video",
            MediaMode.Workfile => "workfile",
            _ => "file",
        };
    }

    private static IEnumerable<(string Path, string LocationLabel, int LocationScore)> GetTrackingCandidates(string projectPath)
    {
        foreach (var path in EnumerateTrackingEntries(projectPath))
        {
            yield return (path, "Project root", 2);
        }

        var parentPath = Directory.GetParent(projectPath)?.FullName;
        if (string.IsNullOrWhiteSpace(parentPath) || string.Equals(parentPath, projectPath, StringComparison.OrdinalIgnoreCase))
        {
            yield break;
        }

        foreach (var path in EnumerateTrackingEntries(parentPath))
        {
            yield return (path, "Parent of project root", 1);
        }
    }

    private static IEnumerable<string> EnumerateTrackingEntries(string rootPath)
    {
        if (!Directory.Exists(rootPath))
        {
            yield break;
        }

        foreach (var path in Directory.EnumerateFileSystemEntries(rootPath))
        {
            var name = Path.GetFileName(path);
            if (name.Contains("suivi", StringComparison.OrdinalIgnoreCase))
            {
                yield return path;
            }
        }
    }

    private bool HasBasePathConfigured()
    {
        return !string.IsNullOrWhiteSpace(_settings.ProjectsBasePath) && Directory.Exists(_settings.ProjectsBasePath);
    }

    private string? GetCurrentProjectPath()
    {
        if (!HasBasePathConfigured() || string.IsNullOrWhiteSpace(_settings.CurrentProject))
        {
            return null;
        }

        var projectPath = Path.Combine(_settings.ProjectsBasePath, _settings.CurrentProject);
        return Directory.Exists(projectPath) ? projectPath : null;
    }

    private string GetSettingsPath()
    {
        return Path.Combine(_pluginDirectory, "settings.json");
    }

    private void EnsureSettingsFileExists()
    {
        if (File.Exists(GetSettingsPath()))
        {
            return;
        }

        SaveSettings(_settings);
    }

    private ProjectJumperSettings LoadSettings()
    {
        try
        {
            var path = GetSettingsPath();
            if (!File.Exists(path))
            {
                return new ProjectJumperSettings();
            }

            var json = File.ReadAllText(path);
            return NormalizeSettings(JsonSerializer.Deserialize<ProjectJumperSettings>(json, JsonOptions) ?? new ProjectJumperSettings());
        }
        catch
        {
            return new ProjectJumperSettings();
        }
    }

    private void SaveSettings(ProjectJumperSettings settings)
    {
        NormalizeSettings(settings);
        var json = JsonSerializer.Serialize(settings, JsonOptions);
        File.WriteAllText(GetSettingsPath(), json);
    }

    private static ProjectJumperSettings NormalizeSettings(ProjectJumperSettings settings)
    {
        settings.VirtualDrive ??= new VirtualDriveSettings();
        settings.RecentBasePaths ??= [];
        settings.RecentQueries ??= [];

        settings.RecentBasePaths = settings.RecentBasePaths
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MaxHistoryEntries)
            .ToList();

        settings.RecentQueries = settings.RecentQueries
            .Where(entry => !string.IsNullOrWhiteSpace(entry.QueryText))
            .GroupBy(entry => $"{entry.ProjectsBasePath}|{entry.CurrentProject}|{entry.QueryText}|{entry.TargetPath}", StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .Take(MaxHistoryEntries)
            .ToList();

        return settings;
    }

    private void EnsureBasePathHistory()
    {
        if (RememberCurrentBasePath())
        {
            SaveSettings(_settings);
        }
    }

    private bool RememberCurrentBasePath()
    {
        return RememberBasePath(_settings.ProjectsBasePath);
    }

    private bool RememberBasePath(string? basePath)
    {
        if (string.IsNullOrWhiteSpace(basePath))
        {
            return false;
        }

        var originalPaths = _settings.RecentBasePaths.ToList();

        _settings.RecentBasePaths.RemoveAll(path => string.Equals(path, basePath, StringComparison.OrdinalIgnoreCase));
        _settings.RecentBasePaths.Insert(0, basePath);
        if (_settings.RecentBasePaths.Count > MaxHistoryEntries)
        {
            _settings.RecentBasePaths.RemoveRange(MaxHistoryEntries, _settings.RecentBasePaths.Count - MaxHistoryEntries);
        }

        return !_settings.RecentBasePaths.SequenceEqual(originalPaths, StringComparer.OrdinalIgnoreCase);
    }

    private void RememberQuery(string queryText, string resultTitle, string targetPath)
    {
        if (string.IsNullOrWhiteSpace(queryText) || string.IsNullOrWhiteSpace(targetPath))
        {
            return;
        }

        var entry = new QueryHistoryEntry
        {
            ProjectsBasePath = _settings.ProjectsBasePath,
            CurrentProject = _settings.CurrentProject,
            QueryText = queryText,
            ResultTitle = resultTitle,
            TargetPath = targetPath,
        };

        _settings.RecentQueries.RemoveAll(existing =>
            string.Equals(existing.ProjectsBasePath, entry.ProjectsBasePath, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(existing.CurrentProject, entry.CurrentProject, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(existing.QueryText, entry.QueryText, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(existing.TargetPath, entry.TargetPath, StringComparison.OrdinalIgnoreCase));

        _settings.RecentQueries.Insert(0, entry);
        if (_settings.RecentQueries.Count > MaxHistoryEntries)
        {
            _settings.RecentQueries.RemoveRange(MaxHistoryEntries, _settings.RecentQueries.Count - MaxHistoryEntries);
        }
    }

    private bool ActivateBasePath(string path)
    {
        _settings.ProjectsBasePath = path;
        if (!Directory.Exists(Path.Combine(path, _settings.CurrentProject)))
        {
            _settings.CurrentProject = string.Empty;
        }

        TryAutoMapVirtualDrive();
        RememberCurrentBasePath();
        SaveSettings(_settings);
        return OpenPath(PreparePathForOpen(path));
    }

    private bool OpenBasePath(string path)
    {
        TryAutoMapVirtualDrive();
        RememberCurrentBasePath();
        SaveSettings(_settings);
        return OpenPath(PreparePathForOpen(path));
    }

    private bool OpenLookupResult(string path, string title, string? queryText)
    {
        TryAutoMapVirtualDrive();
        RememberCurrentBasePath();
        if (!string.IsNullOrWhiteSpace(queryText))
        {
            RememberQuery(queryText, title, path);
        }

        SaveSettings(_settings);
        return OpenPath(PreparePathForOpen(path));
    }

    private bool ReopenHistoryEntry(QueryHistoryEntry entry)
    {
        if (!IsValidHistoryEntry(entry))
        {
            return false;
        }

        _settings.ProjectsBasePath = entry.ProjectsBasePath;
        _settings.CurrentProject = entry.CurrentProject;
        TryAutoMapVirtualDrive();
        RememberCurrentBasePath();
        RememberQuery(entry.QueryText, entry.ResultTitle, entry.TargetPath);
        SaveSettings(_settings);
        return OpenPath(PreparePathForOpen(entry.TargetPath));
    }

    private bool ClearHistory()
    {
        _settings.RecentBasePaths.Clear();
        _settings.RecentQueries.Clear();
        SaveSettings(_settings);
        return true;
    }

    private static bool IsValidHistoryEntry(QueryHistoryEntry entry)
    {
        if (string.IsNullOrWhiteSpace(entry.QueryText) || string.IsNullOrWhiteSpace(entry.ProjectsBasePath))
        {
            return false;
        }

        if (!Directory.Exists(entry.ProjectsBasePath))
        {
            return false;
        }

        return Directory.Exists(entry.TargetPath) || File.Exists(entry.TargetPath);
    }

    private static List<string> SplitTerms(string? search)
    {
        return string.IsNullOrWhiteSpace(search)
            ? []
            : search.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
    }

    private static bool IsCommand(string value, string command)
    {
        return string.Equals(value, command, StringComparison.OrdinalIgnoreCase);
    }

    private static int ComputeScore(string candidate, string filter)
    {
        if (string.IsNullOrWhiteSpace(filter))
        {
            return 100;
        }

        if (string.Equals(candidate, filter, StringComparison.OrdinalIgnoreCase))
        {
            return 300;
        }

        if (candidate.StartsWith(filter, StringComparison.OrdinalIgnoreCase))
        {
            return 200 - Math.Max(0, candidate.Length - filter.Length);
        }

        var containsIndex = candidate.IndexOf(filter, StringComparison.OrdinalIgnoreCase);
        if (containsIndex >= 0)
        {
            return 100 - containsIndex;
        }

        return 0;
    }

    private static bool OpenPath(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = path,
                UseShellExecute = true,
            });

            return true;
        }
        catch
        {
            return false;
        }
    }

    private string PreparePathForOpen(string path)
    {
        if (!_settings.VirtualDrive.UseForOpenedPaths)
        {
            return path;
        }

        var letter = VirtualDriveMapper.NormalizeLetter(_settings.VirtualDrive.Letter);
        var targetPath = ResolveVirtualDriveTargetPath();
        if (letter is null || targetPath is null || !VirtualDriveMapper.GetStatus(letter).IsMapped)
        {
            return path;
        }

        var translatedPath = VirtualDriveMapper.TranslateToVirtualPath(path, letter, targetPath);
        return Directory.Exists(translatedPath) || File.Exists(translatedPath) ? translatedPath : path;
    }

    private bool TryAutoMapVirtualDrive()
    {
        if (!_settings.VirtualDrive.AutoMapOnProjectSelect)
        {
            return false;
        }

        var letter = VirtualDriveMapper.NormalizeLetter(_settings.VirtualDrive.Letter);
        var targetPath = ResolveVirtualDriveTargetPath();
        if (letter is null || targetPath is null)
        {
            return false;
        }

        return VirtualDriveMapper.Map(letter, targetPath).Success;
    }

    private string? ResolveVirtualDriveCommandTarget(IReadOnlyList<string> terms)
    {
        if (terms.Count == 0 || IsCommand(terms[0], "project") || IsCommand(terms[0], "current"))
        {
            return GetCurrentProjectPath() ?? (HasBasePathConfigured() ? _settings.ProjectsBasePath : null);
        }

        if (IsCommand(terms[0], "base") || IsCommand(terms[0], "root"))
        {
            return HasBasePathConfigured() ? _settings.ProjectsBasePath : null;
        }

        var path = string.Join(' ', terms);
        return Directory.Exists(path) ? Path.GetFullPath(path) : null;
    }

    private string? ResolveVirtualDriveTargetPath()
    {
        var target = _settings.VirtualDrive.TargetPath;
        if (string.IsNullOrWhiteSpace(target))
        {
            return GetCurrentProjectPath() ?? (HasBasePathConfigured() ? _settings.ProjectsBasePath : null);
        }

        if (string.Equals(target, "{CurrentProjectPath}", StringComparison.OrdinalIgnoreCase))
        {
            return GetCurrentProjectPath();
        }

        if (string.Equals(target, "{ProjectsBasePath}", StringComparison.OrdinalIgnoreCase))
        {
            return HasBasePathConfigured() ? _settings.ProjectsBasePath : null;
        }

        return Directory.Exists(target) ? Path.GetFullPath(target) : null;
    }

    private static bool ShowVirtualDriveResult(VirtualDriveResult result)
    {
        // PowerToys Run already closes after action; returning the status keeps the action result deterministic.
        return result.Success;
    }

    private enum MediaMode
    {
        None,
        Image,
        Video,
        Workfile,
    }

    private sealed record LookupRequest(string EpisodeFilter, string ShotFilter, MediaMode MediaMode);

    private sealed record ShotMatch(DirectoryInfo Episode, DirectoryInfo Directory, int ShotScore, int EpisodeScore);
}
