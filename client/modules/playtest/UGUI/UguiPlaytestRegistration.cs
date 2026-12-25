#if UNITY_EDITOR || DEVELOPMENT_BUILD
using UnityEngine;

namespace Internal.Playtest.UGUI;

internal static class UguiPlaytestRegistration
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Register()
    {
        PlaytestUiAdapters.Register(new UguiPlaytestAdapter());
    }
}
#endif
