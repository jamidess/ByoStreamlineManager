using System.Security.Cryptography.X509Certificates;
using ByoStreamline.Core.Catalog;
using ByoStreamline.Core.Models;
using ByoStreamline.Core.Verification;

namespace ByoStreamline.Core.Tests;

public sealed class AuthenticodeVerifierTests
{
    [Fact]
    public void Verify_UnsignedRealCompiledDll_ReturnsUnsigned()
    {
        var unsignedDll = typeof(DllCatalog).Assembly.Location;
        Assert.True(File.Exists(unsignedDll));

        var verifier = new AuthenticodeVerifier();
        var result = verifier.Verify(unsignedDll, DllCatalog.ExpectedLeafSignerCommonName);

        Assert.False(result.IsValidNvidiaSignature);
        Assert.Equal(SignatureStatus.Unsigned, result.Status);
    }

    [Fact]
    public void Verify_RealMicrosoftSignedBinary_VerifiesChainAndRejectsWrongSignerForNvidia()
    {
        // dotnet.exe on this machine always carries an embedded Authenticode signature (not NVIDIA Corporation).
        var dotnetExe = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "dotnet",
            "dotnet.exe");

        if (!File.Exists(dotnetExe))
        {
            return;
        }

        var verifier = new AuthenticodeVerifier();
        var nvidiaCheck = verifier.Verify(dotnetExe, DllCatalog.ExpectedLeafSignerCommonName);

        Assert.False(nvidiaCheck.IsValidNvidiaSignature);
        Assert.Equal(0, nvidiaCheck.WinVerifyTrustErrorCode);
        Assert.Equal(SignatureStatus.WrongSigner, nvidiaCheck.Status);
        Assert.False(string.IsNullOrWhiteSpace(nvidiaCheck.LeafSubjectCommonName));
        Assert.NotEqual(DllCatalog.ExpectedLeafSignerCommonName, nvidiaCheck.LeafSubjectCommonName);

