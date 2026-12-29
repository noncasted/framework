using System;
using System.Runtime.InteropServices;
using System.Threading;
using Cysharp.Threading.Tasks;
using Global.UI;
using Internal;

namespace Global.Web;

// The loading screen from index.html: it is visible from the page opening while Unity is still downloading,
// and is hidden only by a call from the game.
public class WebLoadingScreen : ILoadingScreen
{
    // The page shows it in a fade of its own: a page that never reports it shown (a template without the
    // loading screen script, a script error) failed the transition after the timeout instead of hanging it.
    private static readonly TimeSpan ShowTimeout = TimeSpan.FromSeconds(10);

    public async UniTask Show()
    {
        WebLoadingScreenShow();

        await WaitForShow(WebLoadingScreenIsShown, ShowTimeout);
    }

    public void ShowInstantly()
    {
        WebLoadingScreenShowInstantly();
    }

    public void Hide()
    {
        WebLoadingScreenHide();
    }

    public UniTask WaitHidden(IReadOnlyLifetime lifetime)
    {
        return UniTask.WaitUntil(() => WebLoadingScreenIsHidden() == true, cancellationToken: lifetime.Token);
    }

    internal static async UniTask WaitForShow(Func<bool> isShown, TimeSpan timeout)
    {
        using var wait = new CancellationTokenSource();
        await UniTask.WaitUntil(isShown, cancellationToken: wait.Token)
                     .Timeout(timeout, DelayType.Realtime, taskCancellationTokenSource: wait);
    }

    // The functions of the .jslib exist only in a WebGL player: an IL2CPP standalone build fails to link them.
#if UNITY_WEBGL && !UNITY_EDITOR
    [DllImport("__Internal")]
    private static extern void WebLoadingScreenShow();

    [DllImport("__Internal")]
    private static extern void WebLoadingScreenShowInstantly();

    [DllImport("__Internal")]
    private static extern void WebLoadingScreenHide();

    [DllImport("__Internal")]
    private static extern bool WebLoadingScreenIsShown();

    [DllImport("__Internal")]
    private static extern bool WebLoadingScreenIsHidden();
#else
    private static void WebLoadingScreenShow() =>
        throw Internal.JsLibStub.Missing();

    private static void WebLoadingScreenShowInstantly() =>
        throw Internal.JsLibStub.Missing();

    private static void WebLoadingScreenHide() =>
        throw Internal.JsLibStub.Missing();

    private static bool WebLoadingScreenIsShown() =>
        throw Internal.JsLibStub.Missing();

    private static bool WebLoadingScreenIsHidden() =>
        throw Internal.JsLibStub.Missing();
#endif
}
