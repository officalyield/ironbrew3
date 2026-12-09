// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details.
using System.Security.Cryptography;
using Ironbrew3.Core.Compilation.IR;
using Ironbrew3.Core.Obfuscator.Analysis;
using Ironbrew3.Core.Obfuscator.Builders.Free.Building;
using Ironbrew3.Core.Obfuscator.Builders.Free.Opcodes;
using Ironbrew3.Core.Obfuscator.Builders.Free.Virtuals.Custom;
using Ironbrew3.Core.Obfuscator.IR;

namespace Ironbrew3.Core.Obfuscator.Rebuilding;

internal static class StateMachineCFO
{
    private const int MinBlockSize         = 4;
    private const int MinMixSites          = 1;
    private const int MaxMixSites          = 3;
    private const int MinDispatchSlots     = 3;
    private const int MaxDispatchSlots     = 6;
    private const int MaxFlattensPerProto  = 24;
    private const int MaxFlattensModule    = 400;
    private const int FlattenChancePercent = 60;

    private static readonly HashSet<Opcode> ForbiddenInsideBlock =
    [
        Opcode.NEWCLOSURE, Opcode.NEWCLOSURENOUPS,
        Opcode.NAMECALL,
        Opcode.FASTCALL, Opcode.FASTCALL1, Opcode.FASTCALL2, Opcode.FASTCALL2K, Opcode.FASTCALL3,
        Opcode.FORGPREP, Opcode.FORGPREP_INEXT, Opcode.FORGPREP_NEXT,
        Opcode.FORGPREP_FUNCTION, Opcode.FORGPREP_END,
        Opcode.FORGLOOP, Opcode.FORGLOOP_DEFAULT, Opcode.FORGLOOP_GENERIC,
        Opcode.FORNPREP, Opcode.FORNLOOP,
        Opcode.SUPEROP,
        Opcode.POLYMORPHIC,
        Opcode.DECODESTRINGS, Opcode.CUSTOM,
        Opcode.CFO_JUMP, Opcode.CFO_JUMP_XOR,
        Opcode.CFO_OPAQUE_TRUE, Opcode.CFO_OPAQUE_FALSE,
        Opcode.CFO_STATE_SEED, Opcode.CFO_STATE_MIX, Opcode.CFO_DISPATCH
    ];

    private static readonly HashSet<Opcode> BlockTerminators =
    [
        Opcode.JUMP, Opcode.JUMPBACK,
        Opcode.JUMPIF, Opcode.JUMPIFNOT,
        Opcode.JUMPIFEQ, Opcode.JUMPIFLE, Opcode.JUMPIFLT,
        Opcode.JUMPIFNOTEQ, Opcode.JUMPIFNOTLE, Opcode.JUMPIFNOTLT,
        Opcode.JUMPX, Opcode.JUMPXEQKNIL_0, Opcode.JUMPXEQKNIL_1,
        Opcode.JUMPXEQKB_0_0, Opcode.JUMPXEQKB_0_1, Opcode.JUMPXEQKB_1_0, Opcode.JUMPXEQKB_1_1,
        Opcode.JUMPXEQKN_0, Opcode.JUMPXEQKN_1, Opcode.JUMPXEQKS_0, Opcode.JUMPXEQKS_1,
        Opcode.JUMPLOADB, Opcode.JUMPLOADB_TRUE, Opcode.JUMPLOADB_FALSE,
        Opcode.RETURN, Opcode.RETURN_MULTRET,
        Opcode.FORNPREP, Opcode.FORNLOOP,
        Opcode.FORGLOOP, Opcode.FORGLOOP_DEFAULT, Opcode.FORGLOOP_GENERIC,
        Opcode.FORGPREP, Opcode.FORGPREP_INEXT, Opcode.FORGPREP_NEXT,
        Opcode.FORGPREP_FUNCTION, Opcode.FORGPREP_END,
        Opcode.CFO_JUMP, Opcode.CFO_JUMP_XOR,
        Opcode.CFO_OPAQUE_TRUE, Opcode.CFO_OPAQUE_FALSE
    ];

    private sealed class Block
    {
        public int Start;
        public int End;
        public Instruction Terminator => _terminator!;
        private Instruction? _terminator;

        public Block(int start, int end, Instruction terminator)
        {
            Start = start;
            End = end;
            _terminator = terminator;
        }

        public bool IsFlattenable(List<Instruction> insts)
        {
            if (End - Start < MinBlockSize) return false;
            if (Terminator.Opcode != Opcode.JUMP &&
                Terminator.Opcode != Opcode.CFO_JUMP &&
                Terminator.Opcode != Opcode.CFO_JUMP_XOR)
                return false;

            for (var probe = Math.Max(0, Start - 11); probe < End; probe++)
            {
                if (insts[probe].Opcode != Opcode.SUPEROP) continue;
                if (insts[probe].VirtualRef is not SUPEROP s) continue;
                var runEnd = probe + s.Instructions.Count;
                if (runEnd >= Start && probe < End)
                    return false;
            }

            for (var i = Start; i < End - 1; i++)
            {
                if (!SelectiveVirtualization.AllowsFlatten(insts[i]))
                    return false;
                if (ForbiddenInsideBlock.Contains(insts[i].Opcode))
                    return false;
                if (i > Start && insts[i].BackReferences.Count > 0)
                    return false;
            }
            return true;
        }
    }

