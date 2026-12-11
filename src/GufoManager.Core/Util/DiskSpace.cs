namespace GufoManager.Core.Util;

/// <summary>Disk use of models and free space checks.</summary>
public static class DiskSpace
{
    /// <summary>Total size of the files under a folder (0 if it doesn't exist).</summary>
    public static long FolderBytes(string dir)
    {
        if (!Directory.Exists(dir)) return 0;
        long sum = 0;
        var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", opts))
        {
            try { sum += f.Length; } catch (IOException) { }
        }
        return sum;
    }

    /// <summary>Free bytes on the drive holding a path, or null if it can't be read.</summary>
    public static long? FreeBytes(string path)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(path));
            return string.IsNullOrEmpty(root) ? null : new DriveInfo(root).AvailableFreeSpace;
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { return null; }
    }

    public static string DriveOf(string path)
    {
        try { return (Path.GetPathRoot(Path.GetFullPath(path)) ?? path).TrimEnd('\\'); }
        catch (ArgumentException) { return path; }
    }

    /// <summary>Room kept free on top of what an update needs.</summary>
    public const long Margin = 1L << 30;

    /// <summary>
    /// What an update needs on the Gufo folder's drive: the new version is unpacked into a staging
    /// folder beside the current one (the swap is a rename, and the old version is kept as a
    /// backup), so about the size of the unpacked release. Unknown unpacked size: the current
    /// folder's size, or three times the ZIP.
    /// </summary>
    public static long UpdateNeeds(long zipBytes, long currentGufoBytes) =>
        Math.Max(currentGufoBytes, zipBytes * 3) + Margin;

    /// <summary>
    /// A message if there isn't room for an update, or null. The download (if not already on disk)
    /// goes to the cache drive; unpacking goes to the Gufo folder's drive.
    /// </summary>
    public static string? CheckUpdate(long zipBytes, long currentGufoBytes, string gufoDir, long? gufoDriveFree,
                                      string? cacheDir = null, long? cacheDriveFree = null)
    {
        var problems = new List<string>();
        bool sameDrive = cacheDir is not null && string.Equals(DriveOf(cacheDir), DriveOf(gufoDir), StringComparison.OrdinalIgnoreCase);
        long unpack = UpdateNeeds(zipBytes, currentGufoBytes);
        long needOnGufo = unpack + (sameDrive ? zipBytes : 0);
        if (gufoDriveFree is { } g && g < needOnGufo)
            problems.Add($"{DriveOf(gufoDir)} has {Format.Size(g)} free; the update needs about {Format.Size(needOnGufo)} there (the new version is unpacked beside {gufoDir} before the switch).");
        if (cacheDir is not null && !sameDrive && cacheDriveFree is { } c && c < zipBytes + Margin)
            problems.Add($"{DriveOf(cacheDir)} has {Format.Size(c)} free; the download needs about {Format.Size(zipBytes + Margin)}.");
        return problems.Count == 0 ? null
            : "There isn't enough free disk space for this update, so nothing was changed.\n\n" + string.Join("\n", problems) +
              "\n\nFree some space (for example fewer previous versions to keep on the Settings page) and try again.";
    }

    /// <summary>
    /// A message if a model update (`gufo model update`) won't fit on the models drive, or null. Gufo downloads the
    /// changed files before it replaces the old ones, so the drive needs room for the whole download plus the margin.
    /// Unknown size or free space: null (no guess).
    /// </summary>
    public static string? CheckModelUpdate(string what, long downloadBytes, string modelsDir, long? free)
    {
        if (downloadBytes <= 0 || free is not { } f || f >= downloadBytes + Margin) return null;
        return $"There isn't room to update {what}: {DriveOf(modelsDir)} has {Format.Size(f)} free and the update downloads " +
               $"up to {Format.Size(downloadBytes)} (plus 1 GB to spare).\n\nRemove a model you don't use and try again.";
    }
}
