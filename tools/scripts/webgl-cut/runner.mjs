// Game-agnostic automated WebGL test runner & verifier (framework-ready core).
// Executes game-supplied test plans (via --adapter <module.mjs>), verifies traps,
// console cleanliness, Unity boot spans, Web Audio output, and visual frame sanity.
//
// Adapter contract (ESM module exporting):
//   ALL_GROUPS: string[]
//   detectPlatform(buildDir: string): string
//   buildPlan(platform: string, mode: 'train'|'validate', ctx: { build, root }): CaseSpec[]
//   verifyCaseExtra?(item, caseDir, ctx): string[]   // optional game-specific failure reasons
//
// Each CaseSpec:
//   { id, group, parallel?: boolean, command: string, args(ctx) -> string[], env?: {},
//     allowConsoleError?: boolean, requireBootSpans?: boolean,
//     visual?: { requireMotion?: boolean, frames?: string[] } | false,
//     checkAudio?: boolean, allowNonZeroInTrain?: boolean, allowNonZeroInValidate?: boolean }
import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { randomUUID } from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';
import { setTimeout as sleep } from 'node:timers/promises';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { capture } from './capture.mjs';
import { fallbackId, withTextureFallback } from './texture-fallback.mjs';
import { verifyVisuals } from './visual.mjs';

const HERE = path.dirname(fileURLToPath(import.meta.url));
const DEFAULT_CWD = process.cwd();

const DEFAULT_FORBIDDEN_STRICT = /\bEXCEPTION |RuntimeError|STRIPPED_FUNCTION_CALLED|console\.error |DIALOG|Uncaught |UNHANDLEDREJECTION|Unhandled Promise rejection|desync detected/i;
const DEFAULT_FORBIDDEN_ALLOW_ERR = /\bEXCEPTION |RuntimeError|STRIPPED_FUNCTION_CALLED|DIALOG|Uncaught |UNHANDLEDREJECTION|Unhandled Promise rejection|desync detected/i;
const UNITY_BOOT_SPANS = [
    'Unity: framework to preRun',
    'Unity: preRun to runtime',
    'Unity: runtime to subsystems',
    'Unity: subsystems to first scene',
    'Unity: first scene to Awake',
];

function runChild(cmd, args, env, logPath, cwd) {
    return new Promise((resolve) => {
        const start = Date.now();
        const log = fs.createWriteStream(logPath);
        const child = spawn(cmd, args, {
            cwd,
            env: { ...process.env, ...env },
            stdio: ['ignore', 'pipe', 'pipe'],
        });
        child.stdout.pipe(log);
        child.stderr.pipe(log);
        child.on('close', (code) => {
            log.end();
            resolve({ exitCode: code ?? 1, durationMs: Date.now() - start });
        });
    });
}

function collectFiles(dir, suffix) {
    if (!fs.existsSync(dir)) return [];
    return fs.readdirSync(dir)
        .filter((f) => f.endsWith(suffix))
        .sort()
        .map((f) => path.join(dir, f));
}

function listConsoles(dir) {
    if (!fs.existsSync(dir)) return [];
    return fs.readdirSync(dir)
        .filter((f) => /^console\d*\.txt$/.test(f))
        .sort()
        .map((f) => path.join(dir, f));
}

