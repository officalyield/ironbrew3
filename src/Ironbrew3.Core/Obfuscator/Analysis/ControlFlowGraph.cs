// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details. 
using Ironbrew3.Core.Obfuscator.Builders.Free.Opcodes;
using Ironbrew3.Core.Obfuscator.IR;

namespace Ironbrew3.Core.Obfuscator.Analysis;

/// <summary>
/// Basic block / edge graph over a single lifted prototype.
///
/// The passes in <c>Ironbrew3.Core.Obfuscator.Rebuilding</c> all need the same three facts:
/// where the basic blocks start and end, which blocks can reach which, and which instruction
/// indices sit inside a loop. Building that once per prototype keeps CFF, CFS and the
/// selective-virtualization heuristics from disagreeing with each other.
/// </summary>
internal sealed class ControlFlowGraph
{
    internal sealed class BasicBlock
    {
        public int Start;
        public int End;                       // inclusive index of the terminator
        public Instruction Terminator = null!;
        public readonly List<int> Successors = new();
        public readonly List<int> Predecessors = new();
        public bool IsLoopHeader;
        public bool IsUnreachable;

        public int TerminatorIndex => End;
        public int Length => End - Start + 1;
    }

    public Prototype Prototype { get; }
    public List<Instruction> Instructions { get; }
    public List<BasicBlock> Blocks { get; } = new();
    public HashSet<int> LoopInstructions { get; } = new();

    /// <summary>(header block index, latch block index) for every natural loop found.</summary>
    public List<(int Header, int Latch)> Loops { get; } = new();

    /// <summary>Slots that belong to an instruction's inline data (upvalue MOVEs, superoperator runs).</summary>
    public bool[] InlineData { get; }

    private readonly Dictionary<Instruction, int> _indexOf = new();

    private ControlFlowGraph(Prototype prototype)
    {
        Prototype = prototype;
        Instructions = prototype.Instructions!;

        for (var i = 0; i < Instructions.Count; i++)
            _indexOf[Instructions[i]] = i;

        InlineData = BuildInlineMask(Instructions);
    }

    public static ControlFlowGraph Build(Prototype prototype) 
    {
        var graph = new ControlFlowGraph(prototype);
        graph.BuildBlocks();
        graph.BuildEdges();
        graph.FindLoops();
        return graph;
    }

    public int IndexOf(Instruction instruction) => _indexOf.TryGetValue(instruction, out var index) ? index : -1;

    public BasicBlock? BlockAt(int instructionIndex)
    {
        foreach (var block in Blocks)
        {
            if (instructionIndex >= block.Start && instructionIndex <= block.End)
                return block;
        }

        return null;
    }

    /// <summary>Number of inline data slots that follow the given instruction.</summary>
    public static int InlineDataSlots(Instruction instruction)
    {
        switch (instruction.Opcode)
        {
            case Opcode.NEWCLOSURE:
            case Opcode.NEWCLOSURENOUPS:
                return instruction.PrototypeReference?.UpvalueCount ?? 0;

            case Opcode.SUPEROP:
                return instruction.VirtualRef is SUPEROP superOp ? superOp.Instructions.Count : 0;

            default:
                return 0;
        }
    }

    private static bool[] BuildInlineMask(List<Instruction> instructions)
    {
        var mask = new bool[instructions.Count];

        for (var i = 0; i < instructions.Count; i++)
        {
            var slots = InlineDataSlots(instructions[i]);
            if (slots <= 0) continue;

            var last = Math.Min(instructions.Count - 1, i + slots);
            for (var k = i; k <= last; k++)
                mask[k] = true;
        }

        return mask;
    }

    /// <summary>True when control may continue to the next instruction after this one.</summary>
    public static bool FallsThrough(Instruction instruction)
    {
        return instruction.Opcode switch
        {
            Opcode.RETURN or Opcode.RETURN_MULTRET => false,
            Opcode.JUMP or Opcode.JUMPBACK or Opcode.JUMPX => false,
            Opcode.CFO_JUMP or Opcode.CFO_JUMP_XOR => false,
            Opcode.CFO_DISPATCH => false,
            Opcode.FORGPREP => true,
            _ => true
        };
    }

    public static bool IsConditional(Instruction instruction)
    {
        if (instruction.JumpReference is null)
            return false;

        return FallsThrough(instruction);
    }

