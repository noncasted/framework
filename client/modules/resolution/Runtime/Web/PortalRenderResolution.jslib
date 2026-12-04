// The adaptive scale on the page of a portal (PortalRenderPixelRatio.cs): the engine reads Module.devicePixelRatio every frame,
// so the render pixel ratio is the ratio of the browser times the scale, never under minRatio (nor above the ratio of the
// browser), taken again when the page changes its ratio (zoom, another screen). ?dpr= in the address of the frame (a measure,
// as in render-resolution.js) turns the scale off: the engine keeps the ratio of the browser.
mergeInto(LibraryManager.library, {
    $portalRenderResolution: {
        scale: 1,
        minRatio: 0,
        listening: false
    },

    PortalRenderResolutionScale__deps: ['$portalRenderResolution'],
    PortalRenderResolutionScale: function (scale, minRatio) {
        var state = portalRenderResolution;

        if (!(scale > 0 && scale <= 1))
            throw new Error("[PortalRenderResolution] the scale must be in (0, 1], got " + scale);

        if (new URLSearchParams(window.location.search).get("dpr") !== null)
            return;

        state.scale = scale;
        state.minRatio = minRatio;

        function apply() {
            var device = window.devicePixelRatio || 1;
            Module.devicePixelRatio = Math.max(Math.min(state.minRatio, device), device * state.scale);
        }

        if (state.listening === false) {
            state.listening = true;
            window.addEventListener("resize", apply);
        }

        apply();
    }
});
