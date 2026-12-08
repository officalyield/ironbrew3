// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details. 
using Ironbrew3.Core.Compilation.IR;
using Ironbrew3.Core.Obfuscator.Analysis;
using Ironbrew3.Core.Obfuscator.Builders.Free.Building;

namespace Ironbrew3.Core.Obfuscator.IR;

public abstract class InstructionData {}

internal class Instruction : InstructionData
{
    public Runtime.Operation Operation;
    
    public Opcode Opcode;

    public SoftInstruction.WriteType? WriteOverride;
    public int? EnumOverride;
    
    public int A;
    public int B;
    public int C;
    public int D;

    public List<AuxValue>? AuxValues;
    
    public Instruction? JumpReference;
    public List<Instruction> BackReferences = [];

    public List<Instruction>? AuxJumpReferences;
    
    public Constant? ConstantReference;
    public List<Constant>? ConstantImports;

    public Prototype? PrototypeReference;
    
    public Prototype Source;
    public Virtual? VirtualRef;
    public bool Mutated = false;

    /// <summary>Heavy-pass decision made by <see cref="SelectiveVirtualization"/> before any pass runs.</summary>
    public ProtectionClass Protection = ProtectionClass.Default;
}

public class AuxValue : InstructionData
{
    public uint Value;
    
    public AuxValue() {}

    public AuxValue(uint n)
    {
        Value = n;
    }
}