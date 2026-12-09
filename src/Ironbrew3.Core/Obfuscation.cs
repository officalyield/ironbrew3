// This file is a part of the IronBrew3 obfuscation software, see LICENSE for details. 
// ReSharper disable InconsistentNaming
//#define TESTING_COMPILER

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Ironbrew3.Core.BytecodeLibrary;
using Ironbrew3.Core.Compilation;
using IronBrew3.Core.Obfuscator.Builders;
using Ironbrew3.Core.Obfuscator.Builders.Free;
using Ironbrew3.Core.Obfuscator.IR;
using Ironbrew3.Core.Obfuscator.Rebuilding;

using Ironbrew3.Core.Obfuscator.SyntaxTree;
using Ironbrew3.Core.Obfuscator.SyntaxTree.ScriptRewriters;
using Ironbrew3.Core.Obfuscator.SyntaxTree.NamingStrategies;
using Ironbrew3.Core.Obfuscator.SyntaxTree.ScriptRewriters.Security;
using Loretta.CodeAnalysis;
using Loretta.CodeAnalysis.Lua;
using Loretta.CodeAnalysis.Lua.Syntax;
using Loretta.CodeAnalysis.Lua.Experimental;

using Version = Ironbrew3.Core.Obfuscator.Version;

namespace Ironbrew3.Core;

public static class IB3
{
    public static readonly bool IsRunningFromNUnit = AppDomain.CurrentDomain.GetAssemblies().Any(a => a.FullName!.ToLowerInvariant().StartsWith("nunit.framework"));
    private const string IB3_WATERMARK = "--obfuscated with ironbrew3:tm:\n";
    