export function verifyGenericCase(item, caseDir, candidate, { bootSpans, adapter }) {
    const reasons = [];
    const traps = [];
    const readJson = (p) => JSON.parse(fs.readFileSync(p, 'utf8'));
    const trapFiles = collectFiles(caseDir, '.trap.json');
    const consoles = listConsoles(caseDir);

    // 1. Verify every trap manifest matches candidate identity and reports zero traps.
    for (const tf of trapFiles) {
        const trap = readJson(tf);
        if (
            trap.wasm !== candidate.wasm ||
            trap.original !== candidate.original ||
            trap.framework !== candidate.framework
        ) {
            reasons.push(`SHA mismatch in ${path.basename(tf)}`);
        }
        if (trap.functionIndex !== 0 || trap.event !== 'ok') {
            reasons.push(`STRIPPED_FUNCTION_CALLED (${trap.functionIndex}) in ${path.basename(tf)}`);
            const pageMatch = /^page(\d+)/.exec(path.basename(tf));
            const indexedConsole = pageMatch ? path.join(caseDir, `console${pageMatch[1]}.txt`) : null;
            const consolePath = indexedConsole && fs.existsSync(indexedConsole)
                ? indexedConsole
                : path.join(caseDir, 'console.txt');
            traps.push({ caseId: item.id, trapPath: tf, consolePath, functionIndex: trap.functionIndex });
        }
    }

    // 2. Scan console logs for unreachable traps (even if __cold_id was cleared) and forbidden errors.
    const forbidden = item.allowConsoleError ? DEFAULT_FORBIDDEN_ALLOW_ERR : DEFAULT_FORBIDDEN_STRICT;
    for (const cf of consoles) {
        const text = fs.readFileSync(cf, 'utf8');
        if (/RuntimeError: unreachable/i.test(text) && !traps.some((t) => t.consolePath === cf)) {
            reasons.push(`RuntimeError: unreachable in ${path.basename(cf)}`);
            traps.push({ caseId: item.id, trapPath: null, consolePath: cf, functionIndex: null });
        }
        if (forbidden.test(text)) {
            const match = text.match(forbidden);
            reasons.push(`Forbidden console line (${match[0].trim()}) in ${path.basename(cf)}`);
        }
    }

    // 3. Boot spans check (when startup.json exists and case opts in).
    if (bootSpans && item.requireBootSpans !== false) {
        const startupPath = path.join(caseDir, 'startup.json');
        if (fs.existsSync(startupPath)) {
            const boot = readJson(startupPath).filter((s) => s.name.startsWith('Unity: '));
            if (JSON.stringify(boot.map((s) => s.name)) !== JSON.stringify(UNITY_BOOT_SPANS)) {
                reasons.push('Missing or reordered Unity boot spans');
            } else {
                for (let j = 0; j < boot.length; j++) {
                    const s = boot[j];
                    if (!Number.isFinite(s.start) || !Number.isFinite(s.end) || s.end < s.start)
                        reasons.push(`Invalid boot span bounds for ${s.name}`);
                    if (j > 0 && s.start !== boot[j - 1].end)
                        reasons.push(`Discontinuous boot span at ${s.name}`);
                }
            }
        }
    }

    // 4. Visual frame sanity check (non-blank frames + motion delta where expected).
    let visual = null;
    if (item.visual !== false) {
        visual = verifyVisuals(caseDir, item.visual || {});
        if (!visual.ok) reasons.push(...visual.issues.map((m) => `Visual: ${m}`));
    }

    // 5. Audio telemetry & optional WASM heap budget checks (run.json).
    let audio = null;
    const runPath = path.join(caseDir, 'run.json');
    const run = fs.existsSync(runPath) ? readJson(runPath) : null;
    if (run?.audio) audio = run.audio;
    if (item.maxWasmMB !== undefined) {
        const totalMB = run?.wasmTotalMB ?? run?.wasmHeapMB;
        if (typeof totalMB !== 'number') {
            reasons.push(`Missing wasmTotalMB in run.json (budget <= ${item.maxWasmMB} MB)`);
        } else if (totalMB > item.maxWasmMB) {
            reasons.push(`WASM total heap ${totalMB} MB exceeds budget ${item.maxWasmMB} MB`);
        }
    }
    if (item.maxWasmUsedMB !== undefined) {
        const usedMB = run?.wasmUsedMB;
        if (typeof usedMB !== 'number') {
            reasons.push(`Missing wasmUsedMB in run.json (budget <= ${item.maxWasmUsedMB} MB)`);
        } else if (usedMB > item.maxWasmUsedMB) {
            reasons.push(`WASM used heap ${usedMB} MB exceeds budget ${item.maxWasmUsedMB} MB`);
        }
    }

    // 6. Game-specific extra assertions via adapter.
    if (typeof adapter.verifyCaseExtra === 'function') {
        const extra = adapter.verifyCaseExtra(item, caseDir, { candidate, run, consoles });
        if (Array.isArray(extra)) reasons.push(...extra);
    }

    return { ok: reasons.length === 0, reasons, traps, visual, audio };
}

export async function runScheduled(items, maxBrowsers, fn) {
    const budget = Math.max(1, maxBrowsers);
    const results = new Array(items.length);
    const pending = items.map((item, idx) => ({ item, idx }));
    // Start serialized matchmaking and multi-browser cases first so they overlap with solo cases.
    pending.sort((a, b) => {
        const sa = a.item.serialGroup || a.item.parallel === false ? 1 : 0;
        const sb = b.item.serialGroup || b.item.parallel === false ? 1 : 0;
        if (sa !== sb) return sb - sa;
        return (b.item.browsers || 1) - (a.item.browsers || 1);
    });
    let activeBrowsers = 0;
    const activeGroups = new Set();
    let inFlight = 0;

    return new Promise((resolve, reject) => {
        let settled = false;
        const kick = () => {
            if (settled) return;
            if (pending.length === 0 && inFlight === 0) {
                settled = true;
                resolve(results);
                return;
            }
            for (let i = 0; i < pending.length; ) {
                const { item, idx } = pending[i];
                const group = item.serialGroup || (item.parallel === false ? '__serial__' : null);
                const cost = Math.min(budget, Math.max(1, item.browsers || 1));
                if (group && activeGroups.has(group)) {
                    i++;
                    continue;
                }
                if (activeBrowsers + cost > budget) {
                    i++;
                    continue;
                }
                pending.splice(i, 1);
                activeBrowsers += cost;
                if (group) activeGroups.add(group);
                inFlight++;
                Promise.resolve(fn(item, idx)).then(
                    (res) => {
                        results[idx] = res;
                        activeBrowsers -= cost;
                        if (group) activeGroups.delete(group);
                        inFlight--;
                        kick();
                    },
                    (err) => {
                        if (!settled) {
                            settled = true;
                            reject(err);
                        }
                    }
                );
            }
        };
        kick();
    });
}

