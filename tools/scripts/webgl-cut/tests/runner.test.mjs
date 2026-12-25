import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import test from 'node:test';
import { createHash } from 'node:crypto';
import { brotliCompressSync } from 'node:zlib';
import { parseCli, runScheduled, runSuite, verifyGenericCase } from '../runner.mjs';

test('generic runner detects cleared-counter unreachable trap in console', () => {
    const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'runner-test-'));
    try {
        const candidate = { original: 'orig', wasm: 'wasm1', framework: 'fw1' };
        fs.writeFileSync(
            path.join(dir, 'page0.trap.json'),
            JSON.stringify({ original: 'orig', wasm: 'wasm1', framework: 'fw1', functionIndex: 0, event: 'ok' })
        );
        fs.writeFileSync(
            path.join(dir, 'console.txt'),
            'RuntimeError: unreachable\n    at abc.wasm.br:wasm-function[123]:0x456\n'
        );
        const res = verifyGenericCase(
            { id: 'test-case', visual: false, requireBootSpans: false },
            dir,
            candidate,
            { bootSpans: false, adapter: {} }
        );
        assert.equal(res.ok, false);
        assert.equal(res.traps.length, 1);
        assert.equal(res.traps[0].consolePath, path.join(dir, 'console.txt'));
    } finally {
        fs.rmSync(dir, { recursive: true, force: true });
    }
});

test('generic runner passes clean case with valid trap, console, and boot spans', () => {
    const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'runner-pass-'));
    try {
        const candidate = { original: 'orig', wasm: 'wasm1', framework: 'fw1' };
        fs.writeFileSync(
            path.join(dir, 'page0.trap.json'),
            JSON.stringify({ original: 'orig', wasm: 'wasm1', framework: 'fw1', functionIndex: 0, event: 'ok' })
        );
        fs.writeFileSync(path.join(dir, 'console.txt'), '[LoopStartup] Game ready\n');
        fs.writeFileSync(
            path.join(dir, 'startup.json'),
            JSON.stringify([
                { name: 'Unity: framework to preRun', start: 0, end: 10 },
                { name: 'Unity: preRun to runtime', start: 10, end: 20 },
                { name: 'Unity: runtime to subsystems', start: 20, end: 30 },
                { name: 'Unity: subsystems to first scene', start: 30, end: 40 },
                { name: 'Unity: first scene to Awake', start: 40, end: 50 },
            ])
        );
        const res = verifyGenericCase(
            { id: 'clean-case', visual: false, requireBootSpans: true },
            dir,
            candidate,
            { bootSpans: true, adapter: {} }
        );
        assert.equal(res.ok, true, res.reasons.join('; '));
        assert.equal(res.traps.length, 0);
    } finally {
        fs.rmSync(dir, { recursive: true, force: true });
    }
});

test('runScheduled enforces browser budget and serializes matchmaking group while overlapping room/solo cases', async () => {
    const items = [
        { id: 'mm1', browsers: 2, serialGroup: 'matchmaking' },
        { id: 'mm2', browsers: 4, serialGroup: 'matchmaking' },
        { id: 'room1', browsers: 2, serialGroup: null },
        { id: 'room2', browsers: 2, serialGroup: null },
        { id: 'solo1', browsers: 1, serialGroup: null },
        { id: 'solo2', browsers: 1, serialGroup: null },
    ];
    let activeBrowsers = 0;
    let peakBrowsers = 0;
    let activeMm = 0;
    let peakMm = 0;
    const out = await runScheduled(items, 6, async (item) => {
        activeBrowsers += item.browsers;
        peakBrowsers = Math.max(peakBrowsers, activeBrowsers);
        if (item.serialGroup === 'matchmaking') {
            activeMm++;
            peakMm = Math.max(peakMm, activeMm);
        }
        await new Promise((r) => setTimeout(r, 15));
        activeBrowsers -= item.browsers;
        if (item.serialGroup === 'matchmaking') activeMm--;
        return item.id;
    });
    assert.deepEqual(out, items.map((i) => i.id));
    assert.equal(peakMm, 1, 'matchmaking cases must never overlap');
    assert(peakBrowsers <= 6 && peakBrowsers >= 5, `expected concurrency near budget 6, got ${peakBrowsers}`);
});

