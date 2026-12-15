using ByoStreamline.Core.Catalog;

namespace ByoStreamline.Core.Models;

public enum PeValidationStatus
{
    ValidPe64Dll,
    NotPeFile,
    Not64Bit,
    NotDll,
    FileReadError,
}

public sealed record PeArchitectureResult(
    PeValidationStatus Status,
    ushort Machine,
    ushort OptionalHeaderMagic,
    ushort Characteristics,
    string ArchitectureLabel,
    string? ErrorDetail = null)
{
    public bool IsValid => Status == PeValidationStatus.ValidPe64Dll;
}

public enum SignatureStatus
{
    ValidNvidiaSignature,
    Unsigned,
    UntrustedOrInvalidSignature,
    WrongSigner,
    Revoked,
    VerificationError,
}

public sealed record SignatureVerificationResult(
    SignatureStatus Status,
    int WinVerifyTrustErrorCode,
    string? LeafSubjectCommonName,
    string? LeafSubjectDistinguishedName,
    string? IssuerName,
    string? Thumbprint,
    DateTimeOffset? NotBefore,
    DateTimeOffset? NotAfter,
    bool RevocationCheckedOfflineOnly,
    string SummaryMessage)
{
    public bool IsValidNvidiaSignature => Status == SignatureStatus.ValidNvidiaSignature;
}

public sealed record DllVerificationResult(
    string FilePath,
    string FileName,
    DllDescriptor? Descriptor,
    bool IsWhitelistedName,
    bool IsReparsePointFree,
    long FileSizeBytes,
    string? FileVersion,
    string? ProductVersion,
    Version? ParsedVersion,
    PeArchitectureResult PeResult,
    SignatureVerificationResult SignatureResult,
    IReadOnlyList<string> FailureReasons)
{
    public bool IsFullyValid =>
        IsWhitelistedName &&
        IsReparsePointFree &&
        PeResult.IsValid &&
        SignatureResult.IsValidNvidiaSignature &&
        FailureReasons.Count == 0;
}
