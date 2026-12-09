// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details. 

using System.Security.Cryptography;
using System.Text;
using IronBrew3.Core.Obfuscator.Builders;
using Ironbrew3.Core.Obfuscator.Analysis;
using Ironbrew3.Core.Obfuscator.Builders.Free.Building;
using Ironbrew3.Core.Obfuscator.Debugging;
using Ironbrew3.Core.Obfuscator.IR;
using Ironbrew3.Core.Obfuscator.Rebuilding;
using Ironbrew3.Core.Obfuscator.SyntaxTree.NamingStrategies;
using Ironbrew3.Core.Obfuscator.SyntaxTree.ScriptRewriters;
using Ironbrew3.Core.Obfuscator.SyntaxTree.ScriptRewriters.Security;
using Ironbrew3.Core.Obfuscator.SyntaxTree.VirtualRewriters;
using Loretta.CodeAnalysis;
using Loretta.CodeAnalysis.Lua;
using Loretta.CodeAnalysis.Lua.Experimental;
using Loretta.CodeAnalysis.Lua.Syntax;
using InstructionPrinter = Ironbrew3.Core.Obfuscator.IR.InstructionPrinter;

namespace Ironbrew3.Core.Obfuscator.Builders.Free;

// Script Builder
// TODO: Shuffle more stuff (literally anything that can be shuffled)
// TODO: Add new serialiser
// TODO: Rewrite the Lua deserialiser // Shuffle constant deserializer alongsde

// Obfuscation.cs
// TODO: Fill gaps in the binary tree with nops
// TOOD: any unused opcodes that get generated in the tree (usually a lot) should have identifiers randomised with junk

// FOR RELEASE 
// Make control flow obfuscation use grouped statements for performance
// i forgot fill this in later

internal class FreeScriptBuilder : ScriptBuilder
{
    /// <summary>
    /// Text substitutions that must be applied to the *minified* script.
    ///
    /// The byte image is a table of ~40k numbers: every AST rewriter (number obfuscation, opaque
    /// predicates, flattening) would either blow it up or wrap it, and a Lua string literal cannot carry
    /// bytes above 0x7F (Loretta rewrites them as UTF-8 <c>\u{...}</c> escapes, which changes the byte
    /// length). Substituting the table after minification keeps it cheap, exact and untouched.
    /// </summary>
    public static readonly Dictionary<string, string> PostReplacements = new();

    private static readonly Encoding LuaEncoding = Encoding.GetEncoding(28591);
    
    private static readonly Dictionary<Deserializer, string> DeserializerMapping = new()
    {
        { Deserializer.Instructions, ScriptParts.Instructions },
        { Deserializer.BasicInformation, ScriptParts.BasicInformation },
        { Deserializer.Insert, ScriptParts.InsertPrototype }
    };
    
    private static readonly Dictionary<SerializerConstant, string> ConstantDeserializerMapping = new()
    {
        { SerializerConstant.Nil, ScriptParts.DeserializeNil },
        //{ SerializerConstant.Boolean, ScriptParts.DeserializeBoolean },
        { SerializerConstant.Boolean_True, ScriptParts.DeserializeBooleanTrue },
        { SerializerConstant.Boolean_False, ScriptParts.DeserializeBooleanFalse },
        { SerializerConstant.Number, ScriptParts.DeserializeNumber },
        { SerializerConstant.String, ScriptParts.DeserializeString },
    };
    
    private static readonly Dictionary<Register, string> RegisterDeserializerMapping = new()
    {
        { Register.A, ScriptParts.ARegisterRead },
        { Register.B, ScriptParts.BRegisterRead },
        { Register.C, ScriptParts.CRegisterRead },
        { Register.D, ScriptParts.DRegisterRead },
        { Register.ENUM, ScriptParts.EnumRead },
        { Register.AUX, ScriptParts.AuxRead },
        { Register.AUX2, ScriptParts.SetAuxDeserializer },
        { Register.INST, ScriptParts.SetInstructionDeserializer },
    };
    
    private static readonly Dictionary<Register, string> RegisterInterpreterMapping = new()
    {
        { Register.A, ScriptParts.SetARegister },
        { Register.B, ScriptParts.SetBRegister },
        { Register.C, ScriptParts.SetCRegister },
        { Register.D, ScriptParts.SetDRegister },
        { Register.ENUM, ScriptParts.SetEnum },
        { Register.AUX, ScriptParts.SetAux },
    };
    
    public readonly Dictionary<Opcode, Virtual> _instructionVirtualMapping = new();
    private readonly Dictionary<Opcode, int> _instructionEnumMapping = new();
    
