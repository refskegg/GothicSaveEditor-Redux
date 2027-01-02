using System.Globalization;
using System.Text;
using GSE.Daedalus.Ast;
using GSE.Daedalus.Graph;

namespace GSE.Daedalus.Search;

public sealed class DaedalusSearchIndexBuilder : IDaedalusSearchIndexBuilder
{
    public IDaedalusSearchIndex Build(
        DaedalusParseResult parseResult,
        DaedalusGraph fullGraph,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(parseResult);
        ArgumentNullException.ThrowIfNull(fullGraph);

        // Precompute linked LogTopic titles for Quest nodes
        var questToTopicTitle = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var dialogToTopic = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var questToDialogs = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (DaedalusGraphEdge edge in fullGraph.Edges)
        {
            ct.ThrowIfCancellationRequested();

            if (edge.Kind is DaedalusEdgeKind.CreatesLogTopic or DaedalusEdgeKind.AddsLogEntry)
            {
                if (!dialogToTopic.ContainsKey(edge.SourceId))
                    dialogToTopic[edge.SourceId] = edge.TargetId;
            }
            else if (edge.Kind is DaedalusEdgeKind.SetsVariable or DaedalusEdgeKind.RequiresVariable)
            {
                string varNodeId = edge.Kind == DaedalusEdgeKind.SetsVariable ? edge.TargetId : edge.SourceId;
                string dlgNodeId = edge.Kind == DaedalusEdgeKind.SetsVariable ? edge.SourceId : edge.TargetId;
                if (varNodeId.StartsWith("quest:", StringComparison.OrdinalIgnoreCase))
                {
                    if (!questToDialogs.TryGetValue(varNodeId, out var list))
                    {
                        list = [];
                        questToDialogs[varNodeId] = list;
                    }
                    list.Add(dlgNodeId);
                }
            }
        }

        foreach (var (questId, dlgIds) in questToDialogs)
        {
            foreach (string dlgId in dlgIds)
            {
                if (dialogToTopic.TryGetValue(dlgId, out string? topicNodeId) &&
                    fullGraph.NodeById.TryGetValue(topicNodeId, out DaedalusGraphNode? topicNode))
                {
                    questToTopicTitle[questId] = topicNode.Label;
                    break;
                }
            }
        }

        var entries = new List<DaedalusSearchIndex.SearchEntry>(fullGraph.Nodes.Count);

        foreach (DaedalusGraphNode node in fullGraph.Nodes)
        {
            ct.ThrowIfCancellationRequested();

            var fields = new List<DaedalusSearchIndex.SearchField>(4);
            string primaryText = node.Label;
            string secondaryText = node.Subtitle ?? node.Kind.ToString();

            switch (node.Kind)
            {
                case DaedalusNodeKind.Quest:
                {
                    string? linkedTopicTitle = questToTopicTitle.GetValueOrDefault(node.Id);
                    if (string.IsNullOrWhiteSpace(linkedTopicTitle) &&
                        node.Metadata.TryGetValue("LinkedTopic", out string? metaTopicKey))
                    {
                        parseResult.LogTopics.TryGetValue(metaTopicKey, out DaedalusLogTopic? topic);
                        linkedTopicTitle = topic?.DisplayTitle ?? metaTopicKey;
                    }
                    primaryText = node.Label;
                    secondaryText = linkedTopicTitle ?? node.Subtitle ?? "Quest";
                    AddField(fields, node.Label, "Quest", 10);
                    if (!string.IsNullOrWhiteSpace(linkedTopicTitle))
                        AddField(fields, linkedTopicTitle, "LogTopic", 2);
                    break;
                }

                case DaedalusNodeKind.Npc:
                {
                    string npcKey = StripPrefix(node.Id, "npc:") ?? node.Metadata.GetValueOrDefault("Instance") ?? node.Label;
                    if (parseResult.Npcs.TryGetValue(npcKey, out DaedalusNpcInfo? npc) ||
                        parseResult.Npcs.TryGetValue(node.Label, out npc))
                    {
                        primaryText = string.IsNullOrWhiteSpace(npc.DisplayName) ? npc.InstanceName : npc.DisplayName;
                        secondaryText = npc.InstanceName;
                        AddField(fields, npc.DisplayName, "NPC", 10);
                        AddField(fields, npc.InstanceName, "NPC", 8);
                        if (npc.Id.HasValue)
                            AddField(fields, npc.Id.Value.ToString(CultureInfo.InvariantCulture), "NPC", 0);
                    }
                    else
                    {
                        AddField(fields, node.Label, "NPC", 10);
                        if (!string.IsNullOrWhiteSpace(node.Subtitle))
                            AddField(fields, node.Subtitle, "NPC", 5);
                    }
                    break;
                }

                case DaedalusNodeKind.Dialog:
                {
                    string dlgKey = StripPrefix(node.Id, "dialog:") ?? node.Metadata.GetValueOrDefault("Instance") ?? node.Label;
                    if (parseResult.Dialogs.TryGetValue(dlgKey, out DaedalusDialogInfo? dlg))
                    {
                        string npcDisplay = parseResult.Npcs.TryGetValue(dlg.NpcInstance, out DaedalusNpcInfo? npc) &&
                                            !string.IsNullOrWhiteSpace(npc.DisplayName)
                            ? npc.DisplayName
                            : dlg.NpcInstance;

                        primaryText = dlg.InstanceName;
                        secondaryText = !string.IsNullOrWhiteSpace(dlg.Description)
                            ? $"{dlg.Description} ({npcDisplay})"
                            : npcDisplay;

                        AddField(fields, dlg.InstanceName, "Dialog", 10);
                        if (!string.IsNullOrWhiteSpace(dlg.Description))
                            AddField(fields, dlg.Description, "Description", 6);
                        if (!string.IsNullOrWhiteSpace(dlg.NpcInstance))
                            AddField(fields, dlg.NpcInstance, "NPC", 2);
                        if (!string.IsNullOrWhiteSpace(npcDisplay) &&
                            !npcDisplay.Equals(dlg.NpcInstance, StringComparison.OrdinalIgnoreCase))
                            AddField(fields, npcDisplay, "NPC", 2);
                    }
                    else
                    {
                        AddField(fields, node.Label, "Dialog", 10);
                        if (!string.IsNullOrWhiteSpace(node.Subtitle))
                            AddField(fields, node.Subtitle, "Description", 4);
                    }
                    break;
                }

                case DaedalusNodeKind.LogTopic:
                {
                    string? topicKey = node.Metadata.GetValueOrDefault("TopicKey");
                    DaedalusLogTopic? topic = null;
                    if (topicKey != null)
                        parseResult.LogTopics.TryGetValue(topicKey, out topic);
                    topic ??= parseResult.LogTopics.Values.FirstOrDefault(t =>
                        t.DisplayTitle.Equals(node.Label, StringComparison.OrdinalIgnoreCase));

                    if (topic != null)
                    {
                        primaryText = string.IsNullOrWhiteSpace(topic.DisplayTitle) ? topic.TopicKey : topic.DisplayTitle;
                        secondaryText = topic.TopicKey;
                        AddField(fields, topic.DisplayTitle, "LogTopic", 10);
                        AddField(fields, topic.TopicKey, "LogTopic", 8);

                        // Include up to 20 entries with negative bonus so title hits always rank higher
                        int entryCount = Math.Min(topic.Entries.Count, 20);
                        for (int e = 0; e < entryCount; e++)
                        {
                            string entryText = topic.Entries[e].Text;
                            if (!string.IsNullOrWhiteSpace(entryText))
                            {
                                if (entryText.Length > 240)
                                    entryText = entryText[..240];
                                AddField(fields, entryText, "LogEntry", -15);
                            }
                        }
                    }
                    else
                    {
                        AddField(fields, node.Label, "LogTopic", 10);
                        if (!string.IsNullOrWhiteSpace(node.Subtitle))
                            AddField(fields, node.Subtitle, "LogTopic", 5);
                    }
                    break;
                }

                case DaedalusNodeKind.Item:
                {
                    string inst = StripPrefix(node.Id, "item:") ?? node.Metadata.GetValueOrDefault("Instance") ?? node.Label;
                    if (parseResult.Items.TryGetValue(inst, out DaedalusItemInfo? item))
                    {
                        primaryText = string.IsNullOrWhiteSpace(item.DisplayName) ? item.InstanceName : item.DisplayName;
                        secondaryText = item.InstanceName;
                        AddField(fields, item.DisplayName, "Item", 10);
                        AddField(fields, item.InstanceName, "Item", 8);
                    }
                    else
                    {
                        AddField(fields, node.Label, "Item", 10);
                        if (!string.IsNullOrWhiteSpace(node.Subtitle))
                            AddField(fields, node.Subtitle, "Item", 5);
                    }
                    break;
                }

                case DaedalusNodeKind.Variable:
                default:
                {
                    AddField(fields, node.Label, "Variable", 10);
                    if (!string.IsNullOrWhiteSpace(node.Subtitle))
                        AddField(fields, node.Subtitle, "Variable", 2);
                    break;
                }
            }

            if (fields.Count > 0)
            {
                entries.Add(new DaedalusSearchIndex.SearchEntry(
                    node.Id,
                    node.Kind,
                    primaryText,
                    secondaryText,
                    fields));
            }
        }

        return new DaedalusSearchIndex(entries);
    }

