using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using GSE.Core.Encoding;
using GSE.Core.ZenGin;
using GSE.Daedalus.Ast;
using GSE.Daedalus.Lexer;

namespace GSE.Daedalus.Parser;

public sealed class DaedalusParser : IDaedalusParser
{
    private sealed class FileParseOutput
    {
        public string FilePath { get; init; } = string.Empty;
        public List<DaedalusConstantDecl> Constants { get; } = new();
        public List<DaedalusVariableDecl> Variables { get; } = new();
        public List<DaedalusFunctionDecl> Functions { get; } = new();
        public List<DaedalusDialogInfo> Dialogs { get; } = new();
        public List<DaedalusNpcInfo> Npcs { get; } = new();
        public List<DaedalusItemInfo> Items { get; } = new();
        public List<DaedalusParseDiagnostic> Diagnostics { get; } = new();
    }

    private static readonly string[] ItemPrefixes =
    {
        "ItMw_", "ItRw_", "ItAr_", "ItFo_", "ItPo_", "ItMi_", "ItRu_",
        "ItSc_", "ItWr_", "ItKe_", "ItAt_", "ItPl_", "ItRi_", "ItAm_", "ItBe_"
    };

    public async Task<DaedalusParseResult> ParseDirectoryAsync(
        string rootDirectory,
        ZenGinCodePage fallbackCodePage = ZenGinCodePage.Windows1252,
        IProgress<DaedalusParseProgress>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(rootDirectory);
        if (!Directory.Exists(rootDirectory))
            throw new DirectoryNotFoundException($"Scripts directory not found: {rootDirectory}");

        var sw = Stopwatch.StartNew();
        var files = Directory.EnumerateFiles(rootDirectory, "*.d", SearchOption.AllDirectories)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        int total = files.Length;
        int processed = 0;
        var outputs = new ConcurrentBag<FileParseOutput>();

        await Parallel.ForEachAsync(
            files,
            new ParallelOptions
            {
                MaxDegreeOfParallelism = Environment.ProcessorCount,
                CancellationToken = ct
            },
            (file, token) =>
            {
                token.ThrowIfCancellationRequested();
                string text = EncodingHelper.ReadScriptText(file, fallbackCodePage);
                outputs.Add(ParseSingleFile(file, text, token));

                int done = Interlocked.Increment(ref processed);
                if (progress != null && (done % 25 == 0 || done == total))
                {
                    progress.Report(new DaedalusParseProgress(done, total, Path.GetFileName(file)));
                }
                return ValueTask.CompletedTask;
            }).ConfigureAwait(false);

        return MergeOutputs(rootDirectory, outputs, sw.Elapsed, ct);
    }

