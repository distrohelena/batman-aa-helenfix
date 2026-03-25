using System.Globalization;
using System.Security.Cryptography;
using System.Text;

internal static class Program
{
    private const uint ImageBase = 0x0040_0000;
    private const uint BrightnessHookRva = 0x002B96E0;
    private const uint BrightnessReturnRva = BrightnessHookRva + 10;
    private const uint TextScaleHookRva = 0x006B00DA;
    private const uint TextScaleReturnRva = TextScaleHookRva + 9;
    private const uint CaveRva = 0x01A2_85E1;
    private const uint BinkTextScaleReturnLowVa = 0x006B9C88;
    private const uint BinkTextScaleReturnHighVa = 0x006B9D7A;
    private static readonly byte[] ExpectedBrightnessHookBytes = Convert.FromHexString("8B4F088B118B420C6A01");
    private static readonly byte[] ExpectedTextScaleHookBytes = Convert.FromHexString("D9E8D9542404D91C24");

    private static int Main(string[] args)
    {
        if (args.Length == 0)
        {
            PrintUsage();
            return 1;
        }

        try
        {
            string command = args[0];
            string[] tail = args[1..];

            return command switch
            {
                "patch-bink-subtitles" => RunPatchBinkSubtitles(tail),
                "patch-bink-text-scale" => RunPatchBinkTextScale(tail),
                "verify-bink-subtitles" => RunVerifyBinkSubtitles(tail),
                "verify-bink-text-scale" => RunVerifyBinkTextScale(tail),
                "help" or "--help" or "-h" => PrintHelpAndReturn(),
                _ => throw new InvalidOperationException($"Unknown command '{command}'.")
            };
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 2;
        }
    }

