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
9. SuperInstructionFuser.Apply          fusion of frequent pairs into super opcodes (+FinalizeJumps)
10. PolymorphicVm.RotateOpcodeIds       per-build opcode id permutation
11. Serializer.Serialize                binary module (aux already MBA encoded)
12. VmMacroTemplates / AntiTamperSuite  dynamic decoder, dispatch hook, security prologue
13. ScriptParts.Wrapper + shell         classic entry or mutated setmetatable entry
14. AST rewriters                       ControlFlowFlattener, Modulizer, ControlFlowRewriter, opaque predicates
15. IdentifierRewriter / minifier       placeholder substitution and name shuffling
16. AntiTamperSuite / HookDefense       merged as statements (no text round trip) after every rewriter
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
* carrier entry shell (Luraph shape): the whole chunk is one expression,
  `return setmetatable((function(...) BODY end)(ARGS), META):field()()`. The body returns a carrier
  table whose only field is the VM entry thunk; `META` locks itself with a random `__metatable`
  sentinel, answers every missing key with the entry thunk (`__index` decoy), swallows writes
  (`__newindex`), and exposes `__call`/`__tostring`/`__len`. Nothing friendly is visible at the top
  level: no `local x = ...` preamble, no shell function, no comment (the watermark is off by default).
  The anti-tamper prologue is merged into the body immediately before the carrier return, so it lives
  inside the same closure and the chunk still starts with `return setmetatable`.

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

### Anti-hook / anti-`loadstring` — `Rebuilding/HookDefense.cs`

The bootstrap's own primitives are the softest target: wrap `loadstring`/`load` and the decrypted chunk
can be fetched, wrap `pcall`/`xpcall` and the VM's internal errors can be watched, install a `debug`
hook and the dispatcher can be sampled. `HookDefense` ships a probe that runs in the anti-tamper
prologue and again from the dispatch loop:

* executor function hooks present (`hookfunction`, `newcclosure`, `replaceclosure`, `getrawmetatable`,
  `setreadonly`, `checkcaller`, `isexecutorclosure`, `hookmetamethod`, …) → refuse to run,
* `loadstring`/`load`, when the host has them, must be C closures (`debug.info(fn, "s") == "[C]"`) with
  no upvalues, and `tostring` must not contradict that,
* `pcall`, `xpcall`, `getfenv`, `setfenv`, `debug.info`, `coroutine.wrap` must not be Lua closures,
* `debug.gethook()` must be empty.

Every probe is `pcall`-wrapped and a missing function counts as "not present", so a plain Luau host (no
`loadstring`) and a normal Roblox client both pass; only a wrapped or instrumented environment fails.
The probe also verifies that metatable locking is honoured (Luraph V14.7 does the same on Instances),
and a Luraph V14.7 style **builtin pinning** table captures the host functions the bootstrap trusts at
load time and re-checks their identity at every checkpoint.

Verified with `tools/hook_test.sh` (clean host runs, wrapped `loadstring`, `hookfunction` and
`newcclosure` hosts refuse silently: no output, no error text, exit 0).

### Silent opcode poisoning (`FreeScriptBuilder`, `ScriptParts.Wrapper`, `AntiTamperSuite`)

A tamper report never surfaces. Every check — environment probes, hook defense, builtin pinning,
integrity checks, the load time checksum — only increments a build-random flag. The dispatcher reads it
on its next tick, stamps a bogus opcode id into the instruction slot it is about to run
(`inst[INSTRUTIONENUM_INDEX] = flag * 65537`), corrupts the constant pool and returns with no values;
`wrapped` sees the same flag and returns nothing as well. A tampered host therefore gets a script that
quietly does the wrong thing — no `error`, no traceback, no "Ironbrew VM Error" banner (the VM's error
path now re-raises the guest's own error object unchanged, so a program's own `error("x")` still
propagates through `pcall` without naming the VM).

### Bytecode transport and bootstrap cost

The serialized image travels as a hex string (a Lua string literal cannot carry bytes above 0x7F —
they are re-escaped as UTF-8, which changes the byte length), and is decoded through a 256 entry
lookup table built once. The previous decoder ran a `string_gsub` callback per byte; that dominated
the bootstrap of every build and, inside a double VM, turned into a second interpreted pass (a 46 KB
payload took 57 s instead of 0.33 s). The decoder is a single
`local bytecode = (function() … end)()` statement because the AST flatteners rewrite top-level
statements and used to split a bare `for` loop across state machine cases.

