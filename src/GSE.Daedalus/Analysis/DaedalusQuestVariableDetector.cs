using GSE.Daedalus.Ast;

namespace GSE.Daedalus.Analysis;

/// <summary>
/// Semantische Quest- &amp; Story-Variablen-Erkennung für Daedalus-Skripte (ohne MIS_-Zwang).
/// Kombiniert explizite MIS_-Präfixe, bekannte Story-/Kapitel-Namen, Tagebuch-Kopplung
/// und Dialog-Zustandsautomaten unter strikter Vermeidung von False Positives.
/// </summary>
public sealed class DaedalusQuestVariableDetector : IDaedalusQuestVariableDetector
{
    private const int MaxChoiceTraversalDepth = 4;

    private static readonly string[] ExcludedPrefixes =
    [
        "DIA_", "AIV_", "KNOWS_", "PLAYER_TALENT_", "PLAYER_MOBSI_",
        "TEACH_", "LEARN_", "GIL_", "ATR_", "NPC_", "LOG_", "TOPIC_",
        "SVM_", "CRIME_", "PETZ", "MOBSI_",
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
        "self", "other", "victim", "hero", "item", "aivar",
        "TRUE", "FALSE", "NULL",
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

    private static readonly HashSet<string> LogCallNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Log_CreateTopic", "Log_SetTopicStatus", "B_LogEntry", "Log_AddEntry"
    };

    public IReadOnlyDictionary<string, DaedalusDetectedQuestVariable> Detect(
        DaedalusParseResult parseResult,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(parseResult);
        ct.ThrowIfCancellationRequested();

        var detected = new Dictionary<string, (DaedalusQuestDetectionReason Reasons, string? TopicKey)>(
            StringComparer.OrdinalIgnoreCase);

        void AddReason(string varName, DaedalusQuestDetectionReason reason, string? topicKey = null)
        {
            if (detected.TryGetValue(varName, out var existing))
            {
                detected[varName] = (
                    existing.Reasons | reason,
                    existing.TopicKey ?? topicKey);
            }
            else
            {
                detected[varName] = (reason, topicKey);
            }
        }

        // Regel 1 (MisPrefix) & Regel 2 (KnownStoryPrefix)
        foreach (DaedalusVariableDecl v in parseResult.Variables.Values)
        {
            ct.ThrowIfCancellationRequested();

            if (v.Name.StartsWith("MIS_", StringComparison.OrdinalIgnoreCase))
            {
                AddReason(v.Name, DaedalusQuestDetectionReason.MisPrefix);
                continue;
            }

            if (IsEligibleGlobalIntVariable(v.Name, parseResult) && IsKnownStoryName(v.Name))
            {
                AddReason(v.Name, DaedalusQuestDetectionReason.KnownStoryPrefix);
            }
        }

        // Regel 3 (LogTopicCoupling): Gelesen/Geschrieben in Funktion mit Tagebuch-Aufruf
        foreach (DaedalusFunctionDecl fn in parseResult.Functions.Values)
        {
            ct.ThrowIfCancellationRequested();

            string? linkedTopicKey = null;
            bool hasLogCall = false;
            foreach (DaedalusFunctionCall call in fn.Calls)
            {
                if (!LogCallNames.Contains(call.FunctionName))
                    continue;

                hasLogCall = true;
                if (linkedTopicKey is null && call.Arguments.Count > 0 && !string.IsNullOrWhiteSpace(call.Arguments[0]))
                    linkedTopicKey = call.Arguments[0];
            }

            if (!hasLogCall)
                continue;

            foreach (DaedalusVariableWrite w in fn.Writes)
            {
                if (IsEligibleGlobalIntVariable(w.VariableName, parseResult))
                    AddReason(w.VariableName, DaedalusQuestDetectionReason.LogTopicCoupling, linkedTopicKey);
            }

            foreach (DaedalusVariableRead r in fn.Reads)
            {
                if (IsEligibleGlobalIntVariable(r.VariableName, parseResult))
                    AddReason(r.VariableName, DaedalusQuestDetectionReason.LogTopicCoupling, linkedTopicKey);
            }
        }

        // Regel 4 (DialogStateCoupling): In C_INFO.Condition gelesen UND in Information/Choice geschrieben
        var conditionReadVars = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var infoWrittenVars = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var visitedInfoFuncs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (DaedalusDialogInfo dlg in parseResult.Dialogs.Values)
        {
            ct.ThrowIfCancellationRequested();

            if (!string.IsNullOrWhiteSpace(dlg.ConditionFuncName) &&
                parseResult.Functions.TryGetValue(dlg.ConditionFuncName, out DaedalusFunctionDecl? condFn))
            {
                foreach (DaedalusVariableRead r in condFn.Reads)
                {
                    if (IsEligibleGlobalIntVariable(r.VariableName, parseResult))
                        conditionReadVars.Add(r.VariableName);
                }
            }

            if (!string.IsNullOrWhiteSpace(dlg.InformationFuncName))
            {
                CollectWrittenVariablesRecursive(
                    dlg.InformationFuncName,
                    parseResult,
                    infoWrittenVars,
                    visitedInfoFuncs,
                    depth: 0,
                    ct);
            }
        }

        foreach (string varName in conditionReadVars)
        {
            ct.ThrowIfCancellationRequested();
            if (infoWrittenVars.Contains(varName))
                AddReason(varName, DaedalusQuestDetectionReason.DialogStateCoupling);
        }

        var result = new Dictionary<string, DaedalusDetectedQuestVariable>(
            detected.Count,
            StringComparer.OrdinalIgnoreCase);

        foreach (var kvp in detected)
        {
            result[kvp.Key] = new DaedalusDetectedQuestVariable(
                kvp.Key,
                kvp.Value.Reasons,
                kvp.Value.TopicKey);
        }

        return result;
    }