    private static int RunPatchBinkSubtitles(string[] args)
    {
        var options = new ArgumentReader(args);
        string exePath = Path.GetFullPath(options.RequireValue("--exe"));
        float scaleMultiplier = ParseFloat(options.GetValue("--scale-multiplier") ?? "3.0");
        bool writeBackup = options.GetFlag("--backup");
        string? backupPath = options.GetValue("--backup-path");
        options.ThrowIfAnyUnknown();

        byte[] bytes = File.ReadAllBytes(exePath);
        var sections = PeSection.ReadSections(bytes);

        int hookOffset = RvaToOffset(sections, BrightnessHookRva);
        int caveOffset = RvaToOffset(sections, CaveRva);

        EnsureOriginalHook(bytes, hookOffset, ExpectedBrightnessHookBytes, BrightnessHookRva);

        if (writeBackup)
        {
            string finalBackupPath = Path.GetFullPath(
                backupPath ?? $"{exePath}.bink-subtitle-scale-backup-{DateTime.Now:yyyyMMdd-HHmmss}");

            File.Copy(exePath, finalBackupPath, overwrite: false);
            Console.WriteLine($"Backup:          {finalBackupPath}");
        }

        byte[] cavePatch = BuildBrightnessCavePatch(scaleMultiplier);
        WriteCave(bytes, caveOffset, cavePatch);
        WriteHook(bytes, hookOffset, CaveRva, ExpectedBrightnessHookBytes.Length, BrightnessHookRva);

        File.WriteAllBytes(exePath, bytes);

        Console.WriteLine($"Patched exe:     {exePath}");
        Console.WriteLine($"Scale multiplier:{scaleMultiplier.ToString("0.###", CultureInfo.InvariantCulture)}");
        Console.WriteLine($"Hook RVA:        0x{BrightnessHookRva:X8}");
        Console.WriteLine($"Cave RVA:        0x{CaveRva:X8}");
        Console.WriteLine($"SHA-256:         {ComputeSha256(exePath)}");
        return 0;
    }

    private static int RunPatchBinkTextScale(string[] args)
    {
        var options = new ArgumentReader(args);
        string exePath = Path.GetFullPath(options.RequireValue("--exe"));
        float scaleMultiplier = ParseFloat(options.GetValue("--scale-multiplier") ?? "2.0");
        bool global = options.GetFlag("--global");
        bool writeBackup = options.GetFlag("--backup");
        string? backupPath = options.GetValue("--backup-path");
        options.ThrowIfAnyUnknown();

        byte[] bytes = File.ReadAllBytes(exePath);
        var sections = PeSection.ReadSections(bytes);

        int hookOffset = RvaToOffset(sections, TextScaleHookRva);
        int caveOffset = RvaToOffset(sections, CaveRva);

        EnsureOriginalHook(bytes, hookOffset, ExpectedTextScaleHookBytes, TextScaleHookRva);

        if (writeBackup)
        {
            string finalBackupPath = Path.GetFullPath(
                backupPath ?? $"{exePath}.bink-text-scale-backup-{DateTime.Now:yyyyMMdd-HHmmss}");

            File.Copy(exePath, finalBackupPath, overwrite: false);
            Console.WriteLine($"Backup:          {finalBackupPath}");
        }

        byte[] cavePatch = BuildTextScaleCavePatch(scaleMultiplier, global);
        WriteCave(bytes, caveOffset, cavePatch);
        WriteHook(bytes, hookOffset, CaveRva, ExpectedTextScaleHookBytes.Length, TextScaleHookRva);

        File.WriteAllBytes(exePath, bytes);

        Console.WriteLine($"Patched exe:     {exePath}");
        Console.WriteLine($"Scale multiplier:{scaleMultiplier.ToString("0.###", CultureInfo.InvariantCulture)}");
        Console.WriteLine($"Scope:           {(global ? "global" : "filtered")}");
        Console.WriteLine($"Hook RVA:        0x{TextScaleHookRva:X8}");
        Console.WriteLine($"Cave RVA:        0x{CaveRva:X8}");
        Console.WriteLine($"SHA-256:         {ComputeSha256(exePath)}");
        return 0;
    }

    private static int RunVerifyBinkSubtitles(string[] args)
    {
        var options = new ArgumentReader(args);
        string exePath = Path.GetFullPath(options.RequireValue("--exe"));
        options.ThrowIfAnyUnknown();

        byte[] bytes = File.ReadAllBytes(exePath);
        var sections = PeSection.ReadSections(bytes);
        int hookOffset = RvaToOffset(sections, BrightnessHookRva);
        int caveOffset = RvaToOffset(sections, CaveRva);

        bool hookInstalled = bytes[hookOffset] == 0xE9;
        byte[] cavePrefix = bytes[caveOffset..(caveOffset + 4)];
        bool caveInstalled = cavePrefix.SequenceEqual(Convert.FromHexString("F30F5905"));

        Console.WriteLine($"Hook installed:  {hookInstalled}");
        Console.WriteLine($"Cave installed:  {caveInstalled}");
        Console.WriteLine($"SHA-256:         {ComputeSha256(exePath)}");
        return hookInstalled && caveInstalled ? 0 : 1;
    }

    private static int RunVerifyBinkTextScale(string[] args)
    {
        var options = new ArgumentReader(args);
        string exePath = Path.GetFullPath(options.RequireValue("--exe"));
        options.ThrowIfAnyUnknown();

        byte[] bytes = File.ReadAllBytes(exePath);
        var sections = PeSection.ReadSections(bytes);
        int hookOffset = RvaToOffset(sections, TextScaleHookRva);
        int caveOffset = RvaToOffset(sections, CaveRva);

        bool hookInstalled = bytes[hookOffset] == 0xE9;
        byte[] filteredPrefix = bytes[caveOffset..(caveOffset + 3)];
        byte[] globalPrefix = bytes[caveOffset..(caveOffset + 2)];
        bool caveInstalled =
            filteredPrefix.SequenceEqual(Convert.FromHexString("8B4D04")) ||
            globalPrefix.SequenceEqual(Convert.FromHexString("D905"));

        Console.WriteLine($"Hook installed:  {hookInstalled}");
        Console.WriteLine($"Cave installed:  {caveInstalled}");
        Console.WriteLine($"SHA-256:         {ComputeSha256(exePath)}");
        return hookInstalled && caveInstalled ? 0 : 1;
    }

    private static byte[] BuildBrightnessCavePatch(float scaleMultiplier)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);

        // mulss xmm0, dword ptr [abs caveConst]
        writer.Write((byte)0xF3);
        writer.Write((byte)0x0F);
        writer.Write((byte)0x59);
        writer.Write((byte)0x05);
        uint constVa = ImageBase + CaveRva + 23;
        writer.Write(constVa);

        // Replayed instructions from the overwritten hook block.
        writer.Write(ExpectedBrightnessHookBytes);

        // jmp back to the original function
        writer.Write((byte)0xE9);
        uint jumpBackSourceRva = CaveRva + 18;
        int jumpBackRel = unchecked((int)BrightnessReturnRva - unchecked((int)(jumpBackSourceRva + 5)));
        writer.Write(jumpBackRel);

        writer.Write(scaleMultiplier);
        return stream.ToArray();
    }

    private static byte[] BuildTextScaleCavePatch(float scaleMultiplier, bool global)
    {
        if (global)
        {
            return BuildGlobalTextScaleCavePatch(scaleMultiplier);
        }

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);