    public DaedalusParseResult ParseSourceTexts(
        IReadOnlyDictionary<string, string> virtualFiles,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(virtualFiles);
        var sw = Stopwatch.StartNew();
        var outputs = new List<FileParseOutput>(virtualFiles.Count);

        foreach (var kvp in virtualFiles.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
        {
            ct.ThrowIfCancellationRequested();
            outputs.Add(ParseSingleFile(kvp.Key, kvp.Value, ct));
        }

        return MergeOutputs("<virtual>", outputs, sw.Elapsed, ct);
    }

    private static FileParseOutput ParseSingleFile(string filePath, string source, CancellationToken ct)
    {
        var output = new FileParseOutput { FilePath = filePath };
        var lexer = new DaedalusLexer();
        var (tokens, lexDiagnostics) = lexer.Tokenize(source, filePath);
        output.Diagnostics.AddRange(lexDiagnostics);

        int idx = 0;
        int count = tokens.Count;

        while (idx < count && tokens[idx].Kind != DaedalusTokenKind.EndOfFile)
        {
            ct.ThrowIfCancellationRequested();
            var tok = tokens[idx];

            if (tok.Kind == DaedalusTokenKind.Identifier)
            {
                if (tok.Text.Equals("const", StringComparison.OrdinalIgnoreCase))
                {
                    ParseConst(tokens, ref idx, filePath, output);
                    continue;
                }
                if (tok.Text.Equals("var", StringComparison.OrdinalIgnoreCase))
                {
                    ParseVar(tokens, ref idx, filePath, output);
                    continue;
                }
                if (tok.Text.Equals("instance", StringComparison.OrdinalIgnoreCase) ||
                    tok.Text.Equals("prototype", StringComparison.OrdinalIgnoreCase))
                {
                    ParseInstanceOrPrototype(tokens, ref idx, filePath, output);
                    continue;
                }
                if (tok.Text.Equals("func", StringComparison.OrdinalIgnoreCase))
                {
                    ParseFunction(tokens, ref idx, source, filePath, output);
                    continue;
                }
            }

            idx++;
        }

        return output;
    }

    private static void ParseConst(IReadOnlyList<DaedalusToken> tokens, ref int idx, string filePath, FileParseOutput output)
    {
        var kw = tokens[idx];
        idx++; // skip 'const'

        if (idx + 3 >= tokens.Count || tokens[idx].Kind != DaedalusTokenKind.Identifier || tokens[idx + 1].Kind != DaedalusTokenKind.Identifier)
        {
            SyncToSemicolonOrTopLevel(tokens, ref idx);
            return;
        }

        string valType = tokens[idx++].Text;
        string name = tokens[idx++].Text;

        if (tokens[idx].Kind != DaedalusTokenKind.Assign)
        {
            SyncToSemicolonOrTopLevel(tokens, ref idx);
            return;
        }
        idx++; // skip '='

        var exprTokens = new List<DaedalusToken>();
        while (idx < tokens.Count &&
               tokens[idx].Kind != DaedalusTokenKind.Semicolon &&
               tokens[idx].Kind != DaedalusTokenKind.EndOfFile)
        {
            exprTokens.Add(tokens[idx++]);
        }
        if (idx < tokens.Count && tokens[idx].Kind == DaedalusTokenKind.Semicolon) idx++;

        string rawValue = JoinTokens(exprTokens);
        int? intVal = TryParseConstInt(exprTokens);

        output.Constants.Add(new DaedalusConstantDecl(
            name, valType, rawValue, intVal,
            new DaedalusSourceLocation(filePath, kw.Line, kw.Column)));
    }

    private static void ParseVar(IReadOnlyList<DaedalusToken> tokens, ref int idx, string filePath, FileParseOutput output)
    {
        var kw = tokens[idx];
        idx++; // skip 'var'

        if (idx + 1 >= tokens.Count || tokens[idx].Kind != DaedalusTokenKind.Identifier)
        {
            SyncToSemicolonOrTopLevel(tokens, ref idx);
            return;
        }

        string valType = tokens[idx++].Text;

        while (idx < tokens.Count &&
               tokens[idx].Kind != DaedalusTokenKind.Semicolon &&
               tokens[idx].Kind != DaedalusTokenKind.EndOfFile)
        {
            if (tokens[idx].Kind == DaedalusTokenKind.Identifier)
            {
                var nameTok = tokens[idx++];
                int? arraySize = null;

                if (idx < tokens.Count && tokens[idx].Kind == DaedalusTokenKind.OpenBracket)
                {
                    idx++; // [
                    if (idx < tokens.Count && tokens[idx].Kind == DaedalusTokenKind.IntLiteral &&
                        int.TryParse(tokens[idx].Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int sz))
                    {
                        arraySize = sz;
                    }
                    while (idx < tokens.Count && tokens[idx].Kind != DaedalusTokenKind.CloseBracket &&
                           tokens[idx].Kind != DaedalusTokenKind.Semicolon && tokens[idx].Kind != DaedalusTokenKind.EndOfFile)
                    {
                        idx++;
                    }
                    if (idx < tokens.Count && tokens[idx].Kind == DaedalusTokenKind.CloseBracket) idx++;
                }

                output.Variables.Add(new DaedalusVariableDecl(
                    nameTok.Text, valType, arraySize,
                    new DaedalusSourceLocation(filePath, nameTok.Line, nameTok.Column)));
            }
            else if (tokens[idx].Kind == DaedalusTokenKind.Comma)
            {
                idx++;
            }
            else
            {
                idx++;
            }
        }

        if (idx < tokens.Count && tokens[idx].Kind == DaedalusTokenKind.Semicolon) idx++;
        _ = kw;
    }

    private static void ParseInstanceOrPrototype(IReadOnlyList<DaedalusToken> tokens, ref int idx, string filePath, FileParseOutput output)
    {
        var kw = tokens[idx];
        idx++; // skip 'instance' / 'prototype'

        if (idx >= tokens.Count || tokens[idx].Kind != DaedalusTokenKind.Identifier)
        {
            SyncToSemicolonOrTopLevel(tokens, ref idx);
            return;
        }

        string instanceName = tokens[idx++].Text;
        string baseType = string.Empty;

        if (idx < tokens.Count && tokens[idx].Kind == DaedalusTokenKind.OpenParen)
        {
            idx++;
            if (idx < tokens.Count && tokens[idx].Kind == DaedalusTokenKind.Identifier)
                baseType = tokens[idx++].Text;
            while (idx < tokens.Count && tokens[idx].Kind != DaedalusTokenKind.CloseParen &&
                   tokens[idx].Kind != DaedalusTokenKind.OpenBrace && tokens[idx].Kind != DaedalusTokenKind.EndOfFile)
                idx++;
            if (idx < tokens.Count && tokens[idx].Kind == DaedalusTokenKind.CloseParen) idx++;
        }

        // Advance to '{' or ';'
        while (idx < tokens.Count &&
               tokens[idx].Kind != DaedalusTokenKind.OpenBrace &&
               tokens[idx].Kind != DaedalusTokenKind.Semicolon &&
               tokens[idx].Kind != DaedalusTokenKind.EndOfFile)
        {
            idx++;
        }

        if (idx >= tokens.Count || tokens[idx].Kind != DaedalusTokenKind.OpenBrace)
        {
            if (idx < tokens.Count && tokens[idx].Kind == DaedalusTokenKind.Semicolon) idx++;
            return;
        }

        idx++; // skip '{'
        int bodyStart = idx;
        int depth = 1;
        while (idx < tokens.Count && depth > 0 && tokens[idx].Kind != DaedalusTokenKind.EndOfFile)
        {
            if (tokens[idx].Kind == DaedalusTokenKind.OpenBrace) depth++;
            else if (tokens[idx].Kind == DaedalusTokenKind.CloseBrace) depth--;
            if (depth > 0) idx++;
        }
        int bodyEnd = idx;
        if (idx < tokens.Count && tokens[idx].Kind == DaedalusTokenKind.CloseBrace) idx++;
        if (idx < tokens.Count && tokens[idx].Kind == DaedalusTokenKind.Semicolon) idx++;

        if (depth != 0)
        {
            output.Diagnostics.Add(new DaedalusParseDiagnostic(
                DaedalusDiagnosticSeverity.Warning,
                $"Unclosed block in instance '{instanceName}'.",
                new DaedalusSourceLocation(filePath, kw.Line, kw.Column)));
        }

        var fields = ExtractInstanceFields(tokens, bodyStart, bodyEnd);
        var loc = new DaedalusSourceLocation(filePath, kw.Line, kw.Column);

        if (baseType.Equals("C_INFO", StringComparison.OrdinalIgnoreCase))
        {
            fields.TryGetValue("npc", out string? npc);
            fields.TryGetValue("nr", out string? nrStr);
            fields.TryGetValue("condition", out string? condition);
            fields.TryGetValue("information", out string? information);
            fields.TryGetValue("description", out string? description);
            fields.TryGetValue("permanent", out string? permStr);
            fields.TryGetValue("important", out string? impStr);

            int? nr = int.TryParse(nrStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out int nrVal) ? nrVal : null;
            bool permanent = IsTruthy(permStr);
            bool important = IsTruthy(impStr);

            output.Dialogs.Add(new DaedalusDialogInfo(
                instanceName,
                npc ?? string.Empty,
                nr,
                condition,
                information,
                description,
                permanent,
                important,
                loc));
        }
        else if (IsNpcInstance(baseType, instanceName, fields))
        {
            string displayName = fields.TryGetValue("name[0]", out var n0) ? n0
                : (fields.TryGetValue("name", out var n) ? n : instanceName);
            int? id = fields.TryGetValue("id", out var idStr) &&
                      int.TryParse(idStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out int idVal)
                ? idVal : null;

            output.Npcs.Add(new DaedalusNpcInfo(instanceName, displayName, baseType, id, loc));
        }
        else if (IsItemInstance(baseType, instanceName))
        {
            string displayName = fields.TryGetValue("name", out var n) ? n : instanceName;
            fields.TryGetValue("description", out var desc);
            output.Items.Add(new DaedalusItemInfo(instanceName, displayName, desc, baseType, loc));
        }
    }

    private static Dictionary<string, string> ExtractInstanceFields(IReadOnlyList<DaedalusToken> tokens, int start, int end)
    {
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int i = start;

        while (i < end)
        {
            if (tokens[i].Kind == DaedalusTokenKind.Identifier)
            {
                string key = tokens[i].Text;
                int j = i + 1;

                if (j + 2 < end && tokens[j].Kind == DaedalusTokenKind.OpenBracket &&
                    tokens[j + 1].Kind == DaedalusTokenKind.IntLiteral &&
                    tokens[j + 2].Kind == DaedalusTokenKind.CloseBracket)
                {
                    key = $"{key}[{tokens[j + 1].Text}]";
                    j += 3;
                }

                if (j < end && tokens[j].Kind == DaedalusTokenKind.Assign)
                {
                    j++;
                    var valTokens = new List<DaedalusToken>();
                    while (j < end && tokens[j].Kind != DaedalusTokenKind.Semicolon)
                    {
                        valTokens.Add(tokens[j]);
                        j++;
                    }
                    if (valTokens.Count == 1 && valTokens[0].Kind == DaedalusTokenKind.StringLiteral)
                        fields[key] = valTokens[0].Text;
                    else
                        fields[key] = JoinTokens(valTokens);

                    i = j + 1;
                    continue;
                }
            }
            i++;
        }

        return fields;
    }

    private static void ParseFunction(IReadOnlyList<DaedalusToken> tokens, ref int idx, string source, string filePath, FileParseOutput output)
    {
        var kw = tokens[idx];
        idx++; // skip 'func'

        if (idx + 1 >= tokens.Count || tokens[idx].Kind != DaedalusTokenKind.Identifier || tokens[idx + 1].Kind != DaedalusTokenKind.Identifier)
        {
            SyncToSemicolonOrTopLevel(tokens, ref idx);
            return;
        }

        string returnType = tokens[idx++].Text;
        string funcName = tokens[idx++].Text;

        // Skip parameter list (...)
        if (idx < tokens.Count && tokens[idx].Kind == DaedalusTokenKind.OpenParen)
        {
            int pDepth = 1;
            idx++;
            while (idx < tokens.Count && pDepth > 0 && tokens[idx].Kind != DaedalusTokenKind.EndOfFile)
            {
                if (tokens[idx].Kind == DaedalusTokenKind.OpenParen) pDepth++;
                else if (tokens[idx].Kind == DaedalusTokenKind.CloseParen) pDepth--;
                idx++;
            }
        }

        // Advance to '{'
        while (idx < tokens.Count &&
               tokens[idx].Kind != DaedalusTokenKind.OpenBrace &&
               tokens[idx].Kind != DaedalusTokenKind.Semicolon &&
               tokens[idx].Kind != DaedalusTokenKind.EndOfFile)
        {
            idx++;
        }

        if (idx >= tokens.Count || tokens[idx].Kind != DaedalusTokenKind.OpenBrace)
        {
            if (idx < tokens.Count && tokens[idx].Kind == DaedalusTokenKind.Semicolon) idx++;
            return;
        }

        int openBraceOffset = tokens[idx].StartOffset;
        idx++; // skip '{'
        int bodyStart = idx;
        int depth = 1;
        while (idx < tokens.Count && depth > 0 && tokens[idx].Kind != DaedalusTokenKind.EndOfFile)
        {
            if (tokens[idx].Kind == DaedalusTokenKind.OpenBrace) depth++;
            else if (tokens[idx].Kind == DaedalusTokenKind.CloseBrace) depth--;
            if (depth > 0) idx++;
        }
        int bodyEnd = idx;
        int closeBraceOffset = idx < tokens.Count ? tokens[idx].EndOffset : source.Length;
        if (idx < tokens.Count && tokens[idx].Kind == DaedalusTokenKind.CloseBrace) idx++;
        if (idx < tokens.Count && tokens[idx].Kind == DaedalusTokenKind.Semicolon) idx++;

        if (depth != 0)
        {
            output.Diagnostics.Add(new DaedalusParseDiagnostic(
                DaedalusDiagnosticSeverity.Warning,
                $"Unclosed block in function '{funcName}'.",
                new DaedalusSourceLocation(filePath, kw.Line, kw.Column)));
        }

        var reads = new List<DaedalusVariableRead>();
        var writes = new List<DaedalusVariableWrite>();
        var calls = new List<DaedalusFunctionCall>();
        AnalyzeFunctionBody(tokens, bodyStart, bodyEnd, reads, writes, calls);

        int snippetLen = Math.Min(4000, Math.Max(0, closeBraceOffset - openBraceOffset));
        string snippet = snippetLen > 0 ? source.Substring(openBraceOffset, snippetLen) : string.Empty;

        output.Functions.Add(new DaedalusFunctionDecl(
            funcName,
            returnType,
            reads,
            writes,
            calls,
            snippet,
            new DaedalusSourceLocation(filePath, kw.Line, kw.Column)));
    }

    private static void AnalyzeFunctionBody(
        IReadOnlyList<DaedalusToken> tokens,
        int start,
        int end,
        List<DaedalusVariableRead> reads,
        List<DaedalusVariableWrite> writes,
        List<DaedalusFunctionCall> calls)
    {
        var localVars = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int i = start;

        while (i < end)
        {
            var tok = tokens[i];

            // Local var declaration: var <type> <name>;
            if (tok.Kind == DaedalusTokenKind.Identifier && tok.Text.Equals("var", StringComparison.OrdinalIgnoreCase))
            {
                if (i + 2 < end && tokens[i + 1].Kind == DaedalusTokenKind.Identifier && tokens[i + 2].Kind == DaedalusTokenKind.Identifier)
                {
                    localVars.Add(tokens[i + 2].Text);
                }
                while (i < end && tokens[i].Kind != DaedalusTokenKind.Semicolon) i++;
                i++;
                continue;
            }

            // Function call: <ident>(arg1, arg2, ...)
            if (tok.Kind == DaedalusTokenKind.Identifier &&
                i + 1 < end &&
                tokens[i + 1].Kind == DaedalusTokenKind.OpenParen &&
                !tok.Text.Equals("if", StringComparison.OrdinalIgnoreCase) &&
                !tok.Text.Equals("while", StringComparison.OrdinalIgnoreCase))
            {
                string fnName = tok.Text;
                int argIdx = i + 2;
                int pDepth = 1;
                var args = new List<string>();
                var currentArg = new List<DaedalusToken>();

                while (argIdx < end && pDepth > 0)
                {
                    var at = tokens[argIdx];
                    if (at.Kind == DaedalusTokenKind.OpenParen)
                    {
                        pDepth++;
                        currentArg.Add(at);
                    }
                    else if (at.Kind == DaedalusTokenKind.CloseParen)
                    {
                        pDepth--;
                        if (pDepth == 0)
                        {
                            if (currentArg.Count > 0)
                                args.Add(FormatArgument(currentArg));
                        }
                        else
                        {
                            currentArg.Add(at);
                        }
                    }
                    else if (at.Kind == DaedalusTokenKind.Comma && pDepth == 1)
                    {
                        args.Add(FormatArgument(currentArg));
                        currentArg.Clear();
                    }
                    else
                    {
                        currentArg.Add(at);
                    }
                    argIdx++;
                }

                calls.Add(new DaedalusFunctionCall(fnName, args, tok.Line));
                i = argIdx;
                continue;
            }

            // Assignment: <ident> (=|+=|-=) <expr>;
            if (tok.Kind == DaedalusTokenKind.Identifier &&
                i + 1 < end &&
                tokens[i + 1].Kind is DaedalusTokenKind.Assign or DaedalusTokenKind.PlusEqual or DaedalusTokenKind.MinusEqual &&
                !localVars.Contains(tok.Text))
            {
                string op = tokens[i + 1].Text;
                int j = i + 2;
                var valTokens = new List<DaedalusToken>();
                while (j < end && tokens[j].Kind != DaedalusTokenKind.Semicolon)
                {
                    valTokens.Add(tokens[j]);
                    j++;
                }

                writes.Add(new DaedalusVariableWrite(
                    tok.Text,
                    op,
                    JoinTokens(valTokens),
                    TryParseConstInt(valTokens),
                    tok.Line));

                // Record global variable reads on the RHS of assignments (e.g. X = MIS_A + 1;)
                for (int k = 0; k < valTokens.Count; k++)
                {
                    var vt = valTokens[k];
                    if (vt.Kind != DaedalusTokenKind.Identifier)
                        continue;
                    if (localVars.Contains(vt.Text))
                        continue;
                    if (k > 0 && valTokens[k - 1].Kind == DaedalusTokenKind.Dot)
                        continue;
                    if (k + 1 < valTokens.Count && valTokens[k + 1].Kind is DaedalusTokenKind.Dot or DaedalusTokenKind.OpenParen)
                        continue;
                    if (vt.Text.Equals("TRUE", StringComparison.OrdinalIgnoreCase) ||
                        vt.Text.Equals("FALSE", StringComparison.OrdinalIgnoreCase) ||
                        vt.Text.Equals("NULL", StringComparison.OrdinalIgnoreCase))
                        continue;

                    reads.Add(new DaedalusVariableRead(vt.Text, null, null, vt.Line));
                }

                i = j + 1;
                continue;
            }

            // Comparison read: <ident> (==|!=|<|<=|>|>=) <expr>
            if (tok.Kind == DaedalusTokenKind.Identifier &&
                i + 1 < end &&
                tokens[i + 1].Kind is DaedalusTokenKind.EqualEqual or DaedalusTokenKind.NotEqual
                    or DaedalusTokenKind.Less or DaedalusTokenKind.LessEqual
                    or DaedalusTokenKind.Greater or DaedalusTokenKind.GreaterEqual &&
                !localVars.Contains(tok.Text))
            {
                string op = tokens[i + 1].Text;
                string compared = i + 2 < end ? tokens[i + 2].Text : string.Empty;
                reads.Add(new DaedalusVariableRead(tok.Text, op, compared, tok.Line));
                i += 3;
                continue;
            }

            // Boolean read in if (...) e.g. if (MIS_Test) or if (!MIS_Test)
            if (tok.Kind == DaedalusTokenKind.Identifier &&
                tok.Text.Equals("if", StringComparison.OrdinalIgnoreCase) &&
                i + 1 < end && tokens[i + 1].Kind == DaedalusTokenKind.OpenParen)
            {
                int j = i + 2;
                int pDepth = 1;
                while (j < end && pDepth > 0)
                {
                    var ct = tokens[j];
                    if (ct.Kind == DaedalusTokenKind.OpenParen) pDepth++;
                    else if (ct.Kind == DaedalusTokenKind.CloseParen) pDepth--;
                    else if (ct.Kind == DaedalusTokenKind.Identifier &&
                             !localVars.Contains(ct.Text) &&
                             !(j > i + 2 && tokens[j - 1].Kind == DaedalusTokenKind.Dot) &&
                             !(j + 1 < end && tokens[j + 1].Kind is DaedalusTokenKind.Dot or DaedalusTokenKind.OpenParen) &&
                             !ct.Text.Equals("TRUE", StringComparison.OrdinalIgnoreCase) &&
                             !ct.Text.Equals("FALSE", StringComparison.OrdinalIgnoreCase) &&
                             !ct.Text.Equals("NULL", StringComparison.OrdinalIgnoreCase) &&
                             (j == i + 2 || tokens[j - 1].Kind is DaedalusTokenKind.OpenParen or DaedalusTokenKind.AndAnd or DaedalusTokenKind.OrOr or DaedalusTokenKind.Bang) &&
                             (j + 1 >= end || tokens[j + 1].Kind is DaedalusTokenKind.CloseParen or DaedalusTokenKind.AndAnd or DaedalusTokenKind.OrOr))
                    {
                        bool negated = j > i + 2 && tokens[j - 1].Kind == DaedalusTokenKind.Bang;
                        reads.Add(new DaedalusVariableRead(ct.Text, negated ? "==" : "!=", "0", ct.Line));
                    }
                    j++;
                }
            }

            i++;
        }
    }

    private static DaedalusParseResult MergeOutputs(
        string rootDirectory,
        IEnumerable<FileParseOutput> outputs,
        TimeSpan elapsed,
        CancellationToken ct)
    {
        var constants = new Dictionary<string, DaedalusConstantDecl>(StringComparer.OrdinalIgnoreCase);
        var variables = new Dictionary<string, DaedalusVariableDecl>(StringComparer.OrdinalIgnoreCase);
        var functions = new Dictionary<string, DaedalusFunctionDecl>(StringComparer.OrdinalIgnoreCase);
        var dialogs = new Dictionary<string, DaedalusDialogInfo>(StringComparer.OrdinalIgnoreCase);
        var npcs = new Dictionary<string, DaedalusNpcInfo>(StringComparer.OrdinalIgnoreCase);
        var items = new Dictionary<string, DaedalusItemInfo>(StringComparer.OrdinalIgnoreCase);
        var diagnostics = new List<DaedalusParseDiagnostic>();

        var ordered = outputs.OrderBy(o => o.FilePath, StringComparer.OrdinalIgnoreCase).ToList();

        foreach (var o in ordered)
        {
            ct.ThrowIfCancellationRequested();
            foreach (var c in o.Constants) constants[c.Name] = c;
            foreach (var v in o.Variables) variables[v.Name] = v;
            foreach (var f in o.Functions) functions[f.Name] = f;
            foreach (var d in o.Dialogs) dialogs[d.InstanceName] = d;
            foreach (var n in o.Npcs) npcs[n.InstanceName] = n;
            foreach (var it in o.Items) items[it.InstanceName] = it;
            diagnostics.AddRange(o.Diagnostics);
        }

        // Resolve constant values in function writes (e.g. LOG_RUNNING = 1)
        var resolvedFunctions = new Dictionary<string, DaedalusFunctionDecl>(functions.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var kvp in functions)
        {
            var fn = kvp.Value;
            if (fn.Writes.Any(w => !w.ResolvedIntValue.HasValue))
            {
                var updatedWrites = fn.Writes.Select(w =>
                {
                    if (w.ResolvedIntValue.HasValue) return w;
                    int? resolved = ResolveIntConstant(w.RawValue, constants);
                    return resolved.HasValue ? w with { ResolvedIntValue = resolved } : w;
                }).ToList();
                resolvedFunctions[kvp.Key] = fn with { Writes = updatedWrites };
            }
            else
            {
                resolvedFunctions[kvp.Key] = fn;
            }
        }

        // Build LogTopics from TOPIC_* constants + Log_CreateTopic + B_LogEntry
        var logEntriesByTopic = new Dictionary<string, List<DaedalusLogEntry>>(StringComparer.OrdinalIgnoreCase);
        var logTopicCategories = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var logTopicLocations = new Dictionary<string, DaedalusSourceLocation>(StringComparer.OrdinalIgnoreCase);

        foreach (var fn in resolvedFunctions.Values)
        {
            foreach (var call in fn.Calls)
            {
                if (call.FunctionName.Equals("Log_CreateTopic", StringComparison.OrdinalIgnoreCase) && call.Arguments.Count >= 1)
                {
                    string topicKey = call.Arguments[0];
                    if (call.Arguments.Count >= 2)
                        logTopicCategories[topicKey] = call.Arguments[1];
                    logTopicLocations.TryAdd(topicKey, fn.Location with { Line = call.Line });
                }
                else if ((call.FunctionName.Equals("B_LogEntry", StringComparison.OrdinalIgnoreCase) ||
                          call.FunctionName.Equals("Log_AddEntry", StringComparison.OrdinalIgnoreCase)) &&
                         call.Arguments.Count >= 2)
                {
                    string topicKey = call.Arguments[0];
                    string text = call.Arguments[1].Trim('"');
                    if (!logEntriesByTopic.TryGetValue(topicKey, out var list))
                    {
                        list = new List<DaedalusLogEntry>();
                        logEntriesByTopic[topicKey] = list;
                    }
                    list.Add(new DaedalusLogEntry(topicKey, text, fn.Name, fn.Location with { Line = call.Line }));
                    logTopicLocations.TryAdd(topicKey, fn.Location with { Line = call.Line });
                }
                else if (call.FunctionName.Equals("Log_SetTopicStatus", StringComparison.OrdinalIgnoreCase) &&
                         call.Arguments.Count >= 1)
                {
                    string topicKey = call.Arguments[0];
                    logTopicLocations.TryAdd(topicKey, fn.Location with { Line = call.Line });
                }
            }
        }

        var logTopics = new Dictionary<string, DaedalusLogTopic>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in constants.Values)
        {
            if (c.Name.StartsWith("TOPIC_", StringComparison.OrdinalIgnoreCase))
            {
                logEntriesByTopic.TryGetValue(c.Name, out var entries);
                logTopicCategories.TryGetValue(c.Name, out var cat);
                logTopics[c.Name] = new DaedalusLogTopic(
                    c.Name,
                    c.RawValue.Trim('"'),
                    cat,
                    entries ?? (IReadOnlyList<DaedalusLogEntry>)Array.Empty<DaedalusLogEntry>(),
                    c.Location);
            }
        }

        foreach (var kvp in logEntriesByTopic)
        {
            if (!logTopics.ContainsKey(kvp.Key))
            {
                logTopicCategories.TryGetValue(kvp.Key, out var cat);
                logTopics[kvp.Key] = new DaedalusLogTopic(
                    kvp.Key,
                    kvp.Key,
                    cat,
                    kvp.Value,
                    logTopicLocations.GetValueOrDefault(kvp.Key, new DaedalusSourceLocation(rootDirectory, 1, 1)));
            }
        }

        return new DaedalusParseResult
        {
            RootDirectory = rootDirectory,
            ParsedFileCount = ordered.Count,
            Elapsed = elapsed,
            Constants = constants,
            Variables = variables,
            Functions = resolvedFunctions,
            Dialogs = dialogs,
            Npcs = npcs,
            Items = items,
            LogTopics = logTopics,
            Diagnostics = diagnostics
        };
    }

