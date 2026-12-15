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
}
