using ByoStreamline.Core.Models;

namespace ByoStreamline.Core.Verification;

/// <summary>
/// Pure managed PE header inspector that verifies a binary is a valid Windows x64 (PE32+) DLL
/// without ever calling LoadLibrary or executing any untrusted code.
/// </summary>
public static class PeHeaderInspector
{
    private const ushort DosMagic = 0x5A4D; // "MZ"
    private const uint PeSignature = 0x00004550; // "PE\0\0"
    private const ushort MachineAmd64 = 0x8664;
    private const ushort MachineI386 = 0x014C;
    private const ushort MachineArm64 = 0xAA64;
    private const ushort MachineArm64Ec = 0xA641;
    private const ushort OptionalHeaderMagicPe32 = 0x010B;
    private const ushort OptionalHeaderMagicPe32Plus = 0x020B;
    private const ushort ImageFileExecutableImage = 0x0002;
    private const ushort ImageFileDll = 0x2000;
    private const int MinimumDosHeaderSize = 64;
    private const int CoffHeaderSize = 20;
    private const int MinimumPe32PlusOptionalHeaderSize = 112;

    public static PeArchitectureResult Inspect(string filePath)
    {
        try
        {
            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            return Inspect(stream);
        }
        catch (Exception ex)
        {
            return new PeArchitectureResult(
                PeValidationStatus.FileReadError,
                Machine: 0,
                OptionalHeaderMagic: 0,
                Characteristics: 0,
                ArchitectureLabel: "Unreadable",
                ErrorDetail: $"Unable to read PE headers: {ex.Message}");
        }
    }

    public static PeArchitectureResult Inspect(Stream stream)
    {
        if (!stream.CanSeek || !stream.CanRead)
        {
            return new PeArchitectureResult(
                PeValidationStatus.FileReadError,
                0,
                0,
                0,
                "Unreadable",
                "Stream must be readable and seekable.");
        }

        if (stream.Length < MinimumDosHeaderSize)
        {
            return new PeArchitectureResult(
                PeValidationStatus.NotPeFile,
                0,
                0,
                0,
                "Invalid",
                "File is too small to contain a DOS/PE header.");
        }

        using var reader = new BinaryReader(stream, System.Text.Encoding.ASCII, leaveOpen: true);
        stream.Position = 0;

        var dosMagic = reader.ReadUInt16();
        if (dosMagic != DosMagic)
        {
            return new PeArchitectureResult(
                PeValidationStatus.NotPeFile,
                0,
                0,
                0,
                "Not PE",
                "Missing DOS 'MZ' header signature.");
        }

        stream.Position = 0x3C;
        var peHeaderOffset = reader.ReadInt32();
        if (peHeaderOffset < MinimumDosHeaderSize || peHeaderOffset > stream.Length - (4 + CoffHeaderSize + 2))
        {
            return new PeArchitectureResult(
                PeValidationStatus.NotPeFile,
                0,
                0,
                0,
                "Invalid PE",
                $"Invalid PE header offset (0x{peHeaderOffset:X}).");
        }

        stream.Position = peHeaderOffset;
        var peSig = reader.ReadUInt32();
        if (peSig != PeSignature)
        {
            return new PeArchitectureResult(
                PeValidationStatus.NotPeFile,
                0,
                0,
                0,
                "Not PE",
                "Missing 'PE\\0\\0' header signature.");
        }

        var machine = reader.ReadUInt16();
        _ = reader.ReadUInt16(); // NumberOfSections
        _ = reader.ReadUInt32(); // TimeDateStamp
        _ = reader.ReadUInt32(); // PointerToSymbolTable
        _ = reader.ReadUInt32(); // NumberOfSymbols
        var sizeOfOptionalHeader = reader.ReadUInt16();
        var characteristics = reader.ReadUInt16();

        var archLabel = DescribeMachine(machine);

        if (sizeOfOptionalHeader < 2 || peHeaderOffset + 4 + CoffHeaderSize + sizeOfOptionalHeader > stream.Length)
        {
            return new PeArchitectureResult(
                PeValidationStatus.NotPeFile,
                machine,
                0,
                characteristics,
                archLabel,
                "Invalid or truncated PE optional header.");
        }

        var optionalMagic = reader.ReadUInt16();

        if (machine != MachineAmd64 || optionalMagic != OptionalHeaderMagicPe32Plus ||
            sizeOfOptionalHeader < MinimumPe32PlusOptionalHeaderSize)
        {
            var detail = optionalMagic == OptionalHeaderMagicPe32
                ? $"Binary is 32-bit ({archLabel}), but x64 (PE32+) is required."
                : $"Binary architecture is {archLabel} (Machine 0x{machine:X4}, Magic 0x{optionalMagic:X4}), but x64 (AMD64 PE32+) is required.";

            return new PeArchitectureResult(
                PeValidationStatus.Not64Bit,
                machine,
                optionalMagic,
                characteristics,
                archLabel,
                detail);
        }

        var isExecutable = (characteristics & ImageFileExecutableImage) != 0;
        var isDll = (characteristics & ImageFileDll) != 0;
        if (!isExecutable || !isDll)
        {
            return new PeArchitectureResult(
                PeValidationStatus.NotDll,
                machine,
                optionalMagic,
                characteristics,
                archLabel,
                "PE64 binary does not have the IMAGE_FILE_DLL characteristic flag set.");
        }

        return new PeArchitectureResult(
            PeValidationStatus.ValidPe64Dll,
            machine,
            optionalMagic,
            characteristics,
            "x64 (PE32+ DLL)");
    }

    private static string DescribeMachine(ushort machine) => machine switch
    {
        MachineAmd64 => "x64 (AMD64)",
        MachineI386 => "x86 (32-bit)",
        MachineArm64 => "ARM64",
        MachineArm64Ec => "ARM64EC",
        _ => $"Unknown (0x{machine:X4})",
    };
}
