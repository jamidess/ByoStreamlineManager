using ByoStreamline.Core.Models;
using ByoStreamline.Core.Verification;

namespace ByoStreamline.Core.Tests;

public sealed class PeHeaderInspectorTests
{
    [Fact]
    public void Inspect_ValidSyntheticPe64Dll_ReturnsValidPe64Dll()
    {
        using var ms = BuildSyntheticPe(machine: 0x8664, optionalMagic: 0x020B, characteristics: 0x2002);
        var result = PeHeaderInspector.Inspect(ms);

        Assert.True(result.IsValid);
        Assert.Equal(PeValidationStatus.ValidPe64Dll, result.Status);
    }

    [Fact]
    public void Inspect_Synthetic32BitDll_ReturnsNot64Bit()
    {
        using var ms = BuildSyntheticPe(machine: 0x014C, optionalMagic: 0x010B, characteristics: 0x2002);
        var result = PeHeaderInspector.Inspect(ms);

        Assert.False(result.IsValid);
        Assert.Equal(PeValidationStatus.Not64Bit, result.Status);
    }

    [Fact]
    public void Inspect_SyntheticArm64Dll_ReturnsNot64Bit()
    {
        using var ms = BuildSyntheticPe(machine: 0xAA64, optionalMagic: 0x020B, characteristics: 0x2002);
        var result = PeHeaderInspector.Inspect(ms);

        Assert.False(result.IsValid);
        Assert.Equal(PeValidationStatus.Not64Bit, result.Status);
    }

    [Fact]
    public void Inspect_SyntheticX64ExeWithoutDllFlag_ReturnsNotDll()
    {
        using var ms = BuildSyntheticPe(machine: 0x8664, optionalMagic: 0x020B, characteristics: 0x0002);
        var result = PeHeaderInspector.Inspect(ms);

        Assert.False(result.IsValid);
        Assert.Equal(PeValidationStatus.NotDll, result.Status);
    }

    [Fact]
    public void Inspect_JsonText_ReturnsNotPeFile()
    {
        using var ms = new MemoryStream(System.Text.Encoding.UTF8.GetBytes("{\"override\": true}"));
        var result = PeHeaderInspector.Inspect(ms);

        Assert.False(result.IsValid);
        Assert.Equal(PeValidationStatus.NotPeFile, result.Status);
    }

    [Fact]
    public void Inspect_RealWindowsX64SystemDll_ReturnsValidPe64Dll()
    {
        var kernel32 = Path.Combine(Environment.SystemDirectory, "kernel32.dll");
        var result = PeHeaderInspector.Inspect(kernel32);

        Assert.True(result.IsValid, result.ErrorDetail);
        Assert.Equal(PeValidationStatus.ValidPe64Dll, result.Status);
    }

    internal static MemoryStream BuildSyntheticPe(ushort machine, ushort optionalMagic, ushort characteristics)
    {
        const int peOffset = 0x80;
        const int optionalHeaderSize = 0xF0;
        var bytes = new byte[peOffset + 4 + 20 + optionalHeaderSize];

        // DOS MZ signature
        bytes[0] = (byte)'M';
        bytes[1] = (byte)'Z';
        BitConverter.TryWriteBytes(bytes.AsSpan(0x3C), peOffset);

        // PE\0\0
        bytes[peOffset + 0] = (byte)'P';
        bytes[peOffset + 1] = (byte)'E';
        bytes[peOffset + 2] = 0;
        bytes[peOffset + 3] = 0;

        // COFF Header
        BitConverter.TryWriteBytes(bytes.AsSpan(peOffset + 4), machine);
        BitConverter.TryWriteBytes(bytes.AsSpan(peOffset + 4 + 16), (ushort)optionalHeaderSize);
        BitConverter.TryWriteBytes(bytes.AsSpan(peOffset + 4 + 18), characteristics);

        // Optional Header Magic
        BitConverter.TryWriteBytes(bytes.AsSpan(peOffset + 24), optionalMagic);

        return new MemoryStream(bytes);
    }
}
