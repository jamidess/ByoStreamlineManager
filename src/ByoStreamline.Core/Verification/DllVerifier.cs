using System.Diagnostics;
using ByoStreamline.Core.Catalog;
using ByoStreamline.Core.Models;

namespace ByoStreamline.Core.Verification;

/// <summary>
/// Enforces all required security checks on a candidate or installed DLL:
/// 1. Exact filename match against the 10-DLL whitelist (no .json, no sl_nvperf.dll, no arbitrary DLLs).
/// 2. No symlink / reparse point on the file itself.
/// 3. Valid 64-bit PE32+ DLL header (parsed safely without loading the DLL).
/// 4. Valid Windows Authenticode signature chain with leaf signer Common Name == "NVIDIA Corporation".
/// </summary>
public sealed class DllVerifier : IDllVerifier
{
    private readonly AuthenticodeVerifier _authenticodeVerifier;

    public DllVerifier(AuthenticodeVerifier? authenticodeVerifier = null)
    {
        _authenticodeVerifier = authenticodeVerifier ?? new AuthenticodeVerifier();
    }

    public DllVerificationResult Verify(string filePath, string? expectedFileNameOverride = null)
    {
        var failures = new List<string>();
        var actualFileName = string.IsNullOrWhiteSpace(filePath)
            ? string.Empty
            : Path.GetFileName(filePath);
        var effectiveFileName = expectedFileNameOverride ?? actualFileName;

        var isWhitelisted = DllCatalog.TryGetByFileName(effectiveFileName, out var descriptor);
        if (!isWhitelisted)
        {
            failures.Add($"Filename \"{effectiveFileName}\" is not in the strict 10-DLL whitelist.");
        }

        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            failures.Add("File does not exist.");
            return new DllVerificationResult(
                filePath ?? string.Empty,
                effectiveFileName,
                descriptor,
                isWhitelisted,
                IsReparsePointFree: false,
                FileSizeBytes: 0,
                FileVersion: null,
                ProductVersion: null,
                ParsedVersion: null,
                PeResult: new PeArchitectureResult(PeValidationStatus.FileReadError, 0, 0, 0, "Missing", "File does not exist."),
                SignatureResult: new SignatureVerificationResult(
                    SignatureStatus.VerificationError, -1, null, null, null, null, null, null, false, "File does not exist."),
                FailureReasons: failures);
        }

        var isReparsePointFree = !FileSystemSecurity.IsReparsePoint(filePath);
        if (!isReparsePointFree)
        {
            failures.Add("File is a symbolic link or reparse point, which is prohibited.");
        }

        long fileSize = 0;
        try
        {
            fileSize = new FileInfo(filePath).Length;
        }
        catch (Exception ex)
        {
            failures.Add($"Unable to read file metadata: {ex.Message}");
        }

        var peResult = PeHeaderInspector.Inspect(filePath);
        if (!peResult.IsValid)
        {
            failures.Add(peResult.ErrorDetail ?? "File is not a valid 64-bit Windows PE DLL.");
        }

        var sigResult = _authenticodeVerifier.Verify(filePath, DllCatalog.ExpectedLeafSignerCommonName);
        if (!sigResult.IsValidNvidiaSignature)
        {
            failures.Add(sigResult.SummaryMessage);
        }

        var (fileVersion, productVersion, parsedVersion) = ReadVersionInfo(filePath);

        return new DllVerificationResult(
            FilePath: filePath,
            FileName: descriptor?.FileName ?? effectiveFileName,
            Descriptor: descriptor,
            IsWhitelistedName: isWhitelisted,
            IsReparsePointFree: isReparsePointFree,
            FileSizeBytes: fileSize,
            FileVersion: fileVersion,
            ProductVersion: productVersion,
            ParsedVersion: parsedVersion,
            PeResult: peResult,
            SignatureResult: sigResult,
            FailureReasons: failures);
    }

    private static (string? FileVersion, string? ProductVersion, Version? ParsedVersion) ReadVersionInfo(string filePath)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(filePath);
            var parsed = new Version(
                Math.Max(0, info.FileMajorPart),
                Math.Max(0, info.FileMinorPart),
                Math.Max(0, info.FileBuildPart),
                Math.Max(0, info.FilePrivatePart));

            var normalizedFileVersion = parsed == new Version(0, 0, 0, 0)
                ? (string.IsNullOrWhiteSpace(info.FileVersion) ? null : info.FileVersion.Trim())
                : $"{parsed.Major}.{parsed.Minor}.{parsed.Build}.{parsed.Revision}";

            var productVersion = string.IsNullOrWhiteSpace(info.ProductVersion)
                ? null
                : info.ProductVersion.Trim();

            return (normalizedFileVersion, productVersion, parsed == new Version(0, 0, 0, 0) ? null : parsed);
        }
        catch
        {
            return (null, null, null);
        }
    }
}
