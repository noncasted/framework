// The device side of the resolution module for the C# (WebRenderPixelRatio.cs, PortalRenderPixelRatio.cs).
mergeInto(LibraryManager.library, {
    // iOS or iPadOS: iPadOS reports itself as a Mac and is told apart by its touch points (as render-resolution.js does).
    RenderResolutionIsIos: function () {
        var ua = navigator.userAgent;
        return /iPhone|iPad|iPod/i.test(ua) || (/Macintosh/.test(ua) && navigator.maxTouchPoints > 1);
    }
});
