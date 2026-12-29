using System.Buffers.Text;
using System.Security.Cryptography;
using GSE.Core.Encoding;
using GSE.SaveGame.Models;
using GSE.SaveGame.Primitives;

namespace GSE.SaveGame.Readers;

/// <summary>
/// Structured, bounds-checked, thread-safe parser for ZenGin zCArchiverGeneric ASCII SAVEDAT.SAV
/// (used in mods such as The Chronicles of Myrtana: Archolos).
/// </summary>
public sealed class GenericAsciiReader : ISaveGameReader
{
    public static Primitives.SaveGame ReadSaveGame(
        string path,
        System.Text.Encoding? encoding = null,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var reader = new GenericAsciiReader();
        return reader.Read(path, encoding, progress, cancellationToken);
    }

    public Primitives.SaveGame Read(
        string path,
        System.Text.Encoding? encoding = null,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        encoding ??= EncodingHelper.GetEncoding(1252);
        byte[] bytes = File.ReadAllBytes(path);
        byte[] sha256 = SHA256.HashData(bytes);

        var variables = ParseBytes(bytes, encoding, progress, cancellationToken);
        return new Primitives.SaveGame(
            path,
            variables,
            bytes.LongLength,
            sha256,
            SaveArchiveFormat.GenericAscii);
    }

    public List<GothicVariable> ParseBytes(
        ReadOnlySpan<byte> data,
        System.Text.Encoding? encoding = null,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        encoding ??= EncodingHelper.GetEncoding(1252);

        var variables = new List<GothicVariable>(32768);
        var symbolNames = new Dictionary<int, string>(32768);
        var symbolCounts = new Dictionary<int, int>(32768);

        bool hasPendingDialogBool = false;
        int pendingDialogValPos = 0;
        int pendingDialogVal = 0;

        int pos = 0;
        int totalLength = Math.Max(1, data.Length);
        int nextProgressPos = Math.Max(16384, totalLength / 50);

        while (pos < data.Length)
        {
            if (pos >= nextProgressPos)
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report((double)pos / totalLength * 0.85);
                nextProgressPos = pos + Math.Max(16384, totalLength / 50);
            }

            int lineStart = pos;
            int relNewline = data[pos..].IndexOf((byte)'\n');
            int lineEnd = relNewline >= 0 ? pos + relNewline : data.Length;
            pos = relNewline >= 0 ? lineEnd + 1 : data.Length;

            int trimStart = lineStart;
            while (trimStart < lineEnd && (data[trimStart] == (byte)'\t' || data[trimStart] == (byte)' '))
                trimStart++;

            int trimEnd = lineEnd;
            while (trimEnd > trimStart && (data[trimEnd - 1] == (byte)'\r' || data[trimEnd - 1] == (byte)' ' || data[trimEnd - 1] == (byte)'\t'))
                trimEnd--;

            if (trimStart >= trimEnd)
                continue;

            var line = data.Slice(trimStart, trimEnd - trimStart);

            if (line[0] == (byte)'[' && line[^1] == (byte)']')
            {
                hasPendingDialogBool = false;
                continue;
            }

            int eqIdx = line.IndexOf((byte)'=');
            if (eqIdx <= 0)
                continue;

            var key = line[..eqIdx];
            var rest = line[(eqIdx + 1)..];

            int colonIdx = rest.IndexOf((byte)':');
            if (colonIdx <= 0)
                continue;

            var typeSpan = rest[..colonIdx];
            var valSpan = rest[(colonIdx + 1)..];
            int valByteOffset = trimStart + eqIdx + 1 + colonIdx + 1;

            if (key.StartsWith("symName"u8) && typeSpan.SequenceEqual("string"u8))
            {
                if (Utf8Parser.TryParse(key["symName".Length..], out int symIdx, out int consumed)
                    && consumed == key.Length - "symName".Length)
                {
                    string name = encoding.GetString(valSpan);
                    if (!string.IsNullOrWhiteSpace(name))
                        symbolNames[symIdx] = name;
                }
                continue;
            }

            if (key.StartsWith("symValue"u8) && typeSpan.SequenceEqual("int"u8))
            {
                var suffix = key["symValue".Length..];
                int underscoreIdx = suffix.IndexOf((byte)'_');

                if (underscoreIdx < 0)
                {
                    if (Utf8Parser.TryParse(suffix, out int symIdx, out int consumed)
                        && consumed == suffix.Length
                        && Utf8Parser.TryParse(valSpan, out int count, out _))
                    {
                        symbolCounts[symIdx] = count;
                    }
                }
                else
                {
                    if (Utf8Parser.TryParse(suffix[..underscoreIdx], out int symIdx, out int c1)
                        && c1 == underscoreIdx
                        && Utf8Parser.TryParse(suffix[(underscoreIdx + 1)..], out int arrayIdx, out int c2)
                        && c2 == suffix.Length - underscoreIdx - 1
                        && Utf8Parser.TryParse(valSpan, out int intVal, out _)
                        && symbolNames.TryGetValue(symIdx, out string? symName))
                    {
                        bool isArray = symbolCounts.TryGetValue(symIdx, out int count) && count > 1;
                        variables.Add(isArray
                            ? new GothicVariable(symName, valByteOffset, intVal, arrayIdx)
                            : new GothicVariable(symName, valByteOffset, intVal));
                    }
                }
                continue;
            }

            if (key.SequenceEqual("Told"u8) && typeSpan.SequenceEqual("bool"u8))
            {
                if (Utf8Parser.TryParse(valSpan, out int boolVal, out _))
                {
                    pendingDialogValPos = valByteOffset;
                    pendingDialogVal = boolVal;
                    hasPendingDialogBool = true;
                }
                continue;
            }

            if (key.SequenceEqual("InstName"u8) && typeSpan.SequenceEqual("string"u8))
            {
                if (hasPendingDialogBool)
                {
                    string dialogName = encoding.GetString(valSpan);
                    if (!string.IsNullOrWhiteSpace(dialogName))
                    {
                        variables.Add(new GothicVariable(dialogName, pendingDialogValPos, pendingDialogVal));
                    }
                    hasPendingDialogBool = false;
                }
            }
        }

        if (variables.Count == 0)
            throw new InvalidDataException("SREmptyVariablesList: No variables found in ASCII SAVEDAT.SAV.");

        cancellationToken.ThrowIfCancellationRequested();
        progress?.Report(0.88);

        variables.Sort(VariablesComparer.Instance);

        progress?.Report(1.0);
        return variables;
    }
}