# Not released yet

Steps for the games from the commits after the last tag, the format is in [README](README.md). A new step is added at the end in the same
commit as the change. At a release the steps move to `<version>.md`, only this header stays here.

## WebGL Cut checks software texture decoding

Who: games using WebGL Cut.

Search: `git grep -nE 'buildPlan|capture.mjs|gl-no-etc2' -- tools/scripts`

Do: use the framework's `tools/framework/tools/scripts/webgl-cut/capture.mjs` for browser probes.
Inject `capture(...).source` before the loader and call `save` after rendering. Keep a normal `boot`
case or supply a `gl-no-etc2` case in both training and validation. Include it in project checks
that enumerate cases. The runner adds it automatically if missing, including in reduced suites.
For ETC2 assets, check for actual decompression and gameplay in the explicit case. Failed training
stops the pipeline before profile merge. Rebuild and verify the case passes on indexed and bare players.
