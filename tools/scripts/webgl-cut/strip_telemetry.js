// The indexed WASM stores its original function index immediately before the trap.
// A page may keep running after an exception. Attribute only the first matching
// failure, never a later unrelated error to the last value of that global.
window.webglStrip = {
    marker: null,
    reported: false,
    bootFrame: null,
    // Unity can reject createUnityInstance with the same stack that window.error
    // just reported, this time in the message. Match only the indexed trap frame.
    duplicateBoot: function (entry) {
        if (!/unreachable/i.test(entry.message))
            return false;

        const frame = /wasm-function\[\d+\](?::0x[0-9a-f]+)?/i.exec(entry.stack || entry.message);
        if (!frame)
            return false;

        if (entry.category.startsWith("WasmStrip."))
            this.bootFrame = frame[0];
        else if (entry.category === "BootCrash" && this.bootFrame === frame[0])
            return true;
        return false;
    },
    classify: function (message, fallback) {
        if (this.reported || !this.marker || !/unreachable/i.test(message))
            return fallback;

        const index = this.marker.value;
        if (!Number.isInteger(index) || index <= 0)
            return fallback;

        this.reported = true;
        return "WasmStrip.Build_BUILD_HASH.Function_" + index;
    }
};
