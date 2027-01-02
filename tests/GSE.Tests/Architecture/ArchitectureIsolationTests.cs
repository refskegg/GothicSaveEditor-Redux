using GSE.Core.Bridge;
using GSE.Core.Updates;
using GSE.Core.Vdf;
using GSE.Daedalus.Analysis;
using GSE.Daedalus.Binary;
using GSE.Daedalus.Export;
using GSE.Daedalus.Graph;
using GSE.Daedalus.Parser;
using GSE.Daedalus.Preview;
using GSE.Daedalus.Search;
using GSE.SaveGame.Filtering;
using GSE.SaveGame.Readers;

namespace GSE.Tests.Architecture;

public class ArchitectureIsolationTests
{
    [Fact]
    public void SaveGame_DoesNotReference_Daedalus_Or_Wpf()
    {
        var assemblies = new[]
        {
            typeof(BinSafeReader).Assembly,
            typeof(QuestVariableClassifier).Assembly,
            typeof(SaveGameQuestContext).Assembly
        };

        foreach (var asm in assemblies)
        {
            var refs = asm.GetReferencedAssemblies()
                .Select(a => a.Name)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            Assert.DoesNotContain("GSE.Daedalus", refs);
            Assert.DoesNotContain("PresentationFramework", refs);
            Assert.DoesNotContain("WindowsBase", refs);
            Assert.DoesNotContain("PresentationCore", refs);
        }
    }

    [Fact]
    public void Daedalus_DoesNotReference_SaveGame_Or_Wpf()
    {
        var assemblies = new[]
        {
            typeof(DaedalusParser).Assembly,
            typeof(GothicDatDecompiler).Assembly,
            typeof(DaedalusLiveStateEvaluator).Assembly,
            typeof(DaedalusSearchIndex).Assembly,
            typeof(DaedalusVariableReferenceIndex).Assembly,
            typeof(DaedalusCodePreviewService).Assembly,
            typeof(DaedalusScriptExporter).Assembly,
            typeof(DaedalusQuestVariableDetector).Assembly
        };

        foreach (var asm in assemblies)
        {
            var refs = asm.GetReferencedAssemblies()
                .Select(a => a.Name)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            Assert.DoesNotContain("GSE.SaveGame", refs);
            Assert.DoesNotContain("PresentationFramework", refs);
            Assert.DoesNotContain("WindowsBase", refs);
            Assert.DoesNotContain("PresentationCore", refs);
        }
    }

    [Fact]
    public void Core_DoesNotReference_SaveGame_Daedalus_Or_Wpf()
    {
        var assemblies = new[]
        {
            typeof(IGseEventBus).Assembly,
            typeof(BacktrackVariableRequestEvent).Assembly,
            typeof(GitHubUpdateService).Assembly,
            typeof(VdfScriptExtractor).Assembly,
            typeof(IDaedalusQuestSymbolProvider).Assembly,
            typeof(DaedalusQuestSymbolsChangedEvent).Assembly
        };

        foreach (var asm in assemblies)
        {
            var refs = asm.GetReferencedAssemblies()
                .Select(a => a.Name)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            Assert.DoesNotContain("GSE.SaveGame", refs);
            Assert.DoesNotContain("GSE.Daedalus", refs);
            Assert.DoesNotContain("PresentationFramework", refs);
            Assert.DoesNotContain("WindowsBase", refs);
            Assert.DoesNotContain("PresentationCore", refs);
        }
    }
}
