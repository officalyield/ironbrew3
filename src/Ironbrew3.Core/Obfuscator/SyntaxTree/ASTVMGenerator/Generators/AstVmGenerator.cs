// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details.

using System.Security.Cryptography;
using Ironbrew3.Core.Obfuscator.SyntaxTree.AstVmGenerator.IR;
using Loretta.CodeAnalysis;
using Loretta.CodeAnalysis.Lua.Syntax;
using static Loretta.CodeAnalysis.Lua.SyntaxFactory;

namespace Ironbrew3.Core.Obfuscator.SyntaxTree.AstVmGenerator.Generators;

internal class DispatchEntry
{
    public int PcValue;
    public List<StatementSyntax> Body = [];
    public bool IsFake;

    public int Hotness; // korean girls <<3
}

public partial class AstVmGenerator
{
    public static StatementListSyntax GenerateAstVm(AstBlock astBlock) => GenerateAstVm(astBlock, new AstVmOptions());

    public static StatementListSyntax GenerateAstVm(AstBlock astBlock, AstVmOptions options) => new AstVmGenerator(astBlock, options).Generate();


    public readonly AstBlock AstBlock;
    public readonly AstVmOptions Options;

    public readonly string PcVar;

    public readonly string PcAVar;
    public readonly string PcBVar;

    public readonly string ForVarPrefix;
    public readonly string ForLimPrefix;
    public readonly string ForStpPrefix;
    public readonly string ForInitFlagPrefix;
    public readonly string RepeatFlagPrefix;
    public readonly string GenericForFnPrefix;
    public readonly string GenericForStatePrefix;
    public readonly string GenericForVarPrefix;
    public readonly string GenericForFlagPrefix;

    public readonly int HaltSentinel;

    public readonly Dictionary<int, int> PcMap = new();

    private readonly HashSet<string> _takenNames = [];
    private readonly List<string> _rollingKeyNames = [];

    private readonly List<string> _polyBranchStates = [];
    
    private static readonly ParameterListSyntax EmptyParamList = ((AnonymousFunctionExpressionSyntax)ParseExpression("function() end")).Parameters;

    public AstVmGenerator(AstBlock astBlock, AstVmOptions options)
    {
        AstBlock = astBlock;
        Options = options;

        PcVar                 = Name("_PC");
        PcAVar                = Name("_PCa");
        PcBVar                = Name("_PCb");
        ForVarPrefix          = Name("_fvar");
        ForLimPrefix          = Name("_flim");
        ForStpPrefix          = Name("_fstp");
        ForInitFlagPrefix     = Name("_finit");
        RepeatFlagPrefix      = Name("_rflag");
        GenericForFnPrefix    = Name("_gf");
        GenericForStatePrefix = Name("_gs");
        GenericForVarPrefix   = Name("_gvar");
        GenericForFlagPrefix  = Name("_gfinit");

        HaltSentinel = options.IsHaltSentinel ? -(Roll(9999) + 1) : -1;
        
        return;

        string Name(string fixedName) => options.MangleNames ? RandomIdent(_takenNames) : Track(fixedName);
    }

    private string Track(string name)
    {
        _takenNames.Add(name);
        return name;
    }

    public StatementListSyntax Generate()
    {
        var instructions = AstBlock.IRFormat
            .Where(m => m.StatementOpcode != StatementOpcode.StatementList)
            .OrderBy(m => m.Index)
            .ToList();

        if (instructions.Count == 0)
            return StatementList();

        BuildPcMap(instructions);

        var leaders = ComputeLeaders(instructions);
        var blocks  = GroupIntoBlocks(instructions, leaders);

        var output = new List<StatementSyntax>();

        var hoistedDecl = BuildHoistedDeclaration(instructions);
        if (hoistedDecl != null)
            output.Add(hoistedDecl);

        if (Options is { EncodePc: true, UseRollingKeys: true })
        {
            InitializeRollingKeys();
            var keyDecl = BuildRollingKeyDeclaration();
            output.Add(keyDecl);
        }

        var entry = Pc(instructions[0].Index);

        if (Options.EncodePc)
        {
            var (initA, initB) = EncodePcLiterals(entry);
            output.Add(ParseStatement($"local {PcAVar}, {PcBVar} = {initA}, {initB};"));
        }
        else
        {
            output.Add(ParseStatement($"local {PcVar} = {entry};"));
        }

        var entries = BuildDispatchEntries(instructions, blocks);

        if (_polyBranchStates.Count > 0)
        {
            var names = string.Join(", ", _polyBranchStates);
            var zeros = string.Join(", ", _polyBranchStates.Select(_ => "0"));
            output.Add(ParseStatement($"local {names} = {zeros};"));
        }

        var dispatchBody = BuildDispatchBody(entries);

        output.AddRange(BuildDispatchLoop(dispatchBody));

        return StatementList(output).NormalizeWhitespace();
    }

