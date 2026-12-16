using System.IO.Compression;
using ByoStreamline.Core.Verification;

namespace ByoStreamline.Core.Tests;

public sealed class FileSystemSecurityTests
{
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("relative\\path\\streamline")]
    [InlineData(@"C:\")]
    [InlineData(@"\\?\C:\Temp\streamline")]
    public void TryValidateTargetDirectoryPath_RejectsUnsafePaths(string path)
    {
        Assert.False(FileSystemSecurity.TryValidateTargetDirectoryPath(path, out _, out var error));
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void TryValidateTargetDirectoryPath_AcceptsNormalLocalPluginFolder()
    {
        var path = Path.Combine(Path.GetTempPath(), $"byo-valid-{Guid.NewGuid():N}", "plugins", "streamline");
        Assert.True(FileSystemSecurity.TryValidateTargetDirectoryPath(path, out var normalized, out var error), error);
        Assert.False(string.IsNullOrWhiteSpace(normalized));
    }

    [Fact]
    public void IsSafeZipEntry_RejectsTraversalAndUnixSymlinkEntries()
    {
        using var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            archive.CreateEntry("bin/x64/sl.interposer.dll");
            archive.CreateEntry("../../sl.interposer.dll");
            archive.CreateEntry("/etc/passwd");
            archive.CreateEntry("C:/Windows/sl.interposer.dll");

            var symlinkEntry = archive.CreateEntry("bin/x64/sl.common.dll");
            symlinkEntry.ExternalAttributes = unchecked((int)(0xA1FFu << 16)); // Unix symlink 0120777
        }

        ms.Position = 0;
        using var readArchive = new ZipArchive(ms, ZipArchiveMode.Read);

        Assert.True(FileSystemSecurity.IsSafeZipEntry(readArchive.GetEntry("bin/x64/sl.interposer.dll")!));
        Assert.False(FileSystemSecurity.IsSafeZipEntry(readArchive.GetEntry("../../sl.interposer.dll")!));
        Assert.False(FileSystemSecurity.IsSafeZipEntry(readArchive.GetEntry("/etc/passwd")!));
        Assert.False(FileSystemSecurity.IsSafeZipEntry(readArchive.GetEntry("C:/Windows/sl.interposer.dll")!));
        Assert.False(FileSystemSecurity.IsSafeZipEntry(readArchive.GetEntry("bin/x64/sl.common.dll")!));
    }

    [Fact]
    public void IsFileLockedByRunningProcess_DetectsFileShareReadLockWithoutAlteringTimestamp()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"lock-probe-{Guid.NewGuid():N}.dll");
        try
        {
            File.WriteAllText(tempFile, "dummy");
            var originalTimestamp = new DateTime(2025, 1, 2, 3, 4, 5, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(tempFile, originalTimestamp);

            Assert.False(FileSystemSecurity.IsFileLockedByRunningProcess(tempFile));
            Assert.Equal(originalTimestamp, File.GetLastWriteTimeUtc(tempFile));

            // Simulate Wildfire holding a verified DLL open with FILE_SHARE_READ (no write/delete share).
            using (var _ = new FileStream(tempFile, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Assert.True(FileSystemSecurity.IsFileLockedByRunningProcess(tempFile));
            }

            Assert.False(FileSystemSecurity.IsFileLockedByRunningProcess(tempFile));
            Assert.Equal(originalTimestamp, File.GetLastWriteTimeUtc(tempFile));
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }
}
