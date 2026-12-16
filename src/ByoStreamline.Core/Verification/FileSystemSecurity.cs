using System.IO.Compression;
using System.Runtime.InteropServices;
using ByoStreamline.Core.Catalog;

namespace ByoStreamline.Core.Verification;

/// <summary>
/// File-system and archive security guards: strict reparse-point / symlink rejection,
/// path traversal prevention, and safe isolated staging directories.
/// </summary>
public static class FileSystemSecurity
{
    private const uint IoReparseTagMountPoint = 0xA0000003;
    private const uint IoReparseTagSymlink = 0xA000000C;
    private const ushort UnixFileTypeMask = 0xF000;
    private const ushort UnixSymlinkType = 0xA000;
    private const int ErrorSharingViolationHResult = unchecked((int)0x80070020);
    private const int ErrorLockViolationHResult = unchecked((int)0x80070021);

    /// <summary>
    /// Returns true if an exception represents a Windows file-sharing or byte-range lock violation
    /// (e.g. a running application holding a DLL open with FILE_SHARE_READ).
    /// </summary>
    public static bool IsSharingViolation(Exception? ex) =>
        ex is IOException ioEx &&
        (ioEx.HResult == ErrorSharingViolationHResult || ioEx.HResult == ErrorLockViolationHResult);

