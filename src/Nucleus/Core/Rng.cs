using Nucleus.Pure.Random;

namespace Nucleus.Core
{
    /// <summary>The mission's random generator; reseeded when a session starts (<see cref="Session"/>).</summary>
    internal static class Rng
    {
        public static ModRandom Main { get; private set; } = new ModRandom(1);

        public static void Reseed(int seed) => Main = new ModRandom(seed);
    }
}
