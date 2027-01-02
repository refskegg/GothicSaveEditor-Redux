using System.Diagnostics;
using System.Globalization;
using System.Text;
using GSE.Daedalus.Ast;

namespace GSE.Daedalus.Binary;

public interface IDaedalusBinaryDecompiler
{
    DaedalusParseResult Decompile(
        DaedalusBinaryScript binaryScript,
        DaedalusSourceKind sourceKind = DaedalusSourceKind.CompiledDat,
        IReadOnlyDictionary<string, string>? outputUnitTexts = null,
        IProgress<DaedalusParseProgress>? progress = null,
        CancellationToken ct = default);
}

public sealed class GothicDatDecompiler : IDaedalusBinaryDecompiler
{
    private const int MaxSnippetLength = 16_000;

    private enum StackValueKind
    {
        IntLiteral,
        FloatLiteral,
        StringLiteral,
        VarRef,
        InstanceRef,
        Expr,
        CallResult
    }

    private sealed record StackValue(
        StackValueKind Kind,
        string Text,
        int? IntValue,
        int? SymbolIndex,
        string? StringValue,
        IReadOnlyList<int>? ReferencedSymbolIndices = null);

    private readonly DaedalusBytecodeDisassembler _disassembler = new();
    private readonly DaedalusDecompiledCodeBuilder _codeBuilder = new();

    public DaedalusParseResult Decompile(
        DaedalusBinaryScript binaryScript,
        DaedalusSourceKind sourceKind = DaedalusSourceKind.CompiledDat,
        IReadOnlyDictionary<string, string>? outputUnitTexts = null,
        IProgress<DaedalusParseProgress>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(binaryScript);
        var sw = Stopwatch.StartNew();

        var constants = new Dictionary<string, DaedalusConstantDecl>(StringComparer.OrdinalIgnoreCase);
        var variables = new Dictionary<string, DaedalusVariableDecl>(StringComparer.OrdinalIgnoreCase);
        var functions = new Dictionary<string, DaedalusFunctionDecl>(StringComparer.OrdinalIgnoreCase);
        var dialogs = new Dictionary<string, DaedalusDialogInfo>(StringComparer.OrdinalIgnoreCase);
        var npcs = new Dictionary<string, DaedalusNpcInfo>(StringComparer.OrdinalIgnoreCase);
        var items = new Dictionary<string, DaedalusItemInfo>(StringComparer.OrdinalIgnoreCase);
        var diagnostics = new List<DaedalusParseDiagnostic>();
        var topicTitleToKey = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        IReadOnlyList<DaedalusBinarySymbol> symbols = binaryScript.Symbols;

        // Schritt A: Konstanten & globale Variablen
        foreach (DaedalusBinarySymbol sym in symbols)
        {
            if (sym.IsGenerated || sym.IsClassVar || sym.ParentIndex != -1 || string.IsNullOrWhiteSpace(sym.Name))
                continue;

            var loc = MakeLocation(binaryScript.SourceName, sym);

            if (sym.IsConst)
            {
                if (sym.Type == DaedalusSymbolType.Int)
                {
                    int val = sym.IntValues is { Length: > 0 } ? sym.IntValues[0] : 0;
                    constants[sym.Name] = new DaedalusConstantDecl(
                        sym.Name, "int", val.ToString(CultureInfo.InvariantCulture), val, loc);
                }
                else if (sym.Type == DaedalusSymbolType.Float)
                {
                    float val = sym.FloatValues is { Length: > 0 } ? sym.FloatValues[0] : 0f;
                    constants[sym.Name] = new DaedalusConstantDecl(
                        sym.Name, "float", val.ToString(CultureInfo.InvariantCulture), null, loc);
                }
                else if (sym.Type == DaedalusSymbolType.String)
                {
                    string val = sym.StringValues is { Length: > 0 } ? sym.StringValues[0] : string.Empty;
                    constants[sym.Name] = new DaedalusConstantDecl(sym.Name, "string", val, null, loc);

                    if (sym.Name.StartsWith("TOPIC_", StringComparison.OrdinalIgnoreCase) &&
                        !string.IsNullOrEmpty(val))
                    {
                        topicTitleToKey.TryAdd(val, sym.Name);
                    }
                }
            }
            else if (sym.Type is DaedalusSymbolType.Int or DaedalusSymbolType.Float or DaedalusSymbolType.String)
            {
                string typeName = sym.Type switch
                {
                    DaedalusSymbolType.Int => "int",
                    DaedalusSymbolType.Float => "float",
                    _ => "string"
                };

                variables[sym.Name] = new DaedalusVariableDecl(
                    sym.Name,
                    typeName,
                    sym.Count > 1 ? sym.Count : null,
                    loc);
            }
        }

        // Schritt B & C & D: Funktionen und Instanzen auswerten
        int totalWork = symbols.Count;
        int processed = 0;

        foreach (DaedalusBinarySymbol sym in symbols)
        {
            processed++;
            if ((processed & 0x3FF) == 0)
            {
                ct.ThrowIfCancellationRequested();
                progress?.Report(new DaedalusParseProgress(processed, totalWork, binaryScript.SourceName));
            }

            if (sym.IsGenerated || sym.IsExternal || string.IsNullOrWhiteSpace(sym.Name))
                continue;

            if (sym.Type == DaedalusSymbolType.Func && sym.Address >= 0 && sym.Address < binaryScript.Bytecode.Length)
            {
                DaedalusFunctionDecl fnDecl = DecompileFunction(
                    binaryScript, sym, topicTitleToKey, outputUnitTexts);
                functions[sym.Name] = fnDecl;
            }
            else if (sym.Type == DaedalusSymbolType.Instance)
            {
                (string? rootClass, string? baseType) = ResolveClassHierarchy(symbols, sym);
                if (rootClass is null)
                    continue;

                if (rootClass.Equals("C_INFO", StringComparison.OrdinalIgnoreCase))
                {
                    Dictionary<string, StackValue> fields = EvaluateInstanceFields(binaryScript, sym, topicTitleToKey);
                    dialogs[sym.Name] = BuildDialogInfo(binaryScript, sym, fields);
                }
                else if (rootClass.Equals("C_NPC", StringComparison.OrdinalIgnoreCase))
                {
                    Dictionary<string, StackValue> fields = EvaluateInstanceFields(binaryScript, sym, topicTitleToKey);
                    npcs[sym.Name] = BuildNpcInfo(binaryScript, sym, baseType ?? "C_NPC", fields);
                }
                else if (rootClass.Equals("C_ITEM", StringComparison.OrdinalIgnoreCase))
                {
                    Dictionary<string, StackValue> fields = EvaluateInstanceFields(binaryScript, sym, topicTitleToKey);
                    items[sym.Name] = BuildItemInfo(binaryScript, sym, baseType ?? "C_Item", fields);
                }
            }
        }

        progress?.Report(new DaedalusParseProgress(totalWork, totalWork, binaryScript.SourceName));

        // Schritt E: LogTopics zusammenführen
        Dictionary<string, DaedalusLogTopic> logTopics = MergeLogTopics(constants, functions);

        sw.Stop();
        return new DaedalusParseResult
        {
            SourceKind = sourceKind,
            RootDirectory = binaryScript.SourceName,
            ParsedFileCount = 1,
            Elapsed = sw.Elapsed,
            Constants = constants,
            Variables = variables,
            Functions = functions,
            Dialogs = dialogs,
            Npcs = npcs,
            Items = items,
            LogTopics = logTopics,
            Diagnostics = diagnostics,
            BinaryScript = binaryScript,
            OutputUnitTexts = outputUnitTexts
        };
    }

