// The wasm of Unity compiled while it downloads (WebAssembly.compileStreaming), unpacked by the browser
// (DecompressionStream) instead of pako in the worker of Unity's loader. The CDN of Devvit sends Game.wasm.unityweb as
// application/gzip without Content-Encoding and never compresses application/wasm, so the gzip file stays and the page
// unpacks it (the facts of the platform: client/platforms/reddit/CLAUDE.md). The instance is handed to the loader
// through `instantiateWasm` of its config (the hook of the Emscripten module of Game.framework.js), and `codeUrl` is an
// empty blob: url, so the loader downloads and unpacks nothing for the code (the CSP of the webview allows blob: in
// connect-src, not data:).

type ReceiveInstance = (instance: WebAssembly.Instance, module: WebAssembly.Module) => void;

export type InstantiateWasm = (imports: WebAssembly.Imports, receive: ReceiveInstance) => object;

export function emptyCodeUrl(): string {
  return URL.createObjectURL(new Blob([]));
}

// DecompressionStream: Chrome 80, Firefox 113, Safari 16.4. Older browsers keep the loader of Unity with its own pako.
export function canStreamGzippedWasm(): boolean {
  return typeof DecompressionStream === 'function' && typeof WebAssembly.compileStreaming === 'function';
}

// Starts the download and the compilation at once; `onProgress` gets the share of the downloaded gzip bytes (0..1).
export function streamGzippedWasm(
  fetcher: typeof fetch,
  url: string,
  onProgress: (value: number) => void,
  onError: (reason: unknown) => void
): InstantiateWasm {
  const module = fetcher(url).then((response) => {
    if (!response.ok || !response.body) throw new Error(`${response.status} ${url}`);
    const total = Number(response.headers.get('Content-Length'));
    if (!(total > 0)) throw new Error(`${url}: no Content-Length`);
    let loaded = 0;
    const counted = response.body.pipeThrough(
      new TransformStream<Uint8Array<ArrayBuffer>, Uint8Array<ArrayBuffer>>({
        transform(chunk, controller) {
          loaded += chunk.byteLength;
          onProgress(Math.min(loaded / total, 1));
          controller.enqueue(chunk);
        },
      })
    );
    const unpacked = counted.pipeThrough(new DecompressionStream('gzip'));
    return WebAssembly.compileStreaming(new Response(unpacked, { headers: { 'Content-Type': 'application/wasm' } }));
  });
  return (imports, receive) => {
    module
      .then((compiled) => WebAssembly.instantiate(compiled, imports).then((instance) => receive(instance, compiled)))
      .catch(onError);
    return {};
  };
}
