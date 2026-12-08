// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details. 
using System.Text;
using Ironbrew3.Core.Obfuscator.Builders.Free.Opcodes;
using Ironbrew3.Core.Obfuscator.IR;

namespace Ironbrew3.Core.Obfuscator.Analysis;

/// <summary>
/// Per-instruction protection decision.
///
/// The VM is where the security budget is spent (polymorphic opcodes, MBA decoding, VMP dispatch),
/// but a handful of places must stay on the plain, fast path: negotiated hot loops and engine calls
/// such as <c>Instance.new</c>. Those are marked here and every heavy pass checks the mark before
/// it touches an instruction.
/// </summary>
[Flags]
internal enum ProtectionClass
{
    Default = 0,

    /// <summary>Native fast path: no fusion, no re-dispatch, no flattening, no shuffling.</summary>
    Fast = 1 << 0,

    NoFlatten = 1 << 1,
    NoFuse = 1 << 2,
    NoPoly = 1 << 3,
    NoShuffle = 1 << 4,
    NoPermute = 1 << 5,

    /// <summary>Explicitly requested protection; overrides the automatic fast-path heuristics.</summary>
    Enforce = 1 << 6,

    /// <summary>Everything a pass must avoid for a fast-path instruction.</summary>
    Heavy = Fast | NoFlatten | NoFuse | NoPoly | NoShuffle | NoPermute
}

internal sealed class SelectiveVirtualizationReport
{
    public int Prototypes;
    public int NativePrototypes;
    public int MacroPrototypes;
    public int FastInstructions;
    public int LoopInstructions;
    public int EngineCallSites;

    public override string ToString() =>
        $"prototypes={Prototypes} native={NativePrototypes} macros={MacroPrototypes} " +
        $"fast={FastInstructions} loops={LoopInstructions} engine={EngineCallSites}";
}

/// <summary>
/// Decides which instructions get the heavy VM treatment and which stay native.
///
/// Two inputs feed the decision:
///  * explicit macros (<c>IB_NO_VIRTUALIZE</c>, <c>IB_HOT_LOOP</c>, <c>IB_FAST_CALL</c>,
///    <c>IB_NO_FLATTEN</c>, <c>IB_PROTECT_MORE</c>) which the preprocessor leaves behind as a
///    marker constant inside the compiled prototype, and
///  * AST/IR heuristics: natural loops from the CFG and <c>Instance.new</c> style engine calls.
/// </summary>
internal static class SelectiveVirtualization
{
    public const string MarkerPrefix = "IB#";
    public const string MarkerNoVirtualize = "IB#NO_VIRTUALIZE";
    public const string MarkerHotLoop = "IB#HOT_LOOP";
    public const string MarkerFastCall = "IB#FAST_CALL";
    public const string MarkerNoFlatten = "IB#NO_FLATTEN";
    public const string MarkerProtectMore = "IB#PROTECT_MORE";

    /// <summary>Minimum instruction count before a natural loop is treated as hot.</summary>
    private const int HotLoopMinLength = 4;

    /// <summary>How many instructions around an engine call are pinned to the fast path.</summary>
    private const int EngineCallWindow = 4;

    private static readonly Encoding LuaEncoding = Encoding.GetEncoding(28591);

    private static readonly string[] EngineConstantNames =
    [
        "Instance", "Instance.new", "new", "game", "workspace", "Enum"
    ];

    public static bool AllowsFusion(Instruction instruction) =>
        (instruction.Protection & (ProtectionClass.Fast | ProtectionClass.NoFuse)) == 0;

    public static bool AllowsReDispatch(Instruction instruction) =>
        (instruction.Protection & (ProtectionClass.Fast | ProtectionClass.NoPoly)) == 0;

    public static bool AllowsFlatten(Instruction instruction) =>
        (instruction.Protection & (ProtectionClass.Fast | ProtectionClass.NoFlatten)) == 0;

    public static bool AllowsShuffle(Instruction instruction) =>
        (instruction.Protection & (ProtectionClass.Fast | ProtectionClass.NoShuffle)) == 0;

    public static bool AllowsPermute(Instruction instruction) =>
        (instruction.Protection & (ProtectionClass.Fast | ProtectionClass.NoPermute)) == 0;

    public static bool IsFast(Instruction instruction) =>
        (instruction.Protection & ProtectionClass.Fast) != 0;

    private static void Mark(Instruction instruction, ProtectionClass classes)
    {
        instruction.Protection |= classes;
    }

    public static SelectiveVirtualizationReport Apply(Module module)
    {
        var report = new SelectiveVirtualizationReport { Prototypes = module.Prototypes.Count };

        var hotPathEnabled = FeatureFlag.IsEnabled(Feature.FREE_VERSION_HOT_PATH_NATIVE);
        var macrosEnabled = FeatureFlag.IsEnabled(Feature.FREE_VERSION_MACROS);

        foreach (var prototype in module.Prototypes)
        {
            if (prototype.Instructions is not { Count: > 0 } instructions)
                continue;

            var prototypeFlags = ProtectionClass.Default;

            if (macrosEnabled)
                prototypeFlags |= ScanMacros(prototype, instructions, report);

            if (hotPathEnabled)
                ScanEngineCalls(instructions, report);

            if (hotPathEnabled)
                ScanHotLoops(prototype, instructions, report);

            if (prototypeFlags != ProtectionClass.Default)
            {
                foreach (var instruction in instructions)
                    instruction.Protection |= prototypeFlags;

                report.NativePrototypes++;
            }
        }

        foreach (var prototype in module.Prototypes)
        {
            if (prototype.Instructions is null) continue;
            foreach (var instruction in prototype.Instructions)
            {
                if ((instruction.Protection & ProtectionClass.Fast) != 0)
                    report.FastInstructions++;
            }
        }

        return report;
    }

