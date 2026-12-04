import { describe, expect, it, vi } from 'vitest';
import { type EarlyRequest, startEarlyRequests } from './earlyRequests';

const START_REQUESTS: readonly EarlyRequest[] = [
  { method: 'POST', path: '/api/session', body: '{}' },
  { method: 'GET', path: '/api/progress', body: '' },
];

describe('earlyRequests', () => {
  it('starts every request at once and gives each answer once', async () => {
    const fetcher = vi.fn((path: string) => Promise.resolve(new Response(`answer of ${path}`, { status: 200 })));
    startEarlyRequests(fetcher as unknown as typeof fetch, START_REQUESTS);

    expect(fetcher).toHaveBeenCalledTimes(2);
    expect(fetcher.mock.calls[0]).toEqual(['/api/session', expect.objectContaining({ method: 'POST', body: '{}' })]);

    const progress = globalThis.devvitTakeEarly('GET', '/api/progress', '');
    await expect(progress).resolves.toEqual({ status: 200, text: 'answer of /api/progress' });
    expect(globalThis.devvitTakeEarly('GET', '/api/progress', '')).toBeNull();
  });

  it('matches the body too', () => {
    const fetcher = vi.fn(() => Promise.resolve(new Response('{}')));
    startEarlyRequests(fetcher as unknown as typeof fetch, START_REQUESTS);

    expect(globalThis.devvitTakeEarly('POST', '/api/session', '{"x":1}')).toBeNull();
    expect(globalThis.devvitTakeEarly('POST', '/api/session', '{}')).not.toBeNull();
  });

  it('turns a failure of the network into the status 0', async () => {
    const fetcher = vi.fn(() => Promise.reject(new TypeError('Failed to fetch')));
    startEarlyRequests(fetcher as unknown as typeof fetch, START_REQUESTS);

    await expect(globalThis.devvitTakeEarly('GET', '/api/progress', '')).resolves.toEqual({ status: 0, text: 'network: TypeError' });
  });
});
