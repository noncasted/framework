import { badRequest } from './httpError';

export type JsonObject = { [field: string]: unknown };

// Strict readers of a client body: /api/* are public, every field is checked for its type and range, an unknown field is
// rejected; any mismatch is 400.

export function isJsonObject(value: unknown): value is JsonObject {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

export function parseJsonObject(text: string): JsonObject {
  let value: unknown;

  try {
    value = JSON.parse(text);
  } catch {
    throw badRequest('body is not valid JSON');
  }

  if (!isJsonObject(value)) throw badRequest('body is not a JSON object');

  return value;
}

export function rejectUnknownFields(object: JsonObject, allowed: readonly string[], path: string): void {
  for (const field of Object.keys(object)) {
    if (!allowed.includes(field)) throw badRequest(`${path}${field}: unknown field`);
  }
}

export function readObject(object: JsonObject, field: string, path = ''): JsonObject {
  const value = object[field];

  if (!isJsonObject(value)) throw badRequest(`${path}${field}: expected an object`);

  return value;
}

export function readInt(object: JsonObject, field: string, min: number, max: number, path = ''): number {
  const value = object[field];

  if (typeof value !== 'number' || !Number.isSafeInteger(value)) throw badRequest(`${path}${field}: expected an integer`);
  if (value < min || value > max) throw badRequest(`${path}${field}: out of range ${min}..${max}`);

  return value;
}

export function readBoolean(object: JsonObject, field: string, path = ''): boolean {
  const value = object[field];

  if (typeof value !== 'boolean') throw badRequest(`${path}${field}: expected a boolean`);

  return value;
}

export function readString(object: JsonObject, field: string, pattern: RegExp, path = ''): string {
  const value = object[field];

  if (typeof value !== 'string' || !pattern.test(value)) throw badRequest(`${path}${field}: expected a string of ${pattern}`);

  return value;
}

export function readEnum<T extends string>(object: JsonObject, field: string, values: readonly T[], path = ''): T {
  const value = object[field];
  const match = values.find((candidate) => candidate === value);

  if (match === undefined) throw badRequest(`${path}${field}: expected one of ${values.join(', ')}`);

  return match;
}