        writer.Write(Convert.FromHexString("8B4D04")); // mov ecx,[ebp+4]
        writer.Write(Convert.FromHexString("81F9889C6B00")); // cmp ecx,0x006B9C88
        writer.Write(Convert.FromHexString("720C")); // jb default
        writer.Write(Convert.FromHexString("81F97A9D6B00")); // cmp ecx,0x006B9D7A
        writer.Write(Convert.FromHexString("760E")); // jbe custom
        writer.Write(Convert.FromHexString("D9E8")); // fld1
        writer.Write(Convert.FromHexString("D9542404")); // fst dword ptr [esp+4]
        writer.Write(Convert.FromHexString("D91C24")); // fstp dword ptr [esp]
        writer.Write((byte)0xE9);
        uint defaultJumpSourceRva = CaveRva + 28;
        int defaultJumpRel = unchecked((int)TextScaleReturnRva - unchecked((int)(defaultJumpSourceRva + 5)));
        writer.Write(defaultJumpRel);
        writer.Write(Convert.FromHexString("D905")); // fld dword ptr [abs]
        uint constVa = ImageBase + CaveRva + 51;
        writer.Write(constVa);
        writer.Write(Convert.FromHexString("D9542404")); // fst dword ptr [esp+4]
        writer.Write(Convert.FromHexString("D91C24")); // fstp dword ptr [esp]
        writer.Write((byte)0xE9);
        uint scaledJumpSourceRva = CaveRva + 46;
        int scaledJumpRel = unchecked((int)TextScaleReturnRva - unchecked((int)(scaledJumpSourceRva + 5)));
        writer.Write(scaledJumpRel);