    private readonly HashSet<int> _existingEnumMapping = new();
    private readonly HashSet<int> _existingConstantEnum = new();

    public readonly List<Virtual> _customVirtuals = new();
    
    private int GetConstantType()
    {
        int number;
        do
        {
            number = Ib3Random.GetInt32(1, 50);
        } while (_existingConstantEnum.Contains(number));

        _existingConstantEnum.Add(number);

        return number;
    }
    
    private int GetInstructionEnum(Opcode opcode, int length, bool isReal = false)
    {
        int number;

        do
        {
            number = Ib3Random.GetInt32(0, length + _existingEnumMapping.Count);
        } while (_existingEnumMapping.Contains(number));

#if DEBUG
        var realOrFake = isReal ? "[Real]:" : "[Fake]:";
        if (!IB3.IsRunningFromNUnit)
            Console.WriteLine($"{realOrFake} {opcode} -> {number}");
#endif
        
        _instructionEnumMapping.Add(opcode, number);
        _existingEnumMapping.Add(number);
            
        return number;
    }

    private static void AddFakeConstants(Module module)
    {
        var fakeStrings = new List<string>([
            "game", "HttpGet", "require", "loadstring", "assert", "load", "workspace",
            "tonumber", "gmatch", "gsub", "string", "tostring", "pcall", "error", "setmetatable", "getrawmetatable", "getmetatable",
            "rawget", "rawset", "char"," byte", "len", "assert", "gBits8", "gString", "gSizet", "gBits32", "gBits64", "gInt", "Args",
            "Name", "Vargs", "Stack", "Decode", "syn", "encrypt", "decrypt", "encode", "OpargR", "constants", 
            "whitelisted", "pairs", "select", "assert", "pcall", "typeof",
            "type", "unpack", "coroutine", "table", "rawget", "rawset", "new", "__instr__", "__const__", "__init__",
            "tostring", "Chunk", "sizeof", "Key", "__concat", "__namecall", "boomer"
        ]);
       
        foreach (var @string in fakeStrings) {
            module.Constants.Add(new LuaString(LuaEncoding.GetBytes(@string)));
        }
    }

