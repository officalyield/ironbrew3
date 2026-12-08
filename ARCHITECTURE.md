# Ironbrew3 — architecture of the hardened (pro) pass layer

This document describes the additional protection layer that sits on top of the upstream Ironbrew3
free pipeline: what each pass does, where it lives, how the passes are ordered, and what the flags
mean.

## Pipeline order (`FreeScriptBuilder.Build`)

```
1. SelectiveVirtualization.Apply        marks per-instruction protection (macros, hot loops, engine calls)
2. ForLoopMutate / Polymorphic          (upstream passes, now protection aware)
3. ControlFlowSplitter.Apply            CFS: 2–4 instruction chunks joined by opaque jumps
4. StateMachineCFO / OpaqueJumper       CFF: dispatcher states + opaque control flow junk
5. CffOptimizer.Apply                   dead-state pruning, jump threading, NOP removal
6. AddFakeConstants / StringEncryption  string keys + decoy constants
7. module.Shuffle / PrepareForLua       constant/prototype order, jump targets, constant indices
8. MbaObfuscator.Apply                  MBA aux/operand encoding (per-build key)
9. SuperInstructionFuser.Apply          fusion of frequent pairs into super opcodes
10. PolymorphicVm.RotateOpcodeIds       per-build opcode id permutation
11. Serializer.Serialize                binary module (aux already MBA encoded)
12. VmMacroTemplates / AntiTamperSuite  dynamic decoder, dispatch hook, security prologue
13. ScriptParts.Wrapper + shell         classic entry or mutated setmetatable entry
14. AST rewriters                       ControlFlowFlattener, Modulizer, ControlFlowRewriter, opaque predicates
15. IdentifierRewriter / minifier       placeholder substitution and name shuffling
```

Steps 8 and 9 run **after** `PrepareForLua` on purpose: fusion packs operands, and those operands
(constant indices, absolute jump targets) only exist after finalisation.

## Passes

### Selective virtualization — `Analysis/SelectiveVirtualization.cs`, `Analysis/ControlFlowGraph.cs`, `SyntaxTree/ScriptRewriters/MacroSystem.cs`

The VM is where the security budget is spent; a few places must stay fast. Every instruction carries a
`ProtectionClass` and every heavy pass checks it.

| Input | Effect |
| --- | --- |
| `IB_NO_VIRTUALIZE(fn)` | whole prototype: no fusion, no re-dispatch, no flattening, no shuffling |
| `IB_HOT_LOOP(fn)` | same, plus future loop body detection inside the function |
| `IB_FAST_CALL(fn)` | only the next few instructions after the marker stay plain |
| `IB_NO_FLATTEN(fn)` | no CFF/CFS for the prototype |
| `IB_PROTECT_MORE(fn)` | clears the fast mark and forces heavy protection |
| natural loops (CFG back edges, ≥ 4 insns) | loop body stays on the plain handler path |
| `Instance` / `game` / `Enum` / `new` call sites | the call window stays plain |

Macros expand in the preprocessor into `__IB_PROTECTION_MARK__("IB#...")`; the marker survives
`luau-compile -g2` as a string constant, which is how the IR pass recognises it. Prototype debug names
containing `NO_VIRTUALIZE` / `HOT_LOOP` / `NO_FLATTEN` are honoured as well.

`ControlFlowGraph` provides basic blocks, successors/predecessors, natural loops, reachability and the
inline-data mask. All lookups are array/dictionary based (O(N) per prototype).

### MBA — `Rebuilding/MbaObfuscator.cs`, `Rebuilding/MbaRewriter.cs`

Identities used (exact over the unsigned 32-bit ring):

```
a + b   == (a ^ b) + 2 * (a & b)
a - b   == (a ^ b) - 2 * (~a & b)
a ^ b   == a + b - 2 * (a & b)
```

* every instruction aux value is stored as `aux + K` and decoded once in the deserializer with the
  subtraction identity,
* the VM's `bitwise_xor` is replaced by its MBA form, which covers string and constant key decoding,
* `CFO_STATE_MIX` / `CFO_DISPATCH` / the opaque predicates have MBA forms,
* `MbaObfuscator.Mix` is the C# mirror of `MbaRewriter.StateMix`; the CFF verifier and the emitted
  handler therefore compute bit-identical states.

### CFF / CFS — `Rebuilding/StateMachineCFO.cs` (CFF), `Rebuilding/ControlFlowSplitter.cs` (CFS), `Rebuilding/CffOptimizer.cs`

* CFF rewrites a block's terminating jump into a state machine: seed state, mixed states, a dispatch
  instruction selecting the target out of a decoy-filled slot table.
* CFS cuts straight-line blocks into 2–4 instruction chunks joined by opaque unconditional jumps, so
  the instruction stream is no longer linear. Fast-path instructions are never split.
* The optimizer gives the speed back where it costs no security: unreachable instructions pruned,
  `JUMP → JUMP` chains threaded, NOPs dropped. Jump threading keeps back references truthful and the
  pruner never removes a live jump target.

### Super instructions — `Rebuilding/SuperInstructionFuser.cs`, `Rebuilding/SuperInstructionTemplates.cs`, `Virtuals/Custom/SUPEROP.cs`

Patterns: `LOADK+CALL`, `GETGLOBAL/GETIMPORT+GETTABLEKS`, `MOVE+RETURN`, `ADD/SUB/MUL+SETTABLE(KS)`,
`JUMPxx+JUMP`, `NOT+JUMPIF`, `LENGTH+ADD`, … Each fused instruction's operands are packed into the
super opcode's aux payload:

