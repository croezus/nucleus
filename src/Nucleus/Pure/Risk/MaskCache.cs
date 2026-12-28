namespace Nucleus.Pure.Risk
{
    /// <summary>
    /// A bot's risk masks, kept for <see cref="KeepSeconds"/>: one slot with the aircraft layer, one without, each with its own mask, so
    /// asking for both in turn neither rebuilds nor overwrites the other. A new task or a change of its package's mask drops them.
    /// </summary>
    public sealed class MaskCache
    {
        public const double KeepSeconds = 0.5;

        private readonly Slot _all = new Slot();
        private readonly Slot _groundOnly = new Slot();

        public Slot Of(bool ignoreAir) => ignoreAir ? _groundOnly : _all;

        public sealed class Slot
        {
            /// <summary>The slot's own mask, refilled at each build.</summary>
            public readonly RiskMask Own = new RiskMask();

            private double _at = double.NegativeInfinity;
            private object _task;
            private RiskMask _package;
            private int _packageCount;

            /// <summary>What the last build returned: <see cref="Own"/>, the package's mask or null.</summary>
            public RiskMask Value { get; private set; }

            public bool Valid(double now, object task, RiskMask package)
            {
                return now >= _at && now - _at < KeepSeconds && ReferenceEquals(task, _task)
                    && ReferenceEquals(package, _package) && (package == null || package.Count == _packageCount);
            }

            public void Store(double now, object task, RiskMask package, RiskMask value)
            {
                _at = now;
                _task = task;
                _package = package;
                _packageCount = package != null ? package.Count : 0;
                Value = value;
            }
        }
    }
}
