using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Text;

namespace GSE.SaveGame.Readers
{
    public static class ReaderFactory
    {
        public static ISaveGameReader Create(string path)
        {
            return IsGenericAscii(path)
                ? new GenericAsciiReader()
                : new BinSafeReader();
        }

        public static Primitives.SaveGame ReadSaveGame(
            string path,
            Encoding? encoding = null,
            IProgress<double>? progress = null,
            CancellationToken cancellationToken = default)
        {
            var reader = Create(path);
            return reader.Read(path, encoding, progress, cancellationToken);
        }

        public static bool IsGenericAscii(string path)
        {
            ReadOnlySpan<byte> data = File.ReadAllBytes(path);

            int scanLimit = Math.Min(data.Length, 4096);
            bool hasArchiverGeneric = false;
            bool hasAscii = false;

            int lineStart = 0;
            for (int i = 0; i < scanLimit; i++)
            {
                if (data[i] == (byte)'\n')
                {
                    var line = data.Slice(lineStart, i - lineStart).Trim((byte)'\r');
                    if (line.SequenceEqual("zCArchiverGeneric"u8))
                        hasArchiverGeneric = true;
                    else if (line.SequenceEqual("ASCII"u8))
                        hasAscii = true;
                    else if (line.SequenceEqual("END"u8))
                        break;

                    lineStart = i + 1;
                }
            }

            return hasArchiverGeneric && hasAscii;
        }
    }
}