    private DaedalusFunctionDecl DecompileFunction(
        DaedalusBinaryScript script,
        DaedalusBinarySymbol fnSym,
        IReadOnlyDictionary<string, string> topicTitleToKey,
        IReadOnlyDictionary<string, string>? outputUnitTexts)
    {
        var reads = new List<DaedalusVariableRead>();
        var writes = new List<DaedalusVariableWrite>();
        var calls = new List<DaedalusFunctionCall>();

        int endAddr = GetCodeEndAddress(script, fnSym.Address);
        IReadOnlyList<DaedalusInstruction> insns = _disassembler.DisassembleRange(script.Bytecode, fnSym.Address, endAddr);

        EvaluateInstructions(
            script,
            insns,
            Math.Max(1, fnSym.LineStart),
            topicTitleToKey,
            outputUnitTexts,
            reads,
            writes,
            calls,
            fieldAssignments: null,
            snippet: null);

        string returnType = ((DaedalusSymbolType)fnSym.OffsetOrReturnType) switch
        {
            DaedalusSymbolType.Int => "int",
            DaedalusSymbolType.Float => "float",
            DaedalusSymbolType.String => "string",
            DaedalusSymbolType.Instance => "instance",
            _ => "void"
        };

        string snippetStr = _codeBuilder.FormatFunction(script, fnSym, topicTitleToKey, outputUnitTexts, MaxSnippetLength);

        return new DaedalusFunctionDecl(
            fnSym.Name,
            returnType,
            reads,
            writes,
            calls,
            snippetStr,
            MakeLocation(script.SourceName, fnSym));
    }

