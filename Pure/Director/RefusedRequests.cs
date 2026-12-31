using System;
using System.Collections.Generic;

namespace Nucleus.Pure.Director
{
    /// <summary>PC1: requests that were too dangerous for one aircraft, for a while: the planner does not give them to it again.</summary>
    public sealed class RefusedRequests
    {
        public const double DefaultSeconds = 180.0;

        private readonly List<KeyValuePair<int, double>> _items = new List<KeyValuePair<int, double>>(4);

        public bool Any => _items.Count > 0;

        /// <summary>A task that ended for one of these reasons would end the same way again.</summary>
        public static bool Counts(string releaseReason)
            => string.Equals(releaseReason, "too_hot", StringComparison.Ordinal) || string.Equals(releaseReason, "need_sead", StringComparison.Ordinal);

        public void Add(int requestId, double until)
        {
            for (int i = _items.Count - 1; i >= 0; i--)
            {
                if (_items[i].Key == requestId)
                {
                    until = Math.Max(until, _items[i].Value);
                    _items.RemoveAt(i);
                }
            }
            _items.Add(new KeyValuePair<int, double>(requestId, until));
        }

        public void Prune(double now)
        {
            for (int i = _items.Count - 1; i >= 0; i--)
            {
                if (_items[i].Value <= now)
                {
                    _items.RemoveAt(i);
                }
            }
        }

        public bool Has(int requestId)
        {
            for (int i = 0; i < _items.Count; i++)
            {
                if (_items[i].Key == requestId)
                {
                    return true;
                }
            }
            return false;
        }
    }
}