### Double VM — `Obfuscation.cs`

`FREE_VERSION_DOUBLE_VM` feeds the generated VM script back through the whole pipeline: second pass
gets its own keys, opcode permutation, dispatcher split, CFS/CFF, MBA, anti-tamper and entry shell, so
the bootstrap produced by the first pass is itself virtualised. Guarded by a 2.5 MB input cap.
**On by default** (`IB3_DISABLE=DOUBLE_VM` turns it off; the `Standard` preset also turns it off).

Three passes are deliberately skipped on the **second** pass because the input there is a generated
bootstrap — one prototype of several thousand instructions — rather than user code:

* super instruction fusion — no benefit on a one-shot bootstrap, and its long-range jumps used to
  corrupt the re-lifted dispatcher when instructions were removed;
* the legacy `SUPEROPERATORS` pass — it only runs when fusion is off, and on a prototype that large
  it emitted `SUPEROP` instructions with unpacked operands. Those serialized as dispatcher id 0 / a
  stale handler and produced `attempt to index function with number` / `arithmetic on nil` failures
  that moved with the build seed;
* the integrity hook — it checksums the decoded image, but the outer layer re-ciphers that image, so
  the inner guard saw a mismatch and spun in its trap loop. Startup and periodic integrity checks
  stay on for the outer (first) layer and for every single-VM build.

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
| `IB3_DUMP_FINAL_IR=<path>` | write the module exactly as it is serialized |
| `IB3_DUMP_STREAM=<path>` | write every serialized instruction and its dispatcher id |
| `IB3_DUMP_ENUMS=<path>` | write the build's opcode → dispatcher id table |
| `IB3_TRACE=1` | print one line per dispatched instruction (pc + operands) |
| `IB3_SEED=<n>` | deterministic build: the same seed and input produce the same output |
| `IB3_NO_FLATTEN=1` / `IB3_NO_CFR=1` / `IB3_NO_OPAQUE=1` | skip one AST rewriter |
| `IB3_FUSE_ONLY=<OPCODE>` | restrict instruction fusion to one leading opcode |
| `IB3_AT=all\|modules\|m1\|m2\|m3\|probe` | narrow the anti-tamper suite |
| `IB3_NO_JUMP_CHECK=1` | downgrade the post-`FinalizeJumps` target validation from a build error to a warning |

`tools/local_build.sh` compiles `Ironbrew3.Core` and `Ironbrew3.CLI` with Roslyn directly (reference
assemblies from the SDK pack plus DLLs unpacked from NuGet packages) for environments where
`dotnet restore` is unavailable.

## Root-caused VM defects (fixed)

Every entry below was reproduced on Luau 0.685 with a fixed `IB3_SEED` and is covered by
`tests/runtime/` + `tools/luau_test.sh`.