    private static string? StripPrefix(string value, string prefix) =>
        value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? value[prefix.Length..]
            : null;

    private static void AddField(List<DaedalusSearchIndex.SearchField> fields, string raw, string fieldName, int weightBonus)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return;

        string lower = raw.ToLowerInvariant();
        string folded = DaedalusSearchIndex.FoldForSearch(raw);
        fields.Add(new DaedalusSearchIndex.SearchField(raw, lower, folded, fieldName, weightBonus));
    }
}

public sealed class DaedalusSearchIndex : IDaedalusSearchIndex
{
    internal sealed record SearchField(
        string Raw,
        string Lower,
        string Folded,
        string FieldName,
        int WeightBonus);

    internal sealed record SearchEntry(
        string NodeId,
        DaedalusNodeKind Kind,
        string PrimaryText,
        string SecondaryText,
        IReadOnlyList<SearchField> Fields);

    private readonly IReadOnlyList<SearchEntry> _entries;

    internal DaedalusSearchIndex(IReadOnlyList<SearchEntry> entries)
    {
        _entries = entries;
    }

    public int EntryCount => _entries.Count;

    public IReadOnlyList<DaedalusSearchHit> Search(string query, int maxResults = 30)
    {
        if (string.IsNullOrWhiteSpace(query) || maxResults <= 0)
            return Array.Empty<DaedalusSearchHit>();

        string[] rawTokens = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (rawTokens.Length == 0)
            return Array.Empty<DaedalusSearchHit>();

        var tokens = new (string Lower, string Folded)[rawTokens.Length];
        for (int i = 0; i < rawTokens.Length; i++)
        {
            tokens[i] = (rawTokens[i].ToLowerInvariant(), FoldForSearch(rawTokens[i]));
        }

        var hits = new List<DaedalusSearchHit>();

        foreach (SearchEntry entry in _entries)
        {
            int totalScore = 0;
            string bestField = entry.Fields[0].FieldName;
            int bestTokenScore = int.MinValue;
            bool allMatched = true;

            foreach (var (tokenLower, tokenFolded) in tokens)
            {
                int tokenBest = int.MinValue;
                string tokenField = entry.Fields[0].FieldName;

                foreach (SearchField field in entry.Fields)
                {
                    int baseScore = ScoreField(field, tokenLower, tokenFolded);
                    if (baseScore > 0)
                    {
                        int score = baseScore + field.WeightBonus;
                        if (score > tokenBest)
                        {
                            tokenBest = score;
                            tokenField = field.FieldName;
                        }
                    }
                }

                if (tokenBest == int.MinValue)
                {
                    allMatched = false;
                    break;
                }

                totalScore += tokenBest;
                if (tokenBest > bestTokenScore)
                {
                    bestTokenScore = tokenBest;
                    bestField = tokenField;
                }
            }

            if (allMatched)
            {
                hits.Add(new DaedalusSearchHit(
                    entry.NodeId,
                    entry.Kind,
                    entry.PrimaryText,
                    entry.SecondaryText,
                    bestField,
                    totalScore));
            }
        }

        hits.Sort((a, b) =>
        {
            int cmp = b.Score.CompareTo(a.Score);
            if (cmp != 0) return cmp;
            cmp = GetKindPriority(a.Kind).CompareTo(GetKindPriority(b.Kind));
            if (cmp != 0) return cmp;
            return StringComparer.OrdinalIgnoreCase.Compare(a.PrimaryText, b.PrimaryText);
        });

        if (hits.Count > maxResults)
            hits.RemoveRange(maxResults, hits.Count - maxResults);

        return hits;
    }