export async function runSuite(options) {
    const {
        adapterPath,
        build,
        out,
        mode,
        groups = null,
        concurrency = 8,
        bootSpans = true,
        basePort = 8910,
        strictAudio = true,
        allowNegative = false,
        cwd = DEFAULT_CWD,
    } = options;
    assert(mode === 'train' || mode === 'validate', 'mode must be train or validate');
    assert(!allowNegative || mode === 'validate', '--allow-negative is only valid in validate mode');
    const adapter = await import(pathToFileURL(path.resolve(adapterPath)).href);
    const allGroups = adapter.ALL_GROUPS || ['default'];
    const selectedGroups = new Set(groups && groups.length ? groups : allGroups);
    const platform = adapter.detectPlatform(build);

    let candidate = null;
    if (mode === 'validate') {
        candidate = JSON.parse(fs.readFileSync(build + '.json', 'utf8'));
        assert(
            candidate.kind === 'trap' || candidate.kind === 'bare',
            `validate mode requires a trap or bare candidate build, got ${candidate.kind}`
        );
        if (allowNegative) {
            assert(
                candidate.kind === 'trap' && Number.isInteger(candidate.negative) && candidate.negative > 0,
                `--allow-negative requires a trap build with positive negative index, got kind=${candidate.kind} negative=${candidate.negative}`
            );
        } else {
            assert.equal(candidate.negative, null, 'validate mode rejects negative test builds');
        }
        capture(build, '', 'suite-preflight');
    }
    fs.mkdirSync(out, { recursive: true });
    const cases = adapter.buildPlan(platform, mode, { build, root: cwd });
    const selected = cases.filter(c => selectedGroups.has(c.group));
    if (!selected.length) throw new Error(`No cases selected for groups: ${[...selectedGroups].join(',')}`);
    const plan = allowNegative ? selected : withTextureFallback(cases, selected);

    function isTransientInfraFailure(logPath, caseDir) {
        const text = fs.existsSync(logPath) ? fs.readFileSync(logPath, 'utf8') : '';
        if (/Runtime\.evaluate: no answer in \d+ ms|another stand runs \(headless Chromium|EADDRINUSE|Address already in use/i.test(text))
            return true;
        const verdictPath = path.join(caseDir, 'verdict.txt');
        if (fs.existsSync(verdictPath)) {
            const verdict = fs.readFileSync(verdictPath, 'utf8');
            if (/^FAIL lag:|^FAIL sums: only \d+ common ticks/m.test(verdict))
                return true;
        }
        return false;
    }

    const executeOne = async (item, portBase) => {
        const caseDir = path.join(out, item.id);
        const logPath = path.join(out, `${item.id}.log`);
        for (let attempt = 1; attempt <= 2; attempt++) {
            if (attempt > 1) {
                fs.rmSync(caseDir, { recursive: true, force: true });
                await sleep(1000);
                console.log(`[runner:${mode}] RETRY ${item.id} (transient browser/stand contention)`);
            } else {
                console.log(`[runner:${mode}] START ${item.id} (${item.group})`);
            }
            const args = typeof item.args === 'function'
                ? item.args({ build, caseDir, port: portBase, metaPort: portBase + 1 })
                : item.args;
            const fallback = !allowNegative && item.id === fallbackId ? randomUUID() : '';
            const env = { SIZE_PORT: String(portBase), ...(item.env || {}), WEBGL_CUT_NO_ETC2: fallback };
            const res = await runChild(item.command || 'node', args, env, logPath, cwd);
            const profiles = collectFiles(caseDir, '.profile');

            let check = { ok: res.exitCode === 0, reasons: [], traps: [], visual: null, audio: null };
            if (mode === 'validate') {
                check = verifyGenericCase(item, caseDir, candidate, { bootSpans, adapter });
                if (res.exitCode !== 0 && !item.allowNonZeroInValidate && check.ok) {
                    check.ok = false;
                    check.reasons.push(`Non-zero exit code ${res.exitCode}`);
                }
            } else if (res.exitCode !== 0) {
                if (profiles.length > 0 && item.allowNonZeroInTrain) {
                    check.ok = true;
                } else {
                    check.reasons.push(`Training case exited ${res.exitCode} (profiles=${profiles.length})`);
                }
            }
            if (fallback) {
                const files = mode === 'train' ? profiles.map(p => p + '.json') : collectFiles(caseDir, '.trap.json');
                const observed = files.some(file => fs.existsSync(file) && JSON.parse(fs.readFileSync(file)).noEtc2 === fallback);
                if (!observed || res.exitCode !== 0) {
                    check.ok = false;
                    check.reasons.push('gl-no-etc2 requires a successful WebGL2 draw without ETC2 using shared capture.mjs');
                }
            }
            if (!check.ok && check.traps.length === 0 && attempt === 1 && isTransientInfraFailure(logPath, caseDir)) {
                continue;
            }
            console.log(
                `[runner:${mode}] ${check.ok ? 'PASS' : 'FAIL'} ${item.id} (${(res.durationMs / 1000).toFixed(1)}s)` +
                (check.reasons.length ? ` -> ${check.reasons.join('; ')}` : '')
            );
            return {
                id: item.id,
                group: item.group,
                ok: check.ok,
                exitCode: res.exitCode,
                durationMs: res.durationMs,
                profiles,
                traps: check.traps,
                visual: check.visual,
                audio: check.audio,
                reasons: check.reasons,
            };
        }
    };

    const allResults = await runScheduled(plan, concurrency, (item, idx) => executeOne(item, basePort + idx * 2));
    const allProfiles = allResults.flatMap((r) => r.profiles);
    const allTraps = allResults.flatMap((r) => r.traps);
    const audioHits = allResults.filter((r) => r.audio && r.audio.nonSilent > 0).length;
    const failed = allResults.filter((r) => !r.ok);
    const audioChecked = plan.some((c) => c.checkAudio);
    const audioFailed = mode === 'validate' && strictAudio && audioChecked && audioHits === 0;
    if (audioFailed) {
        console.error('[runner:validate] FAIL: zero non-silent Web Audio samples observed across audio-checked cases');
    }

    const report = {
        adapter: path.resolve(adapterPath),
        platform,
        mode,
        build: path.resolve(build),
        wasm: candidate?.wasm ?? null,
        original: candidate?.original ?? null,
        framework: candidate?.framework ?? null,
        summary: {
            total: allResults.length,
            passed: allResults.length - failed.length,
            failed: failed.length,
            profiles: allProfiles.length,
            traps: allTraps.length,
            audioVerifiedCases: audioHits,
            audioFailed,
        },
        profiles: allProfiles,
        traps: allTraps,
        cases: allResults,
    };
    fs.writeFileSync(path.join(out, 'suite-report.json'), JSON.stringify(report, null, 2) + '\n');
    return report;
}

export function parseCli(argv) {
    const out = {
        groups: null,
        concurrency: 8,
        bootSpans: true,
        basePort: 8910,
        strictAudio: true,
        allowNegative: false,
        cwd: DEFAULT_CWD,
    };
    for (let i = 0; i < argv.length; i++) {
        const arg = argv[i];
        if (arg === '--adapter') out.adapterPath = argv[++i];
        else if (arg === '--build') out.build = argv[++i];
        else if (arg === '--out') out.out = argv[++i];
        else if (arg === '--mode') out.mode = argv[++i];
        else if (arg === '--cwd') out.cwd = path.resolve(argv[++i]);
        else if (arg === '--groups') {
            const raw = argv[++i];
            out.groups = raw === 'all' ? null : raw.split(',').filter(Boolean);
        } else if (arg === '--concurrency') out.concurrency = Number(argv[++i]);
        else if (arg === '--boot-spans') out.bootSpans = argv[++i] !== '0';
        else if (arg === '--base-port') out.basePort = Number(argv[++i]);
        else if (arg === '--strict-audio') out.strictAudio = argv[++i] !== '0';
        else if (arg === '--allow-negative') out.allowNegative = true;
        else throw new Error(`Unknown flag: ${arg}`);
    }
    if (!out.adapterPath || !out.build || !out.out || !out.mode)
        throw new Error('Usage: runner.mjs --adapter ADAPTER --build BUILD --out NEW_OUT --mode train|validate');
    return out;
}

if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
    const report = await runSuite(parseCli(process.argv.slice(2)));
    console.log(JSON.stringify(report.summary, null, 2));
    if (report.summary.failed > 0 || report.summary.audioFailed) process.exit(1);
}
