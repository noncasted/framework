// Only retry a missing response. Once headers arrive, leave the body download alone.
async function fetchScene(url, init) {
    if (typeof AbortSignal.any !== 'function') return fetch(url, init);
    const deadline = new AbortController();
    const signal = AbortSignal.any([init.signal, deadline.signal]);
    const timer = setTimeout(() => deadline.abort(), 10000);
    try {
        return await fetch(url, { ...init, signal });
    } catch (error) {
        if (!deadline.signal.aborted || init.signal.aborted) throw error;
        return fetch(url, init);
    } finally {
        clearTimeout(timer);
    }
}
