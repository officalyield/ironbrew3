// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details. 
using Ironbrew3.Core.Obfuscator.Analysis;
using Ironbrew3.Core.Obfuscator.IR;

namespace Ironbrew3.Core.Obfuscator.Rebuilding;

/// <summary>
/// Compiler side clean-up for the control flow passes.
///
/// Obfuscation passes add states, splits and opaque jumps; without a matching optimizer the VM pays
/// for every one of them. This pass gives the speed back where it costs nothing in security:
///
///  * dead state pruning - instructions no path can reach are removed,
///  * jump threading - <c>JUMP -&gt; JUMP</c> chains collapse onto the final target,
///  * NOP removal - including the NOPs an earlier pass left next to a jump.
///
/// Everything is linear in the instruction count (a dictionary of index to instruction plus one
/// CFG walk) so it stays cheap on megabyte sized bytecode.
/// </summary>
internal static class CffOptimizer
{
    public static bool Enabled => FeatureFlag.IsEnabled(Feature.FREE_VERSION_GENERATES_CFF_OPTIMIZER);

    private sealed class Result
    {
        public int Removed;
        public int Threaded;
    }

    public static (int Removed, int Threaded) Apply(Module module)
    {
        var total = new Result();

        if (!Enabled)
            return (0, 0);

        foreach (var prototype in module.Prototypes)
        {
            if (prototype.Instructions is not { Count: > 0 } instructions)
                continue;

            total.Threaded += ThreadJumps(prototype, instructions);
            total.Removed += PruneDeadInstructions(prototype, instructions);
            total.Removed += RemoveNops(prototype, instructions);
        }

        return (total.Removed, total.Threaded);
    }

    /// <summary>Collapse a jump that targets another jump onto the final destination.</summary>
    private static int ThreadJumps(Prototype prototype, List<Instruction> instructions)
    {
        var threaded = 0;
        var seen = new HashSet<Instruction>();

        foreach (var instruction in instructions)
        {
            if (instruction.JumpReference is not { } target)
                continue;

            var current = target;
            var guard = 0;

            while (current.Opcode is Opcode.JUMP or Opcode.CFO_JUMP &&
                   current.JumpReference is { } next &&
                   !ReferenceEquals(next, current) &&
                   guard++ < 8)
            {
                current = next;
            }

            if (ReferenceEquals(current, target))
                continue;

            if (!seen.Add(instruction))
                continue;

            /* Keep back references truthful: the old target no longer receives this edge. */
            target.BackReferences.Remove(instruction);

            instruction.JumpReference = current;
            if (!current.BackReferences.Contains(instruction))
                current.BackReferences.Add(instruction);

            threaded++;
        }

        return threaded;
    }

    /// <summary>Drop every instruction that no reachable basic block covers.</summary>
    private static int PruneDeadInstructions(Prototype prototype, List<Instruction> instructions)
    {
        if (instructions.Count < 2)
            return 0;

        ControlFlowGraph graph;
        try
        {
            graph = ControlFlowGraph.Build(prototype);
        }
        catch (Exception)
        {
            return 0;
        }

        /* Anything that is still a jump target stays, no matter what the CFG thinks. */
        var referenced = new HashSet<Instruction>();
        foreach (var instruction in instructions)
        {
            if (instruction.JumpReference is { } jump)
                referenced.Add(jump);

            if (instruction.AuxJumpReferences is { } auxJumps)
            {
                foreach (var auxJump in auxJumps)
                    referenced.Add(auxJump);
            }
        }

        var keep = new bool[instructions.Count];

        foreach (var block in graph.Blocks)
        {
            if (block.IsUnreachable)
                continue;

            for (var i = block.Start; i <= block.End; i++)
                keep[i] = true;
        }

        // The last instruction is the natural end of the prototype; never remove it.
        keep[instructions.Count - 1] = true;

        var removed = 0;

        for (var i = instructions.Count - 1; i >= 0; i--)
        {
            if (keep[i]) continue;

            var instruction = instructions[i];

            if (instruction.Opcode is Opcode.RETURN or Opcode.RETURN_MULTRET)
                continue;

            if (referenced.Contains(instruction))
                continue;

            foreach (var backReference in instruction.BackReferences)
            {
                if (ReferenceEquals(backReference.JumpReference, instruction))
                    backReference.JumpReference = null;
            }

            instructions.RemoveAt(i);
            removed++;
        }

        return removed;
    }

    private static int RemoveNops(Prototype prototype, List<Instruction> instructions)
    {
        var removed = 0;

        /* A dispatch slot (CFO_DISPATCH) or an XOR jump (CFO_JUMP_XOR) points at its targets through
           AuxJumpReferences, which does not register a back reference. Dropping such a NOP left the
           aux slot pointing at an instruction that no longer exists, and FinalizeJumps then wrote a
           target of 0 ("CFO_DISPATCH aux[1]: dangling jump target"). */
        var auxTargets = new HashSet<Instruction>();
        foreach (var instruction in instructions)
        {
            if (instruction.AuxJumpReferences is { } auxJumps)
            {
                foreach (var auxJump in auxJumps)
                    auxTargets.Add(auxJump);
            }
        }

        for (var i = instructions.Count - 1; i >= 0; i--)
        {
            var instruction = instructions[i];

            if (instruction.Opcode != Opcode.NOP)
                continue;

            if (instruction.BackReferences.Count > 0)
                continue;

            if (auxTargets.Contains(instruction))
                continue;

            instructions.RemoveAt(i);
            removed++;
        }

        return removed;
    }
}
