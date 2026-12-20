import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import test from 'node:test';
import { runScheduled, verifyGenericCase } from '../runner.mjs';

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
