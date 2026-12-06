using System.Buffers.Binary;

namespace GSE.Daedalus.Binary;

public sealed class DaedalusBytecodeDisassembler
{
    public IReadOnlyList<DaedalusInstruction> DisassembleRange(
        ReadOnlySpan<byte> bytecode,
        int startAddress,
        int endAddress)
    {
        int clampedStart = Math.Max(0, startAddress);
        int clampedEnd = Math.Min(endAddress, bytecode.Length);
        if (clampedStart >= clampedEnd)
            return Array.Empty<DaedalusInstruction>();

        var instructions = new List<DaedalusInstruction>();
        int addr = clampedStart;

        while (addr < clampedEnd)
        {
            byte raw = bytecode[addr];
            var opcode = (DaedalusOpcode)raw;

            if (opcode == DaedalusOpcode.PushArrayVar)
            {
                if (addr + 6 > clampedEnd)
                    break;

                int operand = BinaryPrimitives.ReadInt32LittleEndian(bytecode.Slice(addr + 1, 4));
                byte arrayIdx = bytecode[addr + 5];
                instructions.Add(new DaedalusInstruction(addr, opcode, operand, arrayIdx, 6));
                addr += 6;
            }
            else if (IsFiveByteOpcode(opcode))
            {
                if (addr + 5 > clampedEnd)
                    break;

                int operand = BinaryPrimitives.ReadInt32LittleEndian(bytecode.Slice(addr + 1, 4));
                instructions.Add(new DaedalusInstruction(addr, opcode, operand, 0, 5));
                addr += 5;
            }
            else if (IsOneByteOpcode(opcode))
            {
                instructions.Add(new DaedalusInstruction(addr, opcode, 0, 0, 1));
                addr += 1;
            }
            else
            {
                // Unbekannter Opcode -> sauber abbrechen, um Desynchronisation zu vermeiden
                break;
            }
        }

        return instructions;
    }

    private static bool IsFiveByteOpcode(DaedalusOpcode opcode) => opcode is
        DaedalusOpcode.Call or
        DaedalusOpcode.CallExternal or
        DaedalusOpcode.PushInt or
        DaedalusOpcode.PushVar or
        DaedalusOpcode.PushInstance or
        DaedalusOpcode.PushIndex or
        DaedalusOpcode.Jump or
        DaedalusOpcode.JumpIfFalse or
        DaedalusOpcode.SetInstance;

    private static bool IsOneByteOpcode(DaedalusOpcode opcode) => opcode is
        DaedalusOpcode.Add or
        DaedalusOpcode.Sub or
        DaedalusOpcode.Mul or
        DaedalusOpcode.Div or
        DaedalusOpcode.Mod or
        DaedalusOpcode.BitOr or
        DaedalusOpcode.BitAnd or
        DaedalusOpcode.Less or
        DaedalusOpcode.Greater or
        DaedalusOpcode.AssignInt or
        DaedalusOpcode.LogOr or
        DaedalusOpcode.LogAnd or
        DaedalusOpcode.ShiftLeft or
        DaedalusOpcode.ShiftRight or
        DaedalusOpcode.LessOrEqual or
        DaedalusOpcode.Equal or
        DaedalusOpcode.NotEqual or
        DaedalusOpcode.GreaterOrEqual or
        DaedalusOpcode.AddAssign or
        DaedalusOpcode.SubAssign or
        DaedalusOpcode.MulAssign or
        DaedalusOpcode.DivAssign or
        DaedalusOpcode.UnaryPlus or
        DaedalusOpcode.UnaryMinus or
        DaedalusOpcode.UnaryNot or
        DaedalusOpcode.UnaryBitNot or
        DaedalusOpcode.Return or
        DaedalusOpcode.PopInt or
        DaedalusOpcode.PushString or
        DaedalusOpcode.PopVar or
        DaedalusOpcode.AssignString or
        DaedalusOpcode.AssignStringRef or
        DaedalusOpcode.AssignFunc or
        DaedalusOpcode.AssignFloat or
        DaedalusOpcode.AssignInstance;
}
