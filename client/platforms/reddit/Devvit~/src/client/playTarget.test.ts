import { describe, expect, it } from 'vitest';
import { playTarget } from './playTarget';

const chrome = 'Mozilla/5.0 (X11; Linux x86_64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36';
const mac = 'Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Safari/605.1.15';
const android = 'Mozilla/5.0 (Linux; Android 14; Pixel 8) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Mobile Safari/537.36';
const iphone = 'Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Mobile/15E148';

describe('the target of PLAY', () => {
  it('runs the game in the post on a computer', () => {
    expect(playTarget({ nativeClient: false, userAgent: chrome, maxTouchPoints: 0 })).toBe('post');
    expect(playTarget({ nativeClient: false, userAgent: mac, maxTouchPoints: 0 })).toBe('post');
  });

  it('opens the expanded view in the apps of Reddit, on phones and on an iPad', () => {
    expect(playTarget({ nativeClient: true, userAgent: chrome, maxTouchPoints: 0 })).toBe('expanded');
    expect(playTarget({ nativeClient: false, userAgent: android, maxTouchPoints: 5 })).toBe('expanded');
    expect(playTarget({ nativeClient: false, userAgent: iphone, maxTouchPoints: 5 })).toBe('expanded');
    expect(playTarget({ nativeClient: false, userAgent: mac, maxTouchPoints: 5 })).toBe('expanded');
  });
});
