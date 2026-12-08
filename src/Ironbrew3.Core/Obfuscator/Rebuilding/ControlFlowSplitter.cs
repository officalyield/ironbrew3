// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details. 
using System.Security.Cryptography;
using Ironbrew3.Core.Compilation.IR;
using Ironbrew3.Core.Obfuscator.Analysis;
using Ironbrew3.Core.Obfuscator.Builders.Free.Building;
using Ironbrew3.Core.Obfuscator.Builders.Free.Opcodes;
using Ironbrew3.Core.Obfuscator.Builders.Free.Virtuals.Custom;
using Ironbrew3.Core.Obfuscator.IR;

namespace Ironbrew3.Core.Obfuscator.Rebuilding;

/// <summary>
/// Control Flow Splitting (CFS).
///
/// Where flattening rewrites a whole block into a dispatcher, splitting only cuts a block apart and
/// reconnects the pieces through opaque, unconditional jumps. The instruction stream is no longer a
/// straight line, so a naive pattern matcher or deobfuscator cannot read the function linearly, while
/// the VM executes exactly the same instructions in exactly the same order.
///
/// Native fast-path instructions (<c>IB_HOT_LOOP</c>, loop bodies, engine calls) are never split, and
/// neither are instructions that own inline data (upvalue MOVEs, super opcode payloads).
/// </summary>
internal static class ControlFlowSplitter
{
    private const int MinChunkLength = 2;
    private const int MaxChunkLength = 4;
    private const int SplitChancePercent = 70;
    private const int MaxSplitsPerPrototype = 48;

    private static readonly HashSet<Opcode> NeverSplit =
    [
        Opcode.NOP, Opcode.RETURN, Opcode.RETURN_MULTRET,
        Opcode.NEWCLOSURE, Opcode.NEWCLOSURENOUPS,
        Opcode.SUPEROP, Opcode.POLYMORPHIC, Opcode.CUSTOM, Opcode.DECODESTRINGS,
        Opcode.CFO_JUMP, Opcode.CFO_JUMP_XOR, Opcode.CFO_OPAQUE_TRUE, Opcode.CFO_OPAQUE_FALSE,
        Opcode.CFO_STATE_SEED, Opcode.CFO_STATE_MIX, Opcode.CFO_DISPATCH
    ];

    public static bool Enabled => FeatureFlag.IsEnabled(Feature.FREE_VERSION_GENERATES_CFS);

    private static CFO_OPAQUE_TRUE? _splitVirtual;

    public static int Apply(Module module, List<Virtual> customs,
        Dictionary<Opcode, Virtual> instructionVirtualMapping, HashSet<int> existingEnumMapping,
        int maxPrototypes = 96)
    {
        if (!Enabled)
            return 0;

        module.AllOpcodes.Add(Opcode.CFO_OPAQUE_TRUE);

        if (!instructionVirtualMapping.ContainsKey(Opcode.CFO_OPAQUE_TRUE))
        {
            var @enum = GetAvailableEnum(existingEnumMapping);
            _splitVirtual = new CFO_OPAQUE_TRUE { Enum = @enum };
            instructionVirtualMapping[Opcode.CFO_OPAQUE_TRUE] = _splitVirtual;
            customs.Add(_splitVirtual);
        }

        var splits = 0;
        var remaining = maxPrototypes;

        foreach (var prototype in module.Prototypes)
        {
            if (remaining <= 0) break;
            if (prototype.Instructions is not { Count: > MinChunkLength + 1 } instructions) continue;

            remaining--;
            splits += SplitPrototype(prototype, instructions);
        }

        return splits;
    }

    private static int GetAvailableEnum(HashSet<int> existingEnumMapping)
    {
        int number;

        do
        {
            number = RandomNumberGenerator.GetInt32(0, 250);
        } while (existingEnumMapping.Contains(number));

        existingEnumMapping.Add(number);
        return number;
    }

    private static int SplitPrototype(Prototype prototype, List<Instruction> instructions)
    {
        ControlFlowGraph graph;
        try
        {
            graph = ControlFlowGraph.Build(prototype);
        }
        catch (Exception)
        {
            return 0;
        }

        var splits = 0;

        // Walk blocks from the back so indices before the cursor stay valid while inserting.
        for (var b = graph.Blocks.Count - 1; b >= 0; b--)
        {
            if (splits >= MaxSplitsPerPrototype) break;

            var block = graph.Blocks[b];
            if (block.IsUnreachable) continue;
            if (block.Length < MinChunkLength + 1) continue;

            // Plan cut points first; each cut becomes an opaque jump into the following chunk.
            var cuts = new List<int>();
            var cursor = block.Start + RandomNumberGenerator.GetInt32(MinChunkLength, MaxChunkLength + 1);

            while (cursor < block.End)
            {
                if (RandomNumberGenerator.GetInt32(0, 100) < SplitChancePercent)
                    cuts.Add(cursor);

                cursor += RandomNumberGenerator.GetInt32(MinChunkLength, MaxChunkLength + 1);
            }

            for (var c = cuts.Count - 1; c >= 0; c--)
            {
                var cut = cuts[c];
                if (cut <= 0 || cut >= instructions.Count) continue;
                if (graph.InlineData[cut]) continue;

                var anchor = instructions[cut - 1];
                var target = instructions[cut];

                if (NeverSplit.Contains(anchor.Opcode)) continue;
                if (NeverSplit.Contains(target.Opcode)) continue;
                if (!SelectiveVirtualization.AllowsFlatten(anchor)) continue;
                if (SelectiveVirtualization.IsFast(target)) continue;
                if (anchor.JumpReference is not null) continue;
                if (!ControlFlowGraph.FallsThrough(anchor)) continue;

                var jump = BuildOpaqueJump(target, prototype);
                instructions.Insert(cut, jump);
                splits++;
            }
        }

        return splits;
    }

    private static Instruction BuildOpaqueJump(Instruction target, Prototype prototype)
    {
        var jump = new Instruction
        {
            Opcode = Opcode.CFO_OPAQUE_TRUE,
            WriteOverride = SoftInstruction.WriteType.AD,
            A = RandomNumberGenerator.GetInt32(1, 0xFFFF),
            JumpReference = target,
            Source = prototype,
            Mutated = true,
            EnumOverride = _splitVirtual?.Enum,
            VirtualRef = _splitVirtual
        };

        target.BackReferences.Add(jump);

        return jump;
    }
}
