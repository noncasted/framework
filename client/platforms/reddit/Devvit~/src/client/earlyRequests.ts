// The first requests of the game, started by the page at PLAY: the game needs their answers only after its engine and its
// scopes are up (seconds later), so they are ready by then instead of round trips before the menu. The game takes each
// answer once (DevvitApi.jslib of the platform reddit -> globalThis.devvitTakeEarly); its later requests go to the network
// as usual. The list is the game's: the same method, path and body as the game sends at its start.

export type EarlyAnswer = { status: number; text: string };

export type EarlyRequest = { method: 'GET' | 'POST'; path: string; body: string };

declare global {
  // The answer of a request the page started early, taken once; null: not started (the game fetches it itself).
  var devvitTakeEarly: (method: string, path: string, body: string) => Promise<EarlyAnswer> | null;
}

export function earlyKey(method: string, path: string, body: string): string {
  return `${method} ${path} ${body}`;
}

// A failure is an answer with the status 0 (as DevvitApi.jslib reports no response), so the game handles it as its own.
function send(fetcher: typeof fetch, request: EarlyRequest): Promise<EarlyAnswer> {
  const init: RequestInit = { method: request.method, credentials: 'same-origin' };
  if (request.method === 'POST') {
    init.headers = { 'Content-Type': 'application/json' };
    init.body = request.body;
  }
  return fetcher(request.path, init)
    .then((response) => response.text().then((text) => ({ status: response.status, text })))
    .catch((reason: unknown) => ({ status: 0, text: `network: ${reason instanceof Error ? reason.name : String(reason)}` }));
}

export function startEarlyRequests(fetcher: typeof fetch, requests: readonly EarlyRequest[]): void {
  const pending = new Map<string, Promise<EarlyAnswer>>();
  for (const request of requests) pending.set(earlyKey(request.method, request.path, request.body), send(fetcher, request));

  globalThis.devvitTakeEarly = (method, path, body) => {
    const key = earlyKey(method, path, body);
    const answer = pending.get(key) ?? null;
    pending.delete(key);
    return answer;
  };
}
