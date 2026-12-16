using N3.Client.Audio;
using NUnit.Framework;

namespace N3.Client.Tests
{
    public sealed class BgmOrderTests
    {
        [Test]
        public void StartsFromFirstClip()
        {
            Assert.AreEqual(0, BgmOrder.Next(new[] { true, true }, -1));
        }

        [Test]
        public void PlaysInOrderAndLoopsBackToFirst()
        {
            var playable = new[] { true, true };
            Assert.AreEqual(1, BgmOrder.Next(playable, 0));
            Assert.AreEqual(0, BgmOrder.Next(playable, 1));
        }

        [Test]
        public void SingleClipRepeatsItself()
        {
            Assert.AreEqual(0, BgmOrder.Next(new[] { true }, 0));
        }

        [Test]
        public void SkipsMissingClips()
        {
            var playable = new[] { false, true, false };
            Assert.AreEqual(1, BgmOrder.Next(playable, -1));
            Assert.AreEqual(1, BgmOrder.Next(playable, 1));
        }

        [Test]
        public void ReturnsMinusOneWhenNothingPlayable()
        {
            Assert.AreEqual(-1, BgmOrder.Next(new bool[0], -1));
            Assert.AreEqual(-1, BgmOrder.Next(new[] { false, false }, -1));
            Assert.AreEqual(-1, BgmOrder.Next(null, -1));
        }
    }
}