    private static List<Block> FindBlocks(List<Instruction> insts)
    {
        var blocks = new List<Block>();
        var start = 0;

        for (var i = 0; i < insts.Count; i++)
        {
            var inst = insts[i];
            var isTerminator = BlockTerminators.Contains(inst.Opcode);
            var nextIsTarget = i + 1 < insts.Count && insts[i + 1].BackReferences.Count > 0;

            if (isTerminator)
            {
                blocks.Add(new Block(start, i + 1, inst));
                start = i + 1;
            }
            else if (nextIsTarget)
            {
                blocks.Add(new Block(start, i + 1, inst));
                start = i + 1;
            }
        }

        if (start < insts.Count)
        {
            blocks.Add(new Block(start, insts.Count, insts[^1]));
        }

        return blocks;
    }

    private static uint Seed(int a, int d) => MbaObfuscator.Seed((uint)a, (uint)d);

    /* Kept identical to MbaRewriter.StateMix so the C# verifier and the emitted handler agree. */
    private static uint ApplyMix(uint vstate, int b, int a, int d) => MbaObfuscator.Mix(vstate, b, a, d);

    private static uint Rand32() => (uint)Ib3Random.GetInt32(1, int.MaxValue);
    private static int  RandInt(int lo, int hi) => Ib3Random.GetInt32(lo, hi);

    private static CFO_STATE_SEED? _seedVirtual;
    private static CFO_STATE_MIX?  _mixVirtual;
    private static CFO_DISPATCH?   _dispatchVirtual;

    private static Instruction MakeStateSeed(uint seed, Prototype proto)
    {
        return new Instruction
        {
            Opcode = Opcode.CFO_STATE_SEED,
            WriteOverride = SoftInstruction.WriteType.AD,
            A = (int)((seed >> 16) & 0xFFFF),
            D = (int)(seed & 0xFFFF),
            EnumOverride = _seedVirtual!.Enum,
            VirtualRef = _seedVirtual,
            Source = proto,
            Mutated = true,
        };
    }

    private static Instruction MakeStateMix(int b, int a, int d, Prototype proto)
    {
        return new Instruction
        {
            Opcode = Opcode.CFO_STATE_MIX,
            WriteOverride = SoftInstruction.WriteType.ABC, // we need B accessible
            A = a,
            B = b,
            C = 0,
            D = d,
            EnumOverride = _mixVirtual!.Enum,
            VirtualRef = _mixVirtual,
            Source = proto,
            Mutated = true,
        };
    }

    private static Instruction MakeDispatch(int key, int slots, List<Instruction> targets, Prototype proto)
    {
        var aux = new List<AuxValue>(slots);
        for (var i = 0; i < slots; i++) aux.Add(new AuxValue(0));

        return new Instruction
        {
            Opcode = Opcode.CFO_DISPATCH,
            WriteOverride = SoftInstruction.WriteType.ABC,
            A = key,
            B = slots,
            C = 0,
            D = 0,
            AuxValues = aux,
            AuxJumpReferences = targets,
            EnumOverride = _dispatchVirtual!.Enum,
            VirtualRef = _dispatchVirtual,
            Source = proto,
            Mutated = true,
        };
    }

    private static int AllocateEnum(HashSet<int> map)
    {
        int n;
        do { n = Ib3Random.GetInt32(0, Ib3Random.EnumSpace); } while (map.Contains(n));
        map.Add(n);
        return n;
    }

    public static void Visit(Module module, List<Virtual> customs, Dictionary<Opcode, Virtual> instructionVirtualMapping, HashSet<int> existingEnumMapping) {
        module.AllOpcodes.Add(Opcode.CFO_STATE_SEED);
        module.AllOpcodes.Add(Opcode.CFO_STATE_MIX);
        module.AllOpcodes.Add(Opcode.CFO_DISPATCH);

        _seedVirtual     = new CFO_STATE_SEED { Enum = AllocateEnum(existingEnumMapping) };
        _mixVirtual      = new CFO_STATE_MIX  { Enum = AllocateEnum(existingEnumMapping) };
        _dispatchVirtual = new CFO_DISPATCH   { Enum = AllocateEnum(existingEnumMapping) };
        customs.Add(_seedVirtual);
        customs.Add(_mixVirtual);
        customs.Add(_dispatchVirtual);

        var totalFlattens = 0;

        foreach (var prototype in module.Prototypes)
        {
            if (totalFlattens >= MaxFlattensModule) break;
            if (prototype.Instructions is not { Count: > MinBlockSize } insts) continue;

            var blocks = FindBlocks(insts);
            var protoFlattens = 0;

            /* A flat block ends by replacing its terminator with the dispatch instruction. A decoy slot
               that pointed at some other block's terminator therefore lost its instruction as soon as
               that block was flattened (it is overwritten in place), leaving a dangling aux target.
               Terminators are never decoys. */
            var blockTerminators = new HashSet<Instruction>(ReferenceEqualityComparer.Instance);
            foreach (var b in blocks) blockTerminators.Add(b.Terminator);

            for (var bi = blocks.Count - 1; bi >= 0; bi--)
            {
                if (protoFlattens >= MaxFlattensPerProto) break;
                if (totalFlattens >= MaxFlattensModule) break;

                var block = blocks[bi];
                if (!block.IsFlattenable(insts)) continue;

                if (Ib3Random.GetInt32(0, 100) >= FlattenChancePercent) continue;

                if (TryFlatten(prototype, insts, block, blockTerminators, instructionVirtualMapping, existingEnumMapping, customs))
                {
                    protoFlattens++;
                    totalFlattens++;
                }
            }
        }

#if DEBUG
        Console.WriteLine($"[StateMachineCFO] flattened {totalFlattens} block(s)");
#endif
    }

