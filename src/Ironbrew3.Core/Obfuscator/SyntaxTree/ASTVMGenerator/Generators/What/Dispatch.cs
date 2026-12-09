// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details.

using System.Security.Cryptography;
using Ironbrew3.Core.Obfuscator.SyntaxTree.AstVmGenerator.Helpers;
using Ironbrew3.Core.Obfuscator.SyntaxTree.AstVmGenerator.IR;
using Loretta.CodeAnalysis;
using Loretta.CodeAnalysis.Lua.Syntax;
using static Loretta.CodeAnalysis.Lua.SyntaxFactory;

namespace Ironbrew3.Core.Obfuscator.SyntaxTree.AstVmGenerator.Generators;

public partial class AstVmGenerator
{
    private List<DispatchEntry> BuildDispatchEntries(List<MinAst> instructions, List<List<MinAst>> blocks)
    {
        var entries = new List<DispatchEntry>();

        var realPcs = new HashSet<int>(blocks.Select(b => Pc(b[0].Index)));
        var fakePcs = new List<int>();
        foreach (var _ in blocks)
        {
            if (!ChanceHits(Options.FakePathChancePct)) continue;

            int p;
            var attempts = 0;
            do
            {
                p = Ib3Random.GetInt32(Options.PcMin, Options.PcMax);
                
                if (++attempts > 100) 
                    break;
            }
            while (realPcs.Contains(p) || fakePcs.Contains(p));
            if (attempts <= 100) fakePcs.Add(p);
        }

        foreach (var block in blocks)
        {
            var bodyStmts = new List<StatementSyntax>();

            foreach (var ins in block)
                bodyStmts.AddRange(BuildInstructionBody(ins));

            if (IsLinearOpcode(block[^1].StatementOpcode))
            {
                var advance = BuildAdvance(block[^1]);
                var insertAt = bodyStmts.Count; // default: end
                if (Options.ShufflePcWritePosition && bodyStmts.Count > 0)
                {
                    insertAt = Roll(bodyStmts.Count + 1);
                }
                bodyStmts.Insert(insertAt, advance);
            }

            if (fakePcs.Count > 0 && ChanceHits(Options.FakeGuardChancePct))
            {
                var fake = fakePcs[Roll(fakePcs.Count)];
                bodyStmts.Add(BuildFakeGuard(fake));
            }

            entries.Add(new DispatchEntry
            {
                PcValue = Pc(block[0].Index),
                Body = bodyStmts,
                IsFake = false,
                Hotness = LoopNestingDepth(block[0]),
            });
        }

        foreach (var fakePc in fakePcs)
        {
            var allTargets = realPcs.ToList();
            allTargets.AddRange(fakePcs);
            entries.Add(new DispatchEntry
            {
                PcValue = fakePc,
                Body = BuildFakeBody(allTargets),
                IsFake = true,
                Hotness = 0,
            });
        }

        return entries;
    }

    private StatementSyntax BuildRawPcSet(int realPc)
    {
        if (!Options.EncodePc)
            return ParseStatement($"{PcVar} = {realPc};");

        var (lhs, rhs) = EncodePcAssignParts(realPc);
        return ParseStatement($"{lhs} = {rhs};");
    }

    private StatementSyntax BuildFakeGuard(int fakePc)
    {
        var cond = Roll(3) switch
        {
            0 => "1 == 0",
            1 => "1 ~= 1",
            _ => "false",
        };

        if (!Options.EncodePc)
            return ParseStatement($"if {cond} then {PcVar} = {fakePc}; end");

        var (lhs, rhs) = EncodePcAssignParts(fakePc);
        return ParseStatement($"if {cond} then {lhs} = {rhs}; end");
    }

