using GSE.Core.Bridge;
using GSE.SaveGame.Models;

namespace GSE.SaveGame.Filtering;

/// <summary>
/// Einmalig beim Laden eines Spielstands berechneter O(1)-Kontext für die
/// DIA_&lt;Stamm&gt;_...-Abgleich-Heuristik im reinen Savegame-Modus.
/// </summary>
public sealed class SaveGameQuestContext
{
    private static readonly HashSet<string> GuildAndModulePrefixes = new(StringComparer.OrdinalIgnoreCase)
    {
        "ADDON", "SLD", "PAL", "MIL", "KDF", "NOV", "BAU", "VLK", "BDT", "PIR",
        "NONE", "STT", "GRD", "GUR", "TPL", "ORG", "EBR", "SFB", "KDW", "STRF",
        "DJG", "PC", "STR", "NON", "VETERAN"
    };

    private static readonly HashSet<string> StemStopwords = new(StringComparer.OrdinalIgnoreCase)
    {
        "HERO", "SELF", "OTHER", "PLAYER", "NONE", "ADDON", "TEST", "INFO", "EXIT",
        "MAIN", "START", "END", "TEMP", "GUILD", "CITY", "CAMP", "BANDIT", "PIRATE",
        "GUARD", "PALADIN", "MAGE", "NOVICE", "MERC", "FARMER", "CITIZEN", "STRANGER",
        "DRAGON", "TROLL", "WOLF", "SHEEP", "TRADE", "TEACH", "TRAIN", "TALK",
        "QUEST", "STORY", "MISSION", "CHAPTER", "KAPITEL", "FIRST", "SECOND", "THIRD",
        "HELP", "NEWS", "WORK", "GOLD", "ITEM"
    };

    private static readonly string[] StemExcludedSuffixes =
    [
        "_GOLD", "_EXP", "_LP", "_DAY", "_HOUR", "_PRICE", "_COST", "_COUNT",
        "_GUILD", "_TEMP", "_TMP", "_ISDEAD", "_TIMER", "_TIMESTAMP",
        "_LASTTIME", "_NEXTTIME", "_TICK", "_TEACH", "_LEARN", "_TRADE",
        "_PICKPOCKET", "_STOLEN", "_DEFEATED"
    ];

    private readonly HashSet<string> _dialogStems;

    private SaveGameQuestContext(HashSet<string> dialogStems)
    {
        _dialogStems = dialogStems;
    }

    public static SaveGameQuestContext Empty { get; } =
        new(new HashSet<string>(StringComparer.OrdinalIgnoreCase));

    public int DialogStemCount => _dialogStems.Count;

    public bool MatchesDialogStem(string variableName)
    {
        if (_dialogStems.Count == 0 || string.IsNullOrWhiteSpace(variableName))
            return false;

        int underscoreIdx = variableName.IndexOf('_');
        if (underscoreIdx < 4)
            return false;

        string prefix = variableName[..underscoreIdx];
        if (!_dialogStems.Contains(prefix))
            return false;

        foreach (string suffix in StemExcludedSuffixes)
        {
            if (variableName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                return false;
        }

        return true;
    }

    public static SaveGameQuestContext BuildFromVariables(IEnumerable<GothicVariable> variables)
    {
        ArgumentNullException.ThrowIfNull(variables);

        var stems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (GothicVariable v in variables)
        {
            if (v.ArrayIndex.HasValue)
                continue;

            string name = v.VariableName;
            if (!name.StartsWith("DIA_", StringComparison.OrdinalIgnoreCase) || name.Length <= 4)
                continue;

            string[] segments = name[4..].Split('_', StringSplitOptions.RemoveEmptyEntries);
            if (TryExtractDialogStem(segments, out string stem))
                stems.Add(stem);
        }

        return stems.Count == 0 ? Empty : new SaveGameQuestContext(stems);
    }

    private static bool TryExtractDialogStem(string[] segments, out string stem)
    {
        stem = string.Empty;
        if (segments.Length < 2)
            return false;

        int idx = 0;
        while (idx < segments.Length - 1)
        {
            string seg = segments[idx];
            if (GuildAndModulePrefixes.Contains(seg) || IsAllDigits(seg))
            {
                idx++;
                continue;
            }
            break;
        }

        if (idx >= segments.Length - 1)
            return false;

        string candidate = segments[idx];
        if (candidate.Length < 4 || IsAllDigits(candidate) || StemStopwords.Contains(candidate))
            return false;

        stem = candidate;
        return true;
    }

    private static bool IsAllDigits(string s)
    {
        if (s.Length == 0)
            return false;

        foreach (char c in s)
        {
            if (!char.IsAsciiDigit(c))
                return false;
        }

        return true;
    }
}

public static class QuestVariableClassifier
{
    private static readonly string[] ExcludedPrefixes =
    [
        "DIA_", "AIV_", "KNOWS_", "PLAYER_TALENT_", "PLAYER_MOBSI_",
        "TEACH_", "LEARN_", "GIL_", "ATR_", "NPC_", "LOG_", "TOPIC_",
        "SVM_", "CRIME_", "PETZ", "MOBSI_", "B_", "C_",
        "ITMW_", "ITRW_", "ITAR_", "ITFO_", "ITPO_", "ITMI_", "ITRU_",
        "ITSC_", "ITWR_", "ITKE_", "ITAT_", "ITPL_", "ITRI_", "ITAM_", "ITBE_",
        "ZUTILS_", "VOB_LOCATOR_", "AUTO_QUICK_LOOT_", "HOTBAR_", "XP_BAR_", "NINJA_"
    ];

