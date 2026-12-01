namespace GenWave.MediaLibrary.Scan;

/// <summary>
/// Lists every file under the media root exactly once by its real path (gh-#650). The catalog's
/// identity is the path, so a symlink under the root that points back into the root would otherwise
/// list the same physical file twice and add a ghost row for it.
/// <list type="bullet">
/// <item>A symlink (file or folder) whose target is inside the root is skipped; the target is listed
/// under its own path.</item>
/// <item>A symlink whose target is outside the root is followed and listed by its link path, the
/// only path the root has for it.</item>
/// <item>A folder already walked is never walked again, which also stops symlink loops.</item>
/// </list>
/// </summary>
internal static class MediaTreeWalker
{
    // Hidden/System are skipped as before; recursion is done by hand so each folder link is judged.
    static readonly EnumerationOptions OneLevel = new() { IgnoreInaccessible = true };

    public static IEnumerable<string> EnumerateFiles(string root)
    {
        var rootPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var rootReal = RealDirectory(rootPath) ?? rootPath;
        var walked = new HashSet<string>(StringComparer.Ordinal) { rootPath, rootReal };
        var pending = new Stack<string>();
        pending.Push(rootPath);

        while (pending.Count > 0)
        {
            var dir = pending.Pop();
            // No catch: a missing root or a folder vanishing mid-walk fails the whole tick, as the
            // recursive enumerator did, so a mount outage never reads as "every file is gone".
            foreach (var entry in new DirectoryInfo(dir).EnumerateFileSystemInfos("*", OneLevel))
            {
                if (entry.LinkTarget is null)
                {
                    if (entry is DirectoryInfo)
                    {
                        if (walked.Add(entry.FullName)) pending.Push(entry.FullName);
                    }
                    else
                    {
                        yield return entry.FullName;
                    }
                    continue;
                }

                var target = FinalTarget(entry);
                if (target is null || IsUnderRoot(target.FullName, rootPath, rootReal))
                    continue;   // dangling, or an alias of something listed under its own path

                if (target is DirectoryInfo)
                {
                    if (walked.Add(Path.TrimEndingDirectorySeparator(target.FullName))) pending.Push(entry.FullName);
                }
                else
                {
                    yield return entry.FullName;
                }
            }
        }
    }

    static string? RealDirectory(string path)
    {
        try
        {
            var target = new DirectoryInfo(path).ResolveLinkTarget(returnFinalTarget: true);
            return target is null ? null : Path.TrimEndingDirectorySeparator(target.FullName);
        }
        catch (IOException)
        {
            return null;
        }
    }

    static FileSystemInfo? FinalTarget(FileSystemInfo link)
    {
        try
        {
            var target = link.ResolveLinkTarget(returnFinalTarget: true);
            if (target is null || !target.Exists) return null;
            // A link to a folder resolves to a FileSystemInfo of the link's own kind; re-type it from disk.
            return Directory.Exists(target.FullName) ? new DirectoryInfo(target.FullName) : new FileInfo(target.FullName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    static bool IsUnderRoot(string path, string rootPath, string rootReal) =>
        IsUnder(path, rootPath) || IsUnder(path, rootReal);

    static bool IsUnder(string path, string root) =>
        path == root || path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal);
}