    private static int? ResolveIntConstant(string raw, Dictionary<string, DaedalusConstantDecl> constants)
    {
        if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int direct))
            return direct;

        if (raw.Equals("TRUE", StringComparison.OrdinalIgnoreCase)) return 1;
        if (raw.Equals("FALSE", StringComparison.OrdinalIgnoreCase)) return 0;
        if (raw.Equals("LOG_RUNNING", StringComparison.OrdinalIgnoreCase)) return ZenGinArchiveConstants.LogStatusRunning;
        if (raw.Equals("LOG_SUCCESS", StringComparison.OrdinalIgnoreCase)) return ZenGinArchiveConstants.LogStatusSuccess;
        if (raw.Equals("LOG_FAILED", StringComparison.OrdinalIgnoreCase)) return ZenGinArchiveConstants.LogStatusFailed;
        if (raw.Equals("LOG_OBSOLETE", StringComparison.OrdinalIgnoreCase)) return ZenGinArchiveConstants.LogStatusObsolete;

        if (constants.TryGetValue(raw, out var decl) && decl.IntValue.HasValue)
            return decl.IntValue.Value;

        return null;
    }

    private static bool IsNpcInstance(string baseType, string instanceName, Dictionary<string, string> fields)
    {
        if (baseType.Equals("C_NPC", StringComparison.OrdinalIgnoreCase) ||
            baseType.Equals("Npc_Default", StringComparison.OrdinalIgnoreCase) ||
            baseType.StartsWith("Mst_", StringComparison.OrdinalIgnoreCase) ||
            instanceName.StartsWith("Mst_", StringComparison.OrdinalIgnoreCase))
            return true;

        return (fields.ContainsKey("name[0]") || fields.ContainsKey("name")) &&
               (fields.ContainsKey("guild") || fields.ContainsKey("id"));
    }

    private static bool IsItemInstance(string baseType, string instanceName)
    {
        if (baseType.Equals("C_Item", StringComparison.OrdinalIgnoreCase))
            return true;

        foreach (var prefix in ItemPrefixes)
        {
            if (instanceName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static bool IsTruthy(string? val)
    {
        if (string.IsNullOrWhiteSpace(val)) return false;
        return val.Equals("TRUE", StringComparison.OrdinalIgnoreCase) || val == "1";
    }

    private static int? TryParseConstInt(List<DaedalusToken> expr)
    {
        if (expr.Count == 1 && expr[0].Kind == DaedalusTokenKind.IntLiteral &&
            int.TryParse(expr[0].Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v))
            return v;

        if (expr.Count == 2 && expr[0].Kind == DaedalusTokenKind.Minus && expr[1].Kind == DaedalusTokenKind.IntLiteral &&
            int.TryParse(expr[1].Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int neg))
            return -neg;

        if (expr.Count == 1 && expr[0].Kind == DaedalusTokenKind.Identifier)
        {
            if (expr[0].Text.Equals("TRUE", StringComparison.OrdinalIgnoreCase)) return 1;
            if (expr[0].Text.Equals("FALSE", StringComparison.OrdinalIgnoreCase)) return 0;
        }

        return null;
    }

    private static string FormatArgument(List<DaedalusToken> tokens)
    {
        if (tokens.Count == 1 && tokens[0].Kind == DaedalusTokenKind.StringLiteral)
            return $"\"{tokens[0].Text}\"";
        return JoinTokens(tokens);
    }

    private static string JoinTokens(List<DaedalusToken> tokens)
    {
        if (tokens.Count == 0) return string.Empty;
        if (tokens.Count == 1) return tokens[0].Text;
        var sb = new StringBuilder();
        for (int i = 0; i < tokens.Count; i++)
        {
            if (i > 0) sb.Append(' ');
            sb.Append(tokens[i].Kind == DaedalusTokenKind.StringLiteral ? $"\"{tokens[i].Text}\"" : tokens[i].Text);
        }
        return sb.ToString();
    }

    private static void SyncToSemicolonOrTopLevel(IReadOnlyList<DaedalusToken> tokens, ref int idx)
    {
        while (idx < tokens.Count && tokens[idx].Kind != DaedalusTokenKind.EndOfFile)
        {
            if (tokens[idx].Kind == DaedalusTokenKind.Semicolon)
            {
                idx++;
                return;
            }
            if (tokens[idx].Kind == DaedalusTokenKind.Identifier &&
                (tokens[idx].Text.Equals("const", StringComparison.OrdinalIgnoreCase) ||
                 tokens[idx].Text.Equals("var", StringComparison.OrdinalIgnoreCase) ||
                 tokens[idx].Text.Equals("instance", StringComparison.OrdinalIgnoreCase) ||
                 tokens[idx].Text.Equals("prototype", StringComparison.OrdinalIgnoreCase) ||
                 tokens[idx].Text.Equals("func", StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }
            idx++;
        }
    }
}
