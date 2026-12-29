namespace Nucleus.Pure.Net
{
    /// <summary>When a client says hello, and how often a server answers a repeated one.</summary>
    public static class PeerPolicy
    {
        /// <summary>Seconds between two hellos of a welcomed client. Below the lowest <c>Net.HelloTimeoutSeconds</c> (5 s), so a server
        /// that forgot its peers hears the client again before <c>Net.RequireMod</c> refuses it.</summary>
        public const float HelloRepeatSeconds = 4f;
        /// <summary>Shortest time between two answers to the repeated hellos of one peer.</summary>
        public const float WelcomeReplyMinSeconds = 1f;

        /// <summary>Whether the client says hello now: once per connection, then again only to a server that has welcomed it (a vanilla
        /// server never does, and pays for one unknown message only).</summary>
        public static bool HelloDue(bool sent, bool welcomed, float now, float nextRepeat)
        {
            return !sent || (welcomed && now >= nextRepeat);
        }
    }

    /// <summary>Limit on the remote debug commands of one peer (each may write a recorder dump): <see cref="Burst"/> at once, then one
    /// per <see cref="RefillSeconds"/>.</summary>
    public sealed class CommandLimiter
    {
        public const int Burst = 3;
        public const float RefillSeconds = 10f;
        private const float NoticeSeconds = 1f;

        private float _tokens = Burst;
        private float _last;
        private float _nextNotice;

        /// <summary>Takes one command. When refused, <paramref name="waitSeconds"/> is the time until the next one is allowed.</summary>
        public bool TryTake(float now, out float waitSeconds)
        {
            float refilled = _tokens + (now - _last) / RefillSeconds;
            _tokens = refilled < Burst ? refilled : Burst;
            _last = now;
            if (_tokens >= 1f)
            {
                _tokens -= 1f;
                waitSeconds = 0f;
                return true;
            }
            waitSeconds = (1f - _tokens) * RefillSeconds;
            return false;
        }

        /// <summary>Whether to tell the peer about a refusal now (at most once per second).</summary>
        public bool TakeNotice(float now)
        {
            if (now < _nextNotice)
            {
                return false;
            }
            _nextNotice = now + NoticeSeconds;
            return true;
        }
    }
}
