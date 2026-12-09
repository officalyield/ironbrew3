// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details. 
using System.Text;

namespace Ironbrew3.Core.Obfuscator.IR;

internal class Module
{
    private static readonly Encoding LuaEncoding = Encoding.GetEncoding(28591);

    /// <summary>Every opcode whose <c>D</c> operand is an absolute 1-based instruction index.</summary>
    private static readonly HashSet<Opcode> DirectJumpOpcodes = new()
    {
        Opcode.FORNLOOP_STATIC_MUTATED, Opcode.FORNLOOP, Opcode.FORNPREP, Opcode.FORGLOOP,
        Opcode.FORGLOOP_DEFAULT, Opcode.FORGLOOP_GENERIC, Opcode.FORGPREP_INEXT,
        Opcode.FORGPREP_NEXT, Opcode.FORGPREP, Opcode.FORGPREP_END,
        Opcode.JUMP, Opcode.JUMPIF, Opcode.JUMPIFNOT, Opcode.JUMPIFEQ, Opcode.JUMPIFLE,
        Opcode.JUMPIFLT, Opcode.JUMPIFNOTEQ, Opcode.JUMPIFNOTLE, Opcode.JUMPIFNOTLT,
        Opcode.JUMPXEQKNIL_0, Opcode.JUMPXEQKNIL_1, Opcode.JUMPXEQKB_0_0,
        Opcode.JUMPXEQKB_0_1, Opcode.JUMPXEQKB_1_0, Opcode.JUMPXEQKB_1_1,
        Opcode.JUMPXEQKN_0, Opcode.JUMPXEQKN_1, Opcode.JUMPXEQKS_0, Opcode.JUMPXEQKS_1,
        Opcode.CFO_JUMP, Opcode.CFO_OPAQUE_TRUE, Opcode.CFO_OPAQUE_FALSE
    };

    public Prototype InitialPrototype;
    
    public readonly List<Constant> Constants;
    public readonly List<Prototype> Prototypes;
    public int EntryPoint;

    public readonly HashSet<Opcode> AllOpcodes;
    public readonly Dictionary<object, int> ConstantsMap;
    public int? NilConstantIndex;

    public Module()
    {
        Constants = new List<Constant>();
        Prototypes = new List<Prototype>();
        AllOpcodes = new HashSet<Opcode>();
        ConstantsMap = new Dictionary<object, int>();
    }

    public void Shuffle()
    {

        Constants.ShuffleList();
        
        InitialPrototype = Prototypes[EntryPoint];
        Prototypes.ShuffleList();

        EntryPoint = Prototypes.IndexOf(InitialPrototype);
    }

    public void PrepareForLua()
    {
        foreach (var prototype in Prototypes)
        {
            var instructions = prototype.Instructions;

            foreach (var instruction in instructions!)
            {
                switch (instruction.Opcode)
                {
                    case Opcode.NEWCLOSURE:
                    {
                        instruction.D = Prototypes.IndexOf(instruction.PrototypeReference!) + 1;
                        break;
                    }

                    case Opcode.NEWCLOSURENOUPS:
                    {
                        instruction.D = Prototypes.IndexOf(instruction.PrototypeReference!) + 1;
                        break;
                    }
                    
                    // NEWCLOSURENOUPS has been transformed to NEWCLOSURE
                    case Opcode.GETGLOBAL:
                    case Opcode.SETGLOBAL:
                    case Opcode.LOADK:
                    {
                        instruction.D = Constants.IndexOf(instruction.ConstantReference!) + 1;
                        break;
                    }

                    case Opcode.GETTABLEKS:
                    case Opcode.SETTABLEKS:
                    case Opcode.NAMECALL:
                    {
                        instruction.AuxValues![0].Value = (uint)Constants.IndexOf(instruction.ConstantReference!) + 1;
                        break;
                    }

                    // Constant Reference B
                    case Opcode.SUBRK:
                    case Opcode.DIVRK:
                    {
                        instruction.B = Constants.IndexOf(instruction.ConstantReference!) + 1;
                        break;
                    }

                    // Constant Reference C
                    case Opcode.ADDK:
                    case Opcode.SUBK:
                    case Opcode.MULK:
                    case Opcode.DIVK:
                    case Opcode.MODK:
                    case Opcode.POWK:
                    case Opcode.ANDK:
                    case Opcode.ORK:
                    {
                        instruction.C = Constants.IndexOf(instruction.ConstantReference!) + 1;
                        break;
                    }

                    case Opcode.GETIMPORT_2:
                    {
                        instruction.AuxValues![0].Value = (uint)Constants.IndexOf(instruction.ConstantImports![0]) + 1;
                        instruction.AuxValues![1].Value = (uint)Constants.IndexOf(instruction.ConstantImports![1]) + 1;
                        break;
                    }

                    case Opcode.GETIMPORT_3:
                    {
                        instruction.AuxValues![0].Value = (uint)Constants.IndexOf(instruction.ConstantImports![0]) + 1;
                        instruction.AuxValues![1].Value = (uint)Constants.IndexOf(instruction.ConstantImports![1]) + 1;
                        instruction.AuxValues![2].Value = (uint)Constants.IndexOf(instruction.ConstantImports![2]) + 1;
                        break;
                    }
                    
                    // Upvalue reference
                    case Opcode.GETUPVAL:
                    case Opcode.SETUPVAL:
                    {
                        instruction.B += 1;
                        break;
                    }
                    
                    // Constant/Register aux jump D instruction
                    case Opcode.JUMPXEQKN_0:
                    case Opcode.JUMPXEQKN_1:
                    case Opcode.JUMPXEQKS_0:
                    case Opcode.JUMPXEQKS_1:
                    {
                        instruction.AuxValues![0].Value = (uint)Constants.IndexOf(instruction.ConstantReference!) + 1;
                        break;
                    }
                }
            }
        }

        FinalizeJumps();
    }