    private static readonly string[] ExcludedSuffixes =
    [
        "_ISDEAD", "_TIMER", "_TIMESTAMP", "_LASTTIME", "_NEXTTIME", "_TICK"
    ];

    private static readonly HashSet<string> ExcludedExactNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "aivar",
        "DAY", "HOUR", "MINUTE", "SECOND", "GAMETIME", "PLAYTIME", "CURRENT_DAY", "WLD_TIME",
        "GOLD", "EXP", "LP", "POINTS", "COST", "PRICE", "COUNT", "AMOUNT", "INDEX", "TEMP", "TMP"
    };

    private static readonly HashSet<string> KnownStoryExactNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "KAPITEL", "CHAPTER", "AKT", "ACT", "MAINQUEST", "STORY_PROGRESS"
    };

    private static readonly string[] KnownStoryPrefixes =
    [
        "QUEST_", "Q_", "STORY_", "MISSION_", "TASK_"
    ];

    public static bool IsExcludedFromQuests(GothicVariable variable)
    {
        ArgumentNullException.ThrowIfNull(variable);
        return IsExcludedVariableName(variable.VariableName, variable.ArrayIndex.HasValue);
    }

    public static bool IsExcludedVariableName(string variableName, bool isArrayElement = false)
    {
        if (isArrayElement || string.IsNullOrWhiteSpace(variableName))
            return true;

        if (variableName.StartsWith("MIS_", StringComparison.OrdinalIgnoreCase))
            return false;

        if (ExcludedExactNames.Contains(variableName))
            return true;

        foreach (string prefix in ExcludedPrefixes)
        {
            if (variableName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        foreach (string suffix in ExcludedSuffixes)
        {
            if (variableName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Zweistufige Quest-Klassifikation:
    /// - Sind Daedalus-Skripte geladen (questSymbolProvider?.HasLoadedScripts == true),
    ///   gilt ausschließlich die semantische Skript-Wahrheit (+ MIS_-Sicherheitsnetz).
    /// - Ohne geladene Skripte greift die reine Savegame-Heuristik (MIS_, bekannte
    ///   Story-/Kapitel-Präfixe, sowie optional der sichere DIA_&lt;Stamm&gt;-Abgleich).
    /// </summary>
    public static bool IsQuestVariable(
        GothicVariable variable,
        SaveGameQuestContext? questContext = null,
        IDaedalusQuestSymbolProvider? questSymbolProvider = null)
    {
        ArgumentNullException.ThrowIfNull(variable);

        if (variable.ArrayIndex.HasValue)
            return false;

        if (variable.VariableName.StartsWith("MIS_", StringComparison.OrdinalIgnoreCase))
            return true;

        if (IsExcludedFromQuests(variable))
            return false;

        // Stufe 1: Skript-Modus (semantische Wahrheit aus GSE.Daedalus via Bridge)
        if (questSymbolProvider?.HasLoadedScripts == true)
            return questSymbolProvider.IsQuestVariable(variable.VariableName);

        // Stufe 2: Reiner Savegame-Modus (Heuristik)
        if (KnownStoryExactNames.Contains(variable.VariableName))
            return true;

        foreach (string prefix in KnownStoryPrefixes)
        {
            if (variable.VariableName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return questContext?.MatchesDialogStem(variable.VariableName) == true;
    }
}
