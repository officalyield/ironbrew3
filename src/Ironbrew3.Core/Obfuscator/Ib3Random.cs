// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details. 

using System.Security.Cryptography;

namespace Ironbrew3.Core;

/// <summary>
/// The single source of randomness for a build.
///
/// Normally every draw comes from <see cref="RandomNumberGenerator"/>, so two builds of the same
/// script differ in every pass that randomises layout (opcode ids, key schedules, shuffled pass
/// order, chunk extraction, ...). That is what a release wants — but it also makes a failing build
/// impossible to reproduce, which is how a sporadic VM miscompile turns into a week of guessing.
///
/// With <c>IB3_SEED=&lt;n&gt;</c> every draw instead comes from a small, fast LCG, so the same seed and
/// the same input produce a byte identical build. The obfuscation quality does not change: the
/// schedule is still per-build and unpredictable without the seed.
/// </summary>
public static class Ib3Random
{
    private static bool _initialised;
    private static uint _state;

    public static bool Deterministic { get; private set; }

    private static void Initialise()
    {
        if (_initialised) return;
        _initialised = true;

        var raw = Environment.GetEnvironmentVariable("IB3_SEED");

        if (raw is { Length: > 0 } && uint.TryParse(raw, out var seed))
        {
            _state = seed == 0 ? 0x9E3779B9u : seed;
            Deterministic = true;
        }
        else
        {
            _state = (uint)Ib3Random.GetInt32(1, int.MaxValue);
        }
    }

    public static int GetInt32(int maxValue) => GetInt32(0, maxValue);

    public static int GetInt32(int minValue, int maxValue)
    {
        Initialise();

        if (maxValue <= minValue)
            return minValue;

        _state = unchecked(_state * 1664525u + 1013904223u);
        var span = (uint)(maxValue - minValue);
        return minValue + (int)((_state >> 8) % span);
    }
}
