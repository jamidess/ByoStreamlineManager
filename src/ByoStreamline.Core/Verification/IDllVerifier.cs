using ByoStreamline.Core.Models;

namespace ByoStreamline.Core.Verification;

/// <summary>
/// Full security verification gate applied to every DLL before display as valid or installation.
/// </summary>
public interface IDllVerifier
{
    DllVerificationResult Verify(string filePath, string? expectedFileNameOverride = null);
}