    private Dictionary<string, StackValue> EvaluateInstanceFields(
        DaedalusBinaryScript script,
        DaedalusBinarySymbol instSym,
        IReadOnlyDictionary<string, string> topicTitleToKey)
    {
        var fields = new Dictionary<string, StackValue>(StringComparer.OrdinalIgnoreCase);

        // Prototyp-Init zuerst ausführen (Vererbung)
        if (instSym.ParentIndex >= 0 && instSym.ParentIndex < script.Symbols.Count)
        {
            DaedalusBinarySymbol parent = script.Symbols[instSym.ParentIndex];
            if (parent.Type == DaedalusSymbolType.Prototype &&
                parent.Address >= 0 &&
                parent.Address < script.Bytecode.Length)
            {
                int protoEnd = GetCodeEndAddress(script, parent.Address);
                var protoInsns = _disassembler.DisassembleRange(script.Bytecode, parent.Address, protoEnd);
                EvaluateInstructions(script, protoInsns, Math.Max(1, parent.LineStart), topicTitleToKey, null, null, null, null, fields, null);
            }
        }

        if (instSym.Address >= 0 && instSym.Address < script.Bytecode.Length)
        {
            int instEnd = GetCodeEndAddress(script, instSym.Address);
            var instInsns = _disassembler.DisassembleRange(script.Bytecode, instSym.Address, instEnd);
            EvaluateInstructions(script, instInsns, Math.Max(1, instSym.LineStart), topicTitleToKey, null, null, null, null, fields, null);
        }

        return fields;
    }

