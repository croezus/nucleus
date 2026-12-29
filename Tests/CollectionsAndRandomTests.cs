using System;
using Nucleus.Pure.Collections;
using Nucleus.Pure.Random;
using Xunit;

namespace Nucleus.Tests
{
    public class RingBufferTests
    {
        [Fact]
        public void KeepsNewestItemsOldestFirst()
        {
            var ring = new RingBuffer<int>(3);
            for (int i = 1; i <= 5; i++)
            {
                ring.Add(i);
            }
            Assert.Equal(3, ring.Count);
            Assert.Equal(3, ring[0]);
            Assert.Equal(5, ring[2]);
        }

        [Fact]
        public void ResizeKeepsNewest()
        {
            var ring = new RingBuffer<int>(5);
            for (int i = 1; i <= 7; i++)
            {
                ring.Add(i);
            }
            ring.Resize(2);
            Assert.Equal(2, ring.Count);
            Assert.Equal(6, ring[0]);
            Assert.Equal(7, ring[1]);
            ring.Resize(4);
            ring.Add(8);
            Assert.Equal(new[] { 6, 7, 8 }, new[] { ring[0], ring[1], ring[2] });
        }

        [Fact]
        public void IndexOutsideCountThrows()
        {
            var ring = new RingBuffer<int>(3);
            ring.Add(1);
            Assert.Throws<ArgumentOutOfRangeException>(() => ring[1]);
        }

        [Fact]
        public void SetReplacesItemInPlaceIncludingAfterWrapAround()
        {
            var ring = new RingBuffer<int>(3);
            ring.Add(10);
            ring.Add(20);
            ring.Set(1, 25);
            Assert.Equal(25, ring[1]);

            ring.Add(30);
            ring.Add(40); // wraps around: logical [25, 30, 40]
            ring.Set(0, 26);
            ring.Set(2, 41);
            Assert.Equal(new[] { 26, 30, 41 }, new[] { ring[0], ring[1], ring[2] });
            Assert.Throws<ArgumentOutOfRangeException>(() => ring.Set(3, 99));
        }
    }

    public class ModRandomTests
    {
        [Fact]
        public void SameSeedSameSequence()
        {
            var a = new ModRandom(42);
            var b = new ModRandom(42);
            for (int i = 0; i < 100; i++)
            {
                Assert.Equal(a.Gaussian(0, 1), b.Gaussian(0, 1));
                Assert.Equal(a.Range(-5, 5), b.Range(-5, 5));
            }
        }

        [Fact]
        public void GaussianHasRequestedMeanAndSigma()
        {
            var r = new ModRandom(7);
            const int n = 200000;
            double sum = 0;
            double sumSq = 0;
            for (int i = 0; i < n; i++)
            {
                double x = r.Gaussian(3.0, 2.0);
                sum += x;
                sumSq += x * x;
            }
            double mean = sum / n;
            double sigma = Math.Sqrt(sumSq / n - mean * mean);
            Assert.InRange(mean, 2.98, 3.02);
            Assert.InRange(sigma, 1.98, 2.02);
        }

        [Fact]
        public void RangeAndJitterStayInBounds()
        {
            var r = new ModRandom(1);
            for (int i = 0; i < 10000; i++)
            {
                Assert.InRange(r.Range(2f, 3f), 2f, 3f);
                Assert.InRange(r.Jitter(10f, 0.2f), 8f, 12f);
            }
        }
    }
}