    private static bool TryFlatten(Prototype proto, List<Instruction> insts, Block block, HashSet<Instruction> blockTerminators, Dictionary<Opcode, Virtual> instructionVirtualMapping, HashSet<int> enumMap, List<Virtual> customs) {
        var jumpInst = block.Terminator;
        if (jumpInst.JumpReference is not { } realTarget) return false;

        var seedA = RandInt(1, 0xFFFF);
        var seedD = RandInt(1, 0xFFFF);
        uint vstate = Seed(seedA, seedD);

        var eligible = new List<int>();
        for (var i = block.Start + 1; i < block.End - 1; i++)
        {
            if (ForbiddenInsideBlock.Contains(insts[i].Opcode)) continue;
            if (i + 1 < insts.Count && insts[i + 1].BackReferences.Count > 0) continue;
            eligible.Add(i + 1);
        }

        if (eligible.Count == 0) return false;

        var mixCount = Math.Min(eligible.Count, RandInt(MinMixSites, MaxMixSites + 1));

        for (var i = eligible.Count - 1; i > 0; i--)
        {
            var j = RandInt(0, i + 1);
            (eligible[i], eligible[j]) = (eligible[j], eligible[i]);
        }
        var mixSites = eligible.GetRange(0, mixCount);
        mixSites.Sort();

        var mixParams = new List<(int Pos, int B, int A, int D)>(mixCount);
        foreach (var pos in mixSites)
        {
            var b = RandInt(0, 4);
            var a = RandInt(1, 0xFFFF);
            var d = RandInt(1, 0xFFFF);
            mixParams.Add((pos, b, a, d));
            vstate = ApplyMix(vstate, b, a, d);
        }

        var slots = RandInt(MinDispatchSlots, MaxDispatchSlots + 1);

        var bogusPool = new List<Instruction>();
        for (var i = 0; i < insts.Count; i++)
        {
            var ci = insts[i];
            if (ReferenceEquals(ci, realTarget)) continue;
            if (ForbiddenInsideBlock.Contains(ci.Opcode)) continue;
            if (ci.Opcode == Opcode.NOP) continue;
            /* Never a block terminator: flattening that block overwrites it in place. */
            if (blockTerminators.Contains(ci)) continue;
            bogusPool.Add(ci);
        }

        if (bogusPool.Count < slots - 1)
        {
            while (bogusPool.Count < slots - 1) bogusPool.Add(realTarget);
        }

        for (var i = bogusPool.Count - 1; i > 0; i--)
        {
            var j = RandInt(0, i + 1);
            (bogusPool[i], bogusPool[j]) = (bogusPool[j], bogusPool[i]);
        }

        var targets = new List<Instruction>(slots);
        for (var i = 0; i < slots - 1; i++) targets.Add(bogusPool[i]);

        var realSlot = RandInt(0, slots);
        targets.Insert(realSlot, realTarget);

        var nMul = RandInt(0, 256);
        var keyBig = vstate ^ (uint)(realSlot + nMul * slots);
        var key = unchecked((int)keyBig);

        var verifyState = Seed(seedA, seedD);
        foreach (var mp in mixParams) verifyState = ApplyMix(verifyState, mp.B, mp.A, mp.D);
        var verifySlot = (int)(((verifyState ^ keyBig) % (uint)slots));
        if (verifySlot != realSlot)
        {
#if DEBUG
            Console.WriteLine($"[StateMachineCFO] verify failed in '{proto.DebugName}': got {verifySlot}, expected {realSlot}");
#endif
            return false;
        }

        var dispatchInst = MakeDispatch(key, slots, targets, proto);
        if (jumpInst.JumpReference is { } oldTarget)
            oldTarget.BackReferences.Remove(jumpInst);
        foreach (var t in targets)
            t.BackReferences.Add(dispatchInst);
        insts[block.End - 1] = dispatchInst;

        for (var i = mixParams.Count - 1; i >= 0; i--)
        {
            var mp = mixParams[i];
            var mix = MakeStateMix(mp.B, mp.A, mp.D, proto);
            insts.Insert(mp.Pos, mix);
        }

        var seedInst = MakeStateSeed(Seed(seedA, seedD), proto);
        insts.Insert(block.Start, seedInst);

        return true;
    }
}