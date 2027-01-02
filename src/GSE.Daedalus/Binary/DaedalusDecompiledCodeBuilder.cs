using System.Globalization;
using System.Text;

namespace GSE.Daedalus.Binary;

/// <summary>
/// Formatiert Daedalus-Binärsymbole (Funktionen, Instanzen, Prototypen, Klassen)
/// als sauber eingerückten, kompilierfähigen Daedalus-Quellcode.
/// </summary>
public sealed class DaedalusDecompiledCodeBuilder
{
    private readonly DaedalusBytecodeDisassembler _disassembler = new();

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
        string? StringValue);

    public string FormatFunction(
        DaedalusBinaryScript script,
        DaedalusBinarySymbol fnSym,
        IReadOnlyDictionary<string, string> topicTitleToKey,
        IReadOnlyDictionary<string, string>? outputUnitTexts,
        int? maxLength = null)
    {
        ArgumentNullException.ThrowIfNull(script);
        ArgumentNullException.ThrowIfNull(fnSym);

        var children = script.Symbols
            .Where(s => s.ParentIndex == fnSym.Index && !s.IsGenerated && !s.IsClassVar)
            .OrderBy(s => s.Index)
            .ToList();

        int paramCount = Math.Clamp(fnSym.Count, 0, children.Count);
        var paramList = new List<string>(paramCount);
        for (int i = 0; i < paramCount; i++)
        {
            DaedalusBinarySymbol p = children[i];
            paramList.Add($"var {FormatSymbolType(p.Type)} {StripPrefix(p.Name)}");
        }

        var sb = new StringBuilder();
        sb.Append("func ")
          .Append(FormatSymbolType((DaedalusSymbolType)fnSym.OffsetOrReturnType))
          .Append(' ')
          .Append(fnSym.Name)
          .Append('(')
          .Append(string.Join(", ", paramList))
          .AppendLine(")");
        sb.AppendLine("{");

        // Local variables (remaining children after parameters)
        for (int i = paramCount; i < children.Count; i++)
        {
            DaedalusBinarySymbol loc = children[i];
            string arraySuffix = loc.Count > 1 ? $"[{loc.Count.ToString(CultureInfo.InvariantCulture)}]" : string.Empty;
            sb.Append("    var ")
              .Append(FormatSymbolType(loc.Type))
              .Append(' ')
              .Append(StripPrefix(loc.Name))
              .Append(arraySuffix)
              .AppendLine(";");
        }

        if (children.Count > paramCount)
            sb.AppendLine();

        if (fnSym.Address >= 0 && fnSym.Address < script.Bytecode.Length)
        {
            int endAddr = GetCodeEndAddress(script, fnSym.Address);
            IReadOnlyList<DaedalusInstruction> insns = _disassembler.DisassembleRange(script.Bytecode, fnSym.Address, endAddr);
            FormatBodyInstructions(script, insns, endAddr, topicTitleToKey, outputUnitTexts, sb, maxLength);
        }

        sb.AppendLine("};");

        if (maxLength.HasValue && sb.Length > maxLength.Value)
            return sb.ToString(0, maxLength.Value);

        return sb.ToString();
    }

    public string FormatInstance(
        DaedalusBinaryScript script,
        DaedalusBinarySymbol instSym,
        IReadOnlyDictionary<string, string> topicTitleToKey,
        IReadOnlyDictionary<string, string>? outputUnitTexts)
    {
        ArgumentNullException.ThrowIfNull(script);
        ArgumentNullException.ThrowIfNull(instSym);

        string parentName = instSym.ParentIndex >= 0 && instSym.ParentIndex < script.Symbols.Count
            ? script.Symbols[instSym.ParentIndex].Name
            : "C_NPC";

        var sb = new StringBuilder();
        sb.Append("instance ")
          .Append(instSym.Name)
          .Append(" (")
          .Append(parentName)
          .AppendLine(")");
        sb.AppendLine("{");

        if (instSym.Address >= 0 && instSym.Address < script.Bytecode.Length)
        {
            int endAddr = GetCodeEndAddress(script, instSym.Address);
            IReadOnlyList<DaedalusInstruction> insns = _disassembler.DisassembleRange(script.Bytecode, instSym.Address, endAddr);
            FormatBodyInstructions(script, insns, endAddr, topicTitleToKey, outputUnitTexts, sb, maxLength: null);
        }

        sb.AppendLine("};");
        return sb.ToString();
    }

    public string FormatPrototype(
        DaedalusBinaryScript script,
        DaedalusBinarySymbol protoSym,
        IReadOnlyDictionary<string, string> topicTitleToKey,
        IReadOnlyDictionary<string, string>? outputUnitTexts)
    {
        ArgumentNullException.ThrowIfNull(script);
        ArgumentNullException.ThrowIfNull(protoSym);

        string parentName = protoSym.ParentIndex >= 0 && protoSym.ParentIndex < script.Symbols.Count
            ? script.Symbols[protoSym.ParentIndex].Name
            : "C_NPC";

        var sb = new StringBuilder();
        sb.Append("prototype ")
          .Append(protoSym.Name)
          .Append(" (")
          .Append(parentName)
          .AppendLine(")");
        sb.AppendLine("{");

        if (protoSym.Address >= 0 && protoSym.Address < script.Bytecode.Length)
        {
            int endAddr = GetCodeEndAddress(script, protoSym.Address);
            IReadOnlyList<DaedalusInstruction> insns = _disassembler.DisassembleRange(script.Bytecode, protoSym.Address, endAddr);
            FormatBodyInstructions(script, insns, endAddr, topicTitleToKey, outputUnitTexts, sb, maxLength: null);
        }

        sb.AppendLine("};");
        return sb.ToString();
    }

    public string FormatClass(DaedalusBinaryScript script, DaedalusBinarySymbol classSym)
    {
        ArgumentNullException.ThrowIfNull(script);
        ArgumentNullException.ThrowIfNull(classSym);

        var fields = script.Symbols
            .Where(s => s.ParentIndex == classSym.Index && s.IsClassVar)
            .OrderBy(s => s.OffsetOrReturnType)
            .ThenBy(s => s.Index)
            .ToList();

        var sb = new StringBuilder();
        sb.Append("class ").AppendLine(classSym.Name);
        sb.AppendLine("{");

        foreach (DaedalusBinarySymbol field in fields)
        {
            string arraySuffix = field.Count > 1 ? $"[{field.Count.ToString(CultureInfo.InvariantCulture)}]" : string.Empty;
            sb.Append("    var ")
              .Append(FormatSymbolType(field.Type))
              .Append(' ')
              .Append(StripPrefix(field.Name))
              .Append(arraySuffix)
              .AppendLine(";");
        }

        sb.AppendLine("};");
        return sb.ToString();
    }

    public static string EscapeDaedalusString(string raw)
    {
        if (string.IsNullOrEmpty(raw))
            return string.Empty;

        var sb = new StringBuilder(raw.Length);
        for (int i = 0; i < raw.Length; i++)
        {
            char c = raw[i];
            switch (c)
            {
                case '"':
                    sb.Append("\\\"");
                    break;
                case '\r':
                    if (i + 1 < raw.Length && raw[i + 1] == '\n')
                        i++;
                    sb.Append("\\n");
                    break;
                case '\n':
                    sb.Append("\\n");
                    break;
                case '\t':
                    sb.Append("\\t");
                    break;
                default:
                    sb.Append(c);
                    break;
            }
        }
        return sb.ToString();
    }

    public static string FormatSymbolType(DaedalusSymbolType type) => type switch
    {
        DaedalusSymbolType.Int => "int",
        DaedalusSymbolType.Float => "float",
        DaedalusSymbolType.String => "string",
        DaedalusSymbolType.Func => "func",
        DaedalusSymbolType.Instance => "instance",
        _ => "void"
    };

    private static void FormatBodyInstructions(
        DaedalusBinaryScript script,
        IReadOnlyList<DaedalusInstruction> instructions,
        int endAddr,
        IReadOnlyDictionary<string, string> topicTitleToKey,
        IReadOnlyDictionary<string, string>? outputUnitTexts,
        StringBuilder sb,
        int? maxLength)
    {
        var stack = new Stack<StackValue>();
        var blockEndAddresses = new Stack<int>();
        IReadOnlyList<DaedalusBinarySymbol> symbols = script.Symbols;
        int indentLevel = 1;

        StackValue PopOrEmpty() =>
            stack.Count > 0 ? stack.Pop() : new StackValue(StackValueKind.Expr, "?", null, null, null);

        void AppendIndentedLine(string line)
        {
            if (maxLength.HasValue && sb.Length >= maxLength.Value)
                return;
            for (int k = 0; k < indentLevel; k++)
                sb.Append("    ");
            sb.AppendLine(line);
        }

        foreach (DaedalusInstruction insn in instructions)
        {
            if (maxLength.HasValue && sb.Length >= maxLength.Value)
                break;

            // Close any blocks whose end address has been reached
            while (blockEndAddresses.Count > 0 && insn.Address >= blockEndAddresses.Peek())
            {
                blockEndAddresses.Pop();
                indentLevel = Math.Max(1, indentLevel - 1);
                AppendIndentedLine("};");
            }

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
                    AppendIndentedLine($"{lhs.Text} {op} {rhs.Text};");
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
                    stack.Push(new StackValue(StackValueKind.Expr, $"({lhs.Text} {op} {rhs.Text})", null, null, null));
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
                    stack.Push(new StackValue(StackValueKind.Expr, $"{op}{val.Text}", negInt, val.SymbolIndex, null));
                    break;
                }

                case DaedalusOpcode.JumpIfFalse:
                {
                    StackValue cond = stack.Count > 0 ? stack.Pop() : new StackValue(StackValueKind.Expr, "?", null, null, null);
                    AppendIndentedLine($"if ({cond.Text})");
                    AppendIndentedLine("{");
                    indentLevel++;
                    if (insn.Operand > insn.Address && insn.Operand <= endAddr)
                        blockEndAddresses.Push(insn.Operand);
                    break;
                }

                case DaedalusOpcode.Jump:
                {
                    int targetAddr = insn.Operand;
                    if (blockEndAddresses.Count > 0 &&
                        insn.Address + insn.Size == blockEndAddresses.Peek() &&
                        targetAddr > insn.Address + insn.Size &&
                        targetAddr <= endAddr)
                    {
                        blockEndAddresses.Pop();
                        indentLevel = Math.Max(1, indentLevel - 1);
                        AppendIndentedLine("}");
                        AppendIndentedLine("else");
                        AppendIndentedLine("{");
                        indentLevel++;
                        blockEndAddresses.Push(targetAddr);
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

                    string callLine = $"{rawFnName}({string.Join(", ", argTexts)});";
                    if (rawFnName.Equals("AI_Output", StringComparison.OrdinalIgnoreCase) &&
                        argTexts.Length >= 3 &&
                        outputUnitTexts is not null)
                    {
                        string ouKey = argTexts[2].Trim('"');
                        if (outputUnitTexts.TryGetValue(ouKey, out string? ouText))
                            callLine += $" // \"{ouText}\"";
                    }

                    if (fnSym is not null && (fnSym.HasReturn || fnSym.OffsetOrReturnType != 0))
                    {
                        stack.Push(new StackValue(
                            StackValueKind.CallResult,
                            $"{rawFnName}({string.Join(", ", argTexts)})",
                            null,
                            null,
                            null));
                    }
                    else
                    {
                        AppendIndentedLine(callLine);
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
                        AppendIndentedLine($"return {stack.Pop().Text};");
                    else
                        AppendIndentedLine("return;");
                    break;
            }
        }

        while (blockEndAddresses.Count > 0)
        {
            blockEndAddresses.Pop();
            indentLevel = Math.Max(1, indentLevel - 1);
            AppendIndentedLine("};");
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
                ? $"\"{EscapeDaedalusString(args[i].StringValue!)}\""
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
            stack.Push(new StackValue(StackValueKind.StringLiteral, $"\"{EscapeDaedalusString(s)}\"", null, sym.Index, s));
            return;
        }

        string name = sym.IsClassVar || sym.ParentIndex >= 0 ? StripPrefix(sym.Name) : sym.Name;
        if (arrayIndex.HasValue)
            name = $"{name}[{arrayIndex.Value}]";

        int? intVal = sym.IsConst && sym.Type == DaedalusSymbolType.Int && sym.IntValues is { Length: > 0 }
            ? sym.IntValues[Math.Min(arrayIndex ?? 0, sym.IntValues.Length - 1)]
            : null;

        stack.Push(new StackValue(StackValueKind.VarRef, name, intVal, sym.Index, null));
    }

    private static string StripPrefix(string name)
    {
        int dot = name.IndexOf('.');
        return dot >= 0 && dot + 1 < name.Length ? name[(dot + 1)..] : name;
    }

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
}
