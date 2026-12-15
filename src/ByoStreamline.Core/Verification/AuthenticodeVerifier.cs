using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using ByoStreamline.Core.Catalog;
using ByoStreamline.Core.Models;

namespace ByoStreamline.Core.Verification;

/// <summary>
/// Verifies Windows Authenticode signatures via native WinVerifyTrust (wintrust.dll)
/// and inspects the verified leaf signer certificate to require an exact Common Name match
/// (default: "NVIDIA Corporation").
/// </summary>
public sealed class AuthenticodeVerifier
{
    private const string CommonNameOid = "2.5.4.3";

    private static readonly Guid WintrustActionGenericVerifyV2 =
        new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    private const uint WtdUiNone = 2;
    private const uint WtdRevokeWholeChain = 1;
    private const uint WtdChoiceFile = 1;
    private const uint WtdStateActionVerify = 1;
    private const uint WtdStateActionClose = 2;
    private const uint WtdRevocationCheckChainExcludeRoot = 0x00000040;
    private const uint WtdCacheOnlyUrlRetrieval = 0x00001000;

    private const int TrustESuccess = 0;
    private const int TrustENoSignature = unchecked((int)0x800B0100);
    private const int TrustESubjectFormUnknown = unchecked((int)0x800B0003);
    private const int TrustESubjectNotTrusted = unchecked((int)0x800B0004);
    private const int TrustEExplicitDistrust = unchecked((int)0x800B0111);
    private const int TrustEBadDigest = unchecked((int)0x80096010);
    private const int CertERevoked = unchecked((int)0x800B010C);
    private const int CertERevocationFailure = unchecked((int)0x800B010E);
    private const int CryptERevocationOffline = unchecked((int)0x80092013);
    private const int CertEUntrustedRoot = unchecked((int)0x800B0109);
    private const int CertEExpired = unchecked((int)0x800B0101);

