using System;

namespace Nucleus.Pure.Random
{
    /// <summary>
    /// The mod's only randomness source (never <c>UnityEngine.Random</c>, which the game uses).
    /// Seeded per mission, so a run can be reproduced from the seed in the session header. Main thread only.
    /// </summary>
    public sealed class ModRandom
    {
        private readonly System.Random _random;
        private bool _hasSpare;
        private double _spare;

        public ModRandom(int seed)
        {
            Seed = seed;
            _random = new System.Random(seed);
        }

        public int Seed { get; }

        /// <summary>Uniform in [0, 1).</summary>
        public double NextDouble() => _random.NextDouble();

        /// <summary>Uniform integer in [minInclusive, maxExclusive).</summary>
        public int Next(int minInclusive, int maxExclusive) => _random.Next(minInclusive, maxExclusive);

        /// <summary>Uniform in [min, max).</summary>
        public float Range(float min, float max) => (float)(min + (max - min) * _random.NextDouble());

        /// <summary>True with probability <paramref name="p"/>.</summary>
        public bool Chance(double p) => _random.NextDouble() < p;

        /// <summary>Normal distribution (Box–Muller; the second value of each pair is kept for the next call).</summary>
        public double Gaussian(double mean, double sigma)
        {
            if (_hasSpare)
            {
                _hasSpare = false;
                return mean + sigma * _spare;
            }
            double u1;
            do
            {
                u1 = _random.NextDouble();
            }
            while (u1 <= double.Epsilon);
            double u2 = _random.NextDouble();
            double radius = Math.Sqrt(-2.0 * Math.Log(u1));
            double angle = 2.0 * Math.PI * u2;
            _spare = radius * Math.Sin(angle);
            _hasSpare = true;
            return mean + sigma * radius * Math.Cos(angle);
        }

        /// <summary><paramref name="value"/> ± up to <paramref name="fraction"/> of it, so per-bot timers do not fire in sync.</summary>
        public float Jitter(float value, float fraction) => value * (1f + Range(-fraction, fraction));
    }
}
