import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import test from 'node:test';
import vm from 'node:vm';
import { createHash } from 'node:crypto';
import { brotliCompressSync } from 'node:zlib';
import { capture } from '../capture.mjs';
import { runSuite } from '../runner.mjs';
import { fallbackSource, withTextureFallback } from '../texture-fallback.mjs';

test('filtering groups cannot drop the fallback or duplicate a project-specific test', () => {
    const boot = { id: 'desktop', group: 'boot', args: () => ['start'], checkAudio: true };
    const menu = { id: 'menu', group: 'menu' };
    const fallback = { id: 'gl-no-etc2', group: 'faults' };
    const cases = [boot, menu, fallback];
    assert.deepEqual(withTextureFallback([boot, menu], [menu]), [menu, { ...boot, id: fallback.id }]);
    assert.deepEqual(withTextureFallback(cases, [boot]), [boot, fallback]);
    assert.deepEqual(withTextureFallback(cases, cases), cases);
    assert.throws(() => withTextureFallback([menu], [menu]), /boot case/);
    assert.throws(() => withTextureFallback([...cases, fallback], [menu]), /Duplicate/);
});

test('ETC2 is hidden from both APIs before drawing and ETC1 remains available', () => {
    const etc = 'WEBGL_compressed_texture_etc';
    class WebGL2RenderingContext {
        getSupportedExtensions() { return this.lost ? null : [etc, etc + '1']; }
        getExtension(name) { return name; }
        drawElements(count) { return count; }
    }
    const window = {};
    vm.runInNewContext(fallbackSource, { window, WebGL2RenderingContext });
    const gl = new WebGL2RenderingContext();
    assert.deepEqual(gl.getSupportedExtensions(), [etc + '1']);
    assert.equal(gl.getExtension(etc.toUpperCase()), null);
    assert.equal(gl.getExtension(etc + '1'), etc + '1');
    assert.equal(window.__cutDrewWithoutEtc2, undefined);
    assert.equal(gl.drawElements(4), 4);
    assert.equal(window.__cutDrewWithoutEtc2, true);
    gl.lost = true;
    assert.equal(gl.getSupportedExtensions(), null);
});

test('a successful process and a stale profile cannot stand in for a fresh draw', async t => {
    const root = fs.mkdtempSync(path.join(os.tmpdir(), 'cut-etc2-'));
    t.after(() => fs.rmSync(root, { recursive: true, force: true }));
    const adapterPath = path.join(root, 'adapter.mjs');
    fs.writeFileSync(adapterPath, `
        export const ALL_GROUPS = ['boot'];
        export const detectPlatform = () => 'test';
        export const buildPlan = () => [{ id: 'desktop', group: 'boot', command: process.execPath, args: ['-e', ''] }];
    `);
    const out = path.join(root, 'out');
    const stale = path.join(out, 'gl-no-etc2', 'page0.profile');
    fs.mkdirSync(path.dirname(stale), { recursive: true });
    fs.writeFileSync(stale, 'old');
    fs.writeFileSync(stale + '.json', '{"noEtc2":"stale"}');
    const report = await runSuite({ adapterPath, build: root, out, cwd: root, mode: 'train' });
    assert.equal(report.summary.failed, 1);
    assert.equal(report.cases.find(item => !item.ok).id, 'gl-no-etc2');
});

test('capture binds the current draw to the training profile and both release variants', async t => {
    const root = fs.mkdtempSync(path.join(os.tmpdir(), 'cut-etc2-capture-'));
    const prior = process.env.WEBGL_CUT_NO_ETC2;
    t.after(() => {
        if (prior === undefined) delete process.env.WEBGL_CUT_NO_ETC2;
        else process.env.WEBGL_CUT_NO_ETC2 = prior;
        fs.rmSync(root, { recursive: true, force: true });
    });
    const build = path.join(root, 'player');
    fs.mkdirSync(path.join(build, 'Build'), { recursive: true });
    fs.writeFileSync(path.join(build, 'index.html'), '');
    const bytes = Buffer.from('test');
    const wasm = createHash('sha256').update(bytes).digest('hex');
    fs.writeFileSync(path.join(build, 'Build/test.wasm.br'), brotliCompressSync(bytes));
    const page = { session: { evaluate: async expr => {
        if (expr.includes('__cutDrewWithoutEtc2')) return true;
        return expr.includes('__write_profile') ? bytes.toString('base64') : 0;
    } } };
    for (const kind of ['instrumented', 'trap', 'bare']) {
        fs.writeFileSync(build + '.json', JSON.stringify({ kind, wasm }));
        const file = path.join(root, kind === 'instrumented' ? 'page0.profile.json' : 'page0.trap.json');
        for (const token of ['this-run', '']) {
            process.env.WEBGL_CUT_NO_ETC2 = token;
            const probe = capture(build, root, 'boot');
            assert.equal(probe.source.includes(fallbackSource), Boolean(token));
            await probe.save(page, 0);
            assert.equal(JSON.parse(fs.readFileSync(file)).noEtc2, token || undefined);
        }
    }
});
