#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace Internal.Playtest;

// Opt-in semantic game action resolved from any active DI scope and invoked via playtest_act.
public interface IPlaytestCommand
{
    string Name { get; }
    string Description { get; }
    UniTask<object> Execute(IReadOnlyDictionary<string, object> args, CancellationToken ct);
}
#endif