    private static void EvaluateInstructions(
        DaedalusBinaryScript script,
        IReadOnlyList<DaedalusInstruction> instructions,
        int baseLine,
        IReadOnlyDictionary<string, string> topicTitleToKey,
        IReadOnlyDictionary<string, string>? outputUnitTexts,
        List<DaedalusVariableRead>? reads,
        List<DaedalusVariableWrite>? writes,
        List<DaedalusFunctionCall>? calls,
        Dictionary<string, StackValue>? fieldAssignments,
        StringBuilder? snippet)
    {
        var stack = new Stack<StackValue>();
        IReadOnlyList<DaedalusBinarySymbol> symbols = script.Symbols;

        StackValue PopOrEmpty() =>
            stack.Count > 0 ? stack.Pop() : new StackValue(StackValueKind.Expr, "?", null, null, null);

        foreach (DaedalusInstruction insn in instructions)
        {
            switch (insn.Opcode)
            {
                case DaedalusOpcode.PushInt:
                    stack.Push(new StackValue(
                        StackValueKind.IntLiteral,
                        insn.Operand.ToString(CultureInfo.InvariantCulture),
                        insn.Operand,
                        null,
                        null));
                    break;

                case DaedalusOpcode.PushVar:
                case DaedalusOpcode.PushIndex:
                    PushSymbolValue(symbols, insn.Operand, arrayIndex: null, stack);
                    break;

                case DaedalusOpcode.PushArrayVar:
                    PushSymbolValue(symbols, insn.Operand, insn.ArrayIndex, stack);
                    break;

                case DaedalusOpcode.PushInstance:
                {
                    DaedalusBinarySymbol? sym = GetSymbol(symbols, insn.Operand);
                    string name = sym?.Name ?? $"inst_{insn.Operand}";
                    stack.Push(new StackValue(StackValueKind.InstanceRef, name, insn.Operand, insn.Operand, null));
                    break;
                }

                case DaedalusOpcode.PushString:
                    stack.Push(new StackValue(StackValueKind.StringLiteral, "\"\"", null, null, string.Empty));
                    break;

                case DaedalusOpcode.AssignInt:
                case DaedalusOpcode.AddAssign:
                case DaedalusOpcode.SubAssign:
                case DaedalusOpcode.MulAssign:
                case DaedalusOpcode.DivAssign:
                case DaedalusOpcode.AssignString:
                case DaedalusOpcode.AssignStringRef:
                case DaedalusOpcode.AssignFunc:
                case DaedalusOpcode.AssignFloat:
                case DaedalusOpcode.AssignInstance:
                {
                    // ZenGin-Stack-Konvention: rhs zuerst gepusht, dann lhs
                    StackValue lhs = PopOrEmpty();
                    StackValue rhs = PopOrEmpty();
                    string op = insn.Opcode switch
                    {
                        DaedalusOpcode.AddAssign => "+=",
                        DaedalusOpcode.SubAssign => "-=",
                        DaedalusOpcode.MulAssign => "*=",
                        DaedalusOpcode.DivAssign => "/=",
                        _ => "="
                    };

                    if (fieldAssignments is not null && !string.IsNullOrWhiteSpace(lhs.Text))
                    {
                        fieldAssignments[lhs.Text] = rhs;
                    }

                    if (writes is not null && lhs.SymbolIndex is int lhsIdx)
                    {
                        DaedalusBinarySymbol? lhsSym = GetSymbol(symbols, lhsIdx);
                        if (lhsSym is not null && !lhsSym.IsClassVar && !lhsSym.IsConst && lhsSym.ParentIndex == -1)
                        {
                            writes.Add(new DaedalusVariableWrite(lhsSym.Name, op, rhs.Text, rhs.IntValue, baseLine));
                        }
                    }

                    if (reads is not null)
                    {
                        if (rhs.ReferencedSymbolIndices is { Count: > 0 })
                        {
                            foreach (int rIdx in rhs.ReferencedSymbolIndices)
                            {
                                DaedalusBinarySymbol? rSym = GetSymbol(symbols, rIdx);
                                if (IsGlobalVariable(rSym))
                                    reads.Add(new DaedalusVariableRead(rSym!.Name, null, null, baseLine));
                            }
                        }
                        else if (rhs.SymbolIndex is int rIdx)
                        {
                            DaedalusBinarySymbol? rSym = GetSymbol(symbols, rIdx);
                            if (IsGlobalVariable(rSym))
                                reads.Add(new DaedalusVariableRead(rSym!.Name, null, null, baseLine));
                        }
                    }

                    AppendSnippet(snippet, $"{lhs.Text} {op} {rhs.Text};");
                    break;
                }

                case DaedalusOpcode.Equal:
                case DaedalusOpcode.NotEqual:
                case DaedalusOpcode.Less:
                case DaedalusOpcode.LessOrEqual:
                case DaedalusOpcode.Greater:
                case DaedalusOpcode.GreaterOrEqual:
                {
                    StackValue lhs = PopOrEmpty();
                    StackValue rhs = PopOrEmpty();
                    string op = insn.Opcode switch
                    {
                        DaedalusOpcode.Equal => "==",
                        DaedalusOpcode.NotEqual => "!=",
                        DaedalusOpcode.Less => "<",
                        DaedalusOpcode.LessOrEqual => "<=",
                        DaedalusOpcode.Greater => ">",
                        DaedalusOpcode.GreaterOrEqual => ">=",
                        _ => "=="
                    };

                    if (reads is not null)
                    {
                        DaedalusBinarySymbol? lhsSym = lhs.SymbolIndex is int lIdx ? GetSymbol(symbols, lIdx) : null;
                        DaedalusBinarySymbol? rhsSym = rhs.SymbolIndex is int rIdx ? GetSymbol(symbols, rIdx) : null;

                        if (IsGlobalVariable(lhsSym))
                        {
                            reads.Add(new DaedalusVariableRead(lhsSym!.Name, op, rhs.Text, baseLine));
                        }
                        else if (IsGlobalVariable(rhsSym))
                        {
                            reads.Add(new DaedalusVariableRead(rhsSym!.Name, FlipComparison(op), lhs.Text, baseLine));
                        }
                    }

                    stack.Push(new StackValue(
                        StackValueKind.Expr,
                        $"{lhs.Text} {op} {rhs.Text}",
                        null,
                        lhs.SymbolIndex ?? rhs.SymbolIndex,
                        null));
                    break;
                }

                case DaedalusOpcode.Add:
                case DaedalusOpcode.Sub:
                case DaedalusOpcode.Mul:
                case DaedalusOpcode.Div:
                case DaedalusOpcode.Mod:
                case DaedalusOpcode.BitOr:
                case DaedalusOpcode.BitAnd:
                case DaedalusOpcode.LogOr:
                case DaedalusOpcode.LogAnd:
                case DaedalusOpcode.ShiftLeft:
                case DaedalusOpcode.ShiftRight:
                {
                    StackValue lhs = PopOrEmpty();
                    StackValue rhs = PopOrEmpty();
                    string op = insn.Opcode switch
                    {
                        DaedalusOpcode.Add => "+",
                        DaedalusOpcode.Sub => "-",
                        DaedalusOpcode.Mul => "*",
                        DaedalusOpcode.Div => "/",
                        DaedalusOpcode.Mod => "%",
                        DaedalusOpcode.BitOr => "|",
                        DaedalusOpcode.BitAnd => "&",
                        DaedalusOpcode.LogOr => "||",
                        DaedalusOpcode.LogAnd => "&&",
                        DaedalusOpcode.ShiftLeft => "<<",
                        DaedalusOpcode.ShiftRight => ">>",
                        _ => "+"
                    };
                    if (reads is not null && insn.Opcode is DaedalusOpcode.LogAnd or DaedalusOpcode.LogOr)
                    {
                        RecordBooleanConditionRead(lhs, symbols, reads, baseLine);
                        RecordBooleanConditionRead(rhs, symbols, reads, baseLine);
                    }
                    List<int>? refSymbols = CollectSymbolIndices(lhs, rhs);
                    stack.Push(new StackValue(StackValueKind.Expr, $"({lhs.Text} {op} {rhs.Text})", null, null, null, refSymbols));
                    break;
                }

                case DaedalusOpcode.UnaryPlus:
                case DaedalusOpcode.UnaryMinus:
                case DaedalusOpcode.UnaryNot:
                case DaedalusOpcode.UnaryBitNot:
                {
                    StackValue val = PopOrEmpty();
                    string op = insn.Opcode switch
                    {
                        DaedalusOpcode.UnaryPlus => "+",
                        DaedalusOpcode.UnaryMinus => "-",
                        DaedalusOpcode.UnaryNot => "!",
                        DaedalusOpcode.UnaryBitNot => "~",
                        _ => "!"
                    };
                    int? negInt = insn.Opcode == DaedalusOpcode.UnaryMinus && val.IntValue.HasValue
                        ? -val.IntValue.Value
                        : null;
                    stack.Push(new StackValue(
                        StackValueKind.Expr,
                        $"{op}{val.Text}",
                        negInt,
                        val.SymbolIndex,
                        null,
                        val.ReferencedSymbolIndices));
                    break;
                }

                case DaedalusOpcode.JumpIfFalse:
                {
                    if (stack.Count > 0)
                    {
                        StackValue cond = stack.Pop();
                        if (reads is not null && cond.SymbolIndex is int cIdx)
                        {
                            DaedalusBinarySymbol? cSym = GetSymbol(symbols, cIdx);
                            if (IsGlobalVariable(cSym))
                            {
                                if (cond.Kind == StackValueKind.VarRef)
                                    reads.Add(new DaedalusVariableRead(cSym!.Name, "!=", "0", baseLine));
                                else if (cond.Kind == StackValueKind.Expr && cond.Text.StartsWith('!'))
                                    reads.Add(new DaedalusVariableRead(cSym!.Name, "==", "0", baseLine));
                            }
                        }
                        AppendSnippet(snippet, $"if ({cond.Text})");
                    }
                    break;
                }

                case DaedalusOpcode.Call:
                case DaedalusOpcode.CallExternal:
                {
                    DaedalusBinarySymbol? fnSym = insn.Opcode == DaedalusOpcode.Call
                        ? (script.FunctionByAddress.TryGetValue(insn.Operand, out var f) ? f : null)
                        : GetSymbol(symbols, insn.Operand);

                    int argCount = fnSym?.Count ?? 0;
                    var args = new StackValue[argCount];
                    for (int a = argCount - 1; a >= 0; a--)
                        args[a] = PopOrEmpty();

                    string rawFnName = fnSym?.Name ?? $"func_0x{insn.Operand:X}";
                    string[] argTexts = ResolveCallArguments(script, rawFnName, args, topicTitleToKey);

                    if (calls is not null && fnSym is not null)
                    {
                        string normalizedName = rawFnName.Equals("Log_AddEntry", StringComparison.OrdinalIgnoreCase)
                            ? "B_LogEntry"
                            : rawFnName;
                        calls.Add(new DaedalusFunctionCall(normalizedName, argTexts, baseLine));
                    }

                    string callLine = $"{rawFnName}({string.Join(", ", argTexts)});";
                    if (snippet is not null &&
                        rawFnName.Equals("AI_Output", StringComparison.OrdinalIgnoreCase) &&
                        argTexts.Length >= 3 &&
                        outputUnitTexts is not null)
                    {
                        string ouKey = argTexts[2].Trim('"');
                        if (outputUnitTexts.TryGetValue(ouKey, out string? ouText))
                            callLine += $" // \"{ouText}\"";
                    }
                    AppendSnippet(snippet, callLine);

                    if (fnSym is not null && (fnSym.HasReturn || fnSym.OffsetOrReturnType != 0))
                    {
                        stack.Push(new StackValue(
                            StackValueKind.CallResult,
                            $"{rawFnName}({string.Join(", ", argTexts)})",
                            null,
                            null,
                            null));
                    }
                    break;
                }

                case DaedalusOpcode.PopInt:
                case DaedalusOpcode.PopVar:
                    if (stack.Count > 0)
                        stack.Pop();
                    break;

                case DaedalusOpcode.Return:
                    if (stack.Count > 0)
                        AppendSnippet(snippet, $"return {stack.Pop().Text};");
                    else
                        AppendSnippet(snippet, "return;");
                    break;
            }
        }
    }

