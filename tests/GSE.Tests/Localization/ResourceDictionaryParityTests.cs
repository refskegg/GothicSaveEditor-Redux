using System.Xml.Linq;
using GSE.Tests.SaveGame;

namespace GSE.Tests.Localization;

public class ResourceDictionaryParityTests
{
    private static readonly string[] Languages = { "English.xaml", "German.xaml", "Russian.xaml", "Polish.xaml" };

    [Fact]
    public void AllResourceDictionaries_HaveExactKeyParity_AndNonEmptyValues()
    {
        var root = SnapshotTests.FindRepoRoot() ?? throw new InvalidOperationException("Repo root not found");
        string resDir = Path.Combine(root, "src", "GSE.Desktop", "Resources");

        XNamespace xNs = "http://schemas.microsoft.com/winfx/2006/xaml";
        var keysByFile = new Dictionary<string, Dictionary<string, string>>();

        foreach (var file in Languages)
        {
            string path = Path.Combine(resDir, file);
            Assert.True(File.Exists(path), $"Missing resource dictionary: {path}");

            var doc = XDocument.Load(path);
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var elem in doc.Root!.Elements())
            {
                var keyAttr = elem.Attribute(xNs + "Key");
                if (keyAttr == null) continue;
                Assert.False(string.IsNullOrWhiteSpace(elem.Value), $"Empty value for key '{keyAttr.Value}' in {file}");
                dict[keyAttr.Value] = elem.Value;
            }
            keysByFile[file] = dict;
        }

        var baseline = keysByFile["English.xaml"].Keys.ToHashSet(StringComparer.Ordinal);
        foreach (var file in Languages.Skip(1))
        {
            var current = keysByFile[file].Keys.ToHashSet(StringComparer.Ordinal);
            var missing = baseline.Except(current).ToList();
            var extra = current.Except(baseline).ToList();

            Assert.True(missing.Count == 0, $"{file} is missing keys: {string.Join(", ", missing)}");
            Assert.True(extra.Count == 0, $"{file} has extra keys: {string.Join(", ", extra)}");
        }
    }
}
