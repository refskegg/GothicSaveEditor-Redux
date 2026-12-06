using System.Buffers.Binary;
using GSE.Core.Encoding;

namespace GSE.Daedalus.Binary;

public sealed class GothicDatReader : IGothicDatReader
{
    private const int MaxSymbolCount = 2_000_000;

    public DaedalusBinaryScript ReadFile(
        string datFilePath,
        ZenGinCodePage codePage = ZenGinCodePage.Windows1252,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(datFilePath);
        byte[] bytes = File.ReadAllBytes(datFilePath);
        return Read(bytes, Path.GetFileName(datFilePath), codePage, ct);
    }

    public DaedalusBinaryScript Read(
        ReadOnlySpan<byte> data,
        string sourceName,
        ZenGinCodePage codePage = ZenGinCodePage.Windows1252,
        CancellationToken ct = default)
    {
        if (data.Length < 5)
            throw new InvalidDataException("GOTHIC.DAT is too small to contain a valid header.");

        int offset = 0;
        byte version = data[offset++];
        if (version != 50 && version != 49)
            throw new InvalidDataException($"Unsupported GOTHIC.DAT version: {version} (expected 50 or 49).");

        uint symbolCountRaw = ReadUInt32(data, ref offset);
        if (symbolCountRaw > MaxSymbolCount)
            throw new InvalidDataException($"GOTHIC.DAT symbol count exceeds limit: {symbolCountRaw}.");

        int symbolCount = (int)symbolCountRaw;
        long sortTableBytes = (long)symbolCount * 4;
        if (sortTableBytes > data.Length - offset)
            throw new InvalidDataException("GOTHIC.DAT truncated inside symbol sort table.");

        offset += (int)sortTableBytes;

        System.Text.Encoding encoding = EncodingHelper.GetEncoding(codePage);
        var symbols = new List<DaedalusBinarySymbol>(symbolCount);

        for (int i = 0; i < symbolCount; i++)
        {
            if ((i & 0x7FF) == 0)
                ct.ThrowIfCancellationRequested();

            uint hasName = ReadUInt32(data, ref offset);
            string name = string.Empty;
            bool isGenerated = false;

            if (hasName != 0)
            {
                ReadOnlySpan<byte> nameBytes = ReadLineBytes(data, ref offset);
                isGenerated = nameBytes.Length > 0 && nameBytes[0] == 0xFF;
                name = DecodeLine(nameBytes, encoding);
            }

            int offsetOrReturnType = ReadInt32(data, ref offset);
            uint bitfield = ReadUInt32(data, ref offset);

            int count = (int)(bitfield & 0x0FFF);
            var symType = (DaedalusSymbolType)((bitfield >> 12) & 0x0F);
            var flags = (DaedalusSymbolFlags)((bitfield >> 16) & 0x3F);

            // 5 debug uint32 fields (fileIndex, lineStart, lineCount, charStart, charCount)
            int fileIndex = (int)(ReadUInt32(data, ref offset) & 0x7FFFF);
            int lineStart = (int)(ReadUInt32(data, ref offset) & 0x7FFFF);
            int lineCount = (int)(ReadUInt32(data, ref offset) & 0x7FFFF);
            _ = ReadUInt32(data, ref offset); // charStart
            _ = ReadUInt32(data, ref offset); // charCount

            int address = -1;
            int[]? intValues = null;
            float[]? floatValues = null;
            string[]? stringValues = null;

            if ((flags & DaedalusSymbolFlags.ClassVar) == 0)
            {
                switch (symType)
                {
                    case DaedalusSymbolType.Float:
                        EnsureRemaining(data, offset, (long)count * 4, "float payload");
                        floatValues = new float[count];
                        for (int j = 0; j < count; j++)
                            floatValues[j] = ReadSingle(data, ref offset);
                        break;

                    case DaedalusSymbolType.Int:
                        EnsureRemaining(data, offset, (long)count * 4, "int payload");
                        intValues = new int[count];
                        for (int j = 0; j < count; j++)
                            intValues[j] = ReadInt32(data, ref offset);
                        break;

                    case DaedalusSymbolType.String:
                        stringValues = new string[count];
                        for (int j = 0; j < count; j++)
                        {
                            ReadOnlySpan<byte> strBytes = ReadLineBytes(data, ref offset);
                            stringValues[j] = DecodeLine(strBytes, encoding);
                        }
                        break;

                    case DaedalusSymbolType.Class:
                        address = ReadInt32(data, ref offset);
                        break;

                    case DaedalusSymbolType.Func:
                    case DaedalusSymbolType.Prototype:
                    case DaedalusSymbolType.Instance:
                        address = ReadInt32(data, ref offset);
                        break;

                    case DaedalusSymbolType.Void:
                        break;
                }
            }

            int parentIndex = ReadInt32(data, ref offset);

            symbols.Add(new DaedalusBinarySymbol
            {
                Index = i,
                Name = name,
                IsGenerated = isGenerated,
                OffsetOrReturnType = offsetOrReturnType,
                Count = count,
                Type = symType,
                Flags = flags,
                FileIndex = fileIndex,
                LineStart = lineStart,
                LineCount = lineCount,
                ParentIndex = parentIndex,
                Address = address,
                IntValues = intValues,
                FloatValues = floatValues,
                StringValues = stringValues
            });
        }

        uint stackSizeRaw = ReadUInt32(data, ref offset);
        if (stackSizeRaw > (uint)(data.Length - offset))
            throw new InvalidDataException($"GOTHIC.DAT bytecode stack size ({stackSizeRaw}) exceeds remaining data.");

        byte[] bytecode = data.Slice(offset, (int)stackSizeRaw).ToArray();

        var functionByAddress = new Dictionary<int, DaedalusBinarySymbol>();
        foreach (DaedalusBinarySymbol sym in symbols)
        {
            if (!sym.IsExternal &&
                sym.Type is DaedalusSymbolType.Func or DaedalusSymbolType.Prototype or DaedalusSymbolType.Instance &&
                sym.Address >= 0 &&
                sym.Address < bytecode.Length)
            {
                functionByAddress.TryAdd(sym.Address, sym);
            }
        }

        int[] sortedCodeAddresses = functionByAddress.Keys.OrderBy(a => a).ToArray();

        return new DaedalusBinaryScript
        {
            Version = version,
            SourceName = sourceName,
            Symbols = symbols,
            Bytecode = bytecode,
            FunctionByAddress = functionByAddress,
            SortedCodeAddresses = sortedCodeAddresses
        };
    }

