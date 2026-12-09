// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details. 
using System.Security.Cryptography;
using System.Text;
using Ironbrew3.Core.Obfuscator.Analysis;
using Ironbrew3.Core.Obfuscator.Builders.Free.Building;
using Ironbrew3.Core.Obfuscator.Builders.Free.Opcodes;
using Ironbrew3.Core.Obfuscator.IR;

namespace Ironbrew3.Core.Obfuscator.Rebuilding;

/// <summary>
/// Instruction fusion / super instruction pass.
///
/// Bytecode produced by the Luau compiler is full of short idioms: <c>LOADK + CALL</c>,
/// <c>GETIMPORT + GETTABLEKS</c>, <c>MOVE + RETURN</c>, <c>ADD + SETTABLE</c>, <c>TEST + JUMP</c>.
/// Fusing a pair into one polymorphic super opcode removes the idiom from the instruction stream,
/// shrinks the dispatch count and gives the VM one more layer that a lifter has to reverse.
///
/// The pass is deliberately conservative:
///  * only straight line neighbours are fused (no jump targets, no back references),
///  * inline data owners (<c>NEWCLOSURE</c> upvalue MOVEs) are never touched,
///  * native fast-path instructions, loop bodies and engine calls are skipped,
///  * operands must fit the packed payload.
/// </summary>
internal static class SuperInstructionFuser
{
    public static bool Enabled => FeatureFlag.IsEnabled(Feature.FREE_VERSION_GENERATES_SUPERINSTRUCTIONS);

    private const int MaxFusionsPerPrototype = 32;
    private const int MaxFusions = 320;

    private static readonly Dictionary<Opcode, Opcode[]> Patterns = new()
    {
        /* calls and returns */
        [Opcode.LOADK] = [Opcode.CALL, Opcode.NAMECALL, Opcode.RETURN, Opcode.GETTABLEKS, Opcode.SETTABLEKS],
        [Opcode.MOVE] = [Opcode.RETURN, Opcode.CALL, Opcode.SETTABLE, Opcode.SETTABLEKS, Opcode.SETUPVAL],
        [Opcode.PREPVARARGS] = [Opcode.LOADK, Opcode.MOVE, Opcode.GETVARARGS],
        [Opcode.GETVARARGS] = [Opcode.CALL, Opcode.RETURN],

        /* imports and table access */
        [Opcode.GETGLOBAL] = [Opcode.GETTABLEKS, Opcode.CALL, Opcode.GETTABLE, Opcode.SETTABLEKS],
        [Opcode.GETIMPORT_2] = [Opcode.GETTABLEKS, Opcode.CALL, Opcode.SETTABLEKS],
        [Opcode.GETIMPORT_3] = [Opcode.GETTABLEKS, Opcode.CALL],
        [Opcode.GETIMPORT] = [Opcode.GETTABLEKS, Opcode.CALL],
        [Opcode.GETTABLEKS] = [Opcode.GETTABLE, Opcode.CALL, Opcode.MOVE, Opcode.GETTABLEKS],
        [Opcode.NEWTABLE] = [Opcode.SETTABLEKS, Opcode.SETLIST, Opcode.LOADK, Opcode.MOVE],

        /* arithmetic into a store */
        [Opcode.ADD] = [Opcode.SETTABLE, Opcode.SETTABLEKS, Opcode.SETTABLEN, Opcode.MOVE],
        [Opcode.SUB] = [Opcode.SETTABLE, Opcode.SETTABLEKS, Opcode.MOVE],
        [Opcode.MUL] = [Opcode.SETTABLE, Opcode.SETTABLEKS, Opcode.MOVE],
        [Opcode.ADDK] = [Opcode.SETTABLE, Opcode.SETTABLEKS, Opcode.MOVE],
        [Opcode.SUBK] = [Opcode.SETTABLE, Opcode.SETTABLEKS, Opcode.MOVE],
        [Opcode.MULK] = [Opcode.SETTABLE, Opcode.SETTABLEKS, Opcode.MOVE],

        /* comparisons */
        [Opcode.JUMPIFEQ] = [Opcode.JUMP],
        [Opcode.JUMPIFNOTEQ] = [Opcode.JUMP],
        [Opcode.JUMPIFLT] = [Opcode.JUMP],
        [Opcode.JUMPIFLE] = [Opcode.JUMP],

        /* unary chains */
        [Opcode.NOT] = [Opcode.JUMPIF, Opcode.JUMPIFNOT],
        [Opcode.LENGTH] = [Opcode.ADD, Opcode.ADDK, Opcode.MOVE, Opcode.SETTABLE],
    };

    private static readonly HashSet<Opcode> NeverFuse =
    [
        Opcode.NOP, Opcode.BREAK, Opcode.RETURN, Opcode.RETURN_MULTRET,
        Opcode.NEWCLOSURE, Opcode.NEWCLOSURENOUPS,
        Opcode.SUPEROP, Opcode.POLYMORPHIC, Opcode.CUSTOM, Opcode.DECODESTRINGS,
        Opcode.CFO_JUMP, Opcode.CFO_JUMP_XOR, Opcode.CFO_OPAQUE_TRUE, Opcode.CFO_OPAQUE_FALSE,
        Opcode.CFO_STATE_SEED, Opcode.CFO_STATE_MIX, Opcode.CFO_DISPATCH
    ];