    /// <summary>
    /// Marker constants survive the Luau compiler because they are passed to a real (empty) local
    /// function, so a <c>LOADK</c> of an <c>"IB#..."</c> string shows up in the lifted prototype.
    /// </summary>
    private static ProtectionClass ScanMacros(Prototype prototype, List<Instruction> instructions, SelectiveVirtualizationReport report)
    {
        var flags = ProtectionClass.Default;
        var found = false;

        foreach (var instruction in instructions)
        {
            var marker = MarkerOf(instruction);
            if (marker is null) continue;

            found = true;

            switch (marker)
            {
                case MarkerNoVirtualize:
                    flags |= ProtectionClass.Heavy;
                    break;

                case MarkerHotLoop:
                    flags |= ProtectionClass.Fast | ProtectionClass.NoFuse | ProtectionClass.NoPoly;
                    break;

                case MarkerFastCall:
                    MarkFastWindow(instructions, instructions.IndexOf(instruction));
                    break;

                case MarkerNoFlatten:
                    flags |= ProtectionClass.NoFlatten;
                    break;

                case MarkerProtectMore:
                    foreach (var other in instructions)
                        other.Protection &= ~ProtectionClass.Heavy;

                    flags &= ~ProtectionClass.Heavy;
                    break;
            }
        }

        if (prototype.DebugName is { Length: > 0 } debugName)
        {
            if (debugName.Contains("NO_VIRTUALIZE", StringComparison.Ordinal))
            {
                flags |= ProtectionClass.Heavy;
                found = true;
            }
            else if (debugName.Contains("HOT_LOOP", StringComparison.Ordinal))
            {
                flags |= ProtectionClass.Fast | ProtectionClass.NoFuse | ProtectionClass.NoPoly;
                found = true;
            }
            else if (debugName.Contains("NO_FLATTEN", StringComparison.Ordinal))
            {
                flags |= ProtectionClass.NoFlatten;
                found = true;
            }
        }

        if (found)
            report.MacroPrototypes++;

        return flags;
    }

    private static void MarkFastWindow(List<Instruction> instructions, int centre)
    {
        var start = Math.Max(0, centre);
        var end = Math.Min(instructions.Count - 1, centre + 6);

        for (var i = start; i <= end; i++)
            Mark(instructions[i], ProtectionClass.Fast | ProtectionClass.NoFuse | ProtectionClass.NoPoly);
    }

    private static string? MarkerOf(Instruction instruction)
    {
        var text = ConstantText(instruction.ConstantReference);
        if (text is null) return null;

        if (!text.StartsWith(MarkerPrefix, StringComparison.Ordinal))
            return null;

        return text;
    }

    private static string? ConstantText(Constant? constant)
    {
        return constant switch
        {
            LuaString s => LuaEncoding.GetString(s.Value),
            _ => null
        };
    }

    /// <summary>
    /// <c>Instance.new("Part")</c> and friends compile to an import/global load plus a namecall or
    /// table lookup on an engine table. Those call sites are executed far more often than they are
    /// analysed, so they keep the plain handler path.
    /// </summary>
    private static void ScanEngineCalls(List<Instruction> instructions, SelectiveVirtualizationReport report)
    {
        for (var i = 0; i < instructions.Count; i++)
        {
            var instruction = instructions[i];

            var isEngineConstant = false;

            var text = ConstantText(instruction.ConstantReference);
            if (text is not null && Array.IndexOf(EngineConstantNames, text) >= 0)
                isEngineConstant = true;

            if (!isEngineConstant && instruction.Opcode is Opcode.GETGLOBAL or Opcode.SETGLOBAL)
            {
                // GETGLOBAL keeps the name in the aux list for newer Luau versions.
                if (instruction.AuxValues is { Count: > 0 } aux && aux[0].Value == 0xFFFF)
                    isEngineConstant = true;
            }

            if (!isEngineConstant)
                continue;

            var lookaheadEnd = Math.Min(instructions.Count - 1, i + EngineCallWindow);
            var hasCall = false;

            for (var k = i + 1; k <= lookaheadEnd; k++)
            {
                if (instructions[k].Opcode is Opcode.CALL or Opcode.NAMECALL or Opcode.SETTABLEKS or Opcode.GETTABLEKS)
                {
                    hasCall = true;
                    break;
                }
            }

            if (!hasCall) continue;

            report.EngineCallSites++;

            for (var k = i; k <= lookaheadEnd; k++)
                Mark(instructions[k], ProtectionClass.Fast | ProtectionClass.NoFuse | ProtectionClass.NoPoly);
        }
    }

    private static void ScanHotLoops(Prototype prototype, List<Instruction> instructions, SelectiveVirtualizationReport report)
    {
        if (instructions.Count < HotLoopMinLength)
            return;

        ControlFlowGraph graph;
        try
        {
            graph = ControlFlowGraph.Build(prototype);
        }
        catch (Exception)
        {
            // A malformed graph must never take the obfuscator down; the pass simply abstains.
            return;
        }

        foreach (var (header, latch) in graph.Loops)
        {
            var start = graph.Blocks[header].Start;
            var end = graph.Blocks[latch].End;

            if (end - start + 1 < HotLoopMinLength)
                continue;

            for (var i = start; i <= end && i < instructions.Count; i++)
            {
                Mark(instructions[i], ProtectionClass.Fast | ProtectionClass.NoFuse | ProtectionClass.NoPoly);
                report.LoopInstructions++;
            }
        }
    }
}
