using System.Buffers.Binary;
using System.Text;
using GSE.Core.Vdf;

namespace GSE.Tests.Core;

public class VdfScriptExtractorTests : IDisposable
{
    private readonly string _tempDir;

    public VdfScriptExtractorTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "GSE_VdfExtTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public void ExtractGothicDat_And_ExtractOutputUnits_FindsCorrectFilesInArchive()
    {
        string modPath = Path.Combine(_tempDir, "TestMod.mod");
        byte[] gothicDatBytes = [0x32, 0x00, 0x00, 0x00, 0x00];
        byte[] menuDatBytes = [0x32, 0x01, 0x00, 0x00, 0x00];
        byte[] ouCslBytes = Encoding.ASCII.GetBytes("ZenGin Archive\n");

        // Directory tree:
        // 0: DIR "_WORK" (child=1, last)
        // 1: DIR "DATA" (child=2, last)
        // 2: DIR "SCRIPTS" (child=3, last)
        // 3: DIR "_COMPILED" (child=4)
        // 4: FILE "GOTHIC.DAT"
        // 5: FILE "MENU.DAT" (last in _COMPILED)
        // 6: DIR "CONTENT" (sibling of _COMPILED? Wait: let's put OU.CSL right in _COMPILED as sibling or under SCRIPTS)
        // Simpler: 0: DIR "_COMPILED" (child=1, last)
        //          1: FILE "MENU.DAT"
        //          2: FILE "GOTHIC.DAT"
        //          3: FILE "OU.CSL" (last)
        uint rootOffset = 296;
        int entryCount = 4;
        uint payloadBase = rootOffset + (uint)(entryCount * 80);
        uint menuOffset = payloadBase;
        uint gothicOffset = menuOffset + (uint)menuDatBytes.Length;
        uint ouOffset = gothicOffset + (uint)gothicDatBytes.Length;
        uint totalSize = ouOffset + (uint)ouCslBytes.Length;

        byte[] buf = new byte[totalSize];
        Encoding.ASCII.GetBytes("Mod Archive").CopyTo(buf, 0);
        Encoding.ASCII.GetBytes("PSVDSC_V2.00\r\n\r\n").CopyTo(buf, 256);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(272, 4), (uint)entryCount);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(276, 4), 3); // FileCount
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(280, 4), 12345);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(284, 4), totalSize - payloadBase);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(288, 4), rootOffset);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(292, 4), 80);

        WriteEntry(buf, (int)rootOffset + 0 * 80, "_COMPILED", 1, 0, 0xC000_0000);
        WriteEntry(buf, (int)rootOffset + 1 * 80, "MENU.DAT", menuOffset, (uint)menuDatBytes.Length, 0x0000_0000);
        WriteEntry(buf, (int)rootOffset + 2 * 80, "GOTHIC.DAT", gothicOffset, (uint)gothicDatBytes.Length, 0x0000_0000);
        WriteEntry(buf, (int)rootOffset + 3 * 80, "OU.CSL", ouOffset, (uint)ouCslBytes.Length, 0x4000_0000);

        menuDatBytes.CopyTo(buf, (int)menuOffset);
        gothicDatBytes.CopyTo(buf, (int)gothicOffset);
        ouCslBytes.CopyTo(buf, (int)ouOffset);

        File.WriteAllBytes(modPath, buf);

        var extractor = new VdfScriptExtractor();
        var dat = extractor.ExtractGothicDat(modPath);
        Assert.NotNull(dat);
        Assert.Equal("GOTHIC.DAT", dat!.Entry.Name);
        Assert.Equal("_COMPILED/GOTHIC.DAT", dat.Entry.FullPath);
        Assert.Equal(gothicDatBytes, dat.Data);

        var ou = extractor.ExtractOutputUnits(modPath);
        Assert.NotNull(ou);
        Assert.Equal("OU.CSL", ou!.Entry.Name);
        Assert.Equal(ouCslBytes, ou.Data);
    }

    [Fact]
    public void ExtractGothicDat_ArchiveWithoutGothicDat_ReturnsNull()
    {
        string vdfPath = Path.Combine(_tempDir, "NoScripts.vdf");
        byte[] dummy = [1, 2, 3];
        uint rootOffset = 296;
        uint payloadOffset = rootOffset + 80;
        byte[] buf = new byte[payloadOffset + dummy.Length];

        Encoding.ASCII.GetBytes("Empty VDF").CopyTo(buf, 0);
        Encoding.ASCII.GetBytes("PSVDSC_V2.00\r\n\r\n").CopyTo(buf, 256);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(272, 4), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(276, 4), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(280, 4), 12345);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(284, 4), (uint)dummy.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(288, 4), rootOffset);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(292, 4), 80);

        WriteEntry(buf, (int)rootOffset, "MENU.DAT", payloadOffset, (uint)dummy.Length, 0x4000_0000);
        dummy.CopyTo(buf, (int)payloadOffset);
        File.WriteAllBytes(vdfPath, buf);

        var extractor = new VdfScriptExtractor();
        Assert.Null(extractor.ExtractGothicDat(vdfPath));
        Assert.Null(extractor.ExtractOutputUnits(vdfPath));
    }

    private static void WriteEntry(byte[] buf, int offset, string name, uint dataOffset, uint size, uint type)
    {
        Array.Fill(buf, (byte)' ', offset, 64);
        Encoding.ASCII.GetBytes(name).CopyTo(buf, offset);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(offset + 64, 4), dataOffset);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(offset + 68, 4), size);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(offset + 72, 4), type);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(offset + 76, 4), 0);
    }
}