    /// <summary>
    /// Verifies the file's Windows Authenticode signature chain and confirms that the
    /// leaf signer certificate's Common Name (CN) exactly matches <paramref name="expectedLeafCommonName"/>.
    /// </summary>
    public SignatureVerificationResult Verify(
        string filePath,
        string expectedLeafCommonName = DllCatalog.ExpectedLeafSignerCommonName)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return new SignatureVerificationResult(
                SignatureStatus.VerificationError,
                WinVerifyTrustErrorCode: -1,
                LeafSubjectCommonName: null,
                LeafSubjectDistinguishedName: null,
                IssuerName: null,
                Thumbprint: null,
                NotBefore: null,
                NotAfter: null,
                RevocationCheckedOfflineOnly: false,
                SummaryMessage: "File does not exist.");
        }

        var onlineResult = RunWinVerifyTrust(filePath, cacheOnlyUrlRetrieval: false);

        // If online CRL/OCSP check failed solely because the system is offline,
        // retry using Windows' cached revocation store (never disabling revocation checks).
        var usedOfflineCache = false;
        var activeResult = onlineResult;
        if (onlineResult.ErrorCode is CertERevocationFailure or CryptERevocationOffline)
        {
            var cachedResult = RunWinVerifyTrust(filePath, cacheOnlyUrlRetrieval: true);
            if (cachedResult.ErrorCode == TrustESuccess)
            {
                activeResult = cachedResult;
                usedOfflineCache = true;
            }
        }

        if (activeResult.ErrorCode != TrustESuccess)
        {
            var status = activeResult.ErrorCode switch
            {
                TrustENoSignature => SignatureStatus.Unsigned,
                CertERevoked or TrustEExplicitDistrust => SignatureStatus.Revoked,
                _ => SignatureStatus.UntrustedOrInvalidSignature,
            };

            return new SignatureVerificationResult(
                Status: status,
                WinVerifyTrustErrorCode: activeResult.ErrorCode,
                LeafSubjectCommonName: activeResult.LeafCommonName,
                LeafSubjectDistinguishedName: activeResult.LeafSubjectDn,
                IssuerName: activeResult.IssuerName,
                Thumbprint: activeResult.Thumbprint,
                NotBefore: activeResult.NotBefore,
                NotAfter: activeResult.NotAfter,
                RevocationCheckedOfflineOnly: usedOfflineCache,
                SummaryMessage: DescribeTrustError(activeResult.ErrorCode));
        }

        if (string.IsNullOrWhiteSpace(activeResult.LeafCommonName))
        {
            return new SignatureVerificationResult(
                SignatureStatus.VerificationError,
                WinVerifyTrustErrorCode: TrustESuccess,
                LeafSubjectCommonName: null,
                LeafSubjectDistinguishedName: activeResult.LeafSubjectDn,
                IssuerName: activeResult.IssuerName,
                Thumbprint: activeResult.Thumbprint,
                NotBefore: activeResult.NotBefore,
                NotAfter: activeResult.NotAfter,
                RevocationCheckedOfflineOnly: usedOfflineCache,
                SummaryMessage: "Signature verified, but leaf signer Common Name (CN) could not be extracted.");
        }

        if (!string.Equals(activeResult.LeafCommonName, expectedLeafCommonName, StringComparison.Ordinal))
        {
            return new SignatureVerificationResult(
                SignatureStatus.WrongSigner,
                WinVerifyTrustErrorCode: TrustESuccess,
                LeafSubjectCommonName: activeResult.LeafCommonName,
                LeafSubjectDistinguishedName: activeResult.LeafSubjectDn,
                IssuerName: activeResult.IssuerName,
                Thumbprint: activeResult.Thumbprint,
                NotBefore: activeResult.NotBefore,
                NotAfter: activeResult.NotAfter,
                RevocationCheckedOfflineOnly: usedOfflineCache,
                SummaryMessage: $"Signed by \"{activeResult.LeafCommonName}\", expected \"{expectedLeafCommonName}\".");
        }

        var message = usedOfflineCache
            ? $"Valid Authenticode signature by {activeResult.LeafCommonName} (offline CRL cache)."
            : $"Valid Authenticode signature by {activeResult.LeafCommonName}.";

        return new SignatureVerificationResult(
            SignatureStatus.ValidNvidiaSignature,
            WinVerifyTrustErrorCode: TrustESuccess,
            LeafSubjectCommonName: activeResult.LeafCommonName,
            LeafSubjectDistinguishedName: activeResult.LeafSubjectDn,
            IssuerName: activeResult.IssuerName,
            Thumbprint: activeResult.Thumbprint,
            NotBefore: activeResult.NotBefore,
            NotAfter: activeResult.NotAfter,
            RevocationCheckedOfflineOnly: usedOfflineCache,
            SummaryMessage: message);
    }

    private static RawTrustOutcome RunWinVerifyTrust(string filePath, bool cacheOnlyUrlRetrieval)
    {
        IntPtr filePathPtr = IntPtr.Zero;
        IntPtr fileInfoPtr = IntPtr.Zero;
        var actionGuid = WintrustActionGenericVerifyV2;

        var provFlags = WtdRevocationCheckChainExcludeRoot;
        if (cacheOnlyUrlRetrieval)
        {
            provFlags |= WtdCacheOnlyUrlRetrieval;
        }

        var wtd = new WinTrustData
        {
            cbStruct = (uint)Marshal.SizeOf<WinTrustData>(),
            pPolicyCallbackData = IntPtr.Zero,
            pSIPClientData = IntPtr.Zero,
            dwUIChoice = WtdUiNone,
            fdwRevocationChecks = WtdRevokeWholeChain,
            dwUnionChoice = WtdChoiceFile,
            pFile = IntPtr.Zero,
            dwStateAction = WtdStateActionVerify,
            hWVTStateData = IntPtr.Zero,
            pwszURLReference = IntPtr.Zero,
            dwProvFlags = provFlags,
            dwUIContext = 0,
            pSignatureSettings = IntPtr.Zero,
        };

        try
        {
            filePathPtr = Marshal.StringToCoTaskMemUni(filePath);
            var fileInfo = new WinTrustFileInfo
            {
                cbStruct = (uint)Marshal.SizeOf<WinTrustFileInfo>(),
                pcwszFilePath = filePathPtr,
                hFile = IntPtr.Zero,
                pgKnownSubject = IntPtr.Zero,
            };

            fileInfoPtr = Marshal.AllocCoTaskMem(Marshal.SizeOf<WinTrustFileInfo>());
            Marshal.StructureToPtr(fileInfo, fileInfoPtr, fDeleteOld: false);
            wtd.pFile = fileInfoPtr;

            int verifyResult = WinVerifyTrust(IntPtr.Zero, ref actionGuid, ref wtd);

            string? leafCn = null;
            string? leafDn = null;
            string? issuer = null;
            string? thumbprint = null;
            DateTimeOffset? notBefore = null;
            DateTimeOffset? notAfter = null;

            if (wtd.hWVTStateData != IntPtr.Zero)
            {
                TryExtractLeafCertificateMetadata(
                    wtd.hWVTStateData,
                    out leafCn,
                    out leafDn,
                    out issuer,
                    out thumbprint,
                    out notBefore,
                    out notAfter);
            }

            return new RawTrustOutcome(
                verifyResult,
                leafCn,
                leafDn,
                issuer,
                thumbprint,
                notBefore,
                notAfter);
        }
        finally
        {
            if (wtd.hWVTStateData != IntPtr.Zero)
            {
                wtd.dwStateAction = WtdStateActionClose;
                _ = WinVerifyTrust(IntPtr.Zero, ref actionGuid, ref wtd);
            }

            if (fileInfoPtr != IntPtr.Zero)
            {
                Marshal.FreeCoTaskMem(fileInfoPtr);
            }

            if (filePathPtr != IntPtr.Zero)
            {
                Marshal.FreeCoTaskMem(filePathPtr);
            }
        }
    }

    private static void TryExtractLeafCertificateMetadata(
        IntPtr stateData,
        out string? commonName,
        out string? subjectDn,
        out string? issuerName,
        out string? thumbprint,
        out DateTimeOffset? notBefore,
        out DateTimeOffset? notAfter)
    {
        commonName = null;
        subjectDn = null;
        issuerName = null;
        thumbprint = null;
        notBefore = null;
        notAfter = null;

        var provData = WTHelperProvDataFromStateData(stateData);
        if (provData == IntPtr.Zero)
        {
            return;
        }

        var provSigner = WTHelperGetProvSignerFromChain(provData, idxSigner: 0, fCounterSigner: false, idxCounterSigner: 0);
        if (provSigner == IntPtr.Zero)
        {
            return;
        }

        var provCertPtr = WTHelperGetProvCertFromChain(provSigner, idxCert: 0);
        if (provCertPtr == IntPtr.Zero)
        {
            return;
        }

        var certHeader = Marshal.PtrToStructure<CryptProviderCertHeader>(provCertPtr);
        if (certHeader.cbStruct < (uint)Marshal.SizeOf<CryptProviderCertHeader>() || certHeader.pCert == IntPtr.Zero)
        {
            return;
        }

        // X509Certificate2(IntPtr) duplicates the native CERT_CONTEXT handle safely.
        using var cert = new X509Certificate2(certHeader.pCert);
        subjectDn = cert.Subject;
        issuerName = cert.Issuer;
        thumbprint = cert.Thumbprint;
        notBefore = new DateTimeOffset(cert.NotBefore.ToUniversalTime(), TimeSpan.Zero);
        notAfter = new DateTimeOffset(cert.NotAfter.ToUniversalTime(), TimeSpan.Zero);
        commonName = ExtractSingleCommonName(cert.SubjectName);
    }

    /// <summary>
    /// Extracts the exact Common Name (OID 2.5.4.3) from an X.500 Subject DN using structured RDN parsing.
    /// Rejects ambiguous multi-CN subjects.
    /// </summary>
    internal static string? ExtractSingleCommonName(X500DistinguishedName subjectName)
    {
        string? foundCn = null;
        foreach (var rdn in subjectName.EnumerateRelativeDistinguishedNames())
        {
            if (rdn.HasMultipleElements)
            {
                continue;
            }

            var oid = rdn.GetSingleElementType();
            if (!string.Equals(oid.Value, CommonNameOid, StringComparison.Ordinal))
            {
                continue;
            }

            if (foundCn is not null)
            {
                // Multiple CN attributes in subject — reject as ambiguous.
                return null;
            }

            foundCn = rdn.GetSingleElementValue();
        }

        return foundCn;
    }

    private static string DescribeTrustError(int errorCode) => errorCode switch
    {
        TrustENoSignature => "File is not digitally signed (TRUST_E_NOSIGNATURE).",
        TrustESubjectFormUnknown => "File is unsigned or does not have a valid Authenticode PE structure (TRUST_E_SUBJECT_FORM_UNKNOWN).",
        TrustEBadDigest => "File hash does not match signature — file may be modified or corrupted (TRUST_E_BAD_DIGEST).",
        CertERevoked => "Signer certificate has been revoked (CERT_E_REVOKED).",
        TrustEExplicitDistrust => "Certificate is explicitly untrusted (TRUST_E_EXPLICIT_DISTRUST).",
        TrustESubjectNotTrusted => "Signature subject is not trusted (TRUST_E_SUBJECT_NOT_TRUSTED).",
        CertEUntrustedRoot => "Certificate chain terminates in an untrusted root CA (CERT_E_UNTRUSTEDROOT).",
        CertEExpired => "Certificate is expired without a valid trusted timestamp (CERT_E_EXPIRED).",
        CertERevocationFailure or CryptERevocationOffline => "Unable to verify certificate revocation status (offline or unreachable CRL).",
        _ => $"Authenticode verification failed (0x{unchecked((uint)errorCode):X8}).",
    };

    private sealed record RawTrustOutcome(
        int ErrorCode,
        string? LeafCommonName,
        string? LeafSubjectDn,
        string? IssuerName,
        string? Thumbprint,
        DateTimeOffset? NotBefore,
        DateTimeOffset? NotAfter);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WinTrustFileInfo
    {
        public uint cbStruct;
        public IntPtr pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WinTrustData
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public IntPtr pSignatureSettings;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CryptProviderCertHeader
    {
        public uint cbStruct;
        public IntPtr pCert;
    }

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false, CharSet = CharSet.Unicode)]
    private static extern int WinVerifyTrust(
        IntPtr hwnd,
        ref Guid pgActionID,
        ref WinTrustData pWVTData);

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false)]
    private static extern IntPtr WTHelperProvDataFromStateData(IntPtr hStateData);

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false)]
    private static extern IntPtr WTHelperGetProvSignerFromChain(
        IntPtr pProvData,
        uint idxSigner,
        [MarshalAs(UnmanagedType.Bool)] bool fCounterSigner,
        uint idxCounterSigner);

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false)]
    private static extern IntPtr WTHelperGetProvCertFromChain(
        IntPtr pSgnr,
        uint idxCert);
}
