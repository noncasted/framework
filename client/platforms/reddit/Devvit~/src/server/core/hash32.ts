// FNV-1a over the four little-endian bytes of each integer, a text as its UTF-16 units: the same function in the C# of a
// game gives the server and the client the same seeds (the seed of a day of a daily run).

const offset = 2166136261;
const prime = 16777619;

function combine(hash: number, value: number): number {
  let result = hash;

  for (let index = 0; index < 4; index++) {
    result ^= (value >>> (index * 8)) & 0xff;
    result = Math.imul(result, prime) >>> 0;
  }

  return result;
}

function combineText(hash: number, text: string): number {
  let result = hash;

  for (let index = 0; index < text.length; index++) result = combine(result, text.charCodeAt(index));

  return result;
}

// hash32(salt, value) = Hash32.Of(string salt, int value): a named stream of a day. A uint32.
export function hash32(salt: string, value: number): number {
  return combine(combineText(offset, salt), value);
}
