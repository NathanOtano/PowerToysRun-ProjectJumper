using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace Community.PowerToys.Run.Plugin.ProjectJumper;

public static class VirtualDriveMapper
{
    private static readonly Regex SubstLinePattern = new(
        @"^\s*(?<letter>[A-Z]:)\\?:\s*=>\s*(?<target>.+?)\s*$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static string? NormalizeLetter(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim().TrimEnd('\\').TrimEnd(':');
        if (trimmed.Length != 1 || !char.IsLetter(trimmed[0]))
        {
            return null;
        }

        return char.ToUpperInvariant(trimmed[0]) + ":";
    }

    public static string RootForLetter(string letter)
    {
        return NormalizeLetter(letter) + "\\";
    }

    public static VirtualDriveStatus GetStatus(string? letter)
    {
        var normalizedLetter = NormalizeLetter(letter);
        if (normalizedLetter is null)
        {
            return new VirtualDriveStatus(false, string.Empty, null, "No virtual drive letter configured.");
        }

        var mappings = GetMappings();
        if (mappings.TryGetValue(normalizedLetter, out var target))
        {
            return new VirtualDriveStatus(true, normalizedLetter, target, $"{normalizedLetter} is mapped to {target}");
        }

        return new VirtualDriveStatus(false, normalizedLetter, null, $"{normalizedLetter} is not mapped.");
    }

    public static VirtualDriveResult Map(string letter, string targetPath)
    {
        var normalizedLetter = NormalizeLetter(letter);
        if (normalizedLetter is null)
        {
            return VirtualDriveResult.Fail("Invalid drive letter.");
        }

        if (string.IsNullOrWhiteSpace(targetPath) || !Directory.Exists(targetPath))
        {
            return VirtualDriveResult.Fail($"Target folder does not exist: {targetPath}");
        }

        var fullTarget = Path.GetFullPath(targetPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var status = GetStatus(normalizedLetter);
        if (status.IsMapped)
        {
            if (PathsEqual(status.TargetPath, fullTarget))
            {
                return VirtualDriveResult.Ok($"{normalizedLetter} is already mapped to {fullTarget}");
            }

            return VirtualDriveResult.Fail($"{normalizedLetter} is already mapped to {status.TargetPath}. Unmap it first.");
        }

        if (Directory.Exists(RootForLetter(normalizedLetter)))
        {
            return VirtualDriveResult.Fail($"{normalizedLetter} already exists and is not a subst mapping.");
        }

        return RunSubst($"{normalizedLetter} \"{fullTarget}\"", $"{normalizedLetter} mapped to {fullTarget}");
    }

    public static VirtualDriveResult Unmap(string letter)
    {
        var normalizedLetter = NormalizeLetter(letter);
        if (normalizedLetter is null)
        {
            return VirtualDriveResult.Fail("Invalid drive letter.");
        }

        var status = GetStatus(normalizedLetter);
        if (!status.IsMapped)
        {
            return VirtualDriveResult.Ok($"{normalizedLetter} is not mapped.");
        }

        return RunSubst($"{normalizedLetter} /D", $"{normalizedLetter} unmapped.");
    }

    public static string TranslateToVirtualPath(string path, string? letter, string? targetPath)
    {
        var normalizedLetter = NormalizeLetter(letter);
        if (normalizedLetter is null || string.IsNullOrWhiteSpace(targetPath))
        {
            return path;
        }

        var fullPath = Path.GetFullPath(path);
        var fullTarget = Path.GetFullPath(targetPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (!fullPath.StartsWith(fullTarget, StringComparison.OrdinalIgnoreCase))
        {
            return path;
        }

        var suffix = fullPath[fullTarget.Length..].TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return string.IsNullOrWhiteSpace(suffix)
            ? RootForLetter(normalizedLetter)
            : Path.Combine(RootForLetter(normalizedLetter), suffix);
    }

    private static Dictionary<string, string> GetMappings()
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var output = RunCommand("subst", string.Empty);
        foreach (var line in output.Stdout.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var match = SubstLinePattern.Match(line);
            if (match.Success)
            {
                result[match.Groups["letter"].Value.ToUpperInvariant()] = match.Groups["target"].Value.Trim();
            }
        }

        return result;
    }

    private static VirtualDriveResult RunSubst(string arguments, string successMessage)
    {
        var output = RunCommand("subst", arguments);
        if (output.ExitCode == 0)
        {
            return VirtualDriveResult.Ok(successMessage);
        }

        var detail = string.IsNullOrWhiteSpace(output.Stderr) ? output.Stdout : output.Stderr;
        return VirtualDriveResult.Fail(detail.Trim());
    }

    private static CommandOutput RunCommand(string fileName, string arguments)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            },
        };

        process.Start();
        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();
        return new CommandOutput(process.ExitCode, stdout, stderr);
    }

    private static bool PathsEqual(string? left, string? right)
    {
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
        {
            return false;
        }

        return string.Equals(
            Path.GetFullPath(left).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            Path.GetFullPath(right).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            StringComparison.OrdinalIgnoreCase);
    }

    private sealed record CommandOutput(int ExitCode, string Stdout, string Stderr);
}

public sealed record VirtualDriveStatus(bool IsMapped, string Letter, string? TargetPath, string Message);

public sealed record VirtualDriveResult(bool Success, string Message)
{
    public static VirtualDriveResult Ok(string message) => new(true, message);

    public static VirtualDriveResult Fail(string message) => new(false, message);
}
