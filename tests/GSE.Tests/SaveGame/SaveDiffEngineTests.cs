using GSE.SaveGame.Diff;
using GSE.SaveGame.Models;

namespace GSE.Tests.SaveGame;

public class SaveDiffEngineTests
{
    [Fact]
    public async Task CompareAsync_DetectsModifiedAddedRemoved_AndHandlesDeltaOverflow()
    {
        var saveA = new GSE.SaveGame.Primitives.SaveGame("A.sav", new List<GothicVariable>
        {
            new("MIS_ARREST", 10, 1),
            new("DIA_XARDAS_HELLO", 20, 0),
            new("ONLY_IN_A", 30, 5),
            new("OVERFLOW_VAR", 40, int.MinValue),
            new("aivar", 50, 0, 0),
            new("aivar", 54, 1, 10)
        });

        var saveB = new GSE.SaveGame.Primitives.SaveGame("B.sav", new List<GothicVariable>
        {
            new("MIS_ARREST", 10, 2),
            new("DIA_XARDAS_HELLO", 20, 0), // unchanged
            new("ONLY_IN_B", 30, 9),
            new("OVERFLOW_VAR", 40, int.MaxValue),
            new("aivar", 50, 3, 0),
            new("aivar", 54, 1, 10) // unchanged
        });

        var engine = new SaveDiffEngine();
        var result = await engine.CompareAsync(saveA, saveB);

        Assert.Equal(3, result.ModifiedCount); // MIS_ARREST, OVERFLOW_VAR, aivar[0]
        Assert.Equal(1, result.AddedCount);
        Assert.Equal(1, result.RemovedCount);
        Assert.Equal(5, result.Entries.Count);

        var overflow = result.Entries.Single(e => e.FullName == "OVERFLOW_VAR");
        Assert.Equal((long)int.MaxValue - int.MinValue, overflow.Delta);

        Assert.Single(result.ArrayGroups);
        Assert.Equal("aivar", result.ArrayGroups[0].VariableName);
        Assert.Single(result.ArrayGroups[0].ChangedElements);
    }

    [Fact]
    public async Task CompareAsync_FiltersDefaultAndCustomNoise_AndIgnoresInvalidRegex()
    {
        var saveA = new GSE.SaveGame.Primitives.SaveGame("A.sav", new List<GothicVariable>
        {
            new("DAY", 10, 1),
            new("ZUTILS_TEST", 20, 1),
            new("CUSTOM_SKIP_1", 30, 1),
            new("MIS_REAL_QUEST", 40, 1)
        });

        var saveB = new GSE.SaveGame.Primitives.SaveGame("B.sav", new List<GothicVariable>
        {
            new("DAY", 10, 2),
            new("ZUTILS_TEST", 20, 2),
            new("CUSTOM_SKIP_1", 30, 2),
            new("MIS_REAL_QUEST", 40, 2)
        });

        var engine = new SaveDiffEngine();
        Assert.False(engine.ValidateRegexPattern("[unclosed", out _));
        Assert.True(engine.ValidateRegexPattern(@"^CUSTOM_SKIP_", out _));

        var config = new DiffNoiseFilterConfig
        {
            EnableDefaultNoiseFilters = true,
            CustomIgnoreRegexPatterns = new[] { @"^CUSTOM_SKIP_", "[unclosed" }
        };

        var result = await engine.CompareAsync(saveA, saveB, config);
        Assert.Equal(4, result.TotalRawDifferences);
        Assert.Equal(3, result.FilteredNoiseCount);
        Assert.Single(result.Entries);
        Assert.Equal("MIS_REAL_QUEST", result.Entries[0].FullName);
    }

    [Fact]
    public async Task CompareAsync_Performance_50kVariables_Under1000ms()
    {
        var varsA = new List<GothicVariable>(50000);
        var varsB = new List<GothicVariable>(50000);
        for (int i = 0; i < 50000; i++)
        {
            varsA.Add(new GothicVariable($"VAR_{i}", i * 4, i));
            varsB.Add(new GothicVariable($"VAR_{i}", i * 4, (i % 100 == 0) ? i + 1 : i));
        }

        var saveA = new GSE.SaveGame.Primitives.SaveGame("A.sav", varsA);
        var saveB = new GSE.SaveGame.Primitives.SaveGame("B.sav", varsB);

        var engine = new SaveDiffEngine();
        var result = await engine.CompareAsync(saveA, saveB);

        Assert.Equal(500, result.ModifiedCount);
        Assert.True(result.Elapsed.TotalMilliseconds < 1000, $"Diff took {result.Elapsed.TotalMilliseconds} ms");
    }
}
