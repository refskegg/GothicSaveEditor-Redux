using System.Globalization;
using System.Text;
using GSE.Core.Bridge;
using GSE.Daedalus.Ast;
using GSE.Daedalus.Binary;
using GSE.Daedalus.Graph;
using GSE.Daedalus.Lexer;

namespace GSE.Daedalus.Preview;

public sealed class DaedalusCodePreviewService : IDaedalusCodePreviewService
{
    private const int MaxChoiceDepth = 3;

    private static readonly HashSet<string> Keywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "func", "var", "const", "int", "float", "string", "void",
        "if", "else", "return", "instance", "prototype", "class",
        "TRUE", "FALSE", "NULL", "self", "other", "victim", "hero", "item"
    };

    private readonly DaedalusDecompiledCodeBuilder _codeBuilder = new();
    private readonly DaedalusLexer _lexer = new();

    public DaedalusNodeCodePreview BuildPreview(
        DaedalusParseResult parseResult,
        DaedalusGraphNode node,
        ISaveVariableStateProvider? saveState = null,
        IReadOnlySet<string>? knownQuestVariables = null)
    {
        ArgumentNullException.ThrowIfNull(parseResult);
        ArgumentNullException.ThrowIfNull(node);

        var sections = new List<DaedalusCodePreviewSection>();
        string headerTitle = node.Label;
        string sourceOrigin = node.Location is not null
            ? $"{Path.GetFileName(node.Location.FilePath)}:{node.Location.Line}"
            : Path.GetFileName(parseResult.RootDirectory);

        var topicTitleToKey = BuildTopicTitleMap(parseResult);

        switch (node.Kind)
        {
            case DaedalusNodeKind.Dialog:
                BuildDialogSections(parseResult, node, topicTitleToKey, saveState, knownQuestVariables, sections, ref headerTitle);
                break;

            case DaedalusNodeKind.Quest:
            case DaedalusNodeKind.Variable:
                BuildVariableSections(parseResult, node, saveState, knownQuestVariables, sections);
                break;

            case DaedalusNodeKind.Npc:
                BuildNpcSections(parseResult, node, topicTitleToKey, saveState, knownQuestVariables, sections, ref headerTitle);
                break;

            case DaedalusNodeKind.Item:
                BuildItemSections(parseResult, node, topicTitleToKey, saveState, knownQuestVariables, sections, ref headerTitle);
                break;

            case DaedalusNodeKind.LogTopic:
                BuildLogTopicSections(parseResult, node, saveState, knownQuestVariables, sections, ref headerTitle);
                break;
        }

        IReadOnlyList<DaedalusLiveVariableAnnotation> allVars = MergeAllVariables(sections);
        return new DaedalusNodeCodePreview(node.Id, headerTitle, sourceOrigin, sections, allVars);
    }

    public DaedalusNodeCodePreview BuildFunctionPreview(
        DaedalusParseResult parseResult,
        string functionName,
        ISaveVariableStateProvider? saveState = null,
        IReadOnlySet<string>? knownQuestVariables = null)
    {
        ArgumentNullException.ThrowIfNull(parseResult);
        ArgumentException.ThrowIfNullOrWhiteSpace(functionName);

        var sections = new List<DaedalusCodePreviewSection>();
        string sourceOrigin = Path.GetFileName(parseResult.RootDirectory);

        if (parseResult.Functions.TryGetValue(functionName, out DaedalusFunctionDecl? fn))
        {
            sourceOrigin = $"{Path.GetFileName(fn.Location.FilePath)}:{fn.Location.Line}";
            string code = FormatFunctionDecl(fn);
            sections.Add(CreateSection($"func {fn.Name}", fn.Name, code, fn.Location, parseResult, saveState, knownQuestVariables));
        }

        IReadOnlyList<DaedalusLiveVariableAnnotation> allVars = MergeAllVariables(sections);
        return new DaedalusNodeCodePreview($"func:{functionName}", functionName, sourceOrigin, sections, allVars);
    }

    private void BuildDialogSections(
        DaedalusParseResult parseResult,
        DaedalusGraphNode node,
        IReadOnlyDictionary<string, string> topicTitleToKey,
        ISaveVariableStateProvider? saveState,
        IReadOnlySet<string>? knownQuestVariables,
        List<DaedalusCodePreviewSection> sections,
        ref string headerTitle)
    {
        string dlgName = StripNodePrefix(node.Id, "dialog:")
                         ?? node.Metadata.GetValueOrDefault("Instance")
                         ?? node.Label;

        if (!parseResult.Dialogs.TryGetValue(dlgName, out DaedalusDialogInfo? dlg))
            return;

        headerTitle = dlg.InstanceName;

        // 1. instance DIA_... (C_INFO)
        string instCode = TryFormatBinaryInstance(parseResult, dlg.InstanceName, topicTitleToKey)
                          ?? ReconstructDialogInstance(dlg);
        sections.Add(CreateSection(
            $"instance {dlg.InstanceName}",
            dlg.InstanceName,
            instCode,
            dlg.Location,
            parseResult,
            saveState,
            knownQuestVariables));

        // 2. Condition
        if (!string.IsNullOrWhiteSpace(dlg.ConditionFuncName) &&
            parseResult.Functions.TryGetValue(dlg.ConditionFuncName, out DaedalusFunctionDecl? condFn))
        {
            sections.Add(CreateSection(
                $"Condition: {condFn.Name}",
                condFn.Name,
                FormatFunctionDecl(condFn),
                condFn.Location,
                parseResult,
                saveState,
                knownQuestVariables));
        }

        // 3. Information + transitive Info_AddChoice
        if (!string.IsNullOrWhiteSpace(dlg.InformationFuncName) &&
            parseResult.Functions.TryGetValue(dlg.InformationFuncName, out DaedalusFunctionDecl? infoFn))
        {
            sections.Add(CreateSection(
                $"Information: {infoFn.Name}",
                infoFn.Name,
                FormatFunctionDecl(infoFn),
                infoFn.Location,
                parseResult,
                saveState,
                knownQuestVariables));

            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { infoFn.Name };
            AppendChoiceSections(parseResult, infoFn, visited, 0, saveState, knownQuestVariables, sections);
        }
    }

    private void AppendChoiceSections(
        DaedalusParseResult parseResult,
        DaedalusFunctionDecl parentFn,
        HashSet<string> visited,
        int depth,
        ISaveVariableStateProvider? saveState,
        IReadOnlySet<string>? knownQuestVariables,
        List<DaedalusCodePreviewSection> sections)
    {
        if (depth >= MaxChoiceDepth)
            return;

        foreach (DaedalusFunctionCall call in parentFn.Calls)
        {
            if (call.FunctionName.Equals("Info_AddChoice", StringComparison.OrdinalIgnoreCase) &&
                call.Arguments.Count >= 3)
            {
                string choiceName = call.Arguments[2].Trim();
                if (visited.Add(choiceName) &&
                    parseResult.Functions.TryGetValue(choiceName, out DaedalusFunctionDecl? choiceFn))
                {
                    sections.Add(CreateSection(
                        $"Choice: {choiceFn.Name}",
                        choiceFn.Name,
                        FormatFunctionDecl(choiceFn),
                        choiceFn.Location,
                        parseResult,
                        saveState,
                        knownQuestVariables));

                    AppendChoiceSections(parseResult, choiceFn, visited, depth + 1, saveState, knownQuestVariables, sections);
                }
            }
        }
    }

    private void BuildVariableSections(
        DaedalusParseResult parseResult,
        DaedalusGraphNode node,
        ISaveVariableStateProvider? saveState,
        IReadOnlySet<string>? knownQuestVariables,
        List<DaedalusCodePreviewSection> sections)
    {
        string varName = node.LinkedSaveVariableName ?? node.Label;

        // 1. Declaration
        if (parseResult.Variables.TryGetValue(varName, out DaedalusVariableDecl? varDecl))
        {
            string arr = varDecl.ArraySize is > 1 ? $"[{varDecl.ArraySize.Value}]" : string.Empty;
            string declCode = $"var {varDecl.ValueType} {varDecl.Name}{arr};";
            sections.Add(CreateSection($"var {varDecl.Name}", varDecl.Name, declCode, varDecl.Location, parseResult, saveState, knownQuestVariables));
        }
        else
        {
            string declCode = $"var int {varName};";
            sections.Add(CreateSection($"var {varName}", varName, declCode, node.Location, parseResult, saveState, knownQuestVariables));
        }

        // 2. Up to 5 referencing functions
        var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (DaedalusFunctionDecl fn in parseResult.Functions.Values)
        {
            if (added.Count >= 5)
                break;

            bool references = fn.Writes.Any(w => w.VariableName.Equals(varName, StringComparison.OrdinalIgnoreCase)) ||
                              fn.Reads.Any(r => r.VariableName.Equals(varName, StringComparison.OrdinalIgnoreCase));
            if (!references)
                continue;

            if (added.Add(fn.Name))
            {
                sections.Add(CreateSection(
                    $"func {fn.Name}",
                    fn.Name,
                    FormatFunctionDecl(fn),
                    fn.Location,
                    parseResult,
                    saveState,
                    knownQuestVariables));
            }
        }
    }

    private void BuildNpcSections(
        DaedalusParseResult parseResult,
        DaedalusGraphNode node,
        IReadOnlyDictionary<string, string> topicTitleToKey,
        ISaveVariableStateProvider? saveState,
        IReadOnlySet<string>? knownQuestVariables,
        List<DaedalusCodePreviewSection> sections,
        ref string headerTitle)
    {
        string npcKey = StripNodePrefix(node.Id, "npc:") ?? node.Metadata.GetValueOrDefault("Instance") ?? node.Label;
        if (!parseResult.Npcs.TryGetValue(npcKey, out DaedalusNpcInfo? npc))
            return;

        headerTitle = string.IsNullOrWhiteSpace(npc.DisplayName)
            ? npc.InstanceName
            : $"{npc.DisplayName} ({npc.InstanceName})";

        string code = TryFormatBinaryInstance(parseResult, npc.InstanceName, topicTitleToKey)
                      ?? ReconstructNpcInstance(npc);

        sections.Add(CreateSection($"instance {npc.InstanceName}", npc.InstanceName, code, npc.Location, parseResult, saveState, knownQuestVariables));
    }

    private void BuildItemSections(
        DaedalusParseResult parseResult,
        DaedalusGraphNode node,
        IReadOnlyDictionary<string, string> topicTitleToKey,
        ISaveVariableStateProvider? saveState,
        IReadOnlySet<string>? knownQuestVariables,
        List<DaedalusCodePreviewSection> sections,
        ref string headerTitle)
    {
        string itemKey = StripNodePrefix(node.Id, "item:") ?? node.Metadata.GetValueOrDefault("Instance") ?? node.Label;
        if (!parseResult.Items.TryGetValue(itemKey, out DaedalusItemInfo? item))
            return;

        headerTitle = string.IsNullOrWhiteSpace(item.DisplayName)
            ? item.InstanceName
            : $"{item.DisplayName} ({item.InstanceName})";

        string code = TryFormatBinaryInstance(parseResult, item.InstanceName, topicTitleToKey)
                      ?? ReconstructItemInstance(item);

        sections.Add(CreateSection($"instance {item.InstanceName}", item.InstanceName, code, item.Location, parseResult, saveState, knownQuestVariables));
    }

    private void BuildLogTopicSections(
        DaedalusParseResult parseResult,
        DaedalusGraphNode node,
        ISaveVariableStateProvider? saveState,
        IReadOnlySet<string>? knownQuestVariables,
        List<DaedalusCodePreviewSection> sections,
        ref string headerTitle)
    {
        string? topicKey = node.Metadata.GetValueOrDefault("TopicKey");
        DaedalusLogTopic? topic = null;
        if (topicKey is not null)
            parseResult.LogTopics.TryGetValue(topicKey, out topic);
        topic ??= parseResult.LogTopics.Values.FirstOrDefault(t => t.DisplayTitle.Equals(node.Label, StringComparison.OrdinalIgnoreCase));
        if (topic is null)
            return;

        headerTitle = $"{topic.DisplayTitle} ({topic.TopicKey})";

        var sb = new StringBuilder();
        sb.AppendLine($"const string {topic.TopicKey} = \"{DaedalusDecompiledCodeBuilder.EscapeDaedalusString(topic.DisplayTitle)}\";");
        if (!string.IsNullOrWhiteSpace(topic.LogCategory))
            sb.AppendLine($"// Category: {topic.LogCategory}");

        if (topic.Entries.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("// Journal Entries:");
            foreach (DaedalusLogEntry entry in topic.Entries)
            {
                sb.AppendLine($"// [{entry.SourceFunctionName}] {entry.Text}");
            }
        }

        sections.Add(CreateSection(topic.TopicKey, topic.TopicKey, sb.ToString().TrimEnd(), topic.Location, parseResult, saveState, knownQuestVariables));
    }

    private string? TryFormatBinaryInstance(
        DaedalusParseResult parseResult,
        string symbolName,
        IReadOnlyDictionary<string, string> topicTitleToKey)
    {
        if (parseResult.BinaryScript is null)
            return null;

        DaedalusBinarySymbol? sym = parseResult.BinaryScript.Symbols.FirstOrDefault(s =>
            s.Type == DaedalusSymbolType.Instance &&
            s.Name.Equals(symbolName, StringComparison.OrdinalIgnoreCase));

        if (sym is null)
            return null;

        return _codeBuilder.FormatInstance(parseResult.BinaryScript, sym, topicTitleToKey, parseResult.OutputUnitTexts);
    }

    private static string FormatFunctionDecl(DaedalusFunctionDecl fn)
    {
        string body = fn.BodySnippet?.TrimEnd() ?? string.Empty;
        if (body.StartsWith('{'))
            return $"func {fn.ReturnType} {fn.Name}()\r\n{body}";
        if (!body.StartsWith("func ", StringComparison.OrdinalIgnoreCase))
            return $"func {fn.ReturnType} {fn.Name}()\r\n{{\r\n{body}\r\n}};";
        return body;
    }

    private static string ReconstructDialogInstance(DaedalusDialogInfo dlg)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"instance {dlg.InstanceName} (C_INFO)");
        sb.AppendLine("{");
        if (!string.IsNullOrWhiteSpace(dlg.NpcInstance))
            sb.AppendLine($"    npc = {dlg.NpcInstance};");
        if (dlg.Nr.HasValue)
            sb.AppendLine($"    nr = {dlg.Nr.Value.ToString(CultureInfo.InvariantCulture)};");
        if (!string.IsNullOrWhiteSpace(dlg.ConditionFuncName))
            sb.AppendLine($"    condition = {dlg.ConditionFuncName};");
        if (!string.IsNullOrWhiteSpace(dlg.InformationFuncName))
            sb.AppendLine($"    information = {dlg.InformationFuncName};");
        if (!string.IsNullOrWhiteSpace(dlg.Description))
            sb.AppendLine($"    description = \"{DaedalusDecompiledCodeBuilder.EscapeDaedalusString(dlg.Description)}\";");
        if (dlg.Permanent)
            sb.AppendLine("    permanent = TRUE;");
        if (dlg.Important)
            sb.AppendLine("    important = TRUE;");
        sb.Append("};");
        return sb.ToString();
    }

    private static string ReconstructNpcInstance(DaedalusNpcInfo npc)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"instance {npc.InstanceName} ({npc.BaseType})");
        sb.AppendLine("{");
        if (!string.IsNullOrWhiteSpace(npc.DisplayName))
            sb.AppendLine($"    name[0] = \"{DaedalusDecompiledCodeBuilder.EscapeDaedalusString(npc.DisplayName)}\";");
        if (npc.Id.HasValue)
            sb.AppendLine($"    id = {npc.Id.Value.ToString(CultureInfo.InvariantCulture)};");
        sb.Append("};");
        return sb.ToString();
    }

    private static string ReconstructItemInstance(DaedalusItemInfo item)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"instance {item.InstanceName} ({item.BaseType})");
        sb.AppendLine("{");
        if (!string.IsNullOrWhiteSpace(item.DisplayName))
            sb.AppendLine($"    name = \"{DaedalusDecompiledCodeBuilder.EscapeDaedalusString(item.DisplayName)}\";");
        if (!string.IsNullOrWhiteSpace(item.Description))
            sb.AppendLine($"    description = \"{DaedalusDecompiledCodeBuilder.EscapeDaedalusString(item.Description)}\";");
        sb.Append("};");
        return sb.ToString();
    }

    private DaedalusCodePreviewSection CreateSection(
        string title,
        string symbolName,
        string codeText,
        DaedalusSourceLocation? location,
        DaedalusParseResult parseResult,
        ISaveVariableStateProvider? saveState,
        IReadOnlySet<string>? knownQuestVariables)
    {
        List<DaedalusLiveVariableAnnotation> vars = ExtractVariables(codeText, parseResult, saveState, knownQuestVariables);
        var varLookup = vars.ToDictionary(v => v.VariableName, StringComparer.OrdinalIgnoreCase);
        string annotated = BuildAnnotatedCode(codeText, varLookup, saveState);

        return new DaedalusCodePreviewSection(title, symbolName, codeText, annotated, location, vars);
    }

    private List<DaedalusLiveVariableAnnotation> ExtractVariables(
        string codeText,
        DaedalusParseResult parseResult,
        ISaveVariableStateProvider? saveState,
        IReadOnlySet<string>? knownQuestVariables)
    {
        var result = new List<DaedalusLiveVariableAnnotation>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool hasActiveSave = saveState?.HasActiveSave == true;

        IReadOnlyList<DaedalusToken> tokens = _lexer.Tokenize(codeText, "<preview>").Tokens;
        for (int i = 0; i < tokens.Count; i++)
        {
            DaedalusToken tok = tokens[i];
            if (tok.Kind != DaedalusTokenKind.Identifier)
                continue;

            if (Keywords.Contains(tok.Text))
                continue;

            // Skip member access after '.' (e.g. self.aivar) and function calls
            if (i > 0 && tokens[i - 1].Kind == DaedalusTokenKind.Dot)
                continue;
            if (i + 1 < tokens.Count && tokens[i + 1].Kind == DaedalusTokenKind.OpenParen)
                continue;

            bool isKnownVar = parseResult.Variables.ContainsKey(tok.Text);
            bool isKnownDialog = parseResult.Dialogs.ContainsKey(tok.Text);
            bool isMisPrefix = tok.Text.StartsWith("MIS_", StringComparison.OrdinalIgnoreCase);
            bool isSemanticQuest = knownQuestVariables?.Contains(tok.Text) == true;
            bool isDialogPrefix = tok.Text.StartsWith("DIA_", StringComparison.OrdinalIgnoreCase);
            int saveVal = 0;
            bool existsInSave = hasActiveSave && saveState!.TryGetValue(tok.Text, out saveVal);

            if (!isKnownVar && !isKnownDialog && !isMisPrefix && !isSemanticQuest && !isDialogPrefix && !existsInSave)
                continue;

            if (!seen.Add(tok.Text))
                continue;

            bool isQuest = isMisPrefix || isSemanticQuest;
            bool isDialog = isKnownDialog || isDialogPrefix;
            int? currentVal = existsInSave ? saveVal : null;
            string? semantic = ResolveSemanticLabel(currentVal, isMisPrefix, isDialog);

            result.Add(new DaedalusLiveVariableAnnotation(
                tok.Text,
                currentVal,
                existsInSave,
                semantic,
                isQuest,
                isDialog));
        }

        return result;
    }

    private string BuildAnnotatedCode(
        string codeText,
        Dictionary<string, DaedalusLiveVariableAnnotation> varLookup,
        ISaveVariableStateProvider? saveState)
    {
        if (saveState?.HasActiveSave != true || varLookup.Count == 0)
            return codeText;

        string[] lines = codeText.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var sb = new StringBuilder(codeText.Length + 128);

        for (int idx = 0; idx < lines.Length; idx++)
        {
            string line = lines[idx];
            string trimmed = line.TrimStart();

            if (!trimmed.StartsWith("//", StringComparison.Ordinal) && trimmed.Length > 0)
            {
                var lineVars = new List<string>();
                var lineSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                IReadOnlyList<DaedalusToken> lineTokens = _lexer.Tokenize(line, "<line>").Tokens;

                foreach (DaedalusToken tok in lineTokens)
                {
                    if (tok.Kind == DaedalusTokenKind.Identifier &&
                        varLookup.TryGetValue(tok.Text, out DaedalusLiveVariableAnnotation? ann) &&
                        ann.ExistsInSave &&
                        ann.CurrentValue.HasValue &&
                        lineSeen.Add(ann.VariableName))
                    {
                        string labelPart = ann.SemanticLabel is not null ? $" ({ann.SemanticLabel})" : string.Empty;
                        lineVars.Add($"{ann.VariableName} = {ann.CurrentValue.Value}{labelPart}");
                    }
                }

                if (lineVars.Count > 0)
                {
                    sb.Append(line).Append(" // [LIVE: ").Append(string.Join(", ", lineVars)).Append(']');
                }
                else
                {
                    sb.Append(line);
                }
            }
            else
            {
                sb.Append(line);
            }

            if (idx < lines.Length - 1)
                sb.AppendLine();
        }

        return sb.ToString();
    }

    private static string? ResolveSemanticLabel(int? value, bool isQuest, bool isDialog)
    {
        if (!value.HasValue)
            return null;

        if (isQuest)
        {
            return value.Value switch
            {
                0 => "Not Started",
                1 => "LOG_RUNNING",
                2 => "LOG_SUCCESS",
                3 => "LOG_FAILED",
                4 => "LOG_OBSOLETE",
                _ => null
            };
        }

        if (isDialog)
        {
            return value.Value == 0 ? "Open" : "Spoken";
        }

        return null;
    }

    private static IReadOnlyList<DaedalusLiveVariableAnnotation> MergeAllVariables(List<DaedalusCodePreviewSection> sections)
    {
        var map = new Dictionary<string, DaedalusLiveVariableAnnotation>(StringComparer.OrdinalIgnoreCase);
        var list = new List<DaedalusLiveVariableAnnotation>();

        foreach (DaedalusCodePreviewSection sec in sections)
        {
            foreach (DaedalusLiveVariableAnnotation v in sec.ReferencedVariables)
            {
                if (map.TryAdd(v.VariableName, v))
                    list.Add(v);
            }
        }

        return list;
    }

    private static Dictionary<string, string> BuildTopicTitleMap(DaedalusParseResult parseResult)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (DaedalusLogTopic topic in parseResult.LogTopics.Values)
        {
            if (!string.IsNullOrWhiteSpace(topic.DisplayTitle))
                map.TryAdd(topic.DisplayTitle, topic.TopicKey);
        }
        return map;
    }

    private static string? StripNodePrefix(string nodeId, string prefix) =>
        nodeId.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? nodeId[prefix.Length..]
            : null;
}
