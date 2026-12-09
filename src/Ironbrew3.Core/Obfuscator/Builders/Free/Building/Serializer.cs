// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details. 

using System.Buffers;
using System.Text;
using Ironbrew3.Core.Obfuscator.IR;
using Ironbrew3.Core.Obfuscator.Rebuilding;

namespace Ironbrew3.Core.Obfuscator.Builders.Free.Building;

internal static class Serializer
{
    private static readonly Encoding LuaEncoding = Encoding.GetEncoding(28591);
    
    private static SerializerConstant ConstantObjectToType(Constant constant) => constant switch
    {
        LuaTrue => SerializerConstant.Boolean_True,
        LuaFalse => SerializerConstant.Boolean_False,
        LuaString => SerializerConstant.String,
        LuaDouble => SerializerConstant.Number,
        LuaNil => SerializerConstant.Nil,
        _ => throw new Exception($"Out of range constant {constant}")
    };

    private static string Format(byte[] serialized)
    {
        var hex = new StringBuilder(serialized.Length * 2);
        foreach (var b in serialized)
        {
            hex.Append($"{b:X2}");
        }
        return hex.ToString();
    }
    

    /// <summary>Per-build debug output of every serialized instruction and its dispatcher id.</summary>
    private static StreamWriter? _debugStream;

    public static string Serialize(Module module, bool arePrototypesDeserializedFirst,
        Dictionary<SerializerConstant, int> constantsEnumMapping, List<Deserializer> prototypesOrder,
        List<Register> registerOrder, Dictionary<Opcode, Virtual> instructionVirtualMapping,
        MbaSchedule? mbaSchedule = null)
    {
        using var serialized = new MemoryStream();

        if (Environment.GetEnvironmentVariable("IB3_DUMP_STREAM") is { Length: > 0 } streamPath)
        {
            _debugStream = new StreamWriter(streamPath);
            _debugStream.AutoFlush = true;
        }


        void WriteByte(byte value) => serialized.WriteByte(value);
        
        void WriteByteCD(int value) => serialized.WriteByte((byte)value);

        void WriteBytes(ReadOnlySpan<byte> bytes) => serialized.Write(bytes);

        void WriteInt(int value)
        {
            var buffer = ArrayPool<byte>.Shared.Rent(4);
            try
            {
                BitConverter.TryWriteBytes(buffer, value);
                WriteBytes(buffer.AsSpan(0, 4));
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        void WriteDouble(double value)
        {
            var buffer = ArrayPool<byte>.Shared.Rent(8);
            try
            {
                BitConverter.TryWriteBytes(buffer, value);
                WriteBytes(buffer.AsSpan(0, 8));
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        void WriteVariableInteger(uint value)
        {
            do
            {
                WriteByte((byte)((value & 0x7F) | (uint)(value > 0x7F ? 0x80 : 0)));
                value >>= 7;
            } while (value != 0);
        }

        void WriteInstruction(Instruction instruction)
        {
            if (_debugStream is not null)
            {
                var resolved = instruction.EnumOverride ?? instructionVirtualMapping[instruction.Opcode].Enum;
                _debugStream.WriteLine($"{instruction.Opcode} -> {resolved}");
            }

            foreach (var register in registerOrder)
            {
                switch (register)
                {
                    case Register.A:
                        WriteInt(instruction.A);
                        break;
                    case Register.B:
                        WriteInt(instruction.B);
                        break;
                    case Register.C:
                        WriteInt(instruction.C);
                        break;
                    case Register.D:
                        WriteInt(instruction.D);
                        break;
                    case Register.ENUM:
                        WriteInt(instruction.EnumOverride ?? instructionVirtualMapping[instruction.Opcode].Enum);
                        break;
                    case Register.AUX:
                        if (instruction.AuxValues is { Count: > 0 })
                        {
                            WriteByteCD(instruction.AuxValues.Count);
                            foreach (var aux in instruction.AuxValues)
                            {
                                var value = mbaSchedule is null ? aux.Value : mbaSchedule.Encode(aux.Value);
                                WriteVariableInteger(value);
                            }
                        }
                        else
                        {
                            WriteByte(0);
                        }
                        break;
                    case Register.AUX2:
                    case Register.INST:
                        // No operation for these registers
                        break;
                    default:
                        throw new ArgumentOutOfRangeException(nameof(register), $"Unsupported register {register}");
                }
            }
        }

        void WriteConstants()
        {
            WriteVariableInteger((uint)module.Constants.Count);

            foreach (var constant in module.Constants)
            {
                switch (constant)
                {
                    case LuaTrue:
                        
                        WriteByteCD(constantsEnumMapping[SerializerConstant.Boolean_True]);
                        //WriteByte(1);
                        break;
                    case LuaFalse:
                        WriteByteCD(constantsEnumMapping[SerializerConstant.Boolean_False]);
                        //WriteByte(0);
                        break;
                    case LuaNil:
                        WriteByteCD(constantsEnumMapping[SerializerConstant.Nil]);
                        break;
                    case LuaDouble number:
                        WriteByteCD(constantsEnumMapping[SerializerConstant.Number]);
                        WriteDouble(number.Value);
                        break;
                    case LuaString s:
                        WriteByteCD(constantsEnumMapping[SerializerConstant.String]);
                        var encodedString = s.Value;
                        WriteVariableInteger((uint)encodedString.Length);
                        WriteBytes(encodedString);
                        break;
                    default:
                        throw new ArgumentOutOfRangeException(nameof(constant), $"Unsupported constant type {constant.GetType()}");
                }
            }
        }

        void WritePrototypes()
        {
            WriteVariableInteger((uint)module.Prototypes.Count);
            
            foreach (var prototype in module.Prototypes)
            {
                foreach (var prototypeOrder in prototypesOrder)
                {
                    switch (prototypeOrder)
                    {
                        case Deserializer.Instructions:
                            WriteVariableInteger((uint)prototype.Instructions!.Count);
                            foreach (var instruction in prototype.Instructions)
                            {
                                WriteInstruction(instruction);
                            }
                            break;
                        case Deserializer.BasicInformation:
                            WriteByteCD(prototype.ParameterCount ?? 0);
                            break;
                        case Deserializer.Insert:
                            // No operation for insert
                            break;
                        default:
                            throw new ArgumentOutOfRangeException(nameof(prototypeOrder), $"Unsupported prototype order {prototypeOrder}");
                    }
                }
            }
        }

        if (arePrototypesDeserializedFirst)
        {
            WritePrototypes();
            WriteConstants();
        }
        else
        {
            WriteConstants();
            WritePrototypes();
        }

        _debugStream?.Dispose();
        _debugStream = null;

        return Format(serialized.ToArray());
    }
}