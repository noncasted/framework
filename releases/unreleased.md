# Not released yet

Steps for the games from the commits after the last tag, the format is in [README](README.md). A new step is added at the end in the same
commit as the change. At a release the steps move to `<version>.md`, only this header stays here.

### Finish registrations before the container factory runs

This affects clients with hand-written factories that modify their own builder during construction.
Find them with `git grep -nE 'GeneratedScopes\.Register(Variant)?\(' -- 'client/Assets/*.cs'`.
Move writes to the installer before `ScopeContainer.Create`. Constructing another container inside a factory
requires a separate builder. The running factory borrows the registration buffers and rejects changes to them.
Ordinary installers and generated factories need no edits.
