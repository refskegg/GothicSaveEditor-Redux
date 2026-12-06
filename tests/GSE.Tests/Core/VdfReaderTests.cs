using System.Buffers.Binary;
using System.Text;
using GSE.Core.Vdf;

namespace GSE.Tests.Core;

public class VdfReaderTests : IDisposable
{
    private readonly string _tempDir;

    public VdfReaderTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "GSE_VdfTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Theory]
    [InlineData("PSVDSC_V2.00\r\n\r\n")]
    [InlineData("PSVDSC_V2.00\n\r\n\r")]
    public void VdfReader_ReadsHeader_ListsSubdirectories_AndExtractsFiles(string signature)
    {
        string vdfPath = Path.Combine(_tempDir, "test.vdf");
        byte[] payload = Encoding.ASCII.GetBytes("func void Hello() {};");

        // Layout: 296 header + 3*80 entries (240) = 536, payload at 536
        uint rootOffset = 296;
        uint payloadOffset = 296 + 240;
        byte[] buf = new byte[payloadOffset + payload.Length];

        Encoding.ASCII.GetBytes("Test VDF Comment").CopyTo(buf, 0);
        Encoding.ASCII.GetBytes(signature).CopyTo(buf, 256);

        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(272, 4), 3); // EntryCount
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(276, 4), 1); // FileCount
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(280, 4), 12345);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(284, 4), (uint)payload.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(288, 4), rootOffset);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(292, 4), 80);

        // Entry 0: DIR "SCRIPTS" (dir=0x80000000 | last=0x40000000, child index=1)
        WriteEntry(buf, (int)rootOffset, "SCRIPTS", 1, 0, 0xC000_0000, 0);
        // Entry 1: FILE "TEST.D" (last=0x40000000)
        WriteEntry(buf, (int)rootOffset + 80, "TEST.D", payloadOffset, (uint)payload.Length, 0x4000_0000, 0);
        payload.CopyTo(buf, (int)payloadOffset);

        File.WriteAllBytes(vdfPath, buf);

        var reader = new VdfReader();
        var header = reader.ReadHeader(vdfPath);
        Assert.Equal(signature, header.Signature);
        Assert.Equal(3u, header.EntryCount);

        var entries = reader.ListEntries(vdfPath);
        Assert.Equal(2, entries.Count);
        Assert.True(entries[0].IsDirectory);
        Assert.Equal("SCRIPTS/TEST.D", entries[1].FullPath);

        byte[] extracted = reader.ExtractEntry(vdfPath, entries[1]);
        Assert.Equal(payload, extracted);
    }

    [Fact]
    public void VdfReader_ThrowsInvalidData_OnTruncatedFile()
    {
        string vdfPath = Path.Combine(_tempDir, "broken.vdf");
        File.WriteAllBytes(vdfPath, new byte[100]);
        var reader = new VdfReader();
        Assert.Throws<InvalidDataException>(() => reader.ReadHeader(vdfPath));
    }

    private static void WriteEntry(byte[] buf, int offset, string name, uint dataOffset, uint size, uint type, uint attr)
    {
        Array.Fill(buf, (byte)' ', offset, 64);
        Encoding.ASCII.GetBytes(name).CopyTo(buf, offset);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(offset + 64, 4), dataOffset);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(offset + 68, 4), size);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(offset + 72, 4), type);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(offset + 76, 4), attr);
    }
}
