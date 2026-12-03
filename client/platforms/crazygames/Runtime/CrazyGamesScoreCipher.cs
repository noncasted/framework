using System;
using System.Globalization;
using System.Text;

namespace Global.Publisher.CrazyGames
{
    // The encryption of a leaderboard score as the Unity code of the CrazyGames docs makes it (sdk/leaderboards-client):
    // AES-CTR (the blocks by CrazyGamesAes), the key of the portal (32 bytes in base64), a random IV of 12
    // bytes, the counter block IV + a big-endian 32-bit counter from 1; base64 of IV + ciphertext + the marker byte 0x55
    // of the Unity SDK. The plaintext is the whole score in the invariant culture, UTF-8.
    public class CrazyGamesScoreCipher
    {
        public CrazyGamesScoreCipher(string base64Key)
        {
            _aes = new CrazyGamesAes(ReadKey(base64Key));
        }

        public const int KeyBytes = CrazyGamesAes.KeyBytes;
        public const int IvBytes = 12;
        public const byte UnityMarker = 0x55;

        private const int BlockBytes = CrazyGamesAes.BlockBytes;

        private readonly CrazyGamesAes _aes;

        // Not RandomNumberGenerator: the WebGL player halts in it ("RuntimeError: null function" on the first score,
        // CrazyGamesAes). The IV only has to differ between scores.
        private readonly Random _random = new();

        public string Encrypt(long score)
        {
            var iv = new byte[IvBytes];

            _random.NextBytes(iv);

            return Encrypt(score, iv);
        }

        // With a given IV: the tests check the layout against a known answer.
        public string Encrypt(long score, byte[] iv)
        {
            if (score < 0)
                throw new ArgumentOutOfRangeException(nameof(score), score, "[CrazyGamesScoreCipher] A score is 0 or more");

            if (iv.Length != IvBytes)
                throw new ArgumentException($"[CrazyGamesScoreCipher] The IV is {IvBytes} bytes", nameof(iv));

            var plain = Encoding.UTF8.GetBytes(score.ToString(CultureInfo.InvariantCulture));
            var output = new byte[IvBytes + plain.Length + 1];
            Buffer.BlockCopy(iv, 0, output, 0, IvBytes);

            var counter = new byte[BlockBytes];
            Buffer.BlockCopy(iv, 0, counter, 0, IvBytes);
            counter[BlockBytes - 1] = 1;

            var stream = new byte[BlockBytes];

            for (var offset = 0; offset < plain.Length; offset += BlockBytes)
            {
                _aes.EncryptBlock(counter, stream);
                var length = Math.Min(BlockBytes, plain.Length - offset);

                for (var index = 0; index < length; index++)
                    output[IvBytes + offset + index] = (byte)(plain[offset + index] ^ stream[index]);

                Increment(counter);
            }

            output[output.Length - 1] = UnityMarker;

            return Convert.ToBase64String(output);
        }

        // The last 4 bytes of the block, big-endian.
        private static void Increment(byte[] counter)
        {
            for (var index = BlockBytes - 1; index >= IvBytes; index--)
            {
                counter[index]++;

                if (counter[index] != 0)
                    return;
            }
        }

        private static byte[] ReadKey(string base64Key)
        {
            if (string.IsNullOrEmpty(base64Key) == true)
                throw new ArgumentException("[CrazyGamesScoreCipher] No leaderboard key", nameof(base64Key));

            var key = Convert.FromBase64String(base64Key);

            if (key.Length != KeyBytes)
                throw new ArgumentException(
                    $"[CrazyGamesScoreCipher] The leaderboard key is {key.Length} bytes, the portal gives {KeyBytes}",
                    nameof(base64Key));

            return key;
        }
    }
}
