using Nucleus.Pure.Net;
using Xunit;

namespace Nucleus.Tests
{
    public class NetCodecTests
    {
        [Fact]
        public void Hello_RoundTrip()
        {
            byte[] d = NetCodec.Hello("0.10.0");
            Assert.True(NetCodec.TryHello(d, out HelloPayload p));
            Assert.Equal("0.10.0", p.ModVersion);
            Assert.Equal(NetCodec.Protocol, p.Protocol);
            Assert.False(NetCodec.TryWelcome(d, out _));
        }

        [Fact]
        public void Welcome_RoundTrip()
        {
            var w = new WelcomePayload { ModVersion = "0.22.10", DebugAllowed = true };
            Assert.True(NetCodec.TryWelcome(NetCodec.Welcome(w), out WelcomePayload r));
            Assert.Equal("0.22.10", r.ModVersion);
            Assert.Equal(NetCodec.Protocol, r.Protocol);
            Assert.True(r.DebugAllowed);
        }

        [Fact]
        public void Rejects_ForeignShortAndOtherProtocol()
        {
            Assert.False(NetCodec.TryHeader(null, out _, out _, out _));
            Assert.False(NetCodec.TryHeader(new byte[] { 1, 2, 3 }, out _, out _, out _));
            Assert.False(NetCodec.TryHeader(new byte[] { 0, 0, 0, 0, 1, 0, 1 }, out _, out ushort p0, out _));
            Assert.Equal(0, p0);
            byte[] d = NetCodec.Hello("x");
            d[4] = 99; // protocol 99
            Assert.False(NetCodec.TryHeader(d, out _, out ushort p, out _));
            Assert.Equal(99, p);
            byte[] k = NetCodec.Hello("x");
            k[6] = 77; // unknown kind
            Assert.False(NetCodec.TryHeader(k, out _, out _, out _));
            Assert.False(NetCodec.TryHello(new byte[NetCodec.MaxBytes + 1], out _));
        }

        [Fact]
        public void Truncated_Welcome_IsRejected()
        {
            byte[] d = NetCodec.Welcome(new WelcomePayload { ModVersion = "0.10.0" });
            byte[] cut = new byte[d.Length - 3];
            System.Array.Copy(d, cut, cut.Length);
            Assert.False(NetCodec.TryWelcome(cut, out _));
        }
    }
}