    private List<StatementSyntax> BuildFakeBody(List<int> allPcTargets)
    {
        var stmts = new List<StatementSyntax>();

        if (Roll(2) == 0)
        {
            stmts.Add(BuildRawPcSet(PickTarget()));
        }
        else
        {
            var t = PickTarget();
            var f = PickTarget();
            var lhs = Ib3Random.GetInt32(0, 100);
            var rhs = Ib3Random.GetInt32(0, 100);
            var op = Roll(4) switch
            {
                0 => "<",
                1 => ">",
                2 => "==",
                _ => "~=",
            };

            if (!Options.EncodePc)
            {
                stmts.Add(ParseStatement($"if {lhs} {op} {rhs} then {PcVar} = {t}; else {PcVar} = {f}; end"));
            }
            else
            {
                var (tLhs, tRhs) = EncodePcAssignParts(t);
                var (fLhs, fRhs) = EncodePcAssignParts(f);
                stmts.Add(ParseStatement(
                    $"if {lhs} {op} {rhs} then {tLhs} = {tRhs}; " +
                    $"else {fLhs} = {fRhs}; end"));
            }
        }

        return stmts;

        int PickTarget() => Roll(10) < 6 ? HaltSentinel : allPcTargets[Roll(allPcTargets.Count)];
    }

    private List<StatementSyntax> BuildDispatchLoop(List<StatementSyntax> dispatchBody)
    {
        var result = new List<StatementSyntax>();

        if (!Options.EncodePc)
        {
            result.Add(WhileStatement(
                ParseExpression($"{PcVar} ~= {HaltExpr}"),
                StatementList(dispatchBody)));
            return result;
        }

        if (Options.OptimizeForSpeed)
        {
            var shape   = Options.ChangeLoopShape   ? Roll(3) : 0;
            var snapPos = Options.RandomizeSnapshotPosition ? Roll(2) : 0;

            return snapPos == 1 ? BuildBottomSnapshotLoop(dispatchBody) : BuildTopSnapshotLoop(dispatchBody, shape);
        }

        var classicBody = new List<StatementSyntax>
        {
            ParseStatement($"local {PcVar} = {PcAVar} - {PcBVar};"),
        };
        classicBody.AddRange(dispatchBody);
        result.Add(WhileStatement(
            ParseExpression($"({PcAVar} - {PcBVar}) ~= {HaltExpr}"),
            StatementList(classicBody)));
        return result;
    }

    private List<StatementSyntax> BuildTopSnapshotLoop(
        List<StatementSyntax> dispatchBody, int shape)
    {
        var result   = new List<StatementSyntax>();
        var snapshot = ParseStatement($"local {PcVar} = {PcAVar} - {PcBVar};");

        switch (shape)
        {
            case 0:
                // while true do <snap>; if _PC == sent then break end; <body>; end
                var s0 = new List<StatementSyntax> { snapshot,
                    ParseStatement($"if {PcVar} == {HaltExpr} then break end;") };
                s0.AddRange(dispatchBody);
                result.Add(WhileStatement(ParseExpression("true"), StatementList(s0)));
                break;

            case 1:
            {
                // while true do <snap>; if _PC ~= sent then <body> else break end; end
                var inner = IfStatement(
                    ParseExpression($"{PcVar} ~= {HaltExpr}"),
                    StatementList(dispatchBody),
                    new SyntaxList<ElseIfClauseSyntax>(),
                    ElseClause(StatementList(ParseStatement("break;"))));
                result.Add(WhileStatement(
                    ParseExpression("true"),
                    StatementList(snapshot, inner)));
                break;
            }

            default:
            {
                // repeat <snap>; if _PC == sent then break end; <body>; until false
                var rb = new List<StatementSyntax> { snapshot,
                    ParseStatement($"if {PcVar} == {HaltExpr} then break end;") };
                rb.AddRange(dispatchBody);
                result.Add(RepeatUntilStatement(
                    StatementList(rb),
                    ParseExpression("false")));
                break;
            }
        }

        return result;
    }

    private List<StatementSyntax> BuildBottomSnapshotLoop(List<StatementSyntax> dispatchBody)
    {
        var result = new List<StatementSyntax>
        {
            ParseStatement($"local {PcVar} = {PcAVar} - {PcBVar};"),
        };

        var bodyStmts = new List<StatementSyntax>(dispatchBody)
        {
            ParseStatement($"{PcVar} = {PcAVar} - {PcBVar};"),
        };

        result.Add(WhileStatement(
            ParseExpression($"{PcVar} ~= {HaltExpr}"),
            StatementList(bodyStmts)));
        return result;
    }
}