    private void BuildPcMap(List<MinAst> instructions)
    {
        if (!Options.RandomizePcValues)
        {
            foreach (var ins in instructions)
                PcMap[ins.Index] = ins.Index;
            
            return;
        }

        var rangeSize = Math.Max(1, Options.PcMax - Options.PcMin);
        var maxAttempts = Math.Max(64, rangeSize / 4);

        var used = new HashSet<int>();
        foreach (var ins in instructions)
        {
            var v = -1;
            var assigned = false;
            for (var attempt = 0; attempt < maxAttempts; attempt++)
            {
                v = Ib3Random.GetInt32(Options.PcMin, Options.PcMax);
                if (!used.Add(v)) 
                    continue;
                
                assigned = true;
                break;
            }
            if (!assigned)
            {
                v = Options.PcMin;
                while (used.Contains(v) && v < Options.PcMax)
                    v++;
                
                if (v >= Options.PcMax)
                    throw new InvalidOperationException("PC range is too small for the number of instructions; " + "increase AstVmOptions.PcMax or decrease PcMin.");
                used.Add(v);
            }
            PcMap[ins.Index] = v;
        }
    }

    public int Pc(int originalIndex)
    {
        if (originalIndex == -1) 
            return HaltSentinel;
        
        return PcMap.GetValueOrDefault(originalIndex, HaltSentinel);
    }

    public int PcReal(int originalPc) => Pc(originalPc);

    public string HaltExpr => HaltSentinel.ToString();


    private void InitializeRollingKeys()
    {
        _rollingKeyNames.Clear();

        var min = Math.Max(0, Options.RollingKeyMinN);
        var max = Math.Max(min, Options.RollingKeyMaxN);
        if (max == 0) 
            return;

        var n = Ib3Random.GetInt32(min, max + 1);
        for (var i = 0; i < n; i++)
        {
            var name = Options.MangleNames ? RandomIdent(_takenNames) : NextFixedKeyName();
            _rollingKeyNames.Add(name);
            _takenNames.Add(name);
        }
    }

    private string NextFixedKeyName()
    {
        for (var i = 1; i <= int.MaxValue - 1; i++)
        {
            var candidate = $"_K{i}";
            if (_takenNames.Add(candidate))
                return candidate;
        }
        throw new InvalidOperationException("Could not allocate rolling key name");
    }

    private StatementSyntax BuildRollingKeyDeclaration()
    {
        if (_rollingKeyNames.Count == 0) 
            return null!;

        var inits = new List<long>(_rollingKeyNames.Count);
        for (var i = 0; i < _rollingKeyNames.Count; i++)
        {
            var v = Ib3Random.GetInt32(1, Math.Max(2, Options.RollingKeyInitMagnitude));
            inits.Add(v);
        }

        var names = string.Join(", ", _rollingKeyNames);
        var initsStr = string.Join(", ", inits);
        return ParseStatement($"local {names} = {initsStr};");
    }

