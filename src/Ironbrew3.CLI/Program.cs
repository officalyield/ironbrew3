// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details. 

using Ironbrew3.Core;
using Version = Ironbrew3.Core.Obfuscator.Version;

namespace Ironbrew3;

static class Program
{
    public static class Constants
    {
        public const string Watermark = "--ironbrew-3:tm: obfuscation\n";
        public const Version ActiveVersion = Version.Free;
        public static readonly ConsoleColor DefaultColor = Console.ForegroundColor;
    }

    public static (bool, string) ObfuscateFile(string inputPath, string outputPath)
    {

        #if DEBUG
        Console.WriteLine($"< Obfuscating File: '{inputPath}' >");
        #endif
        var source = File.ReadAllText(inputPath);
        var obfuscatedResult = IB3.Obfuscate(source, Version.Free);

        if (!obfuscatedResult.Item1)
            return (false, $"File failed to obfuscate (ObfuscateFile); {obfuscatedResult}");

        
        #if DEBUG

        // Create directory if it doesn't exist
        if (!Directory.Exists("tests"))
        {
            Console.WriteLine("Don't forget to create input.lua in the tests/ directory for testing!");
            Directory.CreateDirectory("tests");
            if (!Directory.Exists("tests/free"))
            {
                Directory.CreateDirectory("tests/free");
            }
        }
        
        File.WriteAllText("tests/obfuscated.lua", obfuscatedResult.Item2);
        #endif
        
        File.WriteAllText(outputPath, obfuscatedResult.Item2);
        #if DEBUG
        Console.WriteLine($"Saved to {outputPath}");
        #endif
        return (true, "");
    }
    
    
    
    /// <summary>
    /// Applies a comma separated feature list such as <c>CFS,VMP,DOUBLE_VM</c>. Accepts the bare name,
    /// the full enum name, and the <c>GENERATES_</c> infix, so both <c>SUPERINSTRUCTIONS</c> and
    /// <c>FREE_VERSION_GENERATES_SUPERINSTRUCTIONS</c> resolve.
    /// </summary>
    private static void ApplyFeatureList(string? list, bool value)
    {
        if (list is not { Length: > 0 })
            return;

        foreach (var rawName in list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var name = rawName.StartsWith("FREE_VERSION_", StringComparison.Ordinal) ? rawName : "FREE_VERSION_" + rawName;
            if (!Enum.TryParse<Feature>(name, out var feature))
            {
                var withGenerates = name.Replace("FREE_VERSION_", "FREE_VERSION_GENERATES_");
                Enum.TryParse(withGenerates, out feature);
            }

            if (Enum.IsDefined(feature))
                FeatureFlag.Set(feature, value);
        }
    }

    static void Main(string[] args)
    {
        /* Debug switch: IB3_PLAIN=1 disables the instruction level passes so a VM failure can be
           narrowed down to a handler instead of a fused super opcode. */
        /* IB3_PRESET=maximum turns on every hardening pass (MBA, CFS, VMP, dynamic keys,
           integrity checks, anti-tamper, CFF) exactly like the documented max preset. */
        if (string.Equals(Environment.GetEnvironmentVariable("IB3_PRESET"), "maximum", StringComparison.OrdinalIgnoreCase))
            FeatureFlag.ApplyPreset(SecurityPreset.Maximum);

        /* IB3_DISABLE=CFS,VMP,... turns individual flags off after the preset is applied. */
        ApplyFeatureList(Environment.GetEnvironmentVariable("IB3_DISABLE"), false);

        /* IB3_ENABLE=CFS,VMP,... turns individual flags on after the preset (default off). The mirror
           of IB3_DISABLE: it is how a pass is added one at a time when a build fails somewhere in
           the pipeline. */
        ApplyFeatureList(Environment.GetEnvironmentVariable("IB3_ENABLE"), true);

        if (Environment.GetEnvironmentVariable("IB3_NO_STR") == "1")
        {
            FeatureFlag.Set(Feature.XOR_AND_WRAP_STRINGS, false);
            FeatureFlag.Set(Feature.PUSH_NUMBERS_INSIDE_VARARG, false);
        }

        if (Environment.GetEnvironmentVariable("IB3_PLAIN") == "1")
        {
            FeatureFlag.Set(Feature.FREE_VERSION_GENERATES_SUPEROPERATORS, false);
            FeatureFlag.Set(Feature.FREE_VERSION_GENERATES_POLYMORPHICS, false);
            FeatureFlag.Set(Feature.FREE_VERSION_GENERATES_DEAD_VIRTUALS, false);
            FeatureFlag.Set(Feature.FREE_VERSION_MODULIZE, false);
        }

        // So we can use this as a binary/actual cli
        if (args.Length == 0)
        {
            var (success, msg) = ObfuscateFile("tests/input.lua", "obfuscated.lua");
            if (!success)
                Console.WriteLine($"{success} {msg}");
            return;
        }

        if (args.Length != 2)
        {
            throw new ArgumentException("Invalid arguments, expected <inputFile> <outputFile>");
        }

        var inputPath = args[0];
        var outputPath = args[1];
        
        var (s, m) = ObfuscateFile(inputPath, outputPath);
        if (!s)
            throw new Exception(m);
        else
        {
            Console.WriteLine($"Saved to {outputPath}");
        }
    }
}