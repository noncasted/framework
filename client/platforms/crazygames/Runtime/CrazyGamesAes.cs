using System;

namespace Global.Publisher.CrazyGames
{
    // The AES-256 block encryption (FIPS-197), the forward direction only: the score cipher needs no more. Own code, not
    // System.Security.Cryptography: the WebGL player loses parts of it to the stripping (RandomNumberGenerator halts with
    // "null function", the transform of AesManaged throws MethodAccessException on TransformFinalBlock).
    public class CrazyGamesAes
    {
        public CrazyGamesAes(byte[] key)
        {
            if (key.Length != KeyBytes)
                throw new ArgumentException($"[CrazyGamesAes] The key is {KeyBytes} bytes", nameof(key));

            _roundKeys = Expand(key);
        }

        public const int KeyBytes = 32;
        public const int BlockBytes = 16;

        private const int Rounds = 14;
        private const int KeyWords = KeyBytes / 4;

        private static readonly byte[] SBox = MakeSBox();

        private readonly byte[] _roundKeys;

        // One block of 16 bytes from input into output (both of BlockBytes).
        public void EncryptBlock(byte[] input, byte[] output)
        {
            if (input.Length != BlockBytes || output.Length != BlockBytes)
                throw new ArgumentException($"[CrazyGamesAes] A block is {BlockBytes} bytes");

            var state = new byte[BlockBytes];

            for (var index = 0; index < BlockBytes; index++)
                state[index] = (byte)(input[index] ^ _roundKeys[index]);

            for (var round = 1; round <= Rounds; round++)
            {
                SubBytes(state);
                ShiftRows(state);

                if (round != Rounds)
                    MixColumns(state);

                for (var index = 0; index < BlockBytes; index++)
                    state[index] ^= _roundKeys[round * BlockBytes + index];
            }

            Buffer.BlockCopy(state, 0, output, 0, BlockBytes);
        }

        private static void SubBytes(byte[] state)
        {
            for (var index = 0; index < BlockBytes; index++)
                state[index] = SBox[state[index]];
        }

        // The state is column-major (byte r + 4c is row r of column c): row r moves r columns left.
        private static void ShiftRows(byte[] state)
        {
            var copy = (byte[])state.Clone();

            for (var row = 1; row < 4; row++)
            for (var column = 0; column < 4; column++)
                state[row + 4 * column] = copy[row + 4 * ((column + row) % 4)];
        }

        private static void MixColumns(byte[] state)
        {
            for (var column = 0; column < 4; column++)
            {
                var at = 4 * column;
                var a0 = state[at];
                var a1 = state[at + 1];
                var a2 = state[at + 2];
                var a3 = state[at + 3];

                state[at] = (byte)(Twice(a0) ^ Twice(a1) ^ a1 ^ a2 ^ a3);
                state[at + 1] = (byte)(a0 ^ Twice(a1) ^ Twice(a2) ^ a2 ^ a3);
                state[at + 2] = (byte)(a0 ^ a1 ^ Twice(a2) ^ Twice(a3) ^ a3);
                state[at + 3] = (byte)(Twice(a0) ^ a0 ^ a1 ^ a2 ^ Twice(a3));
            }
        }

        // Multiplication by x in GF(2^8).
        private static byte Twice(byte value)
        {
            return (byte)((value << 1) ^ ((value & 0x80) != 0 ? 0x1B : 0));
        }

        private static byte[] Expand(byte[] key)
        {
            var words = 4 * (Rounds + 1);
            var expanded = new byte[words * 4];
            Buffer.BlockCopy(key, 0, expanded, 0, KeyBytes);

            byte rcon = 1;
            var temp = new byte[4];

            for (var word = KeyWords; word < words; word++)
            {
                Buffer.BlockCopy(expanded, (word - 1) * 4, temp, 0, 4);

                if (word % KeyWords == 0)
                {
                    var first = temp[0];
                    temp[0] = (byte)(SBox[temp[1]] ^ rcon);
                    temp[1] = SBox[temp[2]];
                    temp[2] = SBox[temp[3]];
                    temp[3] = SBox[first];
                    rcon = Twice(rcon);
                }
                else if (word % KeyWords == 4)
                {
                    for (var index = 0; index < 4; index++)
                        temp[index] = SBox[temp[index]];
                }

                for (var index = 0; index < 4; index++)
                    expanded[word * 4 + index] = (byte)(expanded[(word - KeyWords) * 4 + index] ^ temp[index]);
            }

            return expanded;
        }

        // The S-box from its definition: the inverse in GF(2^8), then the affine map with 0x63.
        private static byte[] MakeSBox()
        {
            var box = new byte[256];
            byte p = 1;
            byte q = 1;

            do
            {
                p = (byte)(p ^ Twice(p));

                q ^= (byte)(q << 1);
                q ^= (byte)(q << 2);
                q ^= (byte)(q << 4);

                if ((q & 0x80) != 0)
                    q ^= 0x09;

                var affine = q ^ Rotate(q, 1) ^ Rotate(q, 2) ^ Rotate(q, 3) ^ Rotate(q, 4);
                box[p] = (byte)(affine ^ 0x63);
            }
            while (p != 1);

            box[0] = 0x63;

            return box;
        }

        private static byte Rotate(byte value, int shift)
        {
            return (byte)((value << shift) | (value >> (8 - shift)));
        }
    }
}