    private List<(string name, int coeff)> PickKeyMix()
    {
        var result = new List<(string, int)>();
        if (_rollingKeyNames.Count == 0) 
            return result;

        if (!ChanceHits(Options.RollingKeyMixChancePct))
            return result;

        var cap = Math.Min(_rollingKeyNames.Count, Math.Max(1, Options.RollingKeyMixMaxTerms));
        var n = Roll(cap) + 1;

        var pool = new List<string>(_rollingKeyNames);
        for (var i = 0; i < n; i++)
        {
            var j = Roll(pool.Count);
            var name = pool[j];
            pool.RemoveAt(j);
            result.Add((name, Roll(8) + 1));
        }
        return result;
    }

    private string RenderKeyMix(List<(string name, int coeff)> mix)
    {
        if (mix.Count == 0) 
            return string.Empty;

        var parts = new List<string>(mix.Count);
        foreach (var (name, coeff) in mix)
        {
            string term;
            if (coeff == 1)
            {
                term = name;
            }
            else if (Options.OptimizeForSpeed)
            {
                term = Roll(2) == 0 ? $"{coeff} * {name}" : $"{name} * {coeff}";
            }
            else
            {
                term = Roll(3) switch
                {
                    0 => $"{coeff} * {name}",
                    1 => $"{name} * {coeff}",
                    _ => coeff <= 3 ? string.Join(" + ", Enumerable.Repeat(name, coeff)) : $"{coeff} * {name}",
                };
            }
            parts.Add(term);
        }

        return string.Join(" + ", parts);
    }

    private string RenderKeyUpdate(string keyName)
    {
        var a = Roll(99) + 1;

        if (Options.OptimizeForSpeed)
            return Roll(2) == 0 ? $"{keyName} + {a}" : $"{keyName} - {a}";

        var b = Roll(99) + 1;
        const int mod = 999_983;

        return Roll(5) switch
        {
            0 => $"{keyName} + {a}",
            1 => $"{keyName} - {a}",
            2 => $"({keyName} + {a}) % {mod}",
            3 => $"({keyName} * {a} + {b}) % {mod}",
            _ => FoldedAddSub(keyName, a, b),
        };
    }

    private string FoldedAddSub(string keyName, int a, int b)
    {
        for (var attempt = 0; attempt < 8 && a == b; attempt++)
            b = Roll(99) + 1;
        
        if (a == b) 
            b = (b % 99) + 1;

        var delta = a - b;
        return delta > 0 ? $"{keyName} + {delta}" : $"{keyName} - {-delta}";
    }

    public class UpdateBundle
    {
        public readonly List<(string name, string expr)> Pairs = [];
    }

    private UpdateBundle PickKeyUpdates()
    {
        var bundle = new UpdateBundle();
        if (_rollingKeyNames.Count == 0) 
            return bundle;
        
        if (!ChanceHits(Options.RollingKeyUpdateChancePct)) 
            
            return bundle;

        var cap = Math.Min(_rollingKeyNames.Count, Math.Max(1, Options.RollingKeyMaxUpdatesPerSite));
        var n = Roll(cap) + 1;

        var pool = new List<string>(_rollingKeyNames);
        for (var i = 0; i < n; i++)
        {
            var j = Roll(pool.Count);
            var name = pool[j];
            pool.RemoveAt(j);
            bundle.Pairs.Add((name, RenderKeyUpdate(name)));
        }
        return bundle;
    }


    private long NextKey() => Ib3Random.GetInt32(1, Math.Max(2, Options.PcKeyMax));

    private static string CombineLiteralAndMix(long literal, string terms)
    {
        if (terms.Length == 0)
            return literal.ToString();
        
        if (literal == 0)
            return terms;
        
        return $"{literal} + {terms}";
    }