    public static int Apply(Module module, List<Virtual> customs,
        Dictionary<Opcode, Virtual> instructionVirtualMapping, HashSet<int> existingEnumMapping)
    {
        if (!Enabled)
            return 0;

        module.AllOpcodes.Add(Opcode.SUPEROP);

        var fusions = 0;

        foreach (var prototype in module.Prototypes)
        {
            if (fusions >= MaxFusions) break;
            if (prototype.Instructions is not { Count: > 1 } instructions) continue;

            var perPrototype = 0;
            var index = 0;

            while (index + 1 < instructions.Count && perPrototype < MaxFusionsPerPrototype)
            {
                var first = instructions[index];
                var second = instructions[index + 1];

                if (!CanFuse(first) || !CanFuse(second))
                {
                    index++;
                    continue;
                }

                if (second.BackReferences.Count > 0)
                {
                    index++;
                    continue;
                }

                /* IB3_FUSE_ONLY=<OPCODE> restricts the pass to one leading opcode; it exists so a
                   misbehaving fusion pattern can be isolated on a real script instead of guessed at. */
                if (Environment.GetEnvironmentVariable("IB3_FUSE_ONLY") is { Length: > 0 } onlyOpcode &&
                    !string.Equals(first.Opcode.ToString(), onlyOpcode, StringComparison.OrdinalIgnoreCase))
                {
                    index++;
                    continue;
                }

                if (!Patterns.TryGetValue(first.Opcode, out var followers) ||
                    Array.IndexOf(followers, second.Opcode) < 0)
                {
                    index++;
                    continue;
                }

                if (!Fits(first) || !Fits(second))
                {
                    index++;
                    continue;
                }

                if (Ib3Random.GetInt32(0, 100) < 35)
                {
                    index++;
                    continue;
                }

                var fused = Fuse(prototype, first, second, instructionVirtualMapping, existingEnumMapping, customs);
                if (fused is null)
                {
                    index++;
                    continue;
                }

                instructions.RemoveRange(index, 2);
                instructions.Insert(index, fused);

                perPrototype++;
                fusions++;
                index++;
            }
        }

        /* Removing instructions shifts every absolute jump target after them, and the fused pair now
           occupies the slot of its first instruction. Both are repaired here, once, instead of leaving
           stale operands to the serializer. */
        module.FinalizeJumps();

#if DEBUG
        Console.WriteLine($"[SuperInstructionFuser] fused {fusions} pair(s)");
#endif

        return fusions;
    }

    private static bool CanFuse(Instruction instruction)
    {
        if (NeverFuse.Contains(instruction.Opcode)) return false;
        if (!SelectiveVirtualization.AllowsFusion(instruction)) return false;
        if (instruction.JumpReference is not null) return false;
        if (instruction.EnumOverride is not null) return false;
        if (instruction.Mutated) return false;
        if (instruction.VirtualRef is null) return false;
        if (!SoftInstructionTypes.TryGet(instruction.Opcode, out _)) return false;

        return true;
    }

    private static bool Fits(Instruction instruction)
    {
        if (instruction.A < 0 || instruction.A > SuperInstructionTemplates.MaxOperand) return false;
        if (instruction.B < 0 || instruction.B > SuperInstructionTemplates.MaxOperand) return false;
        if (instruction.C < 0 || instruction.C > SuperInstructionTemplates.MaxOperand) return false;
        if (instruction.D < -32768 || instruction.D > 32767) return false;

        if (instruction.AuxValues is { Count: > 0 } aux)
            return aux.Count < 8;

        return true;
    }

    private static Instruction? Fuse(Prototype prototype, Instruction first, Instruction second,
        Dictionary<Opcode, Virtual> instructionVirtualMapping, HashSet<int> existingEnumMapping, List<Virtual> customs)
    {
        var salt = Ib3Random.GetInt32(1, 4096);

        var payload = SuperInstructionTemplates.Pack(first, salt);
        payload.AddRange(SuperInstructionTemplates.Pack(second, salt));

        if (payload.Count > SuperInstructionTemplates.MaxPayloadWords)
            return null;

        var @enum = GetAvailableEnum(existingEnumMapping);

        var virtual_ = new SUPEROP
        {
            Enum = @enum,
            Instructions = [first, second],
            PayloadSalt = salt
        };

        var aux = new List<AuxValue>(payload.Count);
        foreach (var word in payload)
            aux.Add(new AuxValue(word));

        var fused = new Instruction
        {
            Opcode = Opcode.SUPEROP,
            WriteOverride = Compilation.IR.SoftInstruction.WriteType.A,
            A = payload.Count,
            AuxValues = aux,
            EnumOverride = @enum,
            VirtualRef = virtual_,
            Source = prototype,
            Mutated = true
        };

        /* Anyone jumping at the first instruction of the pair now has to jump at the super instruction
           that replaced it. The second instruction cannot be a jump target (CanFuse rejects it), so
           this is the complete retarget set. */
        foreach (var backReference in first.BackReferences)
        {
            backReference.JumpReference = fused;
            fused.BackReferences.Add(backReference);
        }

        instructionVirtualMapping[Opcode.SUPEROP] = virtual_;
        customs.Add(virtual_);

        return fused;
    }

    private static int GetAvailableEnum(HashSet<int> existingEnumMapping)
    {
        int number;

        do
        {
            number = Ib3Random.GetInt32(0, Ib3Random.EnumSpace);
        } while (existingEnumMapping.Contains(number));

        existingEnumMapping.Add(number);
        return number;
    }
}

/// <summary>Small helper so fusion can reject opcodes the VM table does not know.</summary>
internal static class SoftInstructionTypes
{
    public static bool TryGet(Opcode opcode, out Compilation.IR.SoftInstruction.OpcodeData data)
    {
        if (Compilation.IR.SoftInstruction.TypeMapping.TryGetValue(opcode, out data))
            return true;

        // Custom opcodes are not part of the Luau table; treat them as "no layout" and skip.
        return false;
    }
}
