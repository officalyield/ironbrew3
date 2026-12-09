// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details.
using System.Security.Cryptography;
using Ironbrew3.Core.Compilation.IR;
using Ironbrew3.Core.Obfuscator.Analysis;
using Ironbrew3.Core.Obfuscator.Builders.Free.Building;
using Ironbrew3.Core.Obfuscator.Builders.Free.Opcodes;
using Ironbrew3.Core.Obfuscator.Builders.Free.Opcodes.Vanilla;
using Ironbrew3.Core.Obfuscator.Builders.Free.Virtuals.Custom;
using Ironbrew3.Core.Obfuscator.IR;

namespace Ironbrew3.Core.Obfuscator.Rebuilding;

internal static class OpaqueJumper
{
    private const int MaxInsertsPerPrototype = 24;
    private const int MaxTotalInserts = 400;
    private const int InsertChancePercent = 10;

    private static readonly HashSet<Opcode> InlineDataAnchors =
    [
        Opcode.NEWCLOSURE,
        Opcode.NEWCLOSURENOUPS,
        Opcode.SUPEROP
    ];

    private static readonly HashSet<Opcode> TightFollowAnchors =
    [
        Opcode.NAMECALL,
        Opcode.FASTCALL,
        Opcode.FASTCALL1,
        Opcode.FASTCALL2,
        Opcode.FASTCALL2K,
        Opcode.FASTCALL3,
        Opcode.FORGPREP,
        Opcode.FORGPREP_NEXT,
        Opcode.FORGPREP_INEXT,
        Opcode.FORGPREP_FUNCTION,
        Opcode.FORGPREP_END
    ];

    private static readonly HashSet<Opcode> NeverPrecede =
    [
        Opcode.NOP,
        Opcode.BREAK,
        Opcode.JUMPTARGET,
        Opcode.CUSTOM,
        Opcode.DECODESTRINGS,
        Opcode.SUPEROP,
        Opcode.POLYMORPHIC,
        Opcode.CFO_JUMP,
        Opcode.CFO_JUMP_XOR,
        Opcode.CFO_OPAQUE_TRUE,
        Opcode.CFO_OPAQUE_FALSE,
        Opcode.CFO_STATE_SEED,
        Opcode.CFO_STATE_MIX,
        Opcode.CFO_DISPATCH
    ];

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

    private static int RollKey() => Ib3Random.GetInt32(1, 250);

    private static int InlineDataSlotsAfter(Instruction instruction)
    {
        if (!InlineDataAnchors.Contains(instruction.Opcode))
            return 0;

        switch (instruction.Opcode)
        {
            case Opcode.NEWCLOSURE:
            case Opcode.NEWCLOSURENOUPS:
            {
                var proto = instruction.PrototypeReference;
                if (proto?.UpvalueCount is { } n)
                    return n;
                return int.MaxValue;
            }

            case Opcode.SUPEROP:
                // Fused operands live in the aux payload; there is no inline tail to protect.
                return 0;
        }

        return 0;
    }

    private static bool CanInsertAt(List<Instruction> instructions, int insertAt)
    {
        if (insertAt <= 0 || insertAt >= instructions.Count)
            return false;

        var prev = instructions[insertAt - 1];
        var next = instructions[insertAt];

        if (NeverPrecede.Contains(prev.Opcode)) return false;
        if (!SelectiveVirtualization.AllowsFlatten(prev)) return false;
        if (SelectiveVirtualization.IsFast(next)) return false;
        if (NeverPrecede.Contains(next.Opcode)) return false;

        if (TightFollowAnchors.Contains(prev.Opcode)) return false;

        if (InlineDataAnchors.Contains(prev.Opcode)) return false;


        return true;
    }

    private static bool[] BuildSafetyMask(List<Instruction> instructions)
    {
        var blocked = new bool[instructions.Count];

        for (var i = 0; i < instructions.Count; i++)
        {
            var inst = instructions[i];
            var slots = InlineDataSlotsAfter(inst);
            if (slots == 0) continue;

            for (var k = 0; k <= slots && i + k < instructions.Count; k++)
                blocked[i + k] = true;
        }

        return blocked;
    }

    private enum InsertKind
    {
        CfoJump,
        CfoJumpXor,
        CfoOpaqueTrue,
        CfoOpaqueFalse,
        VanillaJump,
    }

    private static InsertKind RollInsertKind()
    {
        var roll = Ib3Random.GetInt32(0, 100);
        return roll switch
        {
            <  30 => InsertKind.CfoOpaqueTrue,
            <  55 => InsertKind.CfoJumpXor,
            <  75 => InsertKind.CfoJump,
            <  90 => InsertKind.CfoOpaqueFalse,
            _     => InsertKind.VanillaJump,
        };
    }

