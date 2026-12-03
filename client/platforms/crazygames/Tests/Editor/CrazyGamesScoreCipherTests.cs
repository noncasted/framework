using System;
using NUnit.Framework;

namespace Global.Publisher.CrazyGames.Tests
{
    // The score is encrypted as the Unity code of the CrazyGames docs: the known answers were made by AES-CTR of the
    // Python package cryptography (counter block IV + 00000001) with the same key and IV, plus the Unity marker 0x55.
    public class CrazyGamesScoreCipherTests
    {
        // bytes 0..31 and A0..AB.
        private const string Key = "AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8=";

        private static readonly byte[] Iv =
        {
            0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0xA6, 0xA7, 0xA8, 0xA9, 0xAA, 0xAB
        };

        [TestCase(123456L, "oKGio6SlpqeoqaqrbVulEZp9VQ==")]
        // 17 digits: two blocks, the counter goes on to 2.
        [TestCase(12345678901234567L, "oKGio6SlpqeoqaqrbVulEZp9pJjBEjsYUi3w5tFV")]
        public void Encrypt_KnownAnswer(long score, string expected)
        {
            Assert.That(new CrazyGamesScoreCipher(Key).Encrypt(score, Iv), Is.EqualTo(expected));
        }

        [Test]
        public void Encrypt_RandomIv_KeepsLayout()
        {
            var cipher = new CrazyGamesScoreCipher(Key);
            var first = Convert.FromBase64String(cipher.Encrypt(123456));
            var second = Convert.FromBase64String(cipher.Encrypt(123456));

            Assert.That(first.Length, Is.EqualTo(CrazyGamesScoreCipher.IvBytes + 6 + 1));
            Assert.That(first[first.Length - 1], Is.EqualTo(CrazyGamesScoreCipher.UnityMarker));
            Assert.That(first, Is.Not.EqualTo(second), "a new IV for every score");
        }

        [TestCase("")]
        [TestCase("AAECAwQFBgcICQoLDA0ODw==")]
        public void WrongKey_Throws(string key)
        {
            Assert.Throws<ArgumentException>(() => new CrazyGamesScoreCipher(key));
        }

        [Test]
        public void NegativeScore_Throws()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new CrazyGamesScoreCipher(Key).Encrypt(-1, Iv));
        }
    }
}
