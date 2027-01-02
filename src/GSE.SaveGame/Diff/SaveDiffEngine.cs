using System.Diagnostics;
using System.Text.RegularExpressions;
using GSE.Core.Bridge;
using GSE.Core.Encoding;
using GSE.Core.ZenGin;
using GSE.SaveGame.Filtering;
using GSE.SaveGame.Models;
using GSE.SaveGame.Readers;
using NLog;

namespace GSE.SaveGame.Diff;

public sealed class SaveDiffEngine : ISaveDiffEngine
{
    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(100);
    private readonly IDaedalusQuestSymbolProvider? _questSymbolProvider;

    public SaveDiffEngine(IDaedalusQuestSymbolProvider? questSymbolProvider = null)
    {
        _questSymbolProvider = questSymbolProvider;
    }

    public Task<SaveDiffResult> CompareAsync(
        Primitives.SaveGame saveA,
        Primitives.SaveGame saveB,
        DiffNoiseFilterConfig? config = null,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(saveA);
        ArgumentNullException.ThrowIfNull(saveB);

        return Task.Run(() => CompareCore(saveA, saveB, config ?? new DiffNoiseFilterConfig(), progress, ct), ct);
    }

    public async Task<SaveDiffResult> CompareFilesAsync(
        string pathA,
        string pathB,
        int codePage = 1252,
        DiffNoiseFilterConfig? config = null,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(pathA);
        ArgumentException.ThrowIfNullOrEmpty(pathB);

        var encoding = EncodingHelper.GetEncoding(codePage);
        double progA = 0;
        double progB = 0;
        object progLock = new();

        void ReportLoadProgress()
        {
            if (progress is null) return;
            lock (progLock)
            {
                progress.Report((progA + progB) * 0.30);
            }
        }

        var taskA = Task.Run(() => BinSafeReader.ReadSaveGame(
            pathA,
            encoding,
            new Progress<double>(p => { progA = p; ReportLoadProgress(); }),
            ct), ct);

        var taskB = Task.Run(() => BinSafeReader.ReadSaveGame(
            pathB,
            encoding,
            new Progress<double>(p => { progB = p; ReportLoadProgress(); }),
            ct), ct);

        var saves = await Task.WhenAll(taskA, taskB).ConfigureAwait(false);
        var diffProgress = progress is null
            ? null
            : new Progress<double>(p => progress.Report(0.60 + p * 0.40));

        return await CompareAsync(saves[0], saves[1], config, diffProgress, ct).ConfigureAwait(false);
    }

