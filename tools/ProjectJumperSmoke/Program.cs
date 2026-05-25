using Community.PowerToys.Run.Plugin.ProjectJumper;

var runMapSmoke = args.Any(arg => string.Equals(arg, "--map-smoke", StringComparison.OrdinalIgnoreCase));

Console.WriteLine($"Normalize P => {VirtualDriveMapper.NormalizeLetter("P")}");
Console.WriteLine($"Normalize P: => {VirtualDriveMapper.NormalizeLetter("P:")}");

if (!runMapSmoke)
{
    Console.WriteLine("Pass --map-smoke to create and remove a temporary subst mapping.");
    return;
}

var scratch = Path.Combine(Path.GetTempPath(), "ProjectJumperSmoke", Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(Path.Combine(scratch, "nested"));

var letter = FindFreeLetter();
if (letter is null)
{
    Console.WriteLine("No free drive letter found for subst smoke.");
    Environment.Exit(2);
}

try
{
    var map = VirtualDriveMapper.Map(letter, scratch);
    Console.WriteLine(map.Message);
    if (!map.Success)
    {
        Environment.Exit(3);
    }

    var status = VirtualDriveMapper.GetStatus(letter);
    Console.WriteLine(status.Message);
    if (!status.IsMapped)
    {
        Environment.Exit(4);
    }

    var translated = VirtualDriveMapper.TranslateToVirtualPath(Path.Combine(scratch, "nested"), letter, scratch);
    Console.WriteLine($"translated={translated}");
    if (!translated.StartsWith(VirtualDriveMapper.RootForLetter(letter), StringComparison.OrdinalIgnoreCase))
    {
        Environment.Exit(5);
    }
}
finally
{
    var unmap = VirtualDriveMapper.Unmap(letter);
    Console.WriteLine(unmap.Message);
    Directory.Delete(scratch, recursive: true);
}

static string? FindFreeLetter()
{
    foreach (var letter in new[] { "Q:", "R:", "S:", "T:", "U:", "V:", "W:", "X:", "Y:", "Z:" })
    {
        if (!Directory.Exists(VirtualDriveMapper.RootForLetter(letter)) && !VirtualDriveMapper.GetStatus(letter).IsMapped)
        {
            return letter;
        }
    }

    return null;
}