    private static string[] ResolveCallArguments(
        DaedalusBinaryScript script,
        string fnName,
        StackValue[] args,
        IReadOnlyDictionary<string, string> topicTitleToKey)
    {
        var result = new string[args.Length];
        for (int i = 0; i < args.Length; i++)
            result[i] = args[i].StringValue is not null && args[i].Kind == StackValueKind.StringLiteral
                ? args[i].StringValue!
                : args[i].Text;

        IReadOnlyList<DaedalusBinarySymbol> symbols = script.Symbols;

        if (fnName.Equals("Npc_KnowsInfo", StringComparison.OrdinalIgnoreCase) && args.Length >= 2)
        {
            result[1] = ResolveSymbolNameByIndex(symbols, args[1], DaedalusSymbolType.Instance) ?? result[1];
        }
        else if ((fnName.Equals("Npc_HasItems", StringComparison.OrdinalIgnoreCase) ||
                  fnName.Equals("CreateInvItems", StringComparison.OrdinalIgnoreCase) ||
                  fnName.Equals("CreateInvItem", StringComparison.OrdinalIgnoreCase)) && args.Length >= 2)
        {
            result[1] = ResolveSymbolNameByIndex(symbols, args[1], DaedalusSymbolType.Instance) ?? result[1];
        }
        else if (fnName.Equals("B_GiveInvItems", StringComparison.OrdinalIgnoreCase) && args.Length >= 3)
        {
            result[2] = ResolveSymbolNameByIndex(symbols, args[2], DaedalusSymbolType.Instance) ?? result[2];
        }
        else if (fnName.Equals("Info_AddChoice", StringComparison.OrdinalIgnoreCase) && args.Length >= 3)
        {
            result[0] = ResolveSymbolNameByIndex(symbols, args[0], DaedalusSymbolType.Instance) ?? result[0];
            result[2] = ResolveFuncName(script, args[2]) ?? result[2];
        }
        else if (fnName.Equals("Npc_IsDead", StringComparison.OrdinalIgnoreCase) && args.Length >= 1)
        {
            result[0] = ResolveSymbolNameByIndex(symbols, args[0], DaedalusSymbolType.Instance) ?? result[0];
        }
        else if ((fnName.Equals("Log_CreateTopic", StringComparison.OrdinalIgnoreCase) ||
                  fnName.Equals("Log_SetTopicStatus", StringComparison.OrdinalIgnoreCase) ||
                  fnName.Equals("B_LogEntry", StringComparison.OrdinalIgnoreCase) ||
                  fnName.Equals("Log_AddEntry", StringComparison.OrdinalIgnoreCase)) && args.Length >= 1)
        {
            if (args[0].Kind == StackValueKind.StringLiteral &&
                args[0].StringValue is string title &&
                topicTitleToKey.TryGetValue(title, out string? topicKey))
            {
                result[0] = topicKey;
            }
            else if (args[0].SymbolIndex is int tIdx)
            {
                DaedalusBinarySymbol? tSym = GetSymbol(symbols, tIdx);
                if (tSym is not null && !tSym.IsGenerated && !string.IsNullOrEmpty(tSym.Name))
                    result[0] = tSym.Name;
            }
        }

        return result;
    }

