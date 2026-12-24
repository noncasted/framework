# Not released yet

Steps for the games from the commits after the last tag, the format is in [README](README.md). A new step is added at the end in the same
commit as the change. At a release the steps move to `<version>.md`, only this header stays here.

## Lightbox comparisons

Games with local Lightbox scripts or instructions: search with `git grep -nE 'lightbox-(show|pick)' -- . ':!tools/framework'`.
For several unrelated viewer entries add `--history` to `lightbox-show`. For alternatives use one `lightbox-pick`
and wait for its JSON. For personal desktop rules and hooks run `tools/framework/tools/scripts/lightbox/install.sh --agents`
once per machine and review the Codex Stop hook in `/hooks`.