    private void BuildBlocks()
    {
        var count = Instructions.Count;
        if (count == 0) return;

        var leaders = new SortedSet<int> { 0 };

        for (var i = 0; i < count; i++)
        {
            var instruction = Instructions[i];

            var isBranch = instruction.JumpReference is not null;
            var isReturn = instruction.Opcode is Opcode.RETURN or Opcode.RETURN_MULTRET;

            if (isBranch || isReturn)
            {
                var successors = new List<Instruction>();

                if (instruction.JumpReference is { } jump)
                    successors.Add(jump);

                if (instruction.AuxJumpReferences is { } auxJumps)
                    successors.AddRange(auxJumps);

                foreach (var successor in successors)
                {
                    var index = IndexOf(successor);
                    if (index >= 0 && !InlineData[index])
                        leaders.Add(index);
                }

                var next = i + 1 + InlineDataSlots(instruction);
                if (next < count)
                    leaders.Add(next);
            }
        }

        var ordered = leaders.Where(index => index < count && !InlineData[index]).ToList();
        if (ordered.Count == 0 || ordered[0] != 0)
            ordered.Insert(0, 0);

        for (var i = 0; i < ordered.Count; i++)
        {
            var start = ordered[i];
            var limit = i + 1 < ordered.Count ? ordered[i + 1] : count;
            var end = limit - 1;

            while (end > start && InlineData[end])
                end--;

            var block = new BasicBlock
            {
                Start = start,
                End = Math.Max(start, end),
                Terminator = Instructions[Math.Min(count - 1, Math.Max(start, end))]
            };

            Blocks.Add(block);
        }
    }

    private void BuildEdges()
    {
        foreach (var block in Blocks)
        {
            var terminator = block.Terminator;

            if (terminator.JumpReference is { } jump)
                AddEdge(block, jump);

            if (terminator.AuxJumpReferences is { } auxJumps)
            {
                foreach (var auxJump in auxJumps)
                    AddEdge(block, auxJump);
            }

            if (FallsThrough(terminator))
            {
                var next = block.TerminatorIndex + 1 + InlineDataSlots(terminator);
                if (next < Instructions.Count)
                {
                    var nextBlock = BlockAt(next);
                    if (nextBlock is not null && !block.Successors.Contains(Blocks.IndexOf(nextBlock)))
                    {
                        block.Successors.Add(Blocks.IndexOf(nextBlock));
                        nextBlock.Predecessors.Add(Blocks.IndexOf(block));
                    }
                }
            }
        }
    }

    private void AddEdge(BasicBlock from, Instruction target)
    {
        var targetIndex = IndexOf(target);
        if (targetIndex < 0) return;

        var targetBlock = BlockAt(targetIndex);
        if (targetBlock is null) return;

        var fromIndex = Blocks.IndexOf(from);
        var toIndex = Blocks.IndexOf(targetBlock);

        if (!from.Successors.Contains(toIndex))
            from.Successors.Add(toIndex);

        if (!targetBlock.Predecessors.Contains(fromIndex))
            targetBlock.Predecessors.Add(fromIndex);
    }

    /// <summary>
    /// Natural loop discovery by back edge. Every backward edge <c>latch -> header</c> yields the
    /// set of blocks that reach <c>latch</c> without leaving the region, which is a superset of the
    /// real loop body and is what the hot-path heuristics need.
    /// </summary>
    private void FindLoops()
    {
        for (var latch = 0; latch < Blocks.Count; latch++)
        {
            var latchBlock = Blocks[latch];

            foreach (var successor in latchBlock.Successors)
            {
                if (successor < latch)
                {
                    Loops.Add((successor, latch));
                    Blocks[successor].IsLoopHeader = true;
                    MarkLoopBody(successor, latch);
                    continue;
                }

                // Self loop: the latch is its own header.
                if (successor == latch)
                {
                    Loops.Add((latch, latch));
                    Blocks[latch].IsLoopHeader = true;
                    MarkLoopBody(latch, latch);
                }
            }
        }

        // A reachability pass keeps unreachable decoy blocks out of arithmetic later on.
        if (Blocks.Count == 0) return;

        var reachable = new bool[Blocks.Count];
        var worklist = new Stack<int>();
        worklist.Push(0);
        reachable[0] = true;

        while (worklist.Count > 0)
        {
            var index = worklist.Pop();
            foreach (var successor in Blocks[index].Successors)
            {
                if (reachable[successor]) continue;
                reachable[successor] = true;
                worklist.Push(successor);
            }
        }

        for (var i = 0; i < Blocks.Count; i++)
            Blocks[i].IsUnreachable = !reachable[i];
    }

    private void MarkLoopBody(int header, int latch)
    {
        if (header < 0 || latch >= Blocks.Count) return;

        var members = new HashSet<int>();
        var worklist = new Stack<int>();
        worklist.Push(latch);
        members.Add(latch);

        while (worklist.Count > 0)
        {
            var index = worklist.Pop();
            if (index == header) continue;

            foreach (var predecessor in Blocks[index].Predecessors)
            {
                if (predecessor < header) continue;
                if (!members.Add(predecessor)) continue;
                worklist.Push(predecessor);
            }
        }

        members.Add(header);

        foreach (var index in members)
        {
            var block = Blocks[index];
            for (var position = block.Start; position <= block.End && position < Instructions.Count; position++)
                LoopInstructions.Add(position);
        }
    }
}
