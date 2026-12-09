// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details. 
namespace Ironbrew3.Core;

/// <summary>
/// Which protection level a build asks for. <see cref="Standard"/> is the historic Ironbrew3 behaviour
/// (VM + polymorphic opcodes + super operators). <see cref="Maximum"/> turns on every hardening pass
/// described in ARCHITECTURE.md: MBA, CFF/CFS, VMP, dynamic keys, superinstruction fusion and anti-tamper.
/// </summary>
public enum SecurityPreset
{
    Standard,
    Maximum
}

public static class FeatureFlag
{
    private static readonly Dictionary<Feature, bool> Flags = new()
    {
        /* Free Version */
        /* Off by default: the generated chunk must begin with `return setmetatable(...)` and carry no
           banner a reverse engineer can read. */
        { Feature.INCLUDE_WATERMARK, false },
        { Feature.FREE_VERSION_GENERATES_DEAD_VIRTUALS, true },
        { Feature.FREE_VERSION_GENERATES_SUPEROPERATORS, true },
        { Feature.FREE_VERSION_GENERATES_POLYMORPHICS, true },
        { Feature.FREE_VERSION_MODULIZE, true }, // good stuff
        { Feature.FREE_VERSION_FORNLOOP_MUTATE, false },
        
        { Feature.XOR_AND_WRAP_STRINGS, true },
        { Feature.PUSH_NUMBERS_INSIDE_VARARG, true },
        
        { Feature.FREE_VERSION_GENERATES_STATE_MACHINE_CFO, false }, // breaks for some scripts atm
        { Feature.FREE_VERSION_GENERATES_CFO, false }, // same for this (check basic.lua in validation)

        /* Pro / hardening layer (see ARCHITECTURE.md) */
        { Feature.FREE_VERSION_GENERATES_MBA, false },              // MBA identity rewrites in VM decoding + CFO state
        { Feature.FREE_VERSION_GENERATES_SUPERINSTRUCTIONS, true }, // pattern driven instruction fusion
        { Feature.FREE_VERSION_GENERATES_CFS, false },              // control flow splitting
        { Feature.FREE_VERSION_GENERATES_CFF_OPTIMIZER, true },     // dead state pruning + constant folding in CFF
        { Feature.FREE_VERSION_GENERATES_VMP, false },              // handler splitting, decoys, register permutation
        { Feature.FREE_VERSION_GENERATES_DYNAMIC_KEYS, false },     // per build key schedule for constants/opcodes
        { Feature.FREE_VERSION_GENERATES_ANTI_TAMPER, false },      // MoonVeil / Luraph style environment checks
        { Feature.FREE_VERSION_GENERATES_INTEGRITY_CHECKS, false }, // bytecode + VM self checksumming traps
        { Feature.FREE_VERSION_HOT_PATH_NATIVE, true },             // keep hot loops / Instance.new on the fast path
        { Feature.FREE_VERSION_MACROS, true },                      // IB_* macros and marker macros
        { Feature.FREE_VERSION_DOUBLE_VM, true },                   // second obfuscation pass over the VM (on by default; the outer layer skips fusion, legacy super operators and integrity checks)

        /* Debugging */
        { Feature.IGNORE_MINIFY_STEP, false },
        { Feature.GENERATE_STRING_INSTEAD_OF_NUMBER_INDEX, false } // TODO Make sure its false
    };

    public static bool IsEnabled(Feature feature) => Flags[feature];

    public static void Set(Feature feature, bool value) => Flags[feature] = value;

