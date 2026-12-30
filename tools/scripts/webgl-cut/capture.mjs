// The runner injects these observers before navigation, including on the bare portal page.
import fs from 'node:fs';
import path from 'node:path';
import { createHash } from 'node:crypto';
import { brotliDecompressSync } from 'node:zlib';
import { fallbackSource } from './texture-fallback.mjs';

function extractRolesFromConsole(lines) {
    const roles = [];
    for (const line of lines || []) {
        const m = /"role"\s*:\s*"([a-zA-Z0-9_-]+)"/.exec(line);
        if (m) roles.push(m[1]);
    }
    return roles;
}

const hash = (data) => createHash('sha256').update(data).digest('hex');
const observe = `{
    for (const key of ['instantiate','instantiateStreaming']) {
        const original = WebAssembly[key];
        WebAssembly[key] = (...args) => original(...args).then(value => {
            const e = (value.instance ?? value).exports;
            if (e.__write_profile || e.__cold_id) window.__sizeExports = e;
            return value;
        });
    }
}`;
const collect = `(() => {
    const e = window.__sizeExports;
    if (!e?.__write_profile) throw Error('Profile export unavailable');
    const memory = Object.values(e).find(value => value instanceof WebAssembly.Memory);
    const capacity = 4 << 20;
    const ptr = e.malloc(capacity);
    if (!ptr) throw Error('Profile allocation failed');
    const n = e.__write_profile(ptr,capacity);
    if (n <= 8 || n > capacity) throw Error('Invalid profile length');
    const bytes = new Uint8Array(memory.buffer,ptr,n);
    let text = '';
    for (let i=0;i<n;i+=16384) text+=String.fromCharCode(...bytes.subarray(i,i+16384));
    return btoa(text);
})()`;

export function capture(build, out, scenario) {
    const info = JSON.parse(fs.readFileSync(build + '.json'));
    const dir = path.join(build, 'Build');
    const files = fs.readdirSync(dir);
    function verifyFile(suffix, expected) {
        const matches = files.filter((n) => n.endsWith(suffix));
        if (matches.length !== 1 || hash(brotliDecompressSync(fs.readFileSync(path.join(dir, matches[0])))) !== expected)
            throw Error('Browser build SHA-256 mismatch for ' + suffix);
    }
    verifyFile('.wasm.br', info.wasm);
    if (info.framework !== undefined) verifyFile('.framework.js.br', info.framework);
    const fallback = process.env.WEBGL_CUT_NO_ETC2;
    return {
        isCG: fs.readFileSync(path.join(build, 'index.html'), 'utf8').includes('content="crazygames"'),
        source: fallback ? fallbackSource + observe : observe,
        async save(page, index, suffix = '') {
            const rawRoles = extractRolesFromConsole(page.console?.lines);
            const role = rawRoles.at(-1) ?? (scenario.startsWith('solo-') ? 'solo' : 'page' + index);
            const roles = [...new Set(rawRoles)];
            const base = { original: info.original, wasm: info.wasm, framework: info.framework, scenario, role, roles, index };
            if (fallback && await page.session.evaluate('window.__cutDrewWithoutEtc2 === true'))
                base.noEtc2 = fallback;
            const output = path.join(out, 'page' + index + suffix);
            if (page.connections) fs.writeFileSync(output + '.connections.json', JSON.stringify(page.connections));
            if (info.kind === 'instrumented') {
                const bytes = Buffer.from(await page.session.evaluate(collect), 'base64');
                fs.writeFileSync(output + '.profile', bytes);
                fs.writeFileSync(output + '.profile.json', JSON.stringify({ ...base, profile: hash(bytes) }));
            } else if (info.kind === 'bare') {
                const result = { ...base, functionIndex: 0, event: 'ok', bare: true };
                fs.writeFileSync(output + '.trap.json', JSON.stringify(result));
            } else {
                const id = await page.session.evaluate('window.__sizeExports?.__cold_id?.value');
                if (id === undefined) throw Error('Trap global unavailable');
                const result = { ...base, functionIndex: id, event: id ? 'STRIPPED_FUNCTION_CALLED' : 'ok' };
                fs.writeFileSync(output + '.trap.json', JSON.stringify(result));
                if (id) throw Error(JSON.stringify(result));
            }
        },
    };
}
