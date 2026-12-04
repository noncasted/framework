// The adaptive scale on the page of a portal (PortalRenderPixelRatio.cs): the engine reads Module.devicePixelRatio every frame,
// so the render pixel ratio is the ratio of the browser times the scale, never under minRatio (nor above the ratio of the
// browser), taken again when the page changes its ratio (zoom, another screen). ?dpr= in the address of the frame (a measure,
// as in render-resolution.js) turns the scale off and sets the ratio itself: native - the ratio of the browser, a number - that
// ratio, never above the one of the browser.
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

        var requested = new URLSearchParams(window.location.search).get("dpr");

        if (requested !== null && requested !== "native" && !(Number(requested) > 0))
            throw new Error("[PortalRenderResolution] ?dpr must be native or a positive number, got " + requested);

        state.scale = scale;
        state.minRatio = minRatio;

        function apply() {
            var device = window.devicePixelRatio || 1;

            if (requested === "native")
                Module.devicePixelRatio = device;
            else if (requested !== null)
                Module.devicePixelRatio = Math.min(device, Number(requested));
            else
                Module.devicePixelRatio = Math.max(Math.min(state.minRatio, device), device * state.scale);
        }

        if (state.listening === false) {
            state.listening = true;
            window.addEventListener("resize", apply);
        }

        apply();
    }
});