    private static void CollectWrittenVariablesRecursive(
        string funcName,
        DaedalusParseResult parseResult,
        HashSet<string> writtenVars,
        HashSet<string> visited,
        int depth,
        CancellationToken ct)
    {
        if (depth > MaxChoiceTraversalDepth || !visited.Add(funcName))
            return;

        if (!parseResult.Functions.TryGetValue(funcName, out DaedalusFunctionDecl? fn))
            return;

        ct.ThrowIfCancellationRequested();

        foreach (DaedalusVariableWrite w in fn.Writes)
        {
            if (IsEligibleGlobalIntVariable(w.VariableName, parseResult))
                writtenVars.Add(w.VariableName);
        }

        foreach (DaedalusFunctionCall call in fn.Calls)
        {
            if (call.FunctionName.Equals("Info_AddChoice", StringComparison.OrdinalIgnoreCase) &&
                call.Arguments.Count >= 3 &&
                !string.IsNullOrWhiteSpace(call.Arguments[2]))
            {
                CollectWrittenVariablesRecursive(
                    call.Arguments[2],
                    parseResult,
                    writtenVars,
                    visited,
                    depth + 1,
                    ct);
            }
        }
    }

    private static bool IsEligibleGlobalIntVariable(string name, DaedalusParseResult parseResult)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length < 3)
            return false;

        if (!parseResult.Variables.TryGetValue(name, out DaedalusVariableDecl? decl))
            return false;

        if (!decl.ValueType.Equals("int", StringComparison.OrdinalIgnoreCase))
            return false;

        if (decl.ArraySize is > 1)
            return false;

        if (parseResult.Constants.ContainsKey(name) ||
            parseResult.Dialogs.ContainsKey(name) ||
            parseResult.Npcs.ContainsKey(name) ||
            parseResult.Items.ContainsKey(name) ||
            parseResult.Functions.ContainsKey(name))
        {
            return false;
        }

        return !IsExcludedByNamingRules(name);
    }

    private static bool IsExcludedByNamingRules(string name)
    {
        if (ExcludedExactNames.Contains(name))
            return true;

        foreach (string prefix in ExcludedPrefixes)
        {
            if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        foreach (string suffix in ExcludedSuffixes)
        {
            if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static bool IsKnownStoryName(string name)
    {
        if (KnownStoryExactNames.Contains(name))
            return true;

        foreach (string prefix in KnownStoryPrefixes)
        {
            if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}