    private static int ScoreField(SearchField field, string tokenLower, string tokenFolded)
    {
        if (field.Lower.Equals(tokenLower, StringComparison.Ordinal))
            return 100;

        if (field.Lower.StartsWith(tokenLower, StringComparison.Ordinal))
            return 80;

        int idx = field.Lower.IndexOf(tokenLower, StringComparison.Ordinal);
        if (idx > 0)
        {
            char prev = field.Lower[idx - 1];
            if (prev is '_' or ' ' or '-' or '.' or '(' or ':')
                return 60;
            return 40;
        }

        if (!string.IsNullOrEmpty(tokenFolded))
        {
            if (field.Folded.Equals(tokenFolded, StringComparison.Ordinal))
                return 25;
            if (field.Folded.Contains(tokenFolded, StringComparison.Ordinal))
                return 25;
        }

        return 0;
    }

    private static int GetKindPriority(DaedalusNodeKind kind) => kind switch
    {
        DaedalusNodeKind.Quest => 0,
        DaedalusNodeKind.Dialog => 1,
        DaedalusNodeKind.Npc => 2,
        DaedalusNodeKind.LogTopic => 3,
        DaedalusNodeKind.Variable => 4,
        DaedalusNodeKind.Item => 5,
        _ => 6
    };

    internal static string FoldForSearch(string input)
    {
        if (string.IsNullOrEmpty(input))
            return string.Empty;

        string decomposed = input.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (char c in decomposed)
        {
            UnicodeCategory cat = CharUnicodeInfo.GetUnicodeCategory(c);
            if (cat == UnicodeCategory.NonSpacingMark)
                continue;

            switch (c)
            {
                case 'ł':
                case 'Ł':
                    sb.Append('l');
                    break;
                case 'ß':
                    sb.Append("ss");
                    break;
                default:
                    sb.Append(char.ToLowerInvariant(c));
                    break;
            }
        }

        return sb.ToString();
    }
}
