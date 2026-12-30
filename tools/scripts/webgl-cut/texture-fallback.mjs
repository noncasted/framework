// Repeat a normal boot with the same game assertions, even for a reduced bare suite.
// Adapters can supply a stronger case that also checks for actual texture decompression.
export const fallbackId = 'gl-no-etc2';

export function withTextureFallback(cases, selected) {
    const explicit = cases.filter(item => item.id === fallbackId);
    if (explicit.length > 1) throw Error('Duplicate gl-no-etc2 case');
    if (explicit.length) return selected.includes(explicit[0]) ? selected : [...selected, explicit[0]];
    const boot = cases.find(item => item.group === 'boot' && !item.faultKind);
    if (!boot) throw Error('WebGL Cut needs a boot case or an explicit gl-no-etc2 case');
    return [...selected, { ...boot, id: fallbackId }];
}

// Injected in a fresh browser document before the loader, never into shipped files.
function hideEtc2() {
    const proto = WebGL2RenderingContext.prototype;
    const get = proto.getExtension;
    const list = proto.getSupportedExtensions;
    const etc2 = name => /^WEBGL_compressed_texture_etc$/i.test(name);
    proto.getExtension = function (name) {
        return etc2(name) ? null : get.call(this, name);
    };
    proto.getSupportedExtensions = function () {
        return list.call(this)?.filter(name => !etc2(name)) ?? null;
    };
    // Prove the mask was in effect on a rendering context, including on native non-ETC hardware.
    for (const method of ['drawArrays', 'drawElements', 'drawArraysInstanced', 'drawElementsInstanced', 'drawRangeElements']) {
        const draw = proto[method];
        proto[method] = function observedDraw(...args) {
            const result = draw.apply(this, args);
            if (proto[method] === observedDraw) proto[method] = draw;
            if (window.__cutDrewWithoutEtc2) return result;
            const extensions = this.getSupportedExtensions();
            if (extensions && !extensions.some(etc2) && this.getExtension('WEBGL_compressed_texture_etc') === null)
                window.__cutDrewWithoutEtc2 = true;
            return result;
        };
    }
}

export const fallbackSource = `(${hideEtc2.toString()})();`;
