using System;
#if UNITY_WEBGL && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif

namespace Global.Publisher
{
    public interface IPageReload
    {
        // Reloads the page of the game (the frame of a portal): the game starts again.
        void Reload();
    }

    // Reloads the current page or iframe in a WebGL player.
    public class PageReload : IPageReload
    {
        public void Reload()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            PageReloadNow();
#else
            throw new PlatformNotSupportedException("[PageReload] Page reload requires a WebGL player");
#endif
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")]
        private static extern void PageReloadNow();
#endif
    }
}
