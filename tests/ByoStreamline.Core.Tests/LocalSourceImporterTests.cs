using System.IO.Compression;
using ByoStreamline.Core.Catalog;
using ByoStreamline.Core.Models;
using ByoStreamline.Core.Sources;
using ByoStreamline.Core.Verification;

namespace ByoStreamline.Core.Tests;

public sealed class LocalSourceImporterTests
{
    [Fact]
    public void ImportFromZip_BlocksUnsafeEntriesAndPrefersReleaseOverDevelopment()
    {
        var tempZip = Path.Combine(Path.GetTempPath(), $"test-sdk-{Guid.NewGuid():N}.zip");
        try
        {
            using (var archive = ZipFile.Open(tempZip, ZipArchiveMode.Create))
            {
                AddTextEntry(archive, "bin/x64/development/sl.interposer.dll", "dev-build");
                AddTextEntry(archive, "bin/x64/sl.interposer.dll", "release-build");
                AddTextEntry(archive, "bin/x64/sl_nvperf.dll", "forbidden");
                AddTextEntry(archive, "bin/x64/sl.override.json", "{}");
                AddTextEntry(archive, "../../sl.common.dll", "zip-slip");
            }

            var fakeVerifier = new StubDllVerifier(acceptAllWhitelisted: true);
            var importer = new LocalSourceImporter(fakeVerifier);
            using var session = importer.ImportFromZip(tempZip);

            // Only sl.interposer.dll from bin/x64/ should be selected; never sl_nvperf.dll, .json, dev, or zip-slip.
            Assert.Single(session.ValidCandidates);
            Assert.Equal("sl.interposer.dll", session.ValidCandidates[0].Descriptor.FileName);
            Assert.Equal("bin/x64/sl.interposer.dll", session.ValidCandidates[0].ArchiveEntryPath);
            Assert.Equal("release-build", File.ReadAllText(session.ValidCandidates[0].SourcePath));
            Assert.Contains(session.Warnings, w => w.Contains("unsafe archive entry", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            if (File.Exists(tempZip))
            {
                File.Delete(tempZip);
            }
        }
    }

    [Fact]
    public void ImportFromZip_WithRealVerifier_RejectsUnsignedDlls()
    {
        var tempZip = Path.Combine(Path.GetTempPath(), $"unsigned-sdk-{Guid.NewGuid():N}.zip");
        try
        {
            using (var archive = ZipFile.Open(tempZip, ZipArchiveMode.Create))
            {
                var entry = archive.CreateEntry("bin/x64/sl.interposer.dll");
                using var stream = entry.Open();
                using var realUnsigned = File.OpenRead(typeof(DllCatalog).Assembly.Location);
                realUnsigned.CopyTo(stream);
            }

            var importer = new LocalSourceImporter(new DllVerifier());
            using var session = importer.ImportFromZip(tempZip);

            Assert.Empty(session.ValidCandidates);
            Assert.Single(session.RejectedCandidates);
            Assert.Equal(SignatureStatus.Unsigned, session.RejectedCandidates[0].SignatureResult.Status);
        }
        finally
        {
            if (File.Exists(tempZip))
            {
                File.Delete(tempZip);
            }
        }
    }

    private static void AddTextEntry(ZipArchive archive, string entryPath, string text)
    {
        var entry = archive.CreateEntry(entryPath);
        using var writer = new StreamWriter(entry.Open());
        writer.Write(text);
    }

    internal sealed class StubDllVerifier(bool acceptAllWhitelisted) : IDllVerifier
    {
        public DllVerificationResult Verify(string filePath, string? expectedFileNameOverride = null)
        {
            var fileName = expectedFileNameOverride ?? Path.GetFileName(filePath);
            var isWhitelisted = DllCatalog.TryGetByFileName(fileName, out var descriptor);
            var ok = acceptAllWhitelisted && isWhitelisted && File.Exists(filePath) && !FileSystemSecurity.IsReparsePoint(filePath);

            return new DllVerificationResult(
                FilePath: filePath,
                FileName: descriptor?.FileName ?? fileName,
                Descriptor: descriptor,
                IsWhitelistedName: isWhitelisted,
                IsReparsePointFree: true,
                FileSizeBytes: File.Exists(filePath) ? new FileInfo(filePath).Length : 0,
                FileVersion: "2.14.16.0",
                ProductVersion: "2.14.16",
                ParsedVersion: new Version(2, 14, 16, 0),
                PeResult: new PeArchitectureResult(
                    ok ? PeValidationStatus.ValidPe64Dll : PeValidationStatus.NotPeFile,
                    0x8664, 0x020B, 0x2002, "x64 (PE32+ DLL)"),
                SignatureResult: new SignatureVerificationResult(
                    ok ? SignatureStatus.ValidNvidiaSignature : SignatureStatus.Unsigned,
                    ok ? 0 : unchecked((int)0x800B0100),
                    ok ? DllCatalog.ExpectedLeafSignerCommonName : null,
                    null, null, null, null, null, false,
                    ok ? "Valid stub signature" : "Rejected stub"),
                FailureReasons: ok ? [] : ["Rejected by stub verifier"]);
        }
    }
}
