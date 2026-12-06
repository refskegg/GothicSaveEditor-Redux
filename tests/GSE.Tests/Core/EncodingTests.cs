using System.Text;
using GSE.Core.Encoding;

namespace GSE.Tests.Core;

public class EncodingTests : IDisposable
{
    private readonly string _tempDir;

    public EncodingTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "GSE_EncodingTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Theory]
    [InlineData(ZenGinCodePage.Windows1250, "ąćęłńóśźżĄĆĘŁŃÓŚŹŻ")]
    [InlineData(ZenGinCodePage.Windows1251, "Привет Готика 2 Ночь Ворона")]
    [InlineData(ZenGinCodePage.Windows1252, "ÄÖÜäöüß Questlog")]
    public void ReadScriptText_DecodesCodePages_AndUtf8Bom(ZenGinCodePage codePage, string sample)
    {
        var cpFile = Path.Combine(_tempDir, $"cp_{(int)codePage}.d");
        var enc = EncodingHelper.GetEncoding(codePage);
        File.WriteAllBytes(cpFile, enc.GetBytes(sample));

        Assert.Equal(sample, EncodingHelper.ReadScriptText(cpFile, codePage));

        var bomFile = Path.Combine(_tempDir, $"bom_{(int)codePage}.d");
        File.WriteAllBytes(bomFile, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true).GetPreamble().Concat(Encoding.UTF8.GetBytes(sample)).ToArray());

        Assert.Equal(sample, EncodingHelper.ReadScriptText(bomFile, codePage));
    }

    [Fact]
    public void IsSupportedCodePage_ValidatesKnownZenGinPages()
    {
        Assert.True(EncodingHelper.IsSupportedCodePage(1250));
        Assert.True(EncodingHelper.IsSupportedCodePage(1251));
        Assert.True(EncodingHelper.IsSupportedCodePage(1252));
        Assert.False(EncodingHelper.IsSupportedCodePage(65001));
    }
}