    internal static void ShuffleList<T>(this IList<T> list)
    {
        for (var i = 0; i < list.Count; i++)
        {
            var j = Ib3Random.GetInt32(i, list.Count);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }

    internal static List<List<T>> SplitList<T>(this List<T> list, int chunkSize, bool offset = false)
    {
        var maxSize = chunkSize;
        
        if (chunkSize <= 0)
            throw new ArgumentException("chunkSize must be greater than 0.");

        var retVal = new List<List<T>>();
        var index = 0;
        var isOffset = false;
        while (index < list.Count)
        {
            var count = list.Count - index > chunkSize ? chunkSize : list.Count - index;
            retVal.Add(list.GetRange(index, count));

            index += chunkSize;

            if (isOffset)
            {
                chunkSize = maxSize;
                isOffset = false;
            }
            
            if (offset && Ib3Random.GetInt32(5) == 1)
            {
                chunkSize = Ib3Random.GetInt32(4) == 1 ? chunkSize - 1 : 1;
                isOffset = true;
            }
        }

        return retVal;
    }
    
    /// <summary>
    /// Returns the inner expression ignoring parentheses.
    /// </summary>
    /// <param name="node"></param>
    /// <returns></returns>
    internal static ExpressionSyntax GetInnerExpression(this ExpressionSyntax node)
    {
        do
        {
            if (node is ParenthesizedExpressionSyntax parenthesis)
                node = parenthesis.Expression;
        } while (node is ParenthesizedExpressionSyntax);

        return node;
    }

    static IB3()
    {
        // TODO: Source Generators
    }
    
    private static byte[] XorStr(int key, byte[] bytes)
    {
        var newBytes =  new byte[bytes.Length];
        for (var i = 0; i < bytes.Length; i++)
        {
            newBytes[i] = (byte)(bytes[i] ^ key);
        }

        //var strr = LuaEncoding.GetString(newBytes);
        return newBytes;
    }

    /// <summary>
    /// Western european (ISO) encoding.
    /// </summary>
    public static readonly Encoding LuaEncoding = Encoding.GetEncoding(28591);

    private static byte[] CompileLuau(string session, string source)
    {
        var isLinux = RuntimeInformation.IsOSPlatform(OSPlatform.Linux);
        var luauFile = isLinux ? "./Lua/luau-compile" : "luau-compile.exe";
        
        File.WriteAllText($"t{session}-source.lua", source);
        
        var psi = new ProcessStartInfo
        {
            FileName = luauFile,
            Arguments = $"--binary -g2 -O{Environment.GetEnvironmentVariable("IB3_OPT") ?? "1"} t{session}-source.lua",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };

        using var process = Process.Start(psi);

        using (var file = File.Create($"t{session}.luac"))
        {
            process.StandardOutput.BaseStream.CopyTo(file);
        }

        process.WaitForExit(); // ensure process fully exits
        process.WaitForExitAsync(); // just in case, should be redundant but better safe than sorry
        
        var bytes = File.ReadAllBytes($"t{session}.luac");
        
#if !DEBUG
        File.Delete($"t{session}.luac");
        File.Delete($"t{session}-source.lua");
        File.Delete($"t{session}-compile.lua");
#endif
        
        return bytes;
    }
    
    /// <summary>Upper bound for the second pass: the double VM is skipped on pathologically large output.</summary>
    private const int DoubleVmMaxSourceBytes = 2_500_000;

    public static (bool, string) Obfuscate(string input, Version version, double id = 0)
        => Obfuscate(input, version, id, 0);

    private static (bool, string) Obfuscate(string input, Version version, double id, int layer)
    {
#if DEBUG
        Console.WriteLine("DEBUG!");
#endif

        /* The layer that is about to be virtualised by a second pass is built *without* the anti-tamper
           prologue. Its environment probes would run inside the outer VM, where getfenv/setfenv and
           metatable behaviour are emulated: a legitimately clean host then fails a probe and the guest
           poisons itself, silently. The outermost layer carries the probes instead, which is where they
           protect the whole chunk. If the second pass cannot be produced, the build is redone with the
           prologue (layer -1 = single layer, probes on). */
        var willDoubleVm = layer == 0 && FeatureFlag.IsEnabled(Feature.FREE_VERSION_DOUBLE_VM);
        var antiTamperWasEnabled = FeatureFlag.IsEnabled(Feature.FREE_VERSION_GENERATES_ANTI_TAMPER);

        if (willDoubleVm && antiTamperWasEnabled)
            FeatureFlag.Set(Feature.FREE_VERSION_GENERATES_ANTI_TAMPER, false);

        var preprocessingTree = LuaSyntaxTree.ParseText(input, new LuaParseOptions(LuaSyntaxOptions.Luau));
        
        if (preprocessingTree.GetDiagnostics().FirstOrDefault(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error) is { })
        {
            return (false, $"Syntax Error; {string.Join(",\n", preprocessingTree.GetDiagnostics().ToList())}");
        }
        
        /* Preprocessing for macros and artificial limits */
        var processedNode = Preprocessor.Process(preprocessingTree.GetRoot());
        
        var session = Guid.NewGuid().ToString().Replace("-", "");
#if DEBUG
        session = "debug";
#endif
        var source = processedNode.ToFullString();
        
        // NormalizeWhitespace().ToFullString()
        var bytecode = CompileLuau(session, source);
        
        /* Deserializing and rebuilding Luau modules */
        var luauModule = new Reader(new BinaryReader(new MemoryStream(bytecode))).ReadModule();
        luauModule.StringList.Add(LuaEncoding.GetString(XorStr(69, LuaEncoding.GetBytes("ID: " + id.ToString(CultureInfo.InvariantCulture)))));
        luauModule.PrototypeList[luauModule.EntryPoint].ConstantList.Add(new StringRef(luauModule.StringList.Count - 1));
#if DEBUG
        foreach (var proto in luauModule.PrototypeList)
        {
            Console.WriteLine(proto.ToString(luauModule, luauModule.EntryPoint == luauModule.PrototypeList.IndexOf(proto)));
        }
#endif
        var module = Rebuilder.Rebuild(luauModule);

        if (Environment.GetEnvironmentVariable("IB3_DUMP_IR") is { Length: > 0 } irPath)
            File.WriteAllText(irPath, module.ToString());
        
#if DEBUG
        Console.WriteLine("--------------------");
#endif

        /* Script building */
        SyntaxNode obfuscatedNode;
        
        switch (version)
        {
            case Version.Free:
            {
                var (success, script) = new FreeScriptBuilder().Build(module);

                if (success == false)
                    throw new Exception("Obfuscation failure!");

                obfuscatedNode = script;
                break;
            }
            default:
                throw new ArgumentOutOfRangeException(nameof(version), version, null);
        }

        /* Debug aid: IB3_DUMP=<path> writes the pre-minification script so failing handlers can be read. */
        var dumpPath = Environment.GetEnvironmentVariable("IB3_DUMP");
        if (!string.IsNullOrEmpty(dumpPath))
            File.WriteAllText(dumpPath, ((LuaSyntaxNode)obfuscatedNode.NormalizeWhitespace()).ToFullString());

        /* Integer constants are rendered as hex / binary with digit separators so the constant pool does
           not read as a column of plain decimals. Bit-identical: only the notation changes. */
        obfuscatedNode = NumericStyleRewriter.Apply(obfuscatedNode);

        var beautified = (LuaSyntaxNode)obfuscatedNode.NormalizeWhitespace();
        var obfuscatedBeautified = LuaSyntaxTree.Create(beautified);

        string body;

        try
        {
            body = obfuscatedBeautified.Minify(CustomNamingStrategies.ShuffledNamingStrategy).GetRoot().ToFullString();
        }
        catch (Exception)
        {
            /* The Loretta renamer occasionally trips over a scope shape produced by the control flow
               passes ("slot released two times"). A build must still produce working output, so fall
               back to the beautified script: identifiers stay readable, the VM stays protected. */
            body = beautified.ToFullString();
        }

        var result = FeatureFlag.IsEnabled(Feature.INCLUDE_WATERMARK) ? IB3_WATERMARK + body : body;

        /* Double VM: feed the generated VM script back through the whole pipeline. The second pass gets
           its own keys, opcode permutation, dispatcher split and entry shell, so the bootstrap that
           the first pass produced is itself virtualised. */
        if (willDoubleVm)
            FeatureFlag.Set(Feature.FREE_VERSION_GENERATES_ANTI_TAMPER, antiTamperWasEnabled);

        if (willDoubleVm && result.Length is > 0 and <= DoubleVmMaxSourceBytes)
        {
            /* The second pass virtualises the bootstrap itself, which is a single prototype of several
               thousand instructions. Three passes are skipped there because they are either useless on
               a payload that already runs once or actively break the re-lifted dispatcher:

                 * super instruction fusion gives nothing on a one-shot bootstrap and its long-range
                   jumps interact badly with a prototype of that size;
                 * the legacy SUPEROPERATORS pass then takes its place (it only runs when fusion is off)
                   and emits SUPEROP instructions with unpacked operands, which dispatch into an
                   unrelated handler ("attempt to index function with number" / arithmetic on nil);
                 * the startup/periodic integrity hook checksums the decoded image, but the outer layer
                   re-ciphers that image, so the inner guard sees a mismatch and spins in its trap loop.

               Every other hardening pass (VMP, dynamic keys, CFS/CFF, MBA, dead virtuals, anti-tamper)
               stays on for the outer layer. */
            var fusionWasEnabled = FeatureFlag.IsEnabled(Feature.FREE_VERSION_GENERATES_SUPERINSTRUCTIONS);
            var legacySuperWasEnabled = FeatureFlag.IsEnabled(Feature.FREE_VERSION_GENERATES_SUPEROPERATORS);
            var integrityWasEnabled = FeatureFlag.IsEnabled(Feature.FREE_VERSION_GENERATES_INTEGRITY_CHECKS);
            FeatureFlag.Set(Feature.FREE_VERSION_GENERATES_SUPERINSTRUCTIONS, false);
            FeatureFlag.Set(Feature.FREE_VERSION_GENERATES_SUPEROPERATORS, false);
            FeatureFlag.Set(Feature.FREE_VERSION_GENERATES_INTEGRITY_CHECKS, false);

            try
            {
                /* The second pass re-lifts a generated bootstrap that is one huge prototype with
                   deeply nested vararg closures. A Luau lifter edge case there (an instruction whose
                   auxiliary index no longer resolves after the pass chain) must never cost the user a
                   build: the first pass is already fully hardened (VMP, dynamic keys, CFS/CFF, MBA,
                   anti-tamper, poisoned shell), so a failed second pass degrades to it instead of
                   throwing. */
                var (secondOk, second) = Obfuscate(result, version, id, layer + 1);

                if (secondOk && second.Length > 0)
                    return (true, second);

                Console.Error.WriteLine("[DoubleVM] second pass produced no output; falling back to the single pass build");
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Console.Error.WriteLine($"[DoubleVM] second pass failed ({ex.GetType().Name}); falling back to the single pass build");
                if (Environment.GetEnvironmentVariable("IB3_DOUBLEVM_DEBUG") is { Length: > 0 })
                    Console.Error.WriteLine(ex.ToString());
            }
            finally
            {
                FeatureFlag.Set(Feature.FREE_VERSION_GENERATES_SUPERINSTRUCTIONS, fusionWasEnabled);
                FeatureFlag.Set(Feature.FREE_VERSION_GENERATES_SUPEROPERATORS, legacySuperWasEnabled);
                FeatureFlag.Set(Feature.FREE_VERSION_GENERATES_INTEGRITY_CHECKS, integrityWasEnabled);
            }
        }

        /* No second layer (dropped by the size cap, or the second pass failed): this layer carries the
           whole protection, so it must be rebuilt with its anti-tamper prologue. layer = -1 marks a
           single-layer build, which neither suppresses the prologue nor recurses again. */
        if (willDoubleVm && antiTamperWasEnabled)
            return Obfuscate(input, version, id, -1);

        return (true, result);
    }
    
    public static void OutputInstructions(string input)
    {
        var sourceModule = Compiler.Compile(LuaSyntaxTree.ParseText(input));
        var module = Rebuilder.Rebuild(sourceModule); 
        
        Console.WriteLine(module.ToString());
    }
}