test('generic runner enforces optional maxWasmMB/maxWasmUsedMB budgets and rejects UNHANDLEDREJECTION', () => {
    const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'runner-budget-'));
    try {
        const candidate = { original: 'orig', wasm: 'wasm1', framework: 'fw1' };
        fs.writeFileSync(
            path.join(dir, 'page0.trap.json'),
            JSON.stringify({ original: 'orig', wasm: 'wasm1', framework: 'fw1', functionIndex: 0, event: 'ok' })
        );
        fs.writeFileSync(path.join(dir, 'console.txt'), '[LoopStartup] ok\n');
        fs.writeFileSync(path.join(dir, 'run.json'), JSON.stringify({ wasmTotalMB: 138.19, wasmUsedMB: 119.96 }));

        const okRes = verifyGenericCase(
            { id: 'heap-ok', visual: false, requireBootSpans: false, maxWasmMB: 140, maxWasmUsedMB: 125 },
            dir,
            candidate,
            { bootSpans: false, adapter: {} }
        );
        assert.equal(okRes.ok, true, okRes.reasons.join('; '));

        const overRes = verifyGenericCase(
            { id: 'heap-over', visual: false, requireBootSpans: false, maxWasmMB: 140, maxWasmUsedMB: 115 },
            dir,
            candidate,
            { bootSpans: false, adapter: {} }
        );
        assert.equal(overRes.ok, false);
        assert(overRes.reasons.some((r) => r.includes('WASM used heap 119.96 MB exceeds budget 115 MB')));

        fs.writeFileSync(path.join(dir, 'console.txt'), 'UNHANDLEDREJECTION DOMException: User gesture required\n');
        const rejRes = verifyGenericCase(
            { id: 'unhandled-rej', visual: false, requireBootSpans: false, allowConsoleError: true },
            dir,
            candidate,
            { bootSpans: false, adapter: {} }
        );
        assert.equal(rejRes.ok, false);
        assert(rejRes.reasons.some((r) => r.includes('UNHANDLEDREJECTION')));
    } finally {
        fs.rmSync(dir, { recursive: true, force: true });
    }
});

test('runSuite rejects negative builds by default and accepts them with --allow-negative', async () => {
    const cli = parseCli(['--adapter', 'a.mjs', '--build', 'b', '--out', 'o', '--mode', 'validate', '--allow-negative']);
    assert.equal(cli.allowNegative, true);

    const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'runner-neg-'));
    try {
        const buildDir = path.join(dir, 'neg-build');
        fs.mkdirSync(path.join(buildDir, 'Build'), { recursive: true });
        const wasmRaw = Buffer.from('\0asm\x01\0\0\0', 'binary');
        const fwRaw = Buffer.from('// glue\n', 'utf8');
        const wasmHash = createHash('sha256').update(wasmRaw).digest('hex');
        const fwHash = createHash('sha256').update(fwRaw).digest('hex');
        fs.writeFileSync(path.join(buildDir, 'Build', 'a.wasm.br'), brotliCompressSync(wasmRaw));
        fs.writeFileSync(path.join(buildDir, 'Build', 'a.framework.js.br'), brotliCompressSync(fwRaw));
        fs.writeFileSync(path.join(buildDir, 'index.html'), '<title>neg</title>');
        fs.writeFileSync(
            buildDir + '.json',
            JSON.stringify({
                kind: 'trap',
                negative: 7,
                original: 'orig-sha',
                wasm: wasmHash,
                framework: fwHash,
            })
        );

        const caseScript = path.join(dir, 'fake-case.mjs');
        fs.writeFileSync(
            caseScript,
            `import fs from 'node:fs';
import path from 'node:path';
const out = process.argv[2];
fs.mkdirSync(out, { recursive: true });
fs.writeFileSync(path.join(out, 'page0.trap.json'), JSON.stringify({
    original: 'orig-sha',
    wasm: ${JSON.stringify(wasmHash)},
    framework: ${JSON.stringify(fwHash)},
    functionIndex: 7,
    event: 'STRIPPED_FUNCTION_CALLED',
}));
process.exit(1);
`
        );

        const adapterPath = path.join(dir, 'adapter.mjs');
        fs.writeFileSync(
            adapterPath,
            `export const ALL_GROUPS = ['boot'];
export function detectPlatform() { return 'website'; }
export function buildPlan() {
    return [{
        id: 'boot-neg',
        group: 'boot',
        command: process.execPath,
        args: ({ caseDir }) => [${JSON.stringify(caseScript)}, caseDir],
        visual: false,
        requireBootSpans: false,
    }];
}
`
        );

        await assert.rejects(
            () =>
                runSuite({
                    adapterPath,
                    build: buildDir,
                    out: path.join(dir, 'out-rejected'),
                    mode: 'validate',
                    groups: ['boot'],
                    concurrency: 1,
                    bootSpans: false,
                }),
            /validate mode rejects negative test builds/
        );

        const report = await runSuite({
            adapterPath,
            build: buildDir,
            out: path.join(dir, 'out-allowed'),
            mode: 'validate',
            groups: ['boot'],
            concurrency: 1,
            bootSpans: false,
            allowNegative: true,
        });
        assert.equal(report.summary.failed, 1);
        assert.equal(report.summary.traps, 1);
        assert.equal(report.traps[0].functionIndex, 7);

        // allowNegative must reject non-negative builds so it cannot mask a normal validate run.
        fs.writeFileSync(
            buildDir + '.json',
            JSON.stringify({
                kind: 'trap',
                negative: null,
                original: 'orig-sha',
                wasm: wasmHash,
                framework: fwHash,
            })
        );
        await assert.rejects(
            () =>
                runSuite({
                    adapterPath,
                    build: buildDir,
                    out: path.join(dir, 'out-nonneg'),
                    mode: 'validate',
                    groups: ['boot'],
                    concurrency: 1,
                    bootSpans: false,
                    allowNegative: true,
                }),
            /--allow-negative requires a trap build with positive negative index/
        );
    } finally {
        fs.rmSync(dir, { recursive: true, force: true });
    }
});
