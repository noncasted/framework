import { describe, expect, it, vi } from 'vitest';
import { canStreamGzippedWasm, streamGzippedWasm } from './wasmStreaming';

// The smallest module: the magic and the version, no sections.
const EMPTY_MODULE = new Uint8Array([0x00, 0x61, 0x73, 0x6d, 0x01, 0x00, 0x00, 0x00]);

async function gzipResponse(bytes: Uint8Array<ArrayBuffer>): Promise<Response> {
  const body = await new Response(new Blob([bytes]).stream().pipeThrough(new CompressionStream('gzip'))).arrayBuffer();
  return new Response(body, { headers: { 'Content-Type': 'application/gzip', 'Content-Length': String(body.byteLength) } });
}

function instantiate(response: Response, onProgress = vi.fn(), onError = vi.fn()) {
  const fetcher = vi.fn(() => Promise.resolve(response));
  const hook = streamGzippedWasm(fetcher as unknown as typeof fetch, 'Build/Game.wasm.unityweb', onProgress, onError);
  return { fetcher, hook, onProgress, onError };
}

describe('wasmStreaming', () => {
  it('is available in this runtime', () => {
    expect(canStreamGzippedWasm()).toBe(true);
  });

  it('downloads at once, unpacks, compiles and hands the instance to the loader', async () => {
    const { fetcher, hook, onProgress, onError } = instantiate(await gzipResponse(EMPTY_MODULE));
    expect(fetcher).toHaveBeenCalledWith('Build/Game.wasm.unityweb');

    const received = new Promise<[WebAssembly.Instance, WebAssembly.Module]>((resolve) => {
      expect(hook({}, (instance, module) => resolve([instance, module]))).toEqual({});
    });
    const [instance, module] = await received;
    expect(instance).toBeInstanceOf(WebAssembly.Instance);
    expect(module).toBeInstanceOf(WebAssembly.Module);
    expect(onProgress).toHaveBeenLastCalledWith(1);
    expect(onError).not.toHaveBeenCalled();
  });

  it('reports a failed download to the page', async () => {
    const onError = vi.fn();
    const { hook } = instantiate(new Response('missing', { status: 404 }), vi.fn(), onError);
    hook({}, () => {});
    await vi.waitFor(() => expect(onError).toHaveBeenCalled());
    expect(String(onError.mock.calls[0]![0])).toContain('404');
  });
});
