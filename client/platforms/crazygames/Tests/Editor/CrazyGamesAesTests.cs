using System;
using NUnit.Framework;

namespace Global.Publisher.CrazyGames.Tests
{
    // The own AES-256 against the example vector of FIPS-197 (appendix C.3).
    public class CrazyGamesAesTests
    {
        // The input 00 11 22 .. ff is built by hand: Convert.FromHexString / ToHexString are absent from the profile of
        // Unity.
        [Test]
        public void EncryptBlock_Fips197Vector()
        {
            var key = new byte[CrazyGamesAes.KeyBytes];

            for (var index = 0; index < key.Length; index++)
                key[index] = (byte)index;

            var input = new byte[CrazyGamesAes.BlockBytes];

            for (var index = 0; index < input.Length; index++)
                input[index] = (byte)(index * 0x11);
            var output = new byte[CrazyGamesAes.BlockBytes];

            new CrazyGamesAes(key).EncryptBlock(input, output);

            Assert.That(BitConverter.ToString(output).Replace("-", ""), Is.EqualTo("8EA2B7CA516745BFEAFC49904B496089"));
        }

        [Test]
        public void WrongKeyLength_Throws()
        {
            Assert.Throws<ArgumentException>(() => new CrazyGamesAes(new byte[16]));
        }
    }
}