| Symptom | Cause | Fix |
| --- | --- | --- |
| `for i,v in ipairs(t) do … end` → missing argument / wrong value after the loop | `FORGLOOP`'s exit path did `pc = pc + 1` although the loop already advanced `pc`, skipping the next instruction | fall through instead (`Virtuals/Vanilla/FORGLOOP.cs`) |
| closures lose upvalues → `attempt to index nil with number` | `NEWCLOSURE` read the following `CAPTURE` instructions at run time, but the NOP-removal / dead-code passes deleted them | capture descriptors are lowered into the instruction's aux payload and the `CAPTURE` instructions are removed at build time (`Lifter`, `NEWCLOSURE.cs`) |
| recursive `local function f` → `attempt to call a nil value` | `DUPCLOSURE` also carries `CAPTURE` descriptors and they were ignored | same lowering on `NEWCLOSURENOUPS` |
| random failures that move with the layout | instruction fusion ran *after* `PrepareForLua`, so every absolute jump target after a fused pair was off by one; jump back-references pointed at the removed instruction | `Module.FinalizeJumps()` (idempotent) runs after fusion, and fusion retargets back references |
| fused instructions read the wrong constant | the super opcode prologue unpacked only the low byte of the 16 bit `D` field | unpack `% 65536` and sign-extend |
| constants off by a build key under Maximum | MBA key was added twice (module pass *and* serializer) | encode once, in the serializer |
| `attempt to index function with …` from a decoy handler | a pass-created JUMP handler had no enum, so it serialized as id 0 | the opcode → handler map is completed from the reflective handler set before enums are assigned |
| 57 s startup on a 46 KB payload | the integrity hook hashed the whole image every 4 096 instructions (quadratic) | full hash once at startup, sampled windows afterwards |
| anti-tamper/hook probes never ran | the prologue was attached by text round trip, the parse failed and the error was swallowed | the prologue is merged as statements and a failure is reported |
| Double VM failed on hello world, error moved with the seed (`attempt to index function with number`, `arithmetic on nil/mod`) | opcode ids were rotated with a hard-coded `% 250`, but the re-lifted bootstrap has 280–380 handlers: 30+ distinct handlers collapsed onto the same dispatcher id. Separately, several enum allocators drew from `[0,250)` and span forever once that set filled, and the legacy `SUPEROPERATORS` pass (active on the 2nd pass because fusion is skipped) emitted malformed `SUPEROP` operands | `Ib3Random.EnumSpace = 4096` shared by every enum allocator and the VMP rotation (ids are 4-byte ints; a wider space is a true permutation); decoy gap filling bounded to small gaps so compile time stays flat; the 2nd pass skips fusion, legacy super operators and the integrity hook (see Double VM above) |
| silent jump corruption could serialize as `D = 0` | `FinalizeJumps()` computed `IndexOf(ref) + 1` and a missing reference silently became 0 | `ValidateJumps()` runs at the end of every `FinalizeJumps()`, checks existence/bounds of every direct jump, `CFO_JUMP_XOR` and `CFO_DISPATCH` aux target, and throws a build-time diagnostic (`IB3_NO_JUMP_CHECK=1` downgrades to a warning) |

## Known issues

1. **Double VM falls back to the single pass when the second pass cannot lift the input.** The entry
   shell is one deeply nested expression with vararg closures; on some generated bootstraps the Luau
   lifter raises `ArgumentOutOfRangeException` while re-lifting it, and `Obfuscation.cs` now catches
   that and keeps the first pass build (fully hardened, just without the VM-inside-a-VM layer) instead
   of failing the build. The fallback prints one line to stderr (`[DoubleVM] second pass failed`).

2. **Double VM is on by default and verified.** The two defects that made it fail on hello world —
   the 250-handler id collision and the legacy super-operator pass on the re-lifted bootstrap — are
   fixed (see the root-cause table). The second pass keeps VMP, dynamic keys, CFS/CFF, MBA, anti-tamper
   and the mutated shell; it skips fusion, legacy super operators and integrity checks as described
   above. `IB3_DISABLE=DOUBLE_VM` (or the `Standard` preset) still gives a single-VM build.

3. **AST rewriters remain the least predictable layer.** `ControlFlowFlattener`, `ControlFlowRewriter`,
   `OpaquePredicateRewriter` and `Modulizer` move statements into functions and state machines. Several
   long standing VM failures came from that interaction rather than from the VM itself (capture
   instructions pruned as dead code, `...` reads hoisted into a nested function, numeric `for` headers
   with a step split across cases). `IB3_NO_CFF=1`, `IB3_NO_FLATTEN=1`, `IB3_NO_CFR=1`,
   `IB3_NO_OPAQUE=1` and `IB3_DISABLE=MODULIZE` isolate them.

4. **Upstream correctness is now covered by tests.** `tests/runtime/*.lua` plus `tools/luau_test.sh`
   run a corpus of 20 programs (tables, `ipairs`/`pairs`, closures, upvalues, recursion, varargs,
   metatables, string/table libraries, method calls, error handling, Roblox-shaped `Instance.new`
   calls, a benchmark loop) through the reference Luau 0.685 interpreter and compare output. Both
   presets pass 100 % over repeated runs; `tools/seedscan.sh` reproduces a build from a fixed
   `IB3_SEED` so a failure can be replayed instead of chased.