    /// <summary>
    /// Verify that every jump operand finalized by <see cref="FinalizeJumps"/> still points at an
    /// instruction that exists in its prototype, and that an invalid reference never silently
    /// serialized as <c>D = 0</c>. A dangling reference is always a compiler bug (a pass removed a
    /// target without retargeting its back references), so it is reported as a build-time failure.
    /// </summary>
    /// <summary>
    /// IB3_JUMP_DEBUG=1 diagnostic: report (to stderr) any dispatch slot whose target is no longer part
    /// of its prototype, named with the pipeline stage that produced it.
    /// </summary>
    public void DebugCheckAuxTargets(string stage)
    {
        if (Environment.GetEnvironmentVariable("IB3_JUMP_DEBUG") != "1")
            return;

        for (var pi = 0; pi < Prototypes.Count; pi++)
        {
            var instructions = Prototypes[pi].Instructions;
            if (instructions is null) continue;

            var positions = new HashSet<Instruction>(instructions, ReferenceEqualityComparer.Instance);
            for (var i = 0; i < instructions.Count; i++)
            {
                var instruction = instructions[i];
                if (instruction.AuxJumpReferences is not { } refs)
                    continue;

                for (var k = 0; k < refs.Count; k++)
                {
                    if (!positions.Contains(refs[k]))
                        Console.Error.WriteLine($"[jump-debug] after {stage}: proto {pi} ins {i} {instruction.Opcode} aux[{k}] target missing");
                }
            }
        }
    }

    public void ValidateJumps()
    {
        var problems = new List<string>();

        for (var pi = 0; pi < Prototypes.Count; pi++)
        {
            var instructions = Prototypes[pi].Instructions;
            if (instructions is null) continue;

            var positions = new Dictionary<Instruction, int>(ReferenceEqualityComparer.Instance);
            for (var i = 0; i < instructions.Count; i++)
                positions[instructions[i]] = i;

            for (var i = 0; i < instructions.Count; i++)
            {
                var instruction = instructions[i];

                if (DirectJumpOpcodes.Contains(instruction.Opcode))
                {
                    if (instruction.JumpReference is not { } target)
                    {
                        problems.Add($"proto {pi} ins {i} {instruction.Opcode}: missing jump target (D={instruction.D})");
                        continue;
                    }

                    if (!positions.TryGetValue(target, out var targetIndex))
                    {
                        problems.Add($"proto {pi} ins {i} {instruction.Opcode}: dangling jump target (removed instruction, D={instruction.D})");
                        continue;
                    }

                    if (instruction.D != targetIndex + 1)
                        problems.Add($"proto {pi} ins {i} {instruction.Opcode}: D={instruction.D} but target index is {targetIndex + 1}");
                }

                if (instruction.Opcode is Opcode.CFO_JUMP_XOR && instruction.JumpReference is not null &&
                    !positions.ContainsKey(instruction.JumpReference))
                    problems.Add($"proto {pi} ins {i} CFO_JUMP_XOR: dangling jump target (D={instruction.D})");

                if (instruction.Opcode is Opcode.CFO_DISPATCH && instruction.AuxJumpReferences is { } auxRefs)
                {
                    for (var k = 0; k < auxRefs.Count; k++)
                        if (!positions.ContainsKey(auxRefs[k]))
                            problems.Add($"proto {pi} ins {i} CFO_DISPATCH aux[{k}]: dangling jump target");
                }
            }
        }

        if (problems.Count == 0) return;

        var summary = $"[IB3 jump validation] {problems.Count} invalid jump target(s): {string.Join(" | ", problems.Take(12))}";
        Console.Error.WriteLine(summary);
        if (Environment.GetEnvironmentVariable("IB3_NO_JUMP_CHECK") != "1")
            throw new InvalidOperationException(summary);
    }

