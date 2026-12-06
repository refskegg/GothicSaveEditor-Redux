using System.Text;

namespace GSE.Core.Encoding;

public static class EncodingHelper
{
    private static bool _registered;
    private static readonly object SyncRoot = new();

    public static void EnsureRegistered()
    {
        if (_registered) return;
        lock (SyncRoot)
        {
            if (!_registered)
            {
                System.Text.Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
                _registered = true;
            }
        }
    }

    public static System.Text.Encoding GetEncoding(int codePage = 1252)
    {
        EnsureRegistered();
        return System.Text.Encoding.GetEncoding(codePage);
    }

    public static System.Text.Encoding GetEncoding(ZenGinCodePage codePage)
    {
        return GetEncoding((int)codePage);
    }

    public static bool IsSupportedCodePage(int codePage)
    {
        return codePage is (int)ZenGinCodePage.Windows1250
            or (int)ZenGinCodePage.Windows1251
            or (int)ZenGinCodePage.Windows1252;
    }

    /// <summary>
    /// Liest eine Text-/Skriptdatei (.d): erkennt UTF-8/UTF-16 BOM automatisch,
    /// nutzt ansonsten die konfigurierte ZenGin-Codepage (1250/1251/1252).
    /// </summary>
    public static string ReadScriptText(string filePath, ZenGinCodePage fallbackCodePage)
    {
        ArgumentException.ThrowIfNullOrEmpty(filePath);

        byte[] bytes = File.ReadAllBytes(filePath);
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            return System.Text.Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            return System.Text.Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            return System.Text.Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        }

        return GetEncoding(fallbackCodePage).GetString(bytes);
    }
}
