using ByoStreamline.Core.Catalog;
using ByoStreamline.Core.Discovery;
using ByoStreamline.Core.Installation;
using ByoStreamline.Core.Models;
using ByoStreamline.Core.Verification;

namespace ByoStreamline.Core.Tests;

public sealed class PluginInstallerTests
{
    [Fact]
    public void Install_RejectsUnsignedBinaryAndNeverWritesToTargetDirectory()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"byo-install-reject-{Guid.NewGuid():N}");
        var sourceDir = Path.Combine(tempRoot, "source");
        var targetDir = Path.Combine(tempRoot, "target");

        try
        {
            Directory.CreateDirectory(sourceDir);
            var fakeDll = Path.Combine(sourceDir, "sl.interposer.dll");
            using (var pe = PeHeaderInspectorTests.BuildSyntheticPe(0x8664, 0x020B, 0x2002))
            {
                File.WriteAllBytes(fakeDll, pe.ToArray());
            }

            Assert.True(DllCatalog.TryGetByFileName("sl.interposer.dll", out var descriptor));

            var installer = new PluginInstaller(new DllVerifier());
            var summary = installer.Install(targetDir, [new StagedDllSource(descriptor!, fakeDll, "Test")]);

            Assert.Equal(0, summary.InstalledCount);
            Assert.Equal(1, summary.RejectedCount);
            Assert.False(File.Exists(Path.Combine(targetDir, "sl.interposer.dll")));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public void InstallAndUninstall_ManagesOnlyWhitelistedDllsAndDetectsStrayJson()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"byo-install-ok-{Guid.NewGuid():N}");
        var sourceDir = Path.Combine(tempRoot, "source");
        var targetDir = Path.Combine(tempRoot, "target");

        try
        {
            Directory.CreateDirectory(sourceDir);
            Directory.CreateDirectory(targetDir);

            // Create an unrelated file & stray .json file in target directory.
            var unrelatedNote = Path.Combine(targetDir, "readme.txt");
            var strayJson = Path.Combine(targetDir, "sl.override.json");
            File.WriteAllText(unrelatedNote, "keep me");
            File.WriteAllText(strayJson, "{}");

            var baseDlls = DllCatalog.ResolveRequiredDlls([FeatureId.Base]);
            var sources = new List<StagedDllSource>();
            foreach (var dll in baseDlls)
            {
                var p = Path.Combine(sourceDir, dll.FileName);
                File.WriteAllText(p, "verified-stub-bytes");
                sources.Add(new StagedDllSource(dll, p, "Stub"));
            }

            var stubVerifier = new LocalSourceImporterTests.StubDllVerifier(acceptAllWhitelisted: true);
            var installer = new PluginInstaller(stubVerifier);
            var installSummary = installer.Install(targetDir, sources);

            Assert.True(installSummary.AllSucceeded);
            Assert.Equal(2, installSummary.InstalledCount);

            var inspector = new TargetDirectoryInspector(stubVerifier);
            var status = inspector.Inspect(targetDir);

            Assert.Equal(2, status.InstalledValidCount);
            Assert.True(status.FeatureReadinessList.Single(f => f.Feature.Id == FeatureId.Base).IsComplete);
            Assert.False(status.FeatureReadinessList.Single(f => f.Feature.Id == FeatureId.DlssSuperResolution).IsComplete);
            Assert.Contains("sl.override.json", status.UnexpectedJsonFiles);

            var uninstallSummary = installer.Uninstall(targetDir);
            Assert.Equal(2, uninstallSummary.RemovedFiles.Count);
            Assert.Empty(uninstallSummary.Errors);
            Assert.True(File.Exists(unrelatedNote)); // Unrelated files are never touched!
            Assert.True(File.Exists(strayJson));     // Stray json untouched by default uninstall.
            Assert.False(File.Exists(Path.Combine(targetDir, "sl.interposer.dll")));
            Assert.False(File.Exists(Path.Combine(targetDir, "sl.common.dll")));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public void InstallAndUninstall_WhenDllIsLockedWithFileShareRead_ReportsClearCloseTargetAppError()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"byo-install-locked-{Guid.NewGuid():N}");
        var sourceDir = Path.Combine(tempRoot, "source");
        var targetDir = Path.Combine(tempRoot, "target");

        try
        {
            Directory.CreateDirectory(sourceDir);
            Directory.CreateDirectory(targetDir);

            Assert.True(DllCatalog.TryGetByFileName("sl.interposer.dll", out var descriptor));
            var srcPath = Path.Combine(sourceDir, "sl.interposer.dll");
            var destPath = Path.Combine(targetDir, "sl.interposer.dll");
            File.WriteAllText(srcPath, "new-version");
            File.WriteAllText(destPath, "running-version");

            var stubVerifier = new LocalSourceImporterTests.StubDllVerifier(acceptAllWhitelisted: true);
            var installer = new PluginInstaller(stubVerifier);
            var inspector = new TargetDirectoryInspector(stubVerifier);

            using (var _ = new FileStream(destPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var status = inspector.Inspect(targetDir);
                Assert.Contains("sl.interposer.dll", status.LockedDlls);

                var installSummary = installer.Install(targetDir, [new StagedDllSource(descriptor!, srcPath, "Stub")]);
                Assert.Equal(1, installSummary.ErrorCount);
                Assert.Contains("locked by a running application", installSummary.Items[0].Message, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("Wildfire", installSummary.Items[0].Message, StringComparison.OrdinalIgnoreCase);

                // Ensure no stray .tmp file remains after failed replace.
                Assert.Empty(Directory.EnumerateFiles(targetDir, "*.tmp"));

                var uninstallSummary = installer.Uninstall(targetDir);
                Assert.Single(uninstallSummary.Errors);
                Assert.Contains("locked by a running application", uninstallSummary.Errors[0], StringComparison.OrdinalIgnoreCase);
                Assert.Contains("Wildfire", uninstallSummary.Errors[0], StringComparison.OrdinalIgnoreCase);
            }
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }
}
