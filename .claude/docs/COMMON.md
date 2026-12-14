# Common

Reactive primitives of both sides: lifetimes, event sources, lifetimed values and viewable properties, viewable lists and
dictionaries, ModifiableList (assembly `Framework.Common`, namespace `Internal`, `net10.0` and C# 14, no Unity); `Tests~/`
holds its xunit tests.

`Framework.Common` is referenced directly by everything that uses a lifetime: every asmdef that
references `Internal` (asmdef references are not transitive) and every backend csproj (no transitive project
references). The waits are platform extensions: `ReactiveUniTaskExtensions` in the core (UniTask),
`ReactiveTaskExtensions` in backend `Common` (Task). A listener of a lifetime or a handler of an event source that
throws does not stop the others: the exceptions go to `ReactiveExceptions.Handler` after the pass (the client
logs them as `Exception` of the category `Internal.ReactiveExceptions` in `ReactiveLogging`; the backend has no handler and gets the rethrow). Handlers may advise and dispose during a pass: a subscription added
during a pass is first called by the next pass, a subscription whose lifetime ends during a pass is skipped for the rest of
it (its handler never runs after its lifetime). The editor
feeds the Lifetime Graph through `LifetimeTracker` (compiled only under `UNITY_EDITOR`). Both Unity (`7000.0.0b1+`) and
the dotnet build compile the sources on `net10.0` with C# 14 (including file-scoped namespaces and `extension(...)` blocks
for multi-method extension groups).