        // And when matching the actual extracted leaf CN explicitly, WinVerifyTrust + leaf CN extraction succeeds.
        var matchingCheck = verifier.Verify(dotnetExe, nvidiaCheck.LeafSubjectCommonName!);
        Assert.True(matchingCheck.IsValidNvidiaSignature, matchingCheck.SummaryMessage);
    }

    [Theory]
    [InlineData("CN=NVIDIA Corporation, O=NVIDIA Corporation, L=Santa Clara, S=California, C=US", "NVIDIA Corporation")]
    [InlineData("CN=Fake NVIDIA Corporation, O=Attacker, C=US", "Fake NVIDIA Corporation")]
    [InlineData("OU=NVIDIA Corporation, CN=Attacker, C=US", "Attacker")]
    [InlineData("CN=NVIDIA Corporation, CN=SecondName, O=Test", null)]
    public void ExtractSingleCommonName_ParsesStructuredRdnAccurately(string subjectDn, string? expectedCn)
    {
        var dn = new X500DistinguishedName(subjectDn);
        var actual = AuthenticodeVerifier.ExtractSingleCommonName(dn);
        Assert.Equal(expectedCn, actual);
    }

    [Fact]
    public void Verify_WhenOnlineCrlHangs_TimesOutCleanlyTripsCircuitBreakerAndVerifiesOfflineChain()
    {
        var existingFile = typeof(DllCatalog).Assembly.Location;
        var onlineCallCount = 0;
        var offlineChainCallCount = 0;

        var verifier = new AuthenticodeVerifier(
            trustRunner: (_, mode) => mode switch
            {
                AuthenticodeVerifier.RevocationCheckMode.CacheOnlyWholeChain => new AuthenticodeVerifier.RawTrustOutcome(
                    AuthenticodeVerifier.CertERevocationFailure,
                    null, null, null, null, null, null),
                AuthenticodeVerifier.RevocationCheckMode.OnlineWholeChain => SlowBlockedCrl(ref onlineCallCount),
                AuthenticodeVerifier.RevocationCheckMode.OfflineChainNoRevocation => ValidNvidiaOffline(ref offlineChainCallCount),
                _ => throw new InvalidOperationException(),
            },
            onlineTimeout: TimeSpan.FromMilliseconds(120));

        // First call: Tier 1 uncached -> Tier 2 times out at 120ms & trips circuit breaker -> Tier 3 verifies chain + NVIDIA CN.
        var first = verifier.Verify(existingFile);
        Assert.True(first.IsValidNvidiaSignature, first.SummaryMessage);
        Assert.True(first.RevocationCheckedOfflineOnly);
        Assert.Equal(1, onlineCallCount);
        Assert.Equal(1, offlineChainCallCount);

        // Second call: circuit breaker is open -> skips Tier 2 completely and finishes immediately via Tier 3.
        var second = verifier.Verify(existingFile);
        Assert.True(second.IsValidNvidiaSignature, second.SummaryMessage);
        Assert.True(second.RevocationCheckedOfflineOnly);
        Assert.Equal(1, onlineCallCount);
        Assert.Equal(2, offlineChainCallCount);
    }

    [Theory]
    [InlineData(AuthenticodeVerifier.TrustEBadDigest, SignatureStatus.UntrustedOrInvalidSignature)]
    [InlineData(AuthenticodeVerifier.CertERevoked, SignatureStatus.Revoked)]
    [InlineData(AuthenticodeVerifier.TrustEExplicitDistrust, SignatureStatus.Revoked)]
    [InlineData(AuthenticodeVerifier.CertEUntrustedRoot, SignatureStatus.UntrustedOrInvalidSignature)]
    public void Verify_RealSecurityErrorsInTier1_NeverFallBackToOfflineMode(int errorCode, SignatureStatus expectedStatus)
    {
        var existingFile = typeof(DllCatalog).Assembly.Location;
        var onlineCalls = 0;
        var offlineCalls = 0;

        var verifier = new AuthenticodeVerifier(
            trustRunner: (_, mode) => mode switch
            {
                AuthenticodeVerifier.RevocationCheckMode.CacheOnlyWholeChain => new AuthenticodeVerifier.RawTrustOutcome(
                    errorCode, null, null, null, null, null, null),
                AuthenticodeVerifier.RevocationCheckMode.OnlineWholeChain => new AuthenticodeVerifier.RawTrustOutcome(
                    Interlocked.Increment(ref onlineCalls), null, null, null, null, null, null),
                AuthenticodeVerifier.RevocationCheckMode.OfflineChainNoRevocation => new AuthenticodeVerifier.RawTrustOutcome(
                    Interlocked.Increment(ref offlineCalls), null, null, null, null, null, null),
                _ => throw new InvalidOperationException(),
            },
            onlineTimeout: TimeSpan.FromMilliseconds(120));

        var result = verifier.Verify(existingFile);
        Assert.False(result.IsValidNvidiaSignature);
        Assert.Equal(expectedStatus, result.Status);
        Assert.Equal(0, onlineCalls);
        Assert.Equal(0, offlineCalls);
    }

    [Fact]
    public void Verify_CacheOnlyHit_NeverCallsOnlineOrFallback()
    {
        var existingFile = typeof(DllCatalog).Assembly.Location;
        var onlineCalls = 0;
        var offlineCalls = 0;

        var verifier = new AuthenticodeVerifier(
            trustRunner: (_, mode) => mode switch
            {
                AuthenticodeVerifier.RevocationCheckMode.CacheOnlyWholeChain => new AuthenticodeVerifier.RawTrustOutcome(
                    AuthenticodeVerifier.TrustESuccess,
                    DllCatalog.ExpectedLeafSignerCommonName,
                    "CN=NVIDIA Corporation", "CN=DigiCert", "ABC123",
                    DateTimeOffset.UtcNow.AddDays(-10), DateTimeOffset.UtcNow.AddDays(300)),
                AuthenticodeVerifier.RevocationCheckMode.OnlineWholeChain => new AuthenticodeVerifier.RawTrustOutcome(
                    Interlocked.Increment(ref onlineCalls), null, null, null, null, null, null),
                AuthenticodeVerifier.RevocationCheckMode.OfflineChainNoRevocation => new AuthenticodeVerifier.RawTrustOutcome(
                    Interlocked.Increment(ref offlineCalls), null, null, null, null, null, null),
                _ => throw new InvalidOperationException(),
            },
            onlineTimeout: TimeSpan.FromMilliseconds(120));

        var result = verifier.Verify(existingFile);
        Assert.True(result.IsValidNvidiaSignature);
        Assert.False(result.RevocationCheckedOfflineOnly);
        Assert.Equal(0, onlineCalls);
        Assert.Equal(0, offlineCalls);
    }

    private static AuthenticodeVerifier.RawTrustOutcome SlowBlockedCrl(ref int counter)
    {
        Interlocked.Increment(ref counter);
        Thread.Sleep(2000);
        return new AuthenticodeVerifier.RawTrustOutcome(
            AuthenticodeVerifier.CertERevocationFailure,
            null, null, null, null, null, null);
    }

    private static AuthenticodeVerifier.RawTrustOutcome ValidNvidiaOffline(ref int counter)
    {
        Interlocked.Increment(ref counter);
        return new AuthenticodeVerifier.RawTrustOutcome(
            AuthenticodeVerifier.TrustESuccess,
            DllCatalog.ExpectedLeafSignerCommonName,
            "CN=NVIDIA Corporation, O=NVIDIA Corporation",
            "CN=DigiCert Trusted G4 Code Signing RSA4096 SHA384 2021 CA1",
            "THUMBPRINT",
            DateTimeOffset.UtcNow.AddDays(-30),
            DateTimeOffset.UtcNow.AddDays(365));
    }
}
