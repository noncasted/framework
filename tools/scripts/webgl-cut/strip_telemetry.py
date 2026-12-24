"""Install indexed trap reporting and portal boot reporting for framework telemetry templates."""

import json
import re
from pathlib import Path

from harden import guard_storage


def strip_telemetry(html, framework, wasm):
    # Bound to this Unity/telemetry glue. Refuse an unrecognised layout, including double injection.
    receive = b"wasmExports=instance.exports;"
    crash = b'var errorCategory=category||"BrowserCrash";'
    boot = "category: category || 'BootCrash'"
    dedup = "if (seen[entry.message])"
    start = "<script data-telemetry-crash>"
    if (not re.fullmatch(r"[a-f0-9]{32}", wasm) or "window.webglStrip" in html
            or html.count(start) != 1 or html.count(boot) != 1 or html.count(dedup) != 1
            or framework.count(receive) != 1 or framework.count(crash) != 1):
        raise ValueError("Unexpected indexed player or telemetry layout")

    helper = Path(__file__).with_name("strip_telemetry.js").read_text().replace("BUILD_HASH", wasm)
    html = html.replace(start, start + "\n" + helper)
    html = html.replace(boot, "category: window.webglStrip.classify(messageText, category || 'BootCrash')")
    html = html.replace(dedup, "if (seen[entry.message] || window.webglStrip.duplicateBoot(entry))")
    fallback = b'if(!window.webglStrip){\n' + helper.encode() + b'\n}'
    framework = framework.replace(receive, receive + fallback + b'window.webglStrip.marker=wasmExports["__cold_id"];')
    framework = framework.replace(crash, b'var errorCategory=window.webglStrip.classify(messageText,category||"BrowserCrash");')
    return html, framework


def portal_loader(html, loader, template=None):
    # CrazyGames may supply its own HTML. Include the same reporters in the Unity
    # loader, without depending on template elements or installing listeners twice.
    def script(tag):
        body, = re.findall(r"<script " + tag + r">(.*?)</script>", html, re.S)
        return body

    url, = re.findall(r'<meta name="telemetry-url" content="(https://[^"]+)">', html)
    stage, = re.findall(r'(const bootTags = .*?)const loadingCover = ', html, re.S)
    meta = """document.querySelector('meta[name="telemetry-url"]')"""
    signature = "function createUnityInstance("
    banner = "function d(e,t){"
    failed = "console.error(t)"
    if (stage.count(meta) != 1 or not loader.startswith(signature) or loader.count(signature) != 1
            or loader.count(banner) != 1 or loader.count(failed) != 1):
        raise ValueError("Unexpected portal loader layout")
    if "function reportLoadFailure(" not in stage:
        # Cached Unity exports predate the compatibility hints. The portal uses only the loader.
        if template is None:
            raise ValueError("Cached export needs --template with reportLoadFailure")
        handler, = re.findall(r"(function reportLoadFailure\(.*?\n    \})\s*const loadingCover =", template.read_text(), re.S)
        stage += "\n    " + handler + "\n"
    stage = stage.replace(meta, "({content:" + json.dumps(url) + "})")
    unity = guard_storage(loader.replace(signature, "function startPlayer("))[0]
    unity = unity.replace(banner, banner + 'if(t==="error")window.telemetryCrash?.report(e,"","BootCrash");')
    unity = unity.replace(failed, '(window.telemetryCrash?.report(t,"","BootCrash"),console.error(t))')
    return f"""function createUnityInstance(canvas, config, ...rest) {{
    {unity}
    if (window.webglStrip)
        return startPlayer.apply(this, arguments);
    {script("data-telemetry-crash")}
    {script("data-startup-trace")}
    {stage}
    function failure(error) {{
        const advice = reportLoadFailure(error);
        if (advice && document.body) {{
            const notice = document.createElement("div");
            notice.setAttribute("role", "alert");
            notice.style.cssText = "position:fixed;inset:0;z-index:2147483647;display:grid;place-items:center;overflow:auto;padding:6%;background:#101022;color:#faf8ed;font:20px/1.5 system-ui;text-align:center";
            notice.textContent = advice;
            document.body.appendChild(notice);
        }}
        throw error;
    }}
    try {{
        return startPlayer.apply(this, arguments).then(instance => {{
            pageStage = "ready";
            return instance;
        }}, failure);
    }} catch (error) {{
        return failure(error);
    }}
}}
"""
