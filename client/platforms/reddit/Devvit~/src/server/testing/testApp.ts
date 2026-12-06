import { Hono } from 'hono';
import { platformRoutes } from '../platform/platformRoutes';
import type { PlatformDeps } from '../core/platformDeps';

export type Answer = { status: number; json: Record<string, unknown> };

// The routes of a server over the deps of a test: the platform routes at /api/platform, plus what `mount` adds (the routes
// of the game); `call` sends a JSON body (a string as it is), `fetch` answers any request (the local stand-in of Reddit,
// stand.mjs of the framework tools, serves the routes through it).
export class TestApp<Deps extends PlatformDeps> {
  private readonly app = new Hono();

  constructor(
    readonly deps: Deps,
    mount: (app: Hono, deps: Deps) => void = () => {}
  ) {
    this.app.route('/api/platform', platformRoutes(deps));
    mount(this.app, deps);
  }

  async fetch(request: Request): Promise<Response> {
    return this.app.fetch(request);
  }

  async call(method: 'GET' | 'POST', path: string, body?: unknown): Promise<Answer> {
    const init: RequestInit = { method, headers: { 'Content-Type': 'application/json' } };

    if (body !== undefined) init.body = typeof body === 'string' ? body : JSON.stringify(body);

    const response = await this.app.request(path, init);
    return { status: response.status, json: await response.json() };
  }
}
