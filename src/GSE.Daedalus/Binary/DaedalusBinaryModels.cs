namespace GSE.Daedalus.Binary;

public enum DaedalusSymbolType : byte
{
    Void = 0,
    Float = 1,
    Int = 2,
    String = 3,
    Class = 4,
    Func = 5,
    Prototype = 6,
    Instance = 7
}

[Flags]
public enum DaedalusSymbolFlags : byte
{
    None = 0,
    Const = 1 << 0,     // 0x01
    Return = 1 << 1,    // 0x02
    ClassVar = 1 << 2,  // 0x04
    External = 1 << 3,  // 0x08
    Merged = 1 << 4     // 0x10
}

public enum DaedalusOpcode : byte
{
    Add = 0,               // +
    Sub = 1,               // -
    Mul = 2,               // *
    Div = 3,               // /
    Mod = 4,               // %
    BitOr = 5,             // |
    BitAnd = 6,            // &
    Less = 7,              // <
    Greater = 8,           // >
    AssignInt = 9,         // =
    LogOr = 11,            // ||
    LogAnd = 12,           // &&
    ShiftLeft = 13,        // <<
    ShiftRight = 14,       // >>
    LessOrEqual = 15,      // <=
    Equal = 16,            // ==
    NotEqual = 17,         // !=
    GreaterOrEqual = 18,   // >=
    AddAssign = 19,        // +=
    SubAssign = 20,        // -=
    MulAssign = 21,        // *=
    DivAssign = 22,        // /=
    UnaryPlus = 30,        // +x
    UnaryMinus = 31,       // -x
    UnaryNot = 32,         // !x
    UnaryBitNot = 33,      // ~x
    Return = 60,           // RET (1 Byte)
    Call = 61,             // CALL <int32 addr> (5 Bytes)
    CallExternal = 62,     // CALLEXTERN <int32 symIdx> (5 Bytes)
    PopInt = 63,           // POPINT (1 Byte)
    PushInt = 64,          // PUSHINT <int32 val> (5 Bytes)
    PushVar = 65,          // PUSHVAR <int32 symIdx> (5 Bytes)
    PushString = 66,       // PUSHSTR (1 Byte, Legacy)
    PushInstance = 67,     // PUSHINST <int32 symIdx> (5 Bytes)
    PushIndex = 68,        // PUSHINDEX <int32 symIdx> (5 Bytes)
    PopVar = 69,           // POPVAR (1 Byte)
    AssignString = 70,     // ASSIGNSTR (1 Byte)
    AssignStringRef = 71,  // ASSIGNSTRP (1 Byte)
    AssignFunc = 72,       // ASSIGNFUNC (1 Byte)
    AssignFloat = 73,      // ASSIGNFLOAT (1 Byte)
    AssignInstance = 74,   // ASSIGNINST (1 Byte)
    Jump = 75,             // JUMP <int32 addr> (5 Bytes)
    JumpIfFalse = 76,      // JUMPF <int32 addr> (5 Bytes)
    SetInstance = 80,      // SETINSTANCE <int32 symIdx> (5 Bytes)
    PushArrayVar = 245     // PUSHVAR|ARRAY <int32 symIdx> <byte idx> (6 Bytes)
}

public sealed record DaedalusInstruction(
    int Address,
    DaedalusOpcode Opcode,
    int Operand,
    byte ArrayIndex,
    int Size);

public sealed class DaedalusBinarySymbol
{
    public required int Index { get; init; }
    public required string Name { get; init; }
    public required bool IsGenerated { get; init; } // true wenn rohes Byte 0 == 0xFF
    public required int OffsetOrReturnType { get; init; }
    public required int Count { get; init; }
    public required DaedalusSymbolType Type { get; init; }
    public required DaedalusSymbolFlags Flags { get; init; }
    public required int FileIndex { get; init; }
    public required int LineStart { get; init; }
    public required int LineCount { get; init; }
    public required int ParentIndex { get; init; }
    public int Address { get; init; } = -1;
    public int[]? IntValues { get; init; }
    public float[]? FloatValues { get; init; }
    public string[]? StringValues { get; init; }

    public bool IsConst => (Flags & DaedalusSymbolFlags.Const) != 0;
    public bool IsClassVar => (Flags & DaedalusSymbolFlags.ClassVar) != 0;
    public bool IsExternal => (Flags & DaedalusSymbolFlags.External) != 0;
    public bool HasReturn => (Flags & DaedalusSymbolFlags.Return) != 0;
}

public sealed class DaedalusBinaryScript
{
    public required byte Version { get; init; }
    public required string SourceName { get; init; }
    public required IReadOnlyList<DaedalusBinarySymbol> Symbols { get; init; }
    public required byte[] Bytecode { get; init; }
    public required IReadOnlyDictionary<int, DaedalusBinarySymbol> FunctionByAddress { get; init; }
    public required int[] SortedCodeAddresses { get; init; }
}