    /// <summary>
    /// Applies a named preset. <see cref="SecurityPreset.Maximum"/> is what the CLI uses for
    /// "maximum protection" builds and what the Validation preset tests exercise.
    /// </summary>
    public static void ApplyPreset(SecurityPreset preset)
    {
        switch (preset)
        {
            case SecurityPreset.Standard:
                Set(Feature.FREE_VERSION_GENERATES_MBA, false);
                Set(Feature.FREE_VERSION_GENERATES_SUPERINSTRUCTIONS, true);
                Set(Feature.FREE_VERSION_GENERATES_CFS, false);
                Set(Feature.FREE_VERSION_GENERATES_CFF_OPTIMIZER, true);
                Set(Feature.FREE_VERSION_GENERATES_VMP, false);
                Set(Feature.FREE_VERSION_GENERATES_DYNAMIC_KEYS, false);
                Set(Feature.FREE_VERSION_GENERATES_ANTI_TAMPER, false);
                Set(Feature.FREE_VERSION_GENERATES_INTEGRITY_CHECKS, false);
                Set(Feature.FREE_VERSION_HOT_PATH_NATIVE, true);
                Set(Feature.FREE_VERSION_MACROS, true);
                Set(Feature.FREE_VERSION_DOUBLE_VM, false);
                Set(Feature.FREE_VERSION_GENERATES_STATE_MACHINE_CFO, false);
                Set(Feature.FREE_VERSION_GENERATES_CFO, false);
                break;

            case SecurityPreset.Maximum:
                Set(Feature.FREE_VERSION_GENERATES_MBA, true);
                Set(Feature.FREE_VERSION_GENERATES_SUPERINSTRUCTIONS, true);
                Set(Feature.FREE_VERSION_GENERATES_CFS, true);
                Set(Feature.FREE_VERSION_GENERATES_CFF_OPTIMIZER, true);
                Set(Feature.FREE_VERSION_GENERATES_VMP, true);
                Set(Feature.FREE_VERSION_GENERATES_DYNAMIC_KEYS, true);
                Set(Feature.FREE_VERSION_GENERATES_ANTI_TAMPER, true);
                Set(Feature.FREE_VERSION_GENERATES_INTEGRITY_CHECKS, true);
                Set(Feature.FREE_VERSION_HOT_PATH_NATIVE, true);
                Set(Feature.FREE_VERSION_MACROS, true);
                Set(Feature.FREE_VERSION_DOUBLE_VM, true);
                Set(Feature.FREE_VERSION_GENERATES_STATE_MACHINE_CFO, true);
                Set(Feature.FREE_VERSION_GENERATES_CFO, true);
                Set(Feature.FREE_VERSION_GENERATES_DEAD_VIRTUALS, true);
                Set(Feature.FREE_VERSION_GENERATES_POLYMORPHICS, true);
                Set(Feature.FREE_VERSION_GENERATES_SUPEROPERATORS, true);
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(preset), preset, null);
        }
    }
}

public enum Feature
{
    /* Free Version */
    INCLUDE_WATERMARK,
    FREE_VERSION_GENERATES_DEAD_VIRTUALS, /* Generates dead virtuals */
    FREE_VERSION_GENERATES_SUPEROPERATORS, /* Generate Super Operators */
    FREE_VERSION_GENERATES_POLYMORPHICS, /* Generate Polymorphic Opcodes */
    FREE_VERSION_MODULIZE,
    FREE_VERSION_FORNLOOP_MUTATE,
    XOR_AND_WRAP_STRINGS,
    PUSH_NUMBERS_INSIDE_VARARG,
    FREE_VERSION_GENERATES_STATE_MACHINE_CFO,
    FREE_VERSION_GENERATES_CFO,

    /* Pro / hardening layer */
    FREE_VERSION_GENERATES_MBA,              /* Mixed boolean arithmetic identities */
    FREE_VERSION_GENERATES_SUPERINSTRUCTIONS,/* Fuse frequent instruction pairs into polymorphic super opcodes */
    FREE_VERSION_GENERATES_CFS,              /* Control flow splitting */
    FREE_VERSION_GENERATES_CFF_OPTIMIZER,    /* Dead state pruning + constant folding for CFF */
    FREE_VERSION_GENERATES_VMP,              /* VMP techniques: handler splitting, decoys, register permutation */
    FREE_VERSION_GENERATES_DYNAMIC_KEYS,     /* Per build dynamic key schedule */
    FREE_VERSION_GENERATES_ANTI_TAMPER,      /* Environment / debug library probes */
    FREE_VERSION_GENERATES_INTEGRITY_CHECKS, /* VM + bytecode self checksumming */
    FREE_VERSION_HOT_PATH_NATIVE,            /* Keep hot loops and Instance.new on the native fast path */
    FREE_VERSION_MACROS,                     /* IB_* macros */
    FREE_VERSION_DOUBLE_VM,                  /* Double VM: obfuscate the generated VM again */

    /* Debugging */
    IGNORE_MINIFY_STEP,
    GENERATE_STRING_INSTEAD_OF_NUMBER_INDEX /* In IdentifierRewriter.cs for indices that are randomised it replaces them with their name in the source */
}