    private static void EnsureRemaining(ReadOnlySpan<byte> data, int offset, long required, string context)
    {
        if (required < 0 || required > data.Length - offset)
            throw new InvalidDataException($"GOTHIC.DAT truncated while reading {context}.");
    }

    private static uint ReadUInt32(ReadOnlySpan<byte> data, ref int offset)
    {
        EnsureRemaining(data, offset, 4, "uint32");
        uint value = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(offset, 4));
        offset += 4;
        return value;
    }

    private static int ReadInt32(ReadOnlySpan<byte> data, ref int offset)
    {
        EnsureRemaining(data, offset, 4, "int32");
        int value = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(offset, 4));
        offset += 4;
        return value;
    }

    private static float ReadSingle(ReadOnlySpan<byte> data, ref int offset)
    {
        EnsureRemaining(data, offset, 4, "float32");
        float value = BinaryPrimitives.ReadSingleLittleEndian(data.Slice(offset, 4));
        offset += 4;
        return value;
    }

    private static ReadOnlySpan<byte> ReadLineBytes(ReadOnlySpan<byte> data, ref int offset)
    {
        int start = offset;
        int relIdx = data[offset..].IndexOf((byte)0x0A);
        if (relIdx < 0)
            throw new InvalidDataException("GOTHIC.DAT truncated inside 0x0A-terminated string.");

        offset += relIdx + 1;
        return data.Slice(start, relIdx);
    }

    private static string DecodeLine(ReadOnlySpan<byte> rawBytes, System.Text.Encoding encoding)
    {
        if (rawBytes.Length > 0 && rawBytes[^1] == (byte)'\r')
            rawBytes = rawBytes[..^1];

        return rawBytes.IsEmpty ? string.Empty : encoding.GetString(rawBytes);
    }
}