    private static Instruction BuildInsert(InsertKind kind, Instruction target, Instruction falseTarget, Prototype sourceProto, Dictionary<Opcode, Virtual> virtualMapping, HashSet<int> existingEnumMapping, List<Virtual> customs) {
        var inst = new Instruction
        {
            Source = sourceProto,
            Mutated = true,
        };

        switch (kind)
        {
            case InsertKind.CfoJump:
            {
                inst.Opcode = Opcode.CFO_JUMP;
                inst.WriteOverride = SoftInstruction.WriteType.AD;
                inst.A = 0;
                inst.JumpReference = target;
                target.BackReferences.Add(inst);
                var e = GetAvailableEnum(existingEnumMapping);
                inst.EnumOverride = e;
                inst.VirtualRef = new CFO_JUMP { Enum = e };
                customs.Add(inst.VirtualRef);
                break;
            }

            case InsertKind.CfoJumpXor:
            {
                inst.Opcode = Opcode.CFO_JUMP_XOR;
                inst.WriteOverride = SoftInstruction.WriteType.AD;
                inst.A = RollKey();
                inst.JumpReference = target;
                target.BackReferences.Add(inst);
                var e = GetAvailableEnum(existingEnumMapping);
                inst.EnumOverride = e;
                inst.VirtualRef = new CFO_JUMP_XOR { Enum = e };
                customs.Add(inst.VirtualRef);
                break;
            }

            case InsertKind.CfoOpaqueTrue:
            {
                inst.Opcode = Opcode.CFO_OPAQUE_TRUE;
                inst.WriteOverride = SoftInstruction.WriteType.AD;
                inst.A = RollKey();
                inst.JumpReference = target;
                target.BackReferences.Add(inst);
                var e = GetAvailableEnum(existingEnumMapping);
                inst.EnumOverride = e;
                inst.VirtualRef = new CFO_OPAQUE_TRUE { Enum = e };
                customs.Add(inst.VirtualRef);
                break;
            }

            case InsertKind.CfoOpaqueFalse:
            {
                inst.Opcode = Opcode.CFO_OPAQUE_FALSE;
                inst.WriteOverride = SoftInstruction.WriteType.AD;
                inst.A = RollKey();
                inst.JumpReference = falseTarget;
                falseTarget.BackReferences.Add(inst);
                var e = GetAvailableEnum(existingEnumMapping);
                inst.EnumOverride = e;
                inst.VirtualRef = new CFO_OPAQUE_FALSE { Enum = e };
                customs.Add(inst.VirtualRef);
                break;
            }

            case InsertKind.VanillaJump:
            {
                inst.Opcode = Opcode.JUMP;
                inst.WriteOverride = SoftInstruction.WriteType.AD;
                inst.A = 0;
                inst.JumpReference = target;
                target.BackReferences.Add(inst);
                if (virtualMapping.TryGetValue(Opcode.JUMP, out var jumpVirtual))
                    inst.VirtualRef = jumpVirtual;
                inst.Mutated = true;
                break;
            }

            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }

        return inst;
    }

    public static void Visit(Module module, List<Virtual> customs, Dictionary<Opcode, Virtual> instructionVirtualMapping, HashSet<int> existingEnumMapping) {
        module.AllOpcodes.Add(Opcode.CFO_JUMP);
        module.AllOpcodes.Add(Opcode.CFO_JUMP_XOR);
        module.AllOpcodes.Add(Opcode.CFO_OPAQUE_TRUE);
        module.AllOpcodes.Add(Opcode.CFO_OPAQUE_FALSE);
        module.AllOpcodes.Add(Opcode.JUMP);
        
        /* A JUMP handler must be registered for the opcode before anything is serialized: the builder
           completes the opcode -> handler mapping (with a properly assigned enum) from its reflective
           handler set, so no ad-hoc instance is created here. */

        var totalInserted = 0;

        foreach (var prototype in module.Prototypes)
        {
            if (prototype.Instructions is not { Count: > 1 } instructions)
                continue;
            if (totalInserted >= MaxTotalInserts) break;

            var safetyMask = BuildSafetyMask(instructions);

            var planned = new List<(int InsertAt, Instruction Target, Instruction FalseTarget, InsertKind Kind)>();

            var prototypeInserts = 0;

            for (var i = 1; i < instructions.Count; i++)
            {
                if (prototypeInserts >= MaxInsertsPerPrototype) break;

                if (safetyMask[i - 1]) continue;
                if (!CanInsertAt(instructions, i)) continue;
                if (Ib3Random.GetInt32(0, 100) >= InsertChancePercent) continue;

                var target = instructions[i];

                var falseTarget = instructions[
                    Ib3Random.GetInt32(0, instructions.Count)];
                if (ReferenceEquals(falseTarget, target) && instructions.Count > 1)
                    falseTarget = instructions[(instructions.IndexOf(target) + 1) % instructions.Count];

                planned.Add((i, target, falseTarget, RollInsertKind()));
                prototypeInserts++;
            }

            // reverse
            for (var p = planned.Count - 1; p >= 0; p--)
            {
                var (insertAt, target, falseTarget, kind) = planned[p];
                var newInst = BuildInsert(
                    kind, target, falseTarget, prototype,
                    instructionVirtualMapping, existingEnumMapping, customs);
                instructions.Insert(insertAt, newInst);
                totalInserted++;

#if DEBUG
                Console.WriteLine($"[CFO] inserted {kind} (op={newInst.Opcode}, enum={newInst.EnumOverride}) into {prototype.DebugName} at {insertAt}");
#endif
            }
        }

#if DEBUG
        Console.WriteLine($"[CFO] total inserts: {totalInserted}");
#endif
    }
}