    /// <summary>
    /// Rewrites every jump operand to the absolute 1-based index of its target instruction.
    ///
    /// It is deliberately separate from <see cref="PrepareForLua"/>: constant indices are frozen by
    /// <c>PrepareForLua</c> (they are MBA encoded right afterwards), but jump targets are relative to
    /// the instruction array, and any pass that inserts or removes instructions after
    /// <c>PrepareForLua</c> — instruction fusion is the one that does — invalidates them.
    /// Re-running this method is safe and idempotent: it always recomputes from
    /// <see cref="Instruction.JumpReference"/> and never accumulates.
    /// </summary>
    public void FinalizeJumps()
    {
        foreach (var prototype in Prototypes)
        {
            var instructions = prototype.Instructions;
            if (instructions is null) continue;

            foreach (var instruction in instructions)
            {
                switch (instruction.Opcode)
                {
                    // D jumps
                    case Opcode.FORNLOOP_STATIC_MUTATED:
                    case Opcode.FORNLOOP:
                    case Opcode.FORNPREP:
                    case Opcode.FORGLOOP:
                    case Opcode.FORGLOOP_DEFAULT:
                    case Opcode.FORGLOOP_GENERIC:
                    case Opcode.FORGPREP_INEXT:
                    case Opcode.FORGPREP_NEXT:
                    case Opcode.FORGPREP:
                    case Opcode.FORGPREP_END:
                    case Opcode.JUMP:
                    case Opcode.JUMPIF:
                    case Opcode.JUMPIFNOT:
                    case Opcode.JUMPIFEQ:
                    case Opcode.JUMPIFLE:
                    case Opcode.JUMPIFLT:
                    case Opcode.JUMPIFNOTEQ:
                    case Opcode.JUMPIFNOTLE:
                    case Opcode.JUMPIFNOTLT:
                    case Opcode.JUMPXEQKNIL_0:
                    case Opcode.JUMPXEQKNIL_1:
                    case Opcode.JUMPXEQKB_0_0:
                    case Opcode.JUMPXEQKB_0_1:
                    case Opcode.JUMPXEQKB_1_0:
                    case Opcode.JUMPXEQKB_1_1:
                    case Opcode.JUMPXEQKN_0:
                    case Opcode.JUMPXEQKN_1:
                    case Opcode.JUMPXEQKS_0:
                    case Opcode.JUMPXEQKS_1:
                    case Opcode.CFO_JUMP:
                    case Opcode.CFO_OPAQUE_TRUE:
                    case Opcode.CFO_OPAQUE_FALSE:
                    {
                        instruction.D = instructions.IndexOf(instruction.JumpReference!) + 1;
                        break;
                    }

                    case Opcode.CFO_JUMP_XOR:
                    {
                        var target = instructions.IndexOf(instruction.JumpReference!) + 1;
                        instruction.D = target ^ instruction.A;
                        break;
                    }

                    case Opcode.CFO_DISPATCH:
                    {
                        if (instruction.AuxJumpReferences is { } refs &&
                            instruction.AuxValues is { } aux)
                        {
                            for (var k = 0; k < refs.Count && k < aux.Count; k++)
                            {
                                aux[k].Value = (uint)(instructions.IndexOf(refs[k]) + 1);
                            }
                        }
                        break;
                    }
                }
            }
        }

        ValidateJumps();
    }

    public override string ToString()
    {
        var constants = "constants: (";

        for (var index = 0; index < Constants.Count; index++)
        {
            var constant = Constants[index];

            switch (constant)
            {
                case LuaFalse:
                    constants += "False";
                    break;
                case LuaTrue:
                    constants += "True";
                    break;
                case LuaNil:
                    constants += "Nil";
                    break;
                case LuaDouble number:
                    constants += number.ToString();
                    break;
                case LuaString @string:
                    constants += $"'{LuaEncoding.GetString(@string.Value)}'";
                    break;
                case LuaEncryptedString:
                    constants += "EncryptedString";
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(constant));
            }

            if (index < Constants.Count - 1)
            {
                constants += ", ";
            }
        }

        constants += ")";

        var prototypes = "";

        for (var index = 0; index < Prototypes.Count; index++)
        {
            var prototype = Prototypes[index];
            prototypes += $"{prototype.ToString(index == EntryPoint)}\n";
        }

        return $@"
-> CONSTANTS
{constants}
    
-> PROTOTYPES
{prototypes}
        ";
    }
}