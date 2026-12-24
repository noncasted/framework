import subprocess
import unittest
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from post_strip import ENTRY, retry_scene, tune_heap_growth


class PostStripTests(unittest.TestCase):
    def test_growth_targets_one_known_emscripten_expression(self):
        src = b"var overGrownHeapSize=oldSize*(1+.2/cutDown);"
        self.assertEqual(tune_heap_growth(src, 18), b"var overGrownHeapSize=oldSize*(1+.18/cutDown);")
        for changed in (b"", src + src):
            with self.assertRaises(ValueError):
                tune_heap_growth(changed, 18)

    def test_only_stalled_scene_retries_once_and_respects_cancellation(self):
        queue = ENTRY + b"return fetch(url,init).then(check).finally(WebContentFetchFree)}"
        subprocess.run(["node", "-e", retry_scene(queue, ["First", "Second", "Third"]).decode() + """
            const assert = require("node:assert/strict");
            const scene = "/StreamingAssets/Content/First.scenes." + "a".repeat(32) + ".bundle.gz";
            const controller = new AbortController();
            const run = url => WebContentFetchQueued(url, {signal: controller.signal}, x => x);
            const WebContentFetchFree = () => {};
            let calls = 0, mode = "normal";
            const setTimeout = (cb, ms) => {
                assert.equal(ms, 10000);
                return global.setTimeout(cb, 1);
            };
            async function fetch(url, init) {
                ++calls;
                if (mode === "normal") return 7;
                if (mode === "broken" || calls > 1) throw Error("offline");
                return new Promise((resolve, reject) => {
                    init.signal.addEventListener("abort", () => reject(Error("cancelled")));
                });
            }
            (async () => {
                assert.equal(await run(scene), 7);
                assert.equal(await run("/Music"), 7);
                assert.equal(calls, 2);
                calls = 0;
                mode = "broken";
                await assert.rejects(run(scene), /offline/);
                assert.equal(calls, 1);
                calls = 0;
                mode = "stall";
                await assert.rejects(run(scene), /offline/);
                assert.equal(calls, 2);
                calls = 0;
                await assert.rejects(run(scene.replace("First.", "Second.")), /offline/);
                assert.equal(calls, 2);
                calls = 0;
                await assert.rejects(run(scene.replace("First.", "Third.")), /offline/);
                assert.equal(calls, 2);
                calls = 0;
                const request = run(scene);
                controller.abort();
                await assert.rejects(request, /cancelled/);
                assert.equal(calls, 1);
            })();
        """], check=True)
