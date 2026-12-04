"""The page under test in fullscreen in Chrome of an Android phone: without it the address bar takes ~15% of the height
(a Redmi 12: canvas 1460x539 instead of 1453x638 at the same DPR) and the fps / GPU numbers come out optimistic.

A page enters fullscreen only from a user gesture: a CDP touch (Input.dispatchTouchEvent) is one, so a template that calls
requestFullscreen on the first tap goes fullscreen. The handler of a Unity template exists only after the loader ran,
so the tap is repeated until document.fullscreenElement is set.
"""
import json
import time
import urllib.parse

# The fact written into the summary of a run: fullscreen or not, the CSS viewport and the screen.
VIEWPORT_JS = ('JSON.stringify({fullscreen: !!document.fullscreenElement, api: !!document.fullscreenEnabled, '
               'inner: innerWidth + "x" + innerHeight, screen: screen.width + "x" + screen.height, dpr: devicePixelRatio})')


def same_url(a, b):
    def norm(url):
        parts = urllib.parse.urlsplit(url)
        return parts.scheme, parts.netloc, parts.path.rstrip('/') or '/', parts.query
    return norm(a) == norm(b)


def wait_page(adbctl, port, url, timeout):
    """The page of Chrome that shows the url (opened by an intent: a new tab or the current one)."""
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        found = [p for p in adbctl.pages(port) if same_url(p.get('url', ''), url) and 'webSocketDebuggerUrl' in p]
        if found:
            return found[0]
        time.sleep(0.5)
    adbctl.fail(f'no page of {url} in Chrome after {timeout:.0f} s (adbctl.py list)')


def value(adbctl, page, expression, timeout=10):
    result = adbctl.call(page, 'Runtime.evaluate', {'expression': expression, 'returnByValue': True}, timeout)
    if 'exceptionDetails' in result:
        adbctl.fail(f'exception in the page: {result["exceptionDetails"].get("text")}')
    return result['result'].get('value')


def tap(adbctl, page, x, y):
    """touchStart and touchEnd over one websocket: Chrome keeps the touch per connection ("Must send a TouchStart first")."""
    ws = adbctl.WebSocket(page['webSocketDebuggerUrl'].replace('localhost', '127.0.0.1'), 10)
    try:
        for id, (kind, points) in enumerate((('touchStart', [{'x': x, 'y': y}]), ('touchEnd', [])), 1):
            ws.send(json.dumps({'id': id, 'method': 'Input.dispatchTouchEvent',
                                'params': {'type': kind, 'touchPoints': points}}))
            while True:
                reply = json.loads(ws.receive())
                if reply.get('id') == id:
                    break
            if 'error' in reply:
                adbctl.fail(f'{kind}: CDP error {reply["error"]}')
    finally:
        ws.sock.close()


def enter(adbctl, page, timeout, x=60, y=60):
    """Taps (x, y) every 2 s until the page is fullscreen; the viewport fact as a dict. Not fullscreen in the timeout: exit 1
    (a page without a fullscreen handler on tap: --no-fullscreen)."""
    deadline = time.monotonic() + timeout
    while value(adbctl, page, 'document.readyState') != 'complete':
        if time.monotonic() > deadline:
            adbctl.fail(f'{page["url"]} not loaded in {timeout:.0f} s')
        time.sleep(0.5)
    while True:
        fact = json.loads(value(adbctl, page, VIEWPORT_JS))
        if fact['fullscreen']:
            return fact
        if time.monotonic() > deadline:
            adbctl.fail(f'{page["url"]} not fullscreen after taps at ({x}, {y}) for {timeout:.0f} s: {fact} (a page '
                        f'that does not go fullscreen on a tap: --no-fullscreen)')
        tap(adbctl, page, x, y)
        time.sleep(2)
