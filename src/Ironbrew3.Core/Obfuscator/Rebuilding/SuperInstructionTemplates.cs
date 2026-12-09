// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details. 
using System.Text;
using Ironbrew3.Core.Compilation.IR;
using Ironbrew3.Core.Obfuscator.IR;

namespace Ironbrew3.Core.Obfuscator.Rebuilding;

/// <summary>
/// Code generation for fused super opcodes.
///
/// A fused instruction owns a payload inside its aux list. The payload is a per-build shuffled
/// packing of the original operands:
///
/// <code>
/// word 0 : A + B * 256
/// word 1 : C + (D &amp; 0xFFFF) * 256          (D sign extended again at runtime)
/// word 2 : aux count, followed by that many aux words   (only when the instruction had aux data)
/// </code>
///
/// The fused handler unpacks the words into the same <c>OP_A..OP_D</c> locals every upstream handler
/// already uses, so a handler body can be inlined verbatim and the operands never appear in the
/// instruction stream again.
/// </summary>
internal static class SuperInstructionTemplates
{
    public const int MaxOperand = 255;
    public const int MaxPayloadWords = 15;

    public static int WordsFor(Instruction instruction)
    {
        var count = 2;
        if (instruction.AuxValues is { Count: > 0 } aux)
            count += 1 + aux.Count;

        return count;
    }

    /// <summary>Packs one instruction's operands into payload words.</summary>
    public static List<uint> Pack(Instruction instruction, int payloadSalt)
    {
        var words = new List<uint>(WordsFor(instruction))
        {
            (uint)(instruction.A + instruction.B * 256),
            (uint)(instruction.C + (instruction.D & 0xFFFF) * 256)
        };

        if (instruction.AuxValues is { Count: > 0 } aux)
        {
            words.Add((uint)aux.Count);
            foreach (var value in aux)
                words.Add(value.Value + (uint)payloadSalt);
        }

        return words;
    }

    /// <summary>
    /// Emits the unpack prologue for one fused instruction. <paramref name="offset"/> is the index of
    /// the instruction's first payload word inside the super opcode aux list (1 based, as in Lua).
    /// </summary>
    public static string Prologue(int offset, Instruction instruction, int payloadSalt, out int nextOffset)
    {
        var builder = new StringBuilder();

        builder.Append($"local OP_A = auxValues[{offset}] % 256\n");
        builder.Append($"local OP_B = math_floor(auxValues[{offset}] / 256) % 256\n");
        builder.Append($"local OP_C = auxValues[{offset + 1}] % 256\n");
        /* D is a full signed 16 bit field (constant index, prototype index or small literal). Reading
           only its low byte silently truncated every operand above 255 and every negative literal. */
        builder.Append($"local OP_D = math_floor(auxValues[{offset + 1}] / 256) % 65536\n");
        builder.Append("if OP_D >= 32768 then\n    OP_D = OP_D - 65536\nend\n");

        nextOffset = offset + 2;

        if (instruction.AuxValues is { Count: > 0 } aux)
        {
            nextOffset = offset + 3 + aux.Count;

            var fields = new StringBuilder();
            for (var i = 0; i < aux.Count; i++)
            {
                if (i > 0) fields.Append(", ");
                fields.Append($"auxValues[{offset + 3 + i}] - {payloadSalt}");
            }

            builder.Append($"local auxValues = {{ {fields} }}\n");
        }

        return builder.ToString();
    }
}
