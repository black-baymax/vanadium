namespace Vanadium.Updater;

public static class DirectorySwapper
{
    public static void Swap(
        string sourceDir,
        string targetDir,
        IReadOnlyCollection<string> preserveEntries)
    {
        if (!Directory.Exists(sourceDir))
        {
            throw new DirectoryNotFoundException($"Source directory not found: {sourceDir}");
        }

        Directory.CreateDirectory(targetDir);
        var preserve = new HashSet<string>(preserveEntries, StringComparer.OrdinalIgnoreCase);

        var backupDir = Path.Combine(Path.GetTempPath(), $"vanadium_rollback_{Guid.NewGuid():N}");
        var backedUpFiles = new List<(string BackupPath, string OriginalPath)>();
        var createdFiles = new List<string>();
        var createdDirs = new List<string>();

        try
        {
            foreach (var entry in Directory.EnumerateFileSystemEntries(sourceDir))
            {
                var name = Path.GetFileName(entry);
                if (preserve.Contains(name))
                {
                    continue;
                }

                var destination = Path.Combine(targetDir, name);
                if (Directory.Exists(entry))
                {
                    CopyDirectoryWithBackup(entry, destination, targetDir, backupDir, backedUpFiles, createdFiles, createdDirs);
                }
                else
                {
                    CopyFileWithBackup(entry, destination, targetDir, backupDir, backedUpFiles, createdFiles);
                }
            }

            if (!OperatingSystem.IsWindows())
            {
                EnsureUnixExecutableBits(targetDir);
            }

            TryDeleteDirectory(backupDir);
        }
        catch
        {
            Rollback(backedUpFiles, createdFiles, createdDirs);
            TryDeleteDirectory(backupDir);
            throw;
        }
    }

    private static void CopyDirectoryWithBackup(
        string sourceDir,
        string targetDir,
        string targetRoot,
        string backupDir,
        List<(string BackupPath, string OriginalPath)> backedUpFiles,
        List<string> createdFiles,
        List<string> createdDirs)
    {
        if (!Directory.Exists(targetDir))
        {
            Directory.CreateDirectory(targetDir);
            createdDirs.Add(targetDir);
        }

        foreach (var file in Directory.EnumerateFiles(sourceDir))
        {
            var destFile = Path.Combine(targetDir, Path.GetFileName(file));
            CopyFileWithBackup(file, destFile, targetRoot, backupDir, backedUpFiles, createdFiles);
        }

        foreach (var dir in Directory.EnumerateDirectories(sourceDir))
        {
            var destSub = Path.Combine(targetDir, Path.GetFileName(dir));
            CopyDirectoryWithBackup(dir, destSub, targetRoot, backupDir, backedUpFiles, createdFiles, createdDirs);
        }
    }

    private static void CopyFileWithBackup(
        string sourceFile,
        string destFile,
        string targetRoot,
        string backupDir,
        List<(string BackupPath, string OriginalPath)> backedUpFiles,
        List<string> createdFiles)
    {
        var destParent = Path.GetDirectoryName(destFile);
        if (!string.IsNullOrEmpty(destParent))
        {
            Directory.CreateDirectory(destParent);
        }

        if (File.Exists(destFile))
        {
            var relPath = Path.GetRelativePath(targetRoot, destFile);
            var backupPath = Path.Combine(backupDir, relPath);
            var backupParent = Path.GetDirectoryName(backupPath);
            if (!string.IsNullOrEmpty(backupParent))
            {
                Directory.CreateDirectory(backupParent);
            }

            File.Copy(destFile, backupPath, overwrite: true);
            backedUpFiles.Add((backupPath, destFile));
        }
        else
        {
            createdFiles.Add(destFile);
        }

        File.Copy(sourceFile, destFile, overwrite: true);
    }

    private static void Rollback(
        List<(string BackupPath, string OriginalPath)> backedUpFiles,
        List<string> createdFiles,
        List<string> createdDirs)
    {
        for (var i = backedUpFiles.Count - 1; i >= 0; i--)
        {
            var (backupPath, originalPath) = backedUpFiles[i];
            try
            {
                if (File.Exists(backupPath))
                {
                    var parent = Path.GetDirectoryName(originalPath);
                    if (!string.IsNullOrEmpty(parent))
                    {
                        Directory.CreateDirectory(parent);
                    }

                    File.Copy(backupPath, originalPath, overwrite: true);
                }
            }
            catch
            {
                // Best-effort restore
            }
        }

        for (var i = createdFiles.Count - 1; i >= 0; i--)
        {
            try
            {
                if (File.Exists(createdFiles[i]))
                {
                    File.Delete(createdFiles[i]);
                }
            }
            catch
            {
                // Best-effort cleanup
            }
        }

        for (var i = createdDirs.Count - 1; i >= 0; i--)
        {
            try
            {
                if (Directory.Exists(createdDirs[i]) && !Directory.EnumerateFileSystemEntries(createdDirs[i]).Any())
                {
                    Directory.Delete(createdDirs[i], recursive: false);
                }
            }
            catch
            {
                // Best-effort cleanup
            }
        }
    }

    private static void EnsureUnixExecutableBits(string targetDir)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        const UnixFileMode execBits = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;

        string[] topLevelBins = ["Vanadium", "Vanadium.Updater", "createdump"];
        foreach (var name in topLevelBins)
        {
            var path = Path.Combine(targetDir, name);
            if (File.Exists(path))
            {
                File.SetUnixFileMode(path, File.GetUnixFileMode(path) | execBits);
            }
        }

        var binDir = Path.Combine(targetDir, "bin");
        if (Directory.Exists(binDir))
        {
            foreach (var file in Directory.EnumerateFiles(binDir, "*", SearchOption.AllDirectories))
            {
                var ext = Path.GetExtension(file);
                if (IsNonExecutableDataExtension(ext))
                {
                    continue;
                }

                File.SetUnixFileMode(file, File.GetUnixFileMode(file) | execBits);
            }
        }
    }

    private static bool IsNonExecutableDataExtension(string ext) =>
        ext.Equals(".dat", StringComparison.OrdinalIgnoreCase) ||
        ext.Equals(".mmdb", StringComparison.OrdinalIgnoreCase) ||
        ext.Equals(".metadb", StringComparison.OrdinalIgnoreCase) ||
        ext.Equals(".srs", StringComparison.OrdinalIgnoreCase) ||
        ext.Equals(".json", StringComparison.OrdinalIgnoreCase) ||
        ext.Equals(".txt", StringComparison.OrdinalIgnoreCase) ||
        ext.Equals(".yaml", StringComparison.OrdinalIgnoreCase) ||
        ext.Equals(".yml", StringComparison.OrdinalIgnoreCase) ||
        ext.Equals(".exe", StringComparison.OrdinalIgnoreCase) ||
        ext.Equals(".dll", StringComparison.OrdinalIgnoreCase) ||
        ext.Equals(".so", StringComparison.OrdinalIgnoreCase) ||
        ext.Equals(".dylib", StringComparison.OrdinalIgnoreCase);

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
            // Ignore temp cleanup failures
        }
    }
}