    public bool ValidateRegexPattern(string pattern, out string? errorMessage)
    {
        if (string.IsNullOrWhiteSpace(pattern))
        {
            errorMessage = "Pattern cannot be empty.";
            return false;
        }

        try
        {
            _ = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout);
            errorMessage = null;
            return true;
        }
        catch (ArgumentException ex)
        {
            errorMessage = ex.Message;
            return false;
        }
    }

    private SaveDiffResult CompareCore(
        Primitives.SaveGame saveA,
        Primitives.SaveGame saveB,
        DiffNoiseFilterConfig config,
        IProgress<double>? progress,
        CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        ct.ThrowIfCancellationRequested();

        var compiledNoise = CompileNoiseRegexes(config);
        SaveGameQuestContext questContext = _questSymbolProvider?.HasLoadedScripts == true
            ? SaveGameQuestContext.Empty
            : SaveGameQuestContext.BuildFromVariables(saveA.VariablesList.Concat(saveB.VariablesList));
        var indexA = BuildIndex(saveA.VariablesList, out var arrayCountsA, ct);
        var indexB = BuildIndex(saveB.VariablesList, out var arrayCountsB, ct);

        progress?.Report(0.25);

        int totalRawDifferences = 0;
        int filteredNoiseCount = 0;
        int modifiedCount = 0;
        int addedCount = 0;
        int removedCount = 0;

        var entries = new List<SaveDiffEntry>();

        // 1. Check variables in B (Modified or Added)
        int totalB = indexB.Count;
        int processed = 0;
        foreach (var kvp in indexB)
        {
            if ((processed++ & 2047) == 0)
            {
                ct.ThrowIfCancellationRequested();
                progress?.Report(0.25 + 0.45 * processed / Math.Max(1, totalB));
            }

            var varB = kvp.Value;
            if (indexA.TryGetValue(kvp.Key, out var varA))
            {
                if (varA.Value == varB.Value)
                    continue;

                totalRawDifferences++;
                if (IsNoise(varB.FullName, compiledNoise))
                {
                    filteredNoiseCount++;
                    continue;
                }

                modifiedCount++;
                entries.Add(new SaveDiffEntry(
                    FullName: varB.FullName,
                    VariableName: varB.VariableName,
                    ArrayIndex: varB.ArrayIndex,
                    Kind: DiffChangeKind.Modified,
                    Category: ClassifyVariable(varB, questContext, _questSymbolProvider),
                    ValueA: varA.Value,
                    ValueB: varB.Value,
                    Delta: (long)varB.Value - varA.Value,
                    PositionInA: varA.Position,
                    PositionInB: varB.Position));
            }
            else if (config.IncludeAddedAndRemoved)
            {
                totalRawDifferences++;
                if (IsNoise(varB.FullName, compiledNoise))
                {
                    filteredNoiseCount++;
                    continue;
                }

                addedCount++;
                entries.Add(new SaveDiffEntry(
                    FullName: varB.FullName,
                    VariableName: varB.VariableName,
                    ArrayIndex: varB.ArrayIndex,
                    Kind: DiffChangeKind.Added,
                    Category: ClassifyVariable(varB, questContext, _questSymbolProvider),
                    ValueA: null,
                    ValueB: varB.Value,
                    Delta: null,
                    PositionInA: null,
                    PositionInB: varB.Position));
            }
        }

        // 2. Check variables only in A (Removed)
        if (config.IncludeAddedAndRemoved)
        {
            foreach (var kvp in indexA)
            {
                if (indexB.ContainsKey(kvp.Key))
                    continue;

                var varA = kvp.Value;
                totalRawDifferences++;
                if (IsNoise(varA.FullName, compiledNoise))
                {
                    filteredNoiseCount++;
                    continue;
                }

                removedCount++;
                entries.Add(new SaveDiffEntry(
                    FullName: varA.FullName,
                    VariableName: varA.VariableName,
                    ArrayIndex: varA.ArrayIndex,
                    Kind: DiffChangeKind.Removed,
                    Category: ClassifyVariable(varA, questContext, _questSymbolProvider),
                    ValueA: varA.Value,
                    ValueB: null,
                    Delta: null,
                    PositionInA: varA.Position,
                    PositionInB: null));
            }
        }

        ct.ThrowIfCancellationRequested();
        progress?.Report(0.80);

        entries.Sort(static (a, b) => NaturalStringComparer.Compare(a.FullName.AsSpan(), b.FullName.AsSpan(), ignoreCase: true));

        var arrayGroups = BuildArrayGroups(entries, arrayCountsA, arrayCountsB);

        sw.Stop();
        progress?.Report(1.0);

        return new SaveDiffResult(
            PathA: saveA.FilePath,
            PathB: saveB.FilePath,
            TotalVariablesA: saveA.VariablesList.Count,
            TotalVariablesB: saveB.VariablesList.Count,
            TotalRawDifferences: totalRawDifferences,
            FilteredNoiseCount: filteredNoiseCount,
            ModifiedCount: modifiedCount,
            AddedCount: addedCount,
            RemovedCount: removedCount,
            Entries: entries,
            ArrayGroups: arrayGroups,
            Elapsed: sw.Elapsed);
    }

    private static Dictionary<string, GothicVariable> BuildIndex(
        IReadOnlyList<GothicVariable> variables,
        out Dictionary<string, int> arrayCounts,
        CancellationToken ct)
    {
        var dict = new Dictionary<string, GothicVariable>(variables.Count, StringComparer.OrdinalIgnoreCase);
        arrayCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < variables.Count; i++)
        {
            if ((i & 4095) == 0)
                ct.ThrowIfCancellationRequested();

            var v = variables[i];
            dict.TryAdd(v.FullName, v);

            if (v.ArrayIndex.HasValue)
            {
                arrayCounts.TryGetValue(v.VariableName, out int count);
                arrayCounts[v.VariableName] = count + 1;
            }
        }

        return dict;
    }

    private static List<SaveDiffArrayGroup> BuildArrayGroups(
        List<SaveDiffEntry> sortedEntries,
        Dictionary<string, int> arrayCountsA,
        Dictionary<string, int> arrayCountsB)
    {
        var byVarName = new Dictionary<string, List<SaveDiffEntry>>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in sortedEntries)
        {
            if (!entry.IsArrayElement)
                continue;

            if (!byVarName.TryGetValue(entry.VariableName, out var list))
            {
                list = new List<SaveDiffEntry>();
                byVarName[entry.VariableName] = list;
            }
            list.Add(entry);
        }

        var groups = new List<SaveDiffArrayGroup>(byVarName.Count);
        foreach (var kvp in byVarName)
        {
            arrayCountsA.TryGetValue(kvp.Key, out int totalA);
            arrayCountsB.TryGetValue(kvp.Key, out int totalB);
            groups.Add(new SaveDiffArrayGroup(
                VariableName: kvp.Key,
                Category: kvp.Value[0].Category,
                TotalElementsA: totalA,
                TotalElementsB: totalB,
                ChangedElements: kvp.Value));
        }

        groups.Sort(static (a, b) => NaturalStringComparer.Compare(a.VariableName.AsSpan(), b.VariableName.AsSpan(), ignoreCase: true));
        return groups;
    }

    private static List<Regex> CompileNoiseRegexes(DiffNoiseFilterConfig config)
    {
        var list = new List<Regex>();

        if (config.EnableDefaultNoiseFilters)
        {
            foreach (var pattern in DiffNoiseFilterConfig.DefaultNoiseRegexPatterns)
            {
                list.Add(new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant, RegexTimeout));
            }
        }

        foreach (var pattern in config.CustomIgnoreRegexPatterns)
        {
            if (string.IsNullOrWhiteSpace(pattern))
                continue;

            try
            {
                list.Add(new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant, RegexTimeout));
            }
            catch (ArgumentException ex)
            {
                Logger.Warn(ex, "Ignoring invalid custom diff noise regex pattern: {0}", pattern);
            }
        }

        return list;
    }

    private static bool IsNoise(string fullName, List<Regex> compiledNoise)
    {
        for (int i = 0; i < compiledNoise.Count; i++)
        {
            try
            {
                if (compiledNoise[i].IsMatch(fullName))
                    return true;
            }
            catch (RegexMatchTimeoutException ex)
            {
                Logger.Warn(ex, "Noise regex timed out on variable '{0}'.", fullName);
            }
        }
        return false;
    }

    public static DiffVariableCategory ClassifyVariable(
        GothicVariable variable,
        SaveGameQuestContext? questContext = null,
        IDaedalusQuestSymbolProvider? questSymbolProvider = null)
    {
        if (QuestVariableClassifier.IsQuestVariable(variable, questContext, questSymbolProvider))
            return DiffVariableCategory.Quest;

        if (variable.VariableName.StartsWith("DIA_", StringComparison.OrdinalIgnoreCase))
            return DiffVariableCategory.Dialog;

        if (variable.VariableName.Contains("_ISDEAD", StringComparison.OrdinalIgnoreCase))
            return DiffVariableCategory.DefeatedEnemy;

        if (variable.ArrayIndex.HasValue ||
            variable.VariableName.StartsWith("AIV_", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(variable.VariableName, "aivar", StringComparison.OrdinalIgnoreCase))
            return DiffVariableCategory.AiVar;

        return DiffVariableCategory.Other;
    }
}