    public (string lhs, string rhs) EncodePcAssignParts(int realTargetPc)
    {
        var k = NextKey();
        var t = realTargetPc;

        var form = Roll(4);
        long litA, litB;
        bool swapLhs;
        switch (form)
        {
            case 0: litA = t + k; litB = k;     swapLhs = false; break;
            case 1: litA = k;     litB = k - t; swapLhs = false; break;
            case 2: litA = t + k; litB = k;     swapLhs = true;  break;
            default: litA = k;    litB = k - t; swapLhs = true;  break;
        }

        var mix = PickKeyMix();
        var exprA = CombineLiteralAndMix(litA, RenderKeyMix(mix));
        var exprB = CombineLiteralAndMix(litB, RenderKeyMix(mix));

        string lhsCore, rhsCore;
        if (!swapLhs)
        {
            lhsCore = $"{PcAVar}, {PcBVar}";
            rhsCore = $"{exprA}, {exprB}";
        }
        else
        {
            lhsCore = $"{PcBVar}, {PcAVar}";
            rhsCore = $"{exprB}, {exprA}";
        }

        var updates = PickKeyUpdates();
        if (updates.Pairs.Count <= 0) 
            return (lhsCore, rhsCore);
        
        lhsCore += ", " + string.Join(", ", updates.Pairs.Select(u => u.name));
        rhsCore += ", " + string.Join(", ", updates.Pairs.Select(u => u.expr));

        return (lhsCore, rhsCore);
    }

    public (string aRhs, string bRhs) EncodePcLiterals(int realTargetPc)
    {
        var k = NextKey();
        var t = realTargetPc;

        long litA, litB;
        switch (Roll(2))
        {
            case 0:  litA = t + k; litB = k;     break;
            default: litA = k;     litB = k - t; break;
        }

        var mix = PickKeyMix();
        return (
            CombineLiteralAndMix(litA, RenderKeyMix(mix)),
            CombineLiteralAndMix(litB, RenderKeyMix(mix))
        );
    }

    public string EncodePcTernaryStatement(string cond, int trueRealPc, int falseRealPc)
    {
        var k = NextKey();
        var tt = trueRealPc;
        var ff = falseRealPc;

        var form = Roll(4);
        var condOnA = (form & 1) == 0;
        var swapLhs = (form & 2) != 0;

        var mix = PickKeyMix();
        var termsA = RenderKeyMix(mix);
        var termsB = RenderKeyMix(mix);

        string exprA, exprB;
        if (condOnA)
        {
            var condPart = $"(({cond}) and {tt + k} or {ff + k})";
            exprA = termsA.Length == 0 ? condPart : $"{condPart} + {termsA}";
            exprB = CombineLiteralAndMix(k, termsB);
        }
        else
        {
            var condPart = $"(({cond}) and {k - tt} or {k - ff})";
            exprA = CombineLiteralAndMix(k, termsA);
            exprB = termsB.Length == 0 ? condPart : $"{condPart} + {termsB}";
        }

        string lhs, rhs;
        if (!swapLhs)
        {
            lhs = $"{PcAVar}, {PcBVar}";
            rhs = $"{exprA}, {exprB}";
        }
        else
        {
            lhs = $"{PcBVar}, {PcAVar}";
            rhs = $"{exprB}, {exprA}";
        }

        var updates = PickKeyUpdates();
        if (updates.Pairs.Count <= 0)
            return $"{lhs} = {rhs};";
        
        lhs += ", " + string.Join(", ", updates.Pairs.Select(u => u.name));
        rhs += ", " + string.Join(", ", updates.Pairs.Select(u => u.expr));

        return $"{lhs} = {rhs};";
    }

    public string CurrentPcExpr => Options.EncodePc ? $"({PcAVar} - {PcBVar})" : PcVar;

    private static string RandomIdent(HashSet<string> taken)
    {
        const string letters = "abcdefghijklmnopqrstuvwxyz";
        for (var attempt = 0; attempt < 1024; attempt++)
        {
            var prefix = new string(new[]
            {
                letters[Ib3Random.GetInt32(0, 26)],
                letters[Ib3Random.GetInt32(0, 26)],
            });
            var name = prefix + "_" + Ib3Random.GetInt32(100_000_000, int.MaxValue);
            if (taken.Add(name)) return name;
        }
        throw new InvalidOperationException("Could not allocate a unique mangled name");
    }

    public static bool ChanceHits(int pct) => pct > 0 && Ib3Random.GetInt32(0, 100) < pct;

    public static int Roll(int n) => Ib3Random.GetInt32(0, n);
}