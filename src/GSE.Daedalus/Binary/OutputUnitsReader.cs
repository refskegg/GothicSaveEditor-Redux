using GSE.Core.Encoding;

namespace GSE.Daedalus.Binary;

public sealed class OutputUnitsReader
{
    public IReadOnlyDictionary<string, string> TryRead(
        byte[] data,
        string fileName,
        ZenGinCodePage codePage = ZenGinCodePage.Windows1252)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (data is null || data.Length == 0)
            return result;

        try
        {
            if (!fileName.EndsWith(".csl", StringComparison.OrdinalIgnoreCase))
                return result;

            string text = EncodingHelper.GetEncoding(codePage).GetString(data);
            string? pendingName = null;

            using var reader = new StringReader(text);
            string? line;
            while ((line = reader.ReadLine()) is not null)
            {
                string trimmed = line.Trim();
                if (trimmed.StartsWith("name=string:", StringComparison.OrdinalIgnoreCase))
                {
                    pendingName = trimmed["name=string:".Length..].Trim();
                }
                else if (trimmed.StartsWith("text=string:", StringComparison.OrdinalIgnoreCase) &&
                         !string.IsNullOrEmpty(pendingName))
                {
                    string spokenText = trimmed["text=string:".Length..].Trim();
                    if (!string.IsNullOrEmpty(spokenText))
                        result.TryAdd(pendingName, spokenText);
                    pendingName = null;
                }
                else if (trimmed.StartsWith("[%"))
                {
                    pendingName = null;
                }
            }
        }
        catch
        {
            // Best-effort: niemals das Laden der GOTHIC.DAT blockieren
        }

        return result;
    }
}