        writer.Write(scaleMultiplier);
        return stream.ToArray();
    }

    private static byte[] BuildGlobalTextScaleCavePatch(float scaleMultiplier)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);

        writer.Write(Convert.FromHexString("D905")); // fld dword ptr [abs]
        uint constVa = ImageBase + CaveRva + 62;
        writer.Write(constVa);
        writer.Write(Convert.FromHexString("D9542404")); // fst dword ptr [esp+4]
        writer.Write(Convert.FromHexString("D91C24")); // fstp dword ptr [esp]
        writer.Write(Convert.FromHexString("D944242C")); // fld dword ptr [esp+2c]
        writer.Write((byte)0x52); // push edx
        writer.Write((byte)0x99); // cdq
        writer.Write((byte)0x57); // push edi
        writer.Write(Convert.FromHexString("2BC2")); // sub eax,edx
        writer.Write((byte)0x56); // push esi
        writer.Write(Convert.FromHexString("D1F8")); // sar eax,1
        writer.Write(Convert.FromHexString("83EC08")); // sub esp,8
        writer.Write(Convert.FromHexString("F30F2AC0")); // cvtsi2ss xmm0,eax
        writer.Write(Convert.FromHexString("F30F5905")); // mulss xmm0,[abs]
        writer.Write(constVa);
        writer.Write(Convert.FromHexString("8B442438")); // mov eax,[esp+38]
        writer.Write(Convert.FromHexString("D95C2404")); // fstp dword ptr [esp+4]
        writer.Write(Convert.FromHexString("F30F5CC8")); // subss xmm1,xmm0
        writer.Write(Convert.FromHexString("F30F110C24")); // movss dword ptr [esp],xmm1
        writer.Write((byte)0xE9);
        uint jumpBackSourceRva = CaveRva + 57;
        int jumpBackRel = unchecked((int)0x006B0107 - unchecked((int)(jumpBackSourceRva + 5)));
        writer.Write(jumpBackRel);
        writer.Write(scaleMultiplier);
        return stream.ToArray();
    }

    private static void WriteHook(byte[] bytes, int hookOffset, uint caveRva, int overwrittenLength, uint hookRva)
    {
        uint jumpSourceRva = hookRva;
        int rel = unchecked((int)caveRva - unchecked((int)(jumpSourceRva + 5)));

        bytes[hookOffset + 0] = 0xE9;
        WriteInt32(bytes, hookOffset + 1, rel);
        for (int i = 5; i < overwrittenLength; i++)
        {
            bytes[hookOffset + i] = 0x90;
        }
    }

    private static void WriteCave(byte[] bytes, int caveOffset, byte[] cavePatch)
    {
        byte[] caveArea = bytes[caveOffset..(caveOffset + 0x100)];
        if (caveArea.Any(static b => b != 0x00))
        {
            throw new InvalidOperationException("The code cave is not empty. Refusing to overwrite it.");
        }

        Array.Copy(cavePatch, 0, bytes, caveOffset, cavePatch.Length);
    }

    private static void EnsureOriginalHook(byte[] bytes, int hookOffset, byte[] expectedBytes, uint hookRva)
    {
        byte[] current = bytes[hookOffset..(hookOffset + expectedBytes.Length)];
        if (current.SequenceEqual(expectedBytes))
        {
            return;
        }

        if (current[0] == 0xE9)
        {
            throw new InvalidOperationException("The executable already has a jump at the subtitle hook site.");
        }

        throw new InvalidOperationException(
            $"Unexpected bytes at hook RVA 0x{hookRva:X8}: {Convert.ToHexString(current)}");
    }

    private static int RvaToOffset(IReadOnlyList<PeSection> sections, uint rva)
    {
        foreach (var section in sections)
        {
            if (rva >= section.VirtualAddress && rva < section.VirtualAddress + section.SizeOfRawData)
            {
                return checked((int)(section.PointerToRawData + (rva - section.VirtualAddress)));
            }
        }

        throw new InvalidOperationException($"Could not map RVA 0x{rva:X8} to a file offset.");
    }

    private static void WriteInt32(byte[] bytes, int offset, int value)
    {
        byte[] raw = BitConverter.GetBytes(value);
        Array.Copy(raw, 0, bytes, offset, 4);
    }

    private static float ParseFloat(string value)
    {
        if (!float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed))
        {
            throw new InvalidOperationException($"Invalid float value '{value}'.");
        }

        return parsed;
    }

    private static string ComputeSha256(string path)
    {
        using var stream = File.OpenRead(path);
        byte[] hash = SHA256.HashData(stream);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static int PrintHelpAndReturn()
    {
        PrintUsage();
        return 0;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("NativeSubtitleExePatcher");
        Console.WriteLine();
        Console.WriteLine("Commands:");
        Console.WriteLine("  patch-bink-subtitles --exe <ShippingPC-BmGame.exe> [--scale-multiplier <float>] [--backup] [--backup-path <path>]");
        Console.WriteLine("  patch-bink-text-scale --exe <ShippingPC-BmGame.exe> [--scale-multiplier <float>] [--global] [--backup] [--backup-path <path>]");
        Console.WriteLine("  verify-bink-subtitles --exe <ShippingPC-BmGame.exe>");
        Console.WriteLine("  verify-bink-text-scale --exe <ShippingPC-BmGame.exe>");
    }

    private sealed class ArgumentReader
    {
        private readonly Dictionary<string, string?> _values = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _flags = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _unknown = new();

        public ArgumentReader(IEnumerable<string> args)
        {
            string[] array = args.ToArray();
            for (int i = 0; i < array.Length; i++)
            {
                string current = array[i];
                if (!current.StartsWith("--", StringComparison.Ordinal))
                {
                    _unknown.Add(current);
                    continue;
                }

                if (i + 1 < array.Length && !array[i + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    _values[current] = array[++i];
                }
                else
                {
                    _flags.Add(current);
                }
            }
        }

        public string? GetValue(string name) => _values.TryGetValue(name, out string? value) ? value : null;

        public string RequireValue(string name) =>
            GetValue(name) ?? throw new InvalidOperationException($"Missing required argument '{name}'.");

        public bool GetFlag(string name) => _flags.Contains(name);

        public void ThrowIfAnyUnknown()
        {
            if (_unknown.Count > 0)
            {
                throw new InvalidOperationException($"Unknown arguments: {string.Join(", ", _unknown)}");
            }
        }
    }

    private sealed record PeSection(uint VirtualAddress, uint PointerToRawData, uint SizeOfRawData)
    {
        public static IReadOnlyList<PeSection> ReadSections(byte[] bytes)
        {
            using var stream = new MemoryStream(bytes, writable: false);
            using var reader = new BinaryReader(stream, Encoding.ASCII, leaveOpen: true);

            if (reader.ReadUInt16() != 0x5A4D)
            {
                throw new InvalidOperationException("Not a valid MZ executable.");
            }

            stream.Position = 0x3C;
            int peHeaderOffset = reader.ReadInt32();
            stream.Position = peHeaderOffset;
            if (reader.ReadUInt32() != 0x00004550)
            {
                throw new InvalidOperationException("Not a valid PE executable.");
            }

            stream.Position += 2; // Machine
            ushort sectionCount = reader.ReadUInt16();
            stream.Position += 12; // timestamps + symbol table
            ushort optionalHeaderSize = reader.ReadUInt16();
            stream.Position += 2; // characteristics
            stream.Position += optionalHeaderSize;

            var sections = new List<PeSection>(sectionCount);
            for (int i = 0; i < sectionCount; i++)
            {
                stream.Position += 8; // name
                uint virtualSize = reader.ReadUInt32();
                uint virtualAddress = reader.ReadUInt32();
                uint sizeOfRawData = reader.ReadUInt32();
                uint pointerToRawData = reader.ReadUInt32();
                stream.Position += 16;

                sections.Add(new PeSection(virtualAddress, pointerToRawData, Math.Max(sizeOfRawData, virtualSize)));
            }

            return sections;
        }
    }
}