    private static void RecordBooleanConditionRead(
        StackValue val,
        IReadOnlyList<DaedalusBinarySymbol> symbols,
        List<DaedalusVariableRead> reads,
        int line)
    {
        if (val.Kind == StackValueKind.VarRef && val.SymbolIndex is int idx)
        {
            DaedalusBinarySymbol? sym = GetSymbol(symbols, idx);
            if (IsGlobalVariable(sym))
                reads.Add(new DaedalusVariableRead(sym!.Name, "!=", "0", line));
        }
        else if (val.Kind == StackValueKind.Expr && val.Text.StartsWith('!') && val.SymbolIndex is int negIdx)
        {
            DaedalusBinarySymbol? sym = GetSymbol(symbols, negIdx);
            if (IsGlobalVariable(sym))
                reads.Add(new DaedalusVariableRead(sym!.Name, "==", "0", line));
        }
    }

    private static string? ResolveSymbolNameByIndex(
        IReadOnlyList<DaedalusBinarySymbol> symbols,
        StackValue val,
        DaedalusSymbolType expectedType)
    {
        int? idx = val.IntValue ?? val.SymbolIndex;
        if (idx is int i && i >= 0 && i < symbols.Count)
        {
            DaedalusBinarySymbol sym = symbols[i];
            if (sym.Type == expectedType && !sym.IsGenerated && !string.IsNullOrEmpty(sym.Name))
                return sym.Name;
        }
        return null;
    }

    private static string? ResolveFuncName(DaedalusBinaryScript script, StackValue val)
    {
        if (val.SymbolIndex is int sIdx && sIdx >= 0 && sIdx < script.Symbols.Count)
        {
            DaedalusBinarySymbol sym = script.Symbols[sIdx];
            if (sym.Type == DaedalusSymbolType.Func && !string.IsNullOrEmpty(sym.Name))
                return sym.Name;
        }

        if (val.IntValue is int iVal)
        {
            if (iVal >= 0 && iVal < script.Symbols.Count && script.Symbols[iVal].Type == DaedalusSymbolType.Func)
                return script.Symbols[iVal].Name;

            if (script.FunctionByAddress.TryGetValue(iVal, out DaedalusBinarySymbol? byAddr))
                return byAddr.Name;
        }

        return null;
    }

    private static void PushSymbolValue(
        IReadOnlyList<DaedalusBinarySymbol> symbols,
        int symbolIndex,
        byte? arrayIndex,
        Stack<StackValue> stack)
    {
        DaedalusBinarySymbol? sym = GetSymbol(symbols, symbolIndex);
        if (sym is null)
        {
            stack.Push(new StackValue(StackValueKind.VarRef, $"sym_{symbolIndex}", null, null, null));
            return;
        }

        if (sym.Type == DaedalusSymbolType.String && sym.IsGenerated && sym.StringValues is { Length: > 0 })
        {
            string s = sym.StringValues[0];
            stack.Push(new StackValue(StackValueKind.StringLiteral, $"\"{s}\"", null, sym.Index, s));
            return;
        }

        if (sym.IsConst && !sym.IsClassVar && sym.Type == DaedalusSymbolType.Int && sym.IntValues is { Length: > 0 })
        {
            int iv = sym.IntValues[0];
            stack.Push(new StackValue(StackValueKind.VarRef, sym.Name, iv, sym.Index, null));
            return;
        }

        if (sym.IsConst && !sym.IsClassVar && sym.Type == DaedalusSymbolType.String && sym.StringValues is { Length: > 0 })
        {
            stack.Push(new StackValue(StackValueKind.VarRef, sym.Name, null, sym.Index, sym.StringValues[0]));
            return;
        }

        string displayName = sym.IsClassVar ? StripClassPrefix(sym.Name) : sym.Name;
        if (arrayIndex.HasValue)
            displayName = $"{displayName}[{arrayIndex.Value}]";

        stack.Push(new StackValue(StackValueKind.VarRef, displayName, null, sym.Index, null));
    }