```
word0 = A + B * 256
word1 = C + (D & 0xFFFF) * 256
word2 = aux count, then the aux words (salted per build)
```

The handler unpacks the words into the usual `OP_A..OP_D` locals and inlines the original handler
body, so the fused instructions disappear from the instruction stream entirely.

### Polymorphic dynamic VM / VMP — `Rebuilding/PolymorphicVm.cs`, `Rebuilding/VmMacroTemplates.cs`

* opcode id rotation: every handler enum (and every pinned `EnumOverride`) is shifted by a build
  specific offset modulo 250,
* handler splitting: the binary tree dispatcher is split into 2–4 buckets selected by `enum % N`,
  behind an opaque guard with a trap branch,
* dynamic key schedule: the serialized bytecode is XOR re-ciphered with a rotating key table, decoded
  by the generated script; no plain byte stream exists in the output,
* integrity checks: the decoded image is checksummed at the first dispatch tick and every 65536 ticks,
  with a trap loop on mismatch,
* decoy handlers: 16–48 extra never-firing handlers per build,
* mutated entry shell: the exposed value is a locked metatable carrier with `__call`, `__metatable`,
  `__index`, `__newindex`, `__tostring`, `__len` — the classic bare IIFE shape is gone.

### Anti-tamper — `Rebuilding/AntiTamperSuite.cs`, `Rebuilding/AntiTamperTemplates.cs`

The three reference modules are embedded verbatim (nothing stripped):

* `MoonVeil` — `game`/`Enum`/metatable probing, `pcall`/error-string integrity, trace checks,
* `LuraphV15` — `debug.info` signature checks, `xpcall` behaviour, IEEE-754 precision and the complete
  `UDim2` / `Vector2` / `Path2D` floating point suite (including the release-729 precision case),
* `LuraphV14.7` — builtin pinning, normalised error comparison, `task`/`loadstring` behaviour.

Plus host independent probes (IEEE-754 identity checks, `debug.gethook` detection) that run on any
host, a startup pass over all of it, and a periodic re-check inside the dispatch loop. The prologue is
prepended after the AST rewriters, so no obfuscation pass can rewrite a probe into something that no
longer checks anything. Roblox-only modules are skipped on hosts without `game`/`Instance`.

### Double VM — `Obfuscation.cs`

`FREE_VERSION_DOUBLE_VM` feeds the generated VM script back through the whole pipeline: second pass
gets its own keys, opcode permutation, dispatcher split and entry shell, so the bootstrap produced by
the first pass is itself virtualised. Guarded by a 2.5 MB input cap. **Off by default** (see Known
issues).

## Flags and presets

`FeatureFlag.ApplyPreset(SecurityPreset.Standard | SecurityPreset.Maximum)`.

| Feature | Standard | Maximum |
| --- | --- | --- |
| super operators / polymorphics / dead virtuals / modulize | on | on |
| super instruction fusion | on | on |
| CFF optimizer | on | on |
| hot-path native (macros, loops, engine calls) | on | on |
| MBA | off | on |
| CFS | off | on |
| state machine CFF | off | on |
| VMP (split dispatch, rotation, decoys, shell) | off | on |
| dynamic keys | off | on |
| integrity checks | off | on |
| anti-tamper | off | on |
| double VM | off | on |

## CLI

```
Ironbrew3.CLI <input.lua> <output.lua>
```

Environment switches (debugging / CI):

| Variable | Meaning |
| --- | --- |
| `IB3_PRESET=maximum` | apply the maximum preset |
| `IB3_DISABLE=CFS,VMP,...` | turn individual flags off after the preset |
| `IB3_PLAIN=1` | disable super operators, polymorphics, dead virtuals, modulize |
| `IB3_NO_CFF=1` | skip the AST level rewriters |
| `IB3_NO_STR=1` | disable string XOR/wrapping |
| `IB3_OPT=0..2` | Luau optimisation level for the input compile |
| `IB3_DUMP=<path>` | write the pre-minified script |
| `IB3_DUMP_SCRIPT=<path>` | write the generated script before AST rewriting |
| `IB3_DUMP_IR=<path>` | write the lifted IR |
| `IB3_DUMP_AT=<path>` | write the anti-tamper prologue |

`tools/local_build.sh` compiles `Ironbrew3.Core` and `Ironbrew3.CLI` with Roslyn directly (reference
assemblies from the SDK pack plus DLLs unpacked from NuGet packages) for environments where
`dotnet restore` is unavailable.

## Known issues

1. **Upstream VM correctness.** The free VM fails on ordinary constructs even with every new pass
   disabled and on the unmodified upstream commit `6d1140a`:

   ```
   local t = {name="ironbrew"}; print(t.name)        -> invalid argument #1 to 'char'
   for i,v in ipairs({1,2}) do print(v) end         -> invalid argument #4 to 'move'
   local function mk(n) return function() ... end   -> attempt to index nil with number
   ```

   The same input obfuscates and runs for `print("hi")`, numeric `for`, arithmetic and `..`. The
   failure moves with the random pass layout, so it is a latent lifter/serializer defect rather than
   one broken handler. This is the top priority follow-up: it is what keeps the validation suite red
   and what makes the heavier presets unreliable.

2. **Maximum preset instability.** Because the VM defect is load-bearing, the maximum preset
   occasionally produces a script whose VM fails at runtime on non-trivial input. Default
   (Standard) settings were measured at 8/8 successful runs on the smoke corpus, the maximum preset
   is not stable yet.

3. **Double VM** reliably fails until (1) is fixed: the second pass has to execute a 130 KB VM script,
   which is far beyond what the current lifter handles. Hence it is off by default.
