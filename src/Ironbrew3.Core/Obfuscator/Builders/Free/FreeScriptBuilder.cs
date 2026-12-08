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
            number = RandomNumberGenerator.GetInt32(1, 50);
        } while (_existingConstantEnum.Contains(number));

        _existingConstantEnum.Add(number);

        return number;
    }
    
    private int GetInstructionEnum(Opcode opcode, int length, bool isReal = false)
    {
        int number;

        do
        {
            number = RandomNumberGenerator.GetInt32(0, length + _existingEnumMapping.Count);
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

        if (FeatureFlag.IsEnabled(Feature.FREE_VERSION_GENERATES_STATE_MACHINE_CFO))
            StateMachineCFO.Visit(module, _customVirtuals, _instructionVirtualMapping, _existingEnumMapping);

        if (FeatureFlag.IsEnabled(Feature.FREE_VERSION_GENERATES_CFO))
            OpaqueJumper.Visit(module, _customVirtuals, _instructionVirtualMapping, _existingEnumMapping);

        /* Compiler side clean-up: dead state pruning, jump threading, NOP removal. */
        if (FeatureFlag.IsEnabled(Feature.FREE_VERSION_GENERATES_CFF_OPTIMIZER))
        {
            var (removed, threaded) = CffOptimizer.Apply(module);
#if DEBUG
            Console.WriteLine($"[CffOptimizer] removed {removed} dead instruction(s), threaded {threaded} jump(s)");
#endif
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


        for (var i = 0; i < RandomNumberGenerator.GetInt32(topKeys.Count / 2,  topKeys.Count); i++)
        {
            if (i >= topKeys.Count)
                break;
            
            var indice = RandomNumberGenerator.GetInt32(topKeys.Count);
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
        
        var arePrototypesDeseralizedFirst = RandomNumberGenerator.GetInt32(2) == 1;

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
        
        var readIntegerIsFirst = RandomNumberGenerator.GetInt32(2) == 1;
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
        
        var stringsListIsFirst = RandomNumberGenerator.GetInt32(2) == 1;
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

        var instructionsAreFirst = RandomNumberGenerator.GetInt32(2) == 1;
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
        
        wrapperDeclarations.ShuffleList();

        for (var i = 0; i < 8; i++)
        {
            script = script.Replace("WRAPPERDECLARE" + i, wrapperDeclarations[i]);
        }
        
        
        
        
        /* Binary tree generation */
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

            if (deadVirtualSlots == 0 || RandomNumberGenerator.GetInt32(10) != 2) continue;
            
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
            if (previousEnum + 1 != @virtual.Enum && FeatureFlag.IsEnabled(Feature.FREE_VERSION_GENERATES_DEAD_VIRTUALS))
            {
                for (var nopEnum = previousEnum + 1; nopEnum < @virtual.Enum; nopEnum++)
                {
                    Virtual deadVirtual;
                    
                    do
                    {
                        deadVirtual = allVirtuals[RandomNumberGenerator.GetInt32(allVirtuals.Count)];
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

        /* Serialising */
        var serialized = Serializer.Serialize(module, arePrototypesDeseralizedFirst, constantEnumMapping, deserializerOperations, deserializerRegisterSets, _instructionVirtualMapping, mbaSchedule);
        
        
        
#if DEBUG

        Console.WriteLine(InstructionPrinter.Print(module));
        var debugScript = script.Replace("BINARY_TREE", DebugBinarySearchTreeBuilder.GenerateTree(virtuals).NormalizeWhitespace().ToFullString());
        var debugNode = new IdentifierRewriter(serialized, module.EntryPoint).Visit(new ScriptWrapper(wrappedParameters).Visit(SyntaxFactory.ParseCompilationUnit(debugScript)));
        var path = Directory.Exists("Tests") ? "Tests" : "tests";
        File.WriteAllText(path + "/debug.lua", debugNode.NormalizeWhitespace().ToFullString());
#endif
        
        
        /* Aux decoding depends on the MBA schedule; the deserializer template is already in place. */
        script = script.Replace(MbaRewriter.AuxDecodePlaceholder, mbaSchedule is not null
            ? MbaRewriter.AuxDecodeExpression(mbaSchedule.AuxKey)
            : MbaRewriter.InlineAuxDecodeExpression);

        script = script.Replace("DECODER_BLOCK", vmPlan.DynamicKeys
            ? VmMacroTemplates.DynamicDecoder(vmPlan.KeySchedule)
            : ScriptParts.Decoder);

        if (vmPlan.DynamicKeys)
            serialized = PolymorphicVm.RekeyHex(serialized, vmPlan.KeySchedule);

        var dispatchHook = new System.Text.StringBuilder();

        if (vmPlan.AntiTamper)
            dispatchHook.Append(AntiTamperSuite.DispatchHook(4096));

        if (vmPlan.IntegrityChecks)
            dispatchHook.Append(VmMacroTemplates.IntegrityHook(PolymorphicVm.Checksum(serialized)));

        script = script.Replace("INTEGRITY_HOOK", dispatchHook.ToString());

        var entryExpression = "wrapClosure(module, module[PROTOLIST_INDEX][MAINPROTO_INDEX], {})";
        script = script.Replace("WRAPPERENTRY", vmPlan.Shell
            ? VmMacroTemplates.OuterShell(entryExpression)
            : VmMacroTemplates.PlainEntry(entryExpression));

        script = script.Replace("BINARY_TREE", PolymorphicVm.BuildDispatcher(virtuals, vmPlan));
        if (Environment.GetEnvironmentVariable("IB3_DUMP_SCRIPT") is { Length: > 0 } scriptPath)
            File.WriteAllText(scriptPath, script);

        var parsed = SyntaxFactory.ParseCompilationUnit(script);
        
        
        // === Execute Pipeline of ScriptRewriters obfuscation methods ===
        
        
        /* IB3_NO_CFF=1 keeps the generated script structurally identical to the template output.
           It exists so a failing handler can be told apart from a failing AST rewriter. */
        var skipAstRewriters = Environment.GetEnvironmentVariable("IB3_NO_CFF") == "1";

        var flattenedNode = skipAstRewriters
            ? parsed
            : new ControlFlowFlattener().Visit(parsed).NormalizeWhitespace();
        if (!skipAstRewriters && FeatureFlag.IsEnabled(Feature.FREE_VERSION_MODULIZE))
            flattenedNode = new Modulizer().Visit(flattenedNode).NormalizeWhitespace();
        
        
        //for (var i = 0; i <= RandomNumberGenerator.GetInt32(1,3); i++) // run multiple times for good confusing generation idk lol
        //    modulizedNode = new OpaquePredicateRewriter().Visit(modulizedNode).NormalizeWhitespace();
        
        if (!skipAstRewriters)
        {
            for (var i = 0; i <= RandomNumberGenerator.GetInt32(1,3); i++) // run multiple times for good confusing generation idk lol
                flattenedNode = new ControlFlowRewriter(false).Visit(flattenedNode).NormalizeWhitespace();

            flattenedNode = new OpaquePredicateRewriter().Visit(flattenedNode).NormalizeWhitespace();
        }
        //flattenedNode = new RandomRewriter().Visit(flattenedNode);
        // Finalize
        
        var wrapped = new ScriptWrapper(wrappedParameters).Visit(flattenedNode);
        var node = new IdentifierRewriter(serialized, module.EntryPoint).Visit(wrapped);
        var finalized = new DoStatementRewriter().Visit(node);

        if (vmPlan.AntiTamper)
        {
            try
            {
                /* The anti-tamper suite is prepended after every AST rewriter has run, so the probes
                   are shipped exactly as written and cost no rewriting time. */
                var withPrologue = AntiTamperSuite.Build() + "\n" + finalized.ToFullString();
                var reparsed = LuaSyntaxTree.ParseText(withPrologue, new LuaParseOptions(LuaSyntaxOptions.Luau));

                if (!reparsed.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error))
                    finalized = reparsed.GetRoot();
            }
            catch (Exception)
            {
                /* Never fail a build because the prologue could not be attached. */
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