    private static string StripClassPrefix(string name)
    {
        int dot = name.IndexOf('.');
        return dot >= 0 && dot + 1 < name.Length ? name[(dot + 1)..] : name;
    }

    private static bool IsGlobalVariable(DaedalusBinarySymbol? sym) =>
        sym is not null && !sym.IsGenerated && !sym.IsClassVar && !sym.IsConst && sym.ParentIndex == -1;

    private static DaedalusBinarySymbol? GetSymbol(IReadOnlyList<DaedalusBinarySymbol> symbols, int index) =>
        index >= 0 && index < symbols.Count ? symbols[index] : null;

    private static int GetCodeEndAddress(DaedalusBinaryScript script, int startAddress)
    {
        int idx = Array.BinarySearch(script.SortedCodeAddresses, startAddress);
        if (idx >= 0 && idx + 1 < script.SortedCodeAddresses.Length)
            return script.SortedCodeAddresses[idx + 1];

        for (int i = 0; i < script.SortedCodeAddresses.Length; i++)
        {
            if (script.SortedCodeAddresses[i] > startAddress)
                return script.SortedCodeAddresses[i];
        }

        return script.Bytecode.Length;
    }

    private static (string? RootClass, string? BaseType) ResolveClassHierarchy(
        IReadOnlyList<DaedalusBinarySymbol> symbols,
        DaedalusBinarySymbol sym)
    {
        string? baseType = sym.ParentIndex >= 0 && sym.ParentIndex < symbols.Count
            ? symbols[sym.ParentIndex].Name
            : null;

        int currentIdx = sym.ParentIndex;
        for (int step = 0; step < 16 && currentIdx >= 0 && currentIdx < symbols.Count; step++)
        {
            DaedalusBinarySymbol cur = symbols[currentIdx];
            if (cur.Type == DaedalusSymbolType.Class)
                return (cur.Name, baseType);
            currentIdx = cur.ParentIndex;
        }

        return (null, baseType);
    }

    private static DaedalusDialogInfo BuildDialogInfo(
        DaedalusBinaryScript script,
        DaedalusBinarySymbol sym,
        Dictionary<string, StackValue> fields)
    {
        string npc = ResolveFieldAsSymbol(script, fields, "NPC", DaedalusSymbolType.Instance) ?? string.Empty;
        int? nr = fields.TryGetValue("NR", out var nrVal) ? nrVal.IntValue : null;
        string? cond = ResolveFieldAsFunc(script, fields, "CONDITION");
        string? info = ResolveFieldAsFunc(script, fields, "INFORMATION");
        string? desc = fields.TryGetValue("DESCRIPTION", out var dVal) ? (dVal.StringValue ?? dVal.Text.Trim('"')) : null;
        bool permanent = fields.TryGetValue("PERMANENT", out var pVal) && (pVal.IntValue ?? 0) != 0;
        bool important = fields.TryGetValue("IMPORTANT", out var iVal) && (iVal.IntValue ?? 0) != 0;

        return new DaedalusDialogInfo(
            sym.Name,
            npc,
            nr,
            cond,
            info,
            desc,
            permanent,
            important,
            MakeLocation(script.SourceName, sym));
    }

    private static DaedalusNpcInfo BuildNpcInfo(
        DaedalusBinaryScript script,
        DaedalusBinarySymbol sym,
        string baseType,
        Dictionary<string, StackValue> fields)
    {
        string displayName = sym.Name;
        if (fields.TryGetValue("NAME[0]", out var n0) && !string.IsNullOrWhiteSpace(n0.StringValue ?? n0.Text))
            displayName = n0.StringValue ?? n0.Text.Trim('"');
        else if (fields.TryGetValue("NAME", out var n) && !string.IsNullOrWhiteSpace(n.StringValue ?? n.Text))
            displayName = n.StringValue ?? n.Text.Trim('"');

        int? id = fields.TryGetValue("ID", out var idVal) ? idVal.IntValue : null;

        return new DaedalusNpcInfo(sym.Name, displayName, baseType, id, MakeLocation(script.SourceName, sym));
    }