    public override (bool, SyntaxNode) Build(Module module)
    {
        var allVirtuals = typeof(Virtual).Assembly.GetTypes().Where(v => v.IsSubclassOf(typeof(Virtual))).Select(Activator.CreateInstance).Cast<Virtual>().ToList();
        var virtualCount = allVirtuals.Count;

        /* Decide, once, which instructions stay on the native fast path (macros + loop/engine heuristics).
           MacroSystem markers (IB_NO_VIRTUALIZE, IB_HOT_LOOP, IB_FAST_CALL, IB_NO_FLATTEN,
           IB_PROTECT_MORE) live in the lifted prototypes as marker constants; every protection pass
           below consults these marks before touching an instruction. */
        var protection = SelectiveVirtualization.Apply(module);

        /* Per build VM plan: opcode rotation, handler splitting, dynamic keys, integrity, shell. */
        var vmPlan = PolymorphicVm.Create(_customVirtuals);
#if DEBUG
        Console.WriteLine($"[SelectiveVirtualization] {protection}");
#endif
        _ = protection;

        foreach (var v in allVirtuals.Where(v => module.AllOpcodes.Contains(v.GetOpcode())))
        {
            _instructionVirtualMapping.Add(v.GetOpcode(), v);
        }
        
        if (FeatureFlag.IsEnabled(Feature.FREE_VERSION_FORNLOOP_MUTATE))
            ForLoopMutate.Visit(module, _customVirtuals, _instructionVirtualMapping, _existingEnumMapping);
        
        if (FeatureFlag.IsEnabled(Feature.FREE_VERSION_GENERATES_POLYMORPHICS))
            Polymorphic.Visit(module, _customVirtuals, _instructionVirtualMapping, _existingEnumMapping);

        /* Legacy run based super operator pass (pre-fusion behaviour). */
        if (FeatureFlag.IsEnabled(Feature.FREE_VERSION_GENERATES_SUPEROPERATORS) &&
            !FeatureFlag.IsEnabled(Feature.FREE_VERSION_GENERATES_SUPERINSTRUCTIONS))
            SuperOperator.Visit(module, _customVirtuals, _instructionVirtualMapping, _existingEnumMapping);

        /* Control flow splitting runs before flattening so the flattener sees the split blocks. */
        if (FeatureFlag.IsEnabled(Feature.FREE_VERSION_GENERATES_CFS))
            ControlFlowSplitter.Apply(module, _customVirtuals, _instructionVirtualMapping, _existingEnumMapping);
        module.DebugCheckAuxTargets("CFS");

        if (FeatureFlag.IsEnabled(Feature.FREE_VERSION_GENERATES_STATE_MACHINE_CFO))
            StateMachineCFO.Visit(module, _customVirtuals, _instructionVirtualMapping, _existingEnumMapping);
        module.DebugCheckAuxTargets("CFO");

        if (FeatureFlag.IsEnabled(Feature.FREE_VERSION_GENERATES_CFO))
            OpaqueJumper.Visit(module, _customVirtuals, _instructionVirtualMapping, _existingEnumMapping);

        /* Compiler side clean-up: dead state pruning, jump threading, NOP removal. */
        if (FeatureFlag.IsEnabled(Feature.FREE_VERSION_GENERATES_CFF_OPTIMIZER))
        {
            var (removed, threaded) = CffOptimizer.Apply(module);
#if DEBUG
            Console.WriteLine($"[CffOptimizer] removed {removed} dead instruction(s), threaded {threaded} jump(s)");
#endif
            module.DebugCheckAuxTargets("CffOptimizer");
            _ = removed;
            _ = threaded;
        }
        
        /* based bytecode security feature that does very little */
        AddFakeConstants(module);
        StringEncryption.Visit(module, _customVirtuals, _instructionVirtualMapping, _existingEnumMapping);
        
        module.Shuffle(); 
        module.PrepareForLua();

        /* MBA operand/key encoding runs last so it sees the final constant indices and jump targets. */
        var mbaSchedule = MbaObfuscator.Apply(module);
        module.DebugCheckAuxTargets("MBA");

        /* Instruction fusion runs here, not earlier: at this point every operand carries its final
           constant index / jump target, and its aux values are already MBA encoded, so the packed
           payload is decoded exactly once by the deserializer. */
        if (FeatureFlag.IsEnabled(Feature.FREE_VERSION_GENERATES_SUPERINSTRUCTIONS))
            SuperInstructionFuser.Apply(module, _customVirtuals, _instructionVirtualMapping, _existingEnumMapping);
        
        
        //if (!IB3.IsRunningFromNUnit) 
            //Console.WriteLine(module.ToString());
        
        /* Script generation */
        var topKeys = ScriptParts.TopParts.Keys.ToList();
        var pri1TopKeys = ScriptParts.Pri1TopPart.Keys.ToList();
        
        topKeys.ShuffleList();
        
        var wrappedParameters = pri1TopKeys.TakeWhile(
                (t, i) => i < pri1TopKeys.Count
            ).ToDictionary(
                SyntaxFactory.NamedParameter, t => SyntaxFactory.ParseExpression(ScriptParts.Pri1TopPart[t])
            );


        for (var i = 0; i < Ib3Random.GetInt32(topKeys.Count / 2,  topKeys.Count); i++)
        {
            if (i >= topKeys.Count)
                break;
            
            var indice = Ib3Random.GetInt32(topKeys.Count);
            var key = topKeys[indice];
            var removed = ScriptParts.TopParts[key];
            topKeys.RemoveAt(indice);
            
            wrappedParameters.Add(SyntaxFactory.NamedParameter(key), SyntaxFactory.ParseExpression(removed));
        }
        
        topKeys.ShuffleList();

        var script = topKeys.Aggregate("", (current, key) => current + $"local {key} = {ScriptParts.TopParts[key]}\n");
#if DEBUG
        // Adding dump function for easier debugging
        var debugKeys = ScriptParts.DebugParts.Keys.ToList();
        script += debugKeys.Aggregate("", (current, key) => current + $"local {key} = {ScriptParts.DebugParts[key]}\n");
#endif
 
        script += ScriptParts.Start();
        script += ScriptParts.RawImage;

        if (mbaSchedule is not null)
            script += MbaRewriter.Declarations(mbaSchedule.AuxKey);

        var bitwiseOperations = new List<string>
        {
            ScriptParts.BitwiseAnd, ScriptParts.BitwiseOr,
            mbaSchedule is not null ? MbaRewriter.BitwiseXorMba() : ScriptParts.BitwiseXor,
            ScriptParts.BitwiseLeftShift,
            ScriptParts.BitwiseRightShift, ScriptParts.CharacterSet, ScriptParts.VersionCheck,
        };

        bitwiseOperations.ShuffleList();

        script = bitwiseOperations.Aggregate(script, (current, operation) => current + operation);
        script += ScriptParts.BitwiseXorString;
        script += "DECODER_BLOCK";
        script += ScriptParts.Deserializer;

        var constantDeserializer = ScriptParts.ConstantDeserializer;

        var constantEnumMapping = new Dictionary<SerializerConstant, int>
        {
            { SerializerConstant.Nil, GetConstantType() },
            //{ SerializerConstant.Boolean, GetConstantType() },
            { SerializerConstant.Boolean_True, GetConstantType() },
            { SerializerConstant.Boolean_False, GetConstantType() },
            { SerializerConstant.Number, GetConstantType() },
            { SerializerConstant.String, GetConstantType() }
        };

        var constantEnumOrder = constantEnumMapping.Keys.ToList();
        constantEnumOrder.ShuffleList();

        var constantDeserializerV = new List<Virtual>();
        foreach (var type in constantEnumOrder)
        {
            // Some nasty "hacks" so I don't have to write another BinarySearchGenerator
            constantDeserializerV.Add(new CustomVirtual(constantEnumMapping[type], ConstantDeserializerMapping[type]));
        }
        
        constantDeserializer = constantDeserializer.Replace("CONSTANTBINARYTREE",
            BinarySearchTreeBuilder.CreateBinarySearchTree(constantDeserializerV, "constantType").NormalizeWhitespace()
                .ToFullString());
        constantDeserializerV.Clear();
        
        var arePrototypesDeseralizedFirst = Ib3Random.GetInt32(2) == 1;

        if (arePrototypesDeseralizedFirst)
        {
            script += ScriptParts.PrototypeDeserializer;
            script += constantDeserializer;
        }
        else
        {
            script += constantDeserializer;
            script += ScriptParts.PrototypeDeserializer;
        }
        
        var readIntegerIsFirst = Ib3Random.GetInt32(2) == 1;
        script = script.Replace("READER0", readIntegerIsFirst ? ScriptParts.ReadInteger : ScriptParts.ReadUnsignedInteger);
        script = script.Replace("READER1", readIntegerIsFirst ? ScriptParts.ReadUnsignedInteger : ScriptParts.ReadInteger);

        var deserializeDeclarations = new List<string>
        {
            ScriptParts.DeclarePosition, ScriptParts.DeclareStrings, ScriptParts.DeclarePrototypes
        };

        deserializeDeclarations.ShuffleList();
        
        for (var i = 0; i < 3; i++)
        {
            script = script.Replace("DECL" + i, deserializeDeclarations[i]);
        }
        
        var stringsListIsFirst = Ib3Random.GetInt32(2) == 1;
        script = script.Replace("MODULE0", stringsListIsFirst ? ScriptParts.ModuleStringList : ScriptParts.ModulePrototypeList);
        script = script.Replace("MODULE1", stringsListIsFirst ? ScriptParts.ModulePrototypeList : ScriptParts.ModuleStringList);
        
        var deserializerOperations = new List<Deserializer>
        {
            Deserializer.Instructions, Deserializer.BasicInformation, Deserializer.Insert
        };

        deserializerOperations.ShuffleList();

        for (var i = 0; i < deserializerOperations.Count; i++)
        {
            script = script.Replace("DeserializerInsert" + i, DeserializerMapping[deserializerOperations[i]]);
        }
        
        var deserializerRegisterSets = new List<Register>
        {
            Register.A, Register.B, Register.C, Register.D, Register.ENUM,  
            Register.AUX, Register.AUX2, Register.INST
        };
            
        deserializerRegisterSets.ShuffleList();

        for (var i = 0; i < 8; i++)
        {
            script = script.Replace("REGISTERREAD" + i, RegisterDeserializerMapping[deserializerRegisterSets[i]]);
        }

        var instructionsAreFirst = Ib3Random.GetInt32(2) == 1;
        script = script.Replace("PROTOTYPEINDEX1", instructionsAreFirst ? "INSTRUCTIONS_INDEX" : "PROTOTYPES_INDEX");
        script = script.Replace("PROTOTYPEINDEX2", instructionsAreFirst ? "PROTOTYPES_INDEX" : "INSTRUCTIONS_INDEX");

        script += ScriptParts.Wrapper;
        
        var registerSets = new List<Register>
        {
            Register.A, Register.B, Register.C, Register.D, Register.ENUM, Register.AUX
        };

        registerSets.ShuffleList();

        for (var i = 0; i < 6; i++)
        {
            script = script.Replace("REGISTER" + i, RegisterInterpreterMapping[registerSets[i]]);
        }

        var wrapperDeclarations = new List<string>
        {
            ScriptParts.DeclareTop, ScriptParts.DeclarePC, ScriptParts.DeclareOpenUpvalues,
            ScriptParts.DeclareGeneralizedIterators, ScriptParts.DeclareConstants, ScriptParts.DeclareInstructions,
            ScriptParts.DeclareEnv,
            ScriptParts.DeclareVState // for state-machine CFO; harmless when CFO is off
        };

        /* The dispatch loop's integrity counter needs its declaration in the same scope. */
        if (vmPlan.IntegrityChecks)
            wrapperDeclarations[0] += VmMacroTemplates.IntegrityDeclarations;

        /* Same for the anti-tamper re-check counter. */
        if (vmPlan.AntiTamper)
        {
            wrapperDeclarations[0] += AntiTamperSuite.Declarations;
            wrapperDeclarations[0] += HookDefense.Declarations;
        }
        
        wrapperDeclarations.ShuffleList();

        for (var i = 0; i < 8; i++)
        {
            script = script.Replace("WRAPPERDECLARE" + i, wrapperDeclarations[i]);
        }
        
        
        
        
        /* Binary tree generation */

        /* Passes that run after the mapping was seeded (CFO, fusion, ...) may introduce an opcode
           whose handler has no entry yet — for example a plain JUMP created by the opaque jumper in a
           prototype that never had one. Without an entry the serializer falls back to enum 0, which in
           the dispatcher belongs to some unrelated handler, so the instruction executes the wrong
           body. Complete the mapping from the reflective handler set before any enum is assigned. */
        foreach (var opcode in module.AllOpcodes.ToList())
        {
            /* Keep an entry only if it is the reflective handler instance that also gets an enum below;
               an ad-hoc instance would serialize as enum 0 and dispatch into a decoy body. */
            if (_instructionVirtualMapping.TryGetValue(opcode, out var existing) && allVirtuals.Contains(existing))
                continue;

            var handler = allVirtuals.FirstOrDefault(v => v.GetOpcode() == opcode);
            if (handler is not null)
                _instructionVirtualMapping[opcode] = handler;
        }
        //var allVirtuals = typeof(Virtual).Assembly.GetTypes().Where(v => v.IsSubclassOf(typeof(Virtual))).Select(Activator.CreateInstance).Cast<Virtual>().ToList();
        var virtuals = new List<Virtual>();
        var deadVirtualSlots = FeatureFlag.IsEnabled(Feature.FREE_VERSION_GENERATES_DEAD_VIRTUALS) ? 25 : 0;
        deadVirtualSlots += vmPlan.ExtraDecoyHandlers;
        
        //var virtualCount = allVirtuals.Count;
        for (var index = 0; index < virtualCount; index++)
        {
            var @virtual = allVirtuals[index];

            if (module.AllOpcodes.Contains(@virtual.GetOpcode()))
            {
                @virtual.Enum = GetInstructionEnum(@virtual.GetOpcode(), module.AllOpcodes.Count, true);
                //_instructionVirtualMapping.Add(@virtual.GetOpcode(), @virtual);
                
                virtuals.Add(@virtual);
                
                continue;
            }
            
            // FORGPREP is retarded and has a lot of shit
            if (@virtual.GetOpcode() is Opcode.FORGPREP || @virtual.GetOpcode() is Opcode.SUPEROP || @virtual.GetOpcode() is Opcode.POLYMORPHIC || @virtual.GetOpcode() == Opcode.CUSTOM)
                continue;

            if (deadVirtualSlots == 0 || Ib3Random.GetInt32(10) != 2) continue;
            
            deadVirtualSlots -= 1;
                
            @virtual.Enum = GetInstructionEnum(@virtual.GetOpcode(), module.AllOpcodes.Count);
            @virtual.OverrideRewriter = new DeadVirtualRewriter();
                
            virtuals.Add(@virtual);
        }

        // Add custom virtuals like SUPEROP++++++++++++++++++++
        virtuals.AddRange(_customVirtuals);

        var orderedVirtuals = virtuals.OrderBy(o => o.Enum);

        var previousEnum = -1;
        foreach (var @virtual in orderedVirtuals)
        {
            /* Fill only small gaps. With a wide dispatcher-id space a large gap is normal (the ids
               are drawn from 4096 slots, not packed), and walking it would append thousands of dead
               handlers for no security gain. The dedicated decoy budget above already supplies them. */
            if (previousEnum + 1 != @virtual.Enum && @virtual.Enum - previousEnum <= 8 &&
                FeatureFlag.IsEnabled(Feature.FREE_VERSION_GENERATES_DEAD_VIRTUALS))
            {
                for (var nopEnum = previousEnum + 1; nopEnum < @virtual.Enum; nopEnum++)
                {
                    Virtual deadVirtual;
                    
                    do
                    {
                        deadVirtual = allVirtuals[Ib3Random.GetInt32(allVirtuals.Count)];
                    } while (deadVirtual.GetOpcode() is Opcode.FORGPREP || deadVirtual.GetOpcode() is Opcode.POLYMORPHIC || deadVirtual.GetOpcode() is Opcode.SUPEROP || deadVirtual.GetOpcode() is Opcode.CUSTOM || module.AllOpcodes.Contains(deadVirtual.GetOpcode()));

                    deadVirtual = (Virtual) deadVirtual.Clone();
                    deadVirtual.Enum = nopEnum;
                    deadVirtual.OverrideRewriter = new DeadVirtualRewriter();
                    
                    virtuals.Add(deadVirtual);
                }
            }

            previousEnum = @virtual.Enum;
        }

        /* Opcode ids are renumbered once the handler set is final; serializer and dispatcher agree. */
        if (FeatureFlag.IsEnabled(Feature.FREE_VERSION_GENERATES_VMP))
            PolymorphicVm.RotateOpcodeIds(module, virtuals, _existingEnumMapping);

        /* IB3_DUMP_ENUMS=<path> writes the build's opcode -> dispatcher id table. Without it a
           runtime trace shows only numbers and every opcode has to be guessed. */
        if (Environment.GetEnvironmentVariable("IB3_DUMP_ENUMS") is { Length: > 0 } enumsPath)
        {
            var lines = virtuals
                .OrderBy(v => v.Enum)
                .Select(v => $"{v.GetOpcode()} {v.Enum} {(v.OverrideRewriter is null ? "live" : "decoy")}");
            File.WriteAllLines(enumsPath, lines);
        }

        /* Serialising */
        if (Environment.GetEnvironmentVariable("IB3_DUMP_FINAL_IR") is { Length: > 0 } finalIrPath)
            File.WriteAllText(finalIrPath, module.ToString());

        var serialized = Serializer.Serialize(module, arePrototypesDeseralizedFirst, constantEnumMapping, deserializerOperations, deserializerRegisterSets, _instructionVirtualMapping, mbaSchedule);
        
        
        
        
        
        /* Aux decoding depends on the MBA schedule; the deserializer template is already in place. */
        script = script.Replace(MbaRewriter.AuxDecodePlaceholder, mbaSchedule is not null
            ? MbaRewriter.AuxDecodeExpression(mbaSchedule.AuxKey)
            : MbaRewriter.InlineAuxDecodeExpression);

        /* The serialized image is carried as a table of byte values and rebuilt in 64 byte chunks: the
           old hex string needed one interpreted string_gsub callback per byte at startup, which
           dominated the bootstrap and became quadratic inside a double VM. */
        script = script.Replace("DECODER_BLOCK", vmPlan.DynamicKeys
            ? VmMacroTemplates.DynamicByteDecoder(vmPlan.KeySchedule)
            : VmMacroTemplates.ByteDecoder());

        /* Checksum the decoded image, not the ciphered one: the runtime guard hashes the bytes it
           decodes out of the string, and re-keying (below) changes the hex the script carries. */
        var integrityHex = serialized;
        var integrityChecksum = PolymorphicVm.ChecksumBytes(serialized);
        var integrityChecksumLength = serialized.Length / 2;

        if (vmPlan.DynamicKeys)
            serialized = PolymorphicVm.RekeyHex(serialized, vmPlan.KeySchedule);


        /* The image placeholder in the template is substituted textually: a table literal is not a
           string literal, so the identifier rewriter must not see it. */
        var bytecodeString = serialized;

#if DEBUG

        Console.WriteLine(InstructionPrinter.Print(module));
        var debugScript = script.Replace("BINARY_TREE", DebugBinarySearchTreeBuilder.GenerateTree(virtuals).NormalizeWhitespace().ToFullString());
        var debugNode = new IdentifierRewriter(bytecodeString, module.EntryPoint).Visit(new ScriptWrapper(wrappedParameters).Visit(SyntaxFactory.ParseCompilationUnit(debugScript)));
        var path = Directory.Exists("Tests") ? "Tests" : "tests";
        File.WriteAllText(path + "/debug.lua", debugNode.NormalizeWhitespace().ToFullString());
#endif

        /* Per build names for the entry shell, the poison flag and its primitive. */
        var entryField = Ib3Random.RandomIdentifier(2);
        var trapName = vmPlan.AntiTamper || vmPlan.IntegrityChecks ? Ib3Random.RandomIdentifier(3) : string.Empty;
        var trapFunction = Ib3Random.RandomIdentifier(4);
        var metatableSentinel = Ib3Random.RandomString(8);

        var dispatchHook = new System.Text.StringBuilder();

        if (vmPlan.AntiTamper)
        {
            dispatchHook.Append(AntiTamperSuite.DispatchHook(4096, trapName));
            dispatchHook.Append(HookDefense.DispatchHook(16384, trapName));
        }

        if (vmPlan.IntegrityChecks)
        {
            /* Sample windows for the periodic check: evenly spaced, each 8 bytes, clamped inside the
               decoded image so string_byte never reads past the end. */
            var decodedLength = integrityChecksumLength;
            var sampleCount = Math.Clamp(decodedLength / 512, 4, 16);
            var samples = new int[sampleCount];
            for (var i = 0; i < sampleCount; i++)
                samples[i] = Math.Clamp(1 + (i * (decodedLength - 8)) / Math.Max(1, sampleCount), 1, Math.Max(1, decodedLength - 7));

            var sampleSum = PolymorphicVm.SampleChecksum(integrityHex, samples, 8);
            dispatchHook.Append(VmMacroTemplates.IntegritySampleTable(samples));
            dispatchHook.Append(VmMacroTemplates.IntegrityHook(integrityChecksum, decodedLength, samples, sampleSum, trapName));
        }

        script = script.Replace("INTEGRITY_HOOK", dispatchHook.ToString());

        var entryExpression = "wrapClosure(module, module[PROTOLIST_INDEX][MAINPROTO_INDEX], {})";

        /* Luraph style carrier entry: the body ends by handing back a table whose single field is the
           VM entry thunk. The setmetatable wrapper, its locked metatable and the trailing method call
           are generated by ScriptWrapper, so the output starts with `return setmetatable`. */
        script = script.Replace("WRAPPERENTRY",
            $"return {{{entryField}=function(c) return {entryExpression} end}}");

        /* IB3_TRACE=1 prints one line per dispatched instruction (pc + decoded operands).
           It exists so a VM misbehaviour can be followed instruction by instruction. */
        script = script.Replace("TRACE_HOOK", Environment.GetEnvironmentVariable("IB3_TRACE") is { Length: > 0 }
            ? "output('IB3TRACE', pc, enum, OP_A, OP_B, OP_C, OP_D)"
            : "");

        /* Silent opcode poisoning. Every anti-tamper check only raises the closure scoped poison flag;
           nothing is thrown and nothing is printed. The dispatcher picks the flag up on its next tick,
           stamps a bogus opcode id into the instruction slot it is about to run and corrupts the
           constant pool, then returns with no values. `wrapped` sees the flag and returns nothing as
           well, so a tampered host gets a script that quietly does the wrong thing instead of an
           error message pointing at the check that failed. */
        if (string.IsNullOrEmpty(trapName))
        {
            script = script.Replace("POISON_HOOK", "").Replace("POISON_GUARD", "");
        }
        else
        {
            script = script.Replace("POISON_HOOK", $@"
      if {trapName} and {trapName} > 0 then
        local ib_pi = instructions[pc]
        if ib_pi then
          ib_pi[INSTRUTIONENUM_INDEX] = {trapName} * 65537
        end
        constants[1] = {trapName}
        return
      end");
            script = script.Replace("POISON_GUARD", $"if {trapName} and {trapName} > 0 then return end");
        }

        if (Environment.GetEnvironmentVariable("IB3_VMP_DEBUG") == "1")
        {
            var dup = virtuals.GroupBy(v => v.Enum).Where(g => g.Count() > 1).ToList();
            Console.Error.WriteLine($"[vmp] handlers={virtuals.Count} distinct={virtuals.Select(v => v.Enum).Distinct().Count()} splitMod={vmPlan.HandlerSplitModulus}");
            foreach (var d in dup.Take(10))
                Console.Error.WriteLine($"[vmp] duplicate enum {d.Key}: {string.Join(",", d.Select(v => v.GetOpcode()))}");
        }

        script = script.Replace("BINARY_TREE", PolymorphicVm.BuildDispatcher(virtuals, vmPlan));        if (Environment.GetEnvironmentVariable("IB3_DUMP_SCRIPT") is { Length: > 0 } scriptPath)
            File.WriteAllText(scriptPath, script);

        var parsed = SyntaxFactory.ParseCompilationUnit(script);
        
        
        // === Execute Pipeline of ScriptRewriters obfuscation methods ===
        
        
        /* IB3_NO_CFF=1 keeps the generated script structurally identical to the template output.
           It exists so a failing handler can be told apart from a failing AST rewriter. */
        var skipAstRewriters = Environment.GetEnvironmentVariable("IB3_NO_CFF") == "1";

        /* Per-pass kill switches. They exist so a failing pass can be isolated: the aggregate
           IB3_NO_CFF switch can only prove "one of the AST rewriters did it". */
        var skipFlattener = skipAstRewriters || Environment.GetEnvironmentVariable("IB3_NO_FLATTEN") == "1";
        var skipFlowRewriter = skipAstRewriters || Environment.GetEnvironmentVariable("IB3_NO_CFR") == "1";
        var skipOpaque = skipAstRewriters || Environment.GetEnvironmentVariable("IB3_NO_OPAQUE") == "1";

        var flattenedNode = skipFlattener
            ? parsed
            : new ControlFlowFlattener().Visit(parsed).NormalizeWhitespace();
        if (!skipAstRewriters && FeatureFlag.IsEnabled(Feature.FREE_VERSION_MODULIZE))
        {
            /* The Modulizer re-parses its own output and refuses to hand back invalid Lua. On rare
               shapes (the carrier return in particular) it loses a table field key and emits a bare
               `= function ...`; the exception names the line but the build still dies. A cosmetic pass
               must never cost a build, so a failure keeps the pre-Modulizer tree and warns. */
            try
            {
                flattenedNode = new Modulizer().Visit(flattenedNode).NormalizeWhitespace();
            }
            catch (InvalidOperationException ex)
            {
                Console.Error.WriteLine($"[Modulizer] skipped: {ex.Message.Split('\n')[0]}");
            }
        }
        
        
        //for (var i = 0; i <= Ib3Random.GetInt32(1,3); i++) // run multiple times for good confusing generation idk lol
        //    modulizedNode = new OpaquePredicateRewriter().Visit(modulizedNode).NormalizeWhitespace();
        
        if (!skipAstRewriters)
        {
            if (!skipFlowRewriter)
            {
                for (var i = 0; i <= Ib3Random.GetInt32(1,3); i++) // run multiple times for good confusing generation idk lol
                    flattenedNode = new ControlFlowRewriter(false).Visit(flattenedNode).NormalizeWhitespace();
            }

            if (!skipOpaque)
                flattenedNode = new OpaquePredicateRewriter().Visit(flattenedNode).NormalizeWhitespace();
        }
        //flattenedNode = new RandomRewriter().Visit(flattenedNode);
        // Finalize
        
        var wrapped = new ScriptWrapper(wrappedParameters)
        {
            EntryField = entryField,
            MetatableSentinel = metatableSentinel
        }.Visit(flattenedNode);
        var node = new IdentifierRewriter(bytecodeString, module.EntryPoint).Visit(wrapped);
        var finalized = new DoStatementRewriter().Visit(node);

        if (vmPlan.AntiTamper && !string.IsNullOrEmpty(trapName))
        {
            /* Attached after every AST rewriter has run, so the probes ship exactly as written: the
               rewriters move statements into functions and parameterise their free variables, which
               turned the poison flag into a parameter (reset to 0) when the prologue went through them.
               The statements land right before the carrier return, inside the entry closure, so the
               chunk still begins with `return setmetatable`. */
            var prologue = LuaSyntaxTree.ParseText(AntiTamperSuite.Build(trapName, trapFunction), new LuaParseOptions(LuaSyntaxOptions.Luau));

            if (prologue.GetDiagnostics().All(d => d.Severity != DiagnosticSeverity.Error) &&
                finalized is CompilationUnitSyntax prologueBody)
            {
                /* Every string literal in the prologue is emitted as decimal byte escapes: the prologue is
                   attached after the string encryption pass and after every AST rewriter, so its probe
                   names, host API names and reference-brand markers would otherwise ship in plain text
                   inside an otherwise unreadable file. */
                var prologueRoot = (CompilationUnitSyntax)StringLiteralEscaper.Apply(prologue.GetRoot());
                finalized = ScriptWrapper.InsertBeforeEntryReturn(prologueBody, prologueRoot.Statements.Statements, entryField);
            }
            else if (Environment.GetEnvironmentVariable("IB3_DUMP_AT") is { Length: > 0 })
            {
                Console.Error.WriteLine("[AntiTamper] prologue has syntax errors, not attached");
            }
        }

#if DEBUG
        
        File.WriteAllText(path + "/free/obfuscated-nonminified.lua", finalized.NormalizeWhitespace().ToFullString());
        
        var obfuscatedBeautified = LuaSyntaxTree.Create((LuaSyntaxNode)finalized.NormalizeWhitespace());
        File.WriteAllText(path + "/free/obfuscated-beautified-minified.lua", obfuscatedBeautified.Minify(CustomNamingStrategies.ShuffledNamingStrategy).GetRoot().NormalizeWhitespace().ToFullString());
        
        var minifiedNode = obfuscatedBeautified.Minify(CustomNamingStrategies.ShuffledNamingStrategy).GetRoot(); 
        File.WriteAllText(path + "/free/obfuscated-beautified.lua", minifiedNode.NormalizeWhitespace().ToFullString());
        
#endif
        
        return (true, finalized);
    }
}