    /// <summary>
    /// Non-destructively probes whether an existing file is actively locked against write/delete
    /// by another running process (such as Wildfire holding a verified DLL open with FILE_SHARE_READ).
    /// Does not write any bytes or alter file timestamps.
    /// </summary>
    public static bool IsFileLockedByRunningProcess(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath) || IsReparsePoint(filePath))
        {
            return false;
        }

        try
        {
            using var _ = new FileStream(filePath, FileMode.Open, FileAccess.Write, FileShare.Read);
            return false;
        }
        catch (IOException ex) when (IsSharingViolation(ex))
        {
            return true;
        }
        catch
        {
            // Do not misclassify ACL/read-only errors as an active process lock.
            return false;
        }
    }

    /// <summary>
    /// Returns true if the given file or directory carries the Windows ReparsePoint attribute
    /// (symbolic link, junction, mount point, cloud placeholder, etc.).
    /// </summary>
    public static bool IsReparsePoint(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            if (!File.Exists(path) && !Directory.Exists(path))
            {
                return false;
            }

            var attrs = File.GetAttributes(path);
            return (attrs & FileAttributes.ReparsePoint) != 0;
        }
        catch
        {
            // Fail closed on inaccessible metadata when verifying security-sensitive paths.
            return true;
        }
    }

    /// <summary>
    /// Returns true if a directory path is a symlink/junction/reparse point itself,
    /// or if any existing ancestor directory is a symbolic link or directory junction.
    /// </summary>
    public static bool HasReparsePointOrSymlinkInDirectoryHierarchy(string directoryPath)
    {
        if (string.IsNullOrWhiteSpace(directoryPath))
        {
            return true;
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(directoryPath);
        }
        catch
        {
            return true;
        }

        // For the target directory itself, reject ANY reparse point if it already exists.
        if (Directory.Exists(fullPath) && IsReparsePoint(fullPath))
        {
            return true;
        }

        // Also reject if a file (or symlink file) exists where a directory is expected.
        if (File.Exists(fullPath))
        {
            return true;
        }

        // Walk existing ancestor directories and reject symlinks or junctions.
        var current = new DirectoryInfo(fullPath).Parent;
        while (current is not null)
        {
            if (current.Exists)
            {
                if (current.LinkTarget is not null)
                {
                    return true;
                }

                if ((current.Attributes & FileAttributes.ReparsePoint) != 0 &&
                    IsSymlinkOrMountPointTag(current.FullName))
                {
                    return true;
                }
            }

            current = current.Parent;
        }

        return false;
    }

    /// <summary>
    /// Validates and normalizes a target directory path, rejecting traversal or symlinks/junctions.
    /// Does not create the directory.
    /// </summary>
    public static bool TryValidateTargetDirectoryPath(string? rawPath, out string normalizedPath, out string? error)
    {
        normalizedPath = string.Empty;
        error = null;

        if (string.IsNullOrWhiteSpace(rawPath))
        {
            error = "Target directory path cannot be empty.";
            return false;
        }

        var trimmed = rawPath.Trim();
        if (trimmed.Contains('\0'))
        {
            error = "Target directory path contains invalid null characters.";
            return false;
        }

        // Reject device/NT namespace prefixes.
        if (trimmed.StartsWith(@"\\?\", StringComparison.Ordinal) ||
            trimmed.StartsWith(@"\\.\", StringComparison.Ordinal))
        {
            error = "Device namespace paths are not permitted.";
            return false;
        }

        try
        {
            if (!Path.IsPathFullyQualified(trimmed))
            {
                error = "Target directory must be a fully qualified local path.";
                return false;
            }

            normalizedPath = Path.GetFullPath(trimmed).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (normalizedPath.Length == 2 && normalizedPath[1] == ':')
            {
                error = "Refusing to use a drive root directly as the plugin directory.";
                return false;
            }
        }
        catch (Exception ex)
        {
            error = $"Invalid target directory path: {ex.Message}";
            return false;
        }

        if (HasReparsePointOrSymlinkInDirectoryHierarchy(normalizedPath))
        {
            error = "Target directory or one of its parent directories is a symbolic link, junction, or reparse point.";
            return false;
        }

        return true;
    }

    /// <summary>
    /// Ensures the target directory exists safely and re-checks that neither the directory
    /// nor any created segment is a reparse point / symlink.
    /// </summary>
    public static string EnsureSafeTargetDirectory(string targetDirectory)
    {
        if (!TryValidateTargetDirectoryPath(targetDirectory, out var normalized, out var error))
        {
            throw new InvalidOperationException(error ?? "Invalid target directory.");
        }

        if (!Directory.Exists(normalized))
        {
            Directory.CreateDirectory(normalized);
        }

        if (HasReparsePointOrSymlinkInDirectoryHierarchy(normalized))
        {
            throw new InvalidOperationException("Target directory became a reparse point or symlink.");
        }

        return normalized;
    }

    /// <summary>
    /// Resolves a destination file path inside a validated target directory for a strictly whitelisted DLL.
    /// Verifies that the final path stays directly inside the target directory and is not a symlink.
    /// </summary>
    public static string GetSafeWhitelistedDestinationPath(string normalizedTargetDir, DllDescriptor descriptor)
    {
        if (!DllCatalog.IsWhitelistedFileName(descriptor.FileName))
        {
            throw new InvalidOperationException($"File '{descriptor.FileName}' is not in the strict 10-DLL whitelist.");
        }

        var combined = Path.GetFullPath(Path.Combine(normalizedTargetDir, descriptor.FileName));
        var parentDir = Path.GetDirectoryName(combined);
        if (!string.Equals(parentDir, normalizedTargetDir, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Resolved destination path escaped the target directory.");
        }

        if (File.Exists(combined) && IsReparsePoint(combined))
        {
            throw new InvalidOperationException($"Existing destination file '{descriptor.FileName}' is a symlink or reparse point and will not be overwritten.");
        }

        if (Directory.Exists(combined))
        {
            throw new InvalidOperationException($"A directory exists at destination file path '{combined}'.");
        }

        return combined;
    }

    /// <summary>
    /// Validates a ZIP archive entry against Zip-Slip path traversal and symlink entries.
    /// </summary>
    public static bool IsSafeZipEntry(ZipArchiveEntry entry)
    {
        if (entry is null || string.IsNullOrWhiteSpace(entry.FullName))
        {
            return false;
        }

        // Ignore directory entries.
        if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
        {
            return false;
        }

        if (entry.FullName.Contains('\0') || entry.FullName.Contains(':'))
        {
            return false;
        }

        var normalized = entry.FullName.Replace('\\', '/');
        if (normalized.StartsWith('/'))
        {
            return false;
        }

        var segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0 || segments.Any(s => s is "." or ".."))
        {
            return false;
        }

        // Reject Unix symlink entries stored in ZIP external attributes.
        var unixMode = (ushort)((entry.ExternalAttributes >> 16) & 0xFFFF);
        if ((unixMode & UnixFileTypeMask) == UnixSymlinkType)
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// Creates an isolated temporary staging directory for verify-before-write operations.
    /// </summary>
    public static string CreateIsolatedStagingDirectory(string purpose = "stage")
    {
        var safePurpose = new string(purpose.Where(char.IsLetterOrDigit).ToArray());
        if (string.IsNullOrEmpty(safePurpose))
        {
            safePurpose = "stage";
        }

        var root = Path.Combine(
            Path.GetTempPath(),
            "ByoStreamlineManager",
            $"{safePurpose}-{Guid.NewGuid():N}");

        Directory.CreateDirectory(root);
        return root;
    }

    /// <summary>
    /// Best-effort cleanup of a temporary staging directory.
    /// </summary>
    public static void TryDeleteDirectory(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            return;
        }

        try
        {
            Directory.Delete(path, recursive: true);
        }
        catch
        {
            // Ignore transient cleanup failures in %TEMP%.
        }
    }

    private static bool IsSymlinkOrMountPointTag(string path)
    {
        var handle = FindFirstFileW(path.TrimEnd('\\'), out var data);
        if (handle == new IntPtr(-1))
        {
            // If we cannot inspect the reparse tag, fail closed.
            return true;
        }

        try
        {
            return data.dwReserved0 is IoReparseTagSymlink or IoReparseTagMountPoint;
        }
        finally
        {
            FindClose(handle);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Win32FindData
    {
        public uint dwFileAttributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME ftCreationTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME ftLastAccessTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME ftLastWriteTime;
        public uint nFileSizeHigh;
        public uint nFileSizeLow;
        public uint dwReserved0;
        public uint dwReserved1;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string cFileName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)]
        public string cAlternateFileName;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindFirstFileW(string lpFileName, out Win32FindData lpFindFileData);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FindClose(IntPtr hFindFile);
}