    private static DaedalusItemInfo BuildItemInfo(
        DaedalusBinaryScript script,
        DaedalusBinarySymbol sym,
        string baseType,
        Dictionary<string, StackValue> fields)
    {
        string displayName = sym.Name;
        if (fields.TryGetValue("NAME", out var n) && !string.IsNullOrWhiteSpace(n.StringValue ?? n.Text))
            displayName = n.StringValue ?? n.Text.Trim('"');

        string? desc = fields.TryGetValue("DESCRIPTION", out var d)
            ? (d.StringValue ?? d.Text.Trim('"'))
            : null;

        return new DaedalusItemInfo(sym.Name, displayName, desc, baseType, MakeLocation(script.SourceName, sym));
    }

    private static string? ResolveFieldAsSymbol(
        DaedalusBinaryScript script,
        Dictionary<string, StackValue> fields,
        string fieldName,
        DaedalusSymbolType expectedType)
    {
        if (!fields.TryGetValue(fieldName, out StackValue? val))
            return null;

        return ResolveSymbolNameByIndex(script.Symbols, val, expectedType) ?? val.Text;
    }

    private static string? ResolveFieldAsFunc(
        DaedalusBinaryScript script,
        Dictionary<string, StackValue> fields,
        string fieldName)
    {
        if (!fields.TryGetValue(fieldName, out StackValue? val))
            return null;

        return ResolveFuncName(script, val) ?? val.Text;
    }

    private static Dictionary<string, DaedalusLogTopic> MergeLogTopics(
        Dictionary<string, DaedalusConstantDecl> constants,
        Dictionary<string, DaedalusFunctionDecl> functions)
    {
        var topics = new Dictionary<string, DaedalusLogTopic>(StringComparer.OrdinalIgnoreCase);
        var entriesByTopic = new Dictionary<string, List<DaedalusLogEntry>>(StringComparer.OrdinalIgnoreCase);
        var categoryByTopic = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (DaedalusConstantDecl c in constants.Values)
        {
            if (c.Name.StartsWith("TOPIC_", StringComparison.OrdinalIgnoreCase))
            {
                topics[c.Name] = new DaedalusLogTopic(
                    c.Name,
                    c.RawValue,
                    null,
                    Array.Empty<DaedalusLogEntry>(),
                    c.Location);
            }
        }

        foreach (DaedalusFunctionDecl fn in functions.Values)
        {
            foreach (DaedalusFunctionCall call in fn.Calls)
            {
                if (call.FunctionName.Equals("Log_CreateTopic", StringComparison.OrdinalIgnoreCase) &&
                    call.Arguments.Count >= 1)
                {
                    string key = call.Arguments[0];
                    if (call.Arguments.Count >= 2)
                        categoryByTopic[key] = call.Arguments[1];

                    if (!topics.ContainsKey(key))
                    {
                        topics[key] = new DaedalusLogTopic(
                            key, key, categoryByTopic.GetValueOrDefault(key),
                            Array.Empty<DaedalusLogEntry>(), fn.Location);
                    }
                }
                else if ((call.FunctionName.Equals("B_LogEntry", StringComparison.OrdinalIgnoreCase) ||
                          call.FunctionName.Equals("Log_AddEntry", StringComparison.OrdinalIgnoreCase)) &&
                         call.Arguments.Count >= 2)
                {
                    string key = call.Arguments[0];
                    if (!entriesByTopic.TryGetValue(key, out List<DaedalusLogEntry>? list))
                    {
                        list = new List<DaedalusLogEntry>();
                        entriesByTopic[key] = list;
                    }

                    list.Add(new DaedalusLogEntry(
                        key,
                        call.Arguments[1],
                        fn.Name,
                        fn.Location with { Line = call.Line }));
                }
            }
        }

        foreach (string key in topics.Keys.ToList())
        {
            DaedalusLogTopic existing = topics[key];
            List<DaedalusLogEntry>? list = entriesByTopic.GetValueOrDefault(key);
            string? cat = categoryByTopic.GetValueOrDefault(key) ?? existing.LogCategory;

            topics[key] = existing with
            {
                LogCategory = cat,
                Entries = list is null ? Array.Empty<DaedalusLogEntry>() : list
            };
        }

        return topics;
    }

    private static string FlipComparison(string op) => op switch
    {
        "<" => ">",
        "<=" => ">=",
        ">" => "<",
        ">=" => "<=",
        _ => op
    };

    private static void AppendSnippet(StringBuilder? sb, string line)
    {
        if (sb is not null && sb.Length < MaxSnippetLength)
            sb.AppendLine(line);
    }

    private static List<int>? CollectSymbolIndices(StackValue a, StackValue b)
    {
        List<int>? list = null;
        void AddFrom(StackValue v)
        {
            if (v.ReferencedSymbolIndices is { Count: > 0 })
            {
                list ??= [];
                list.AddRange(v.ReferencedSymbolIndices);
            }
            else if (v.SymbolIndex is int idx)
            {
                list ??= [];
                list.Add(idx);
            }
        }
        AddFrom(a);
        AddFrom(b);
        return list;
    }

    private static DaedalusSourceLocation MakeLocation(string sourceName, DaedalusBinarySymbol sym) =>
        new(sourceName, Math.Max(1, sym.LineStart), 1);
}
