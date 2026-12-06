using System.Buffers.Binary;

namespace GSE.Core.Vdf;

public sealed class VdfReader : IVdfReader
{
    private const int HeaderSize = 296; // 256 comment + 16 signature + 6 * 4 metadata
    private const int CommentSize = 256;
    private const int SignatureSize = 16;
    private const int MinEntrySize = 80; // 64 name + 4 * 4 fields
    private const uint FlagDirectory = 0x8000_0000;
    private const uint FlagLastEntry = 0x4000_0000;

    private const string SignatureG1 = "PSVDSC_V2.00\r\n\r\n";
    private const string SignatureG2 = "PSVDSC_V2.00\n\r\n\r";

    public VdfHeader ReadHeader(string vdfPath)
    {
        ArgumentException.ThrowIfNullOrEmpty(vdfPath);
        using var fs = new FileStream(vdfPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        return ReadHeaderFromStream(fs);
    }

    public IReadOnlyList<VdfEntry> ListEntries(string vdfPath, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(vdfPath);
        using var fs = new FileStream(vdfPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        var header = ReadHeaderFromStream(fs);

        if (header.EntryCount == 0)
            return Array.Empty<VdfEntry>();

        long tableSize = (long)header.EntryCount * header.EntrySize;
        if (header.RootOffset + tableSize > fs.Length)
            throw new InvalidDataException($"VDF entry table exceeds file length ({header.RootOffset} + {tableSize} > {fs.Length}).");

        var entries = new List<VdfEntry>((int)Math.Min(header.EntryCount, 65536));
        var visitedIndices = new HashSet<uint>();

        ReadDirectory(fs, header, 0, string.Empty, entries, visitedIndices, ct);
        return entries;
    }

    public byte[] ExtractEntry(string vdfPath, VdfEntry entry)
    {
        ArgumentException.ThrowIfNullOrEmpty(vdfPath);
        ArgumentNullException.ThrowIfNull(entry);

        if (entry.IsDirectory)
            throw new InvalidOperationException($"Cannot extract directory entry '{entry.FullPath}'.");

        using var fs = new FileStream(vdfPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        if ((long)entry.Offset + entry.Size > fs.Length)
            throw new InvalidDataException($"VDF entry '{entry.FullPath}' exceeds file length.");

        fs.Seek(entry.Offset, SeekOrigin.Begin);
        var buffer = new byte[entry.Size];
        fs.ReadExactly(buffer);
        return buffer;
    }

    private static VdfHeader ReadHeaderFromStream(FileStream fs)
    {
        if (fs.Length < HeaderSize)
            throw new InvalidDataException($"VDF file is too small ({fs.Length} bytes < {HeaderSize} bytes).");

        Span<byte> buf = stackalloc byte[HeaderSize];
        fs.Seek(0, SeekOrigin.Begin);
        fs.ReadExactly(buf);

        string comment = System.Text.Encoding.ASCII.GetString(buf.Slice(0, CommentSize)).TrimEnd('\0', ' ', (char)0x1A);
        string signature = System.Text.Encoding.ASCII.GetString(buf.Slice(CommentSize, SignatureSize));

        if (signature != SignatureG1 && signature != SignatureG2)
            throw new InvalidDataException($"Invalid VDF signature: '{signature}'.");

        int offset = CommentSize + SignatureSize;
        uint entryCount = BinaryPrimitives.ReadUInt32LittleEndian(buf.Slice(offset, 4));
        uint fileCount = BinaryPrimitives.ReadUInt32LittleEndian(buf.Slice(offset + 4, 4));
        uint timestamp = BinaryPrimitives.ReadUInt32LittleEndian(buf.Slice(offset + 8, 4));
        uint dataSize = BinaryPrimitives.ReadUInt32LittleEndian(buf.Slice(offset + 12, 4));
        uint rootOffset = BinaryPrimitives.ReadUInt32LittleEndian(buf.Slice(offset + 16, 4));
        uint entrySize = BinaryPrimitives.ReadUInt32LittleEndian(buf.Slice(offset + 20, 4));

        if (entrySize < MinEntrySize)
            throw new InvalidDataException($"Invalid VDF entry size: {entrySize}.");

        return new VdfHeader(comment, signature, entryCount, fileCount, timestamp, dataSize, rootOffset, entrySize);
    }

    private static void ReadDirectory(
        FileStream fs,
        VdfHeader header,
        uint startIndex,
        string parentPath,
        List<VdfEntry> results,
        HashSet<uint> visitedIndices,
        CancellationToken ct)
    {
        byte[] entryBuf = new byte[header.EntrySize];
        uint index = startIndex;

        while (index < header.EntryCount)
        {
            ct.ThrowIfCancellationRequested();

            if (!visitedIndices.Add(index))
                throw new InvalidDataException($"Cycle detected in VDF directory table at entry index {index}.");

            long entryPos = (long)header.RootOffset + (long)index * header.EntrySize;
            fs.Seek(entryPos, SeekOrigin.Begin);
            fs.ReadExactly(entryBuf);

            string name = System.Text.Encoding.ASCII.GetString(entryBuf, 0, 64).TrimEnd('\0', ' ');
            uint offset = BinaryPrimitives.ReadUInt32LittleEndian(entryBuf.AsSpan(64, 4));
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(entryBuf.AsSpan(68, 4));
            uint type = BinaryPrimitives.ReadUInt32LittleEndian(entryBuf.AsSpan(72, 4));
            uint attributes = BinaryPrimitives.ReadUInt32LittleEndian(entryBuf.AsSpan(76, 4));

            bool isDir = (type & FlagDirectory) != 0;
            bool isLast = (type & FlagLastEntry) != 0;

            string fullPath = string.IsNullOrEmpty(parentPath) ? name : $"{parentPath}/{name}";
            var entry = new VdfEntry(name, fullPath, isDir, offset, size, attributes);
            results.Add(entry);

            if (isDir && offset < header.EntryCount && offset != index)
            {
                ReadDirectory(fs, header, offset, fullPath, results, visitedIndices, ct);
            }

            if (isLast)
                break;

            index++;
        }
    }
}
