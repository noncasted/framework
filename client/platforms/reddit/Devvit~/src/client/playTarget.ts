// Where the PLAY of the poster in the post runs the game. On a phone (the Reddit app or a mobile browser) the expanded view
// is the whole screen: PLAY opens it. On a computer the expanded view is a small modal whose frame Reddit picks ("Mobile"
// by default in its size menu): the game runs in the post itself.

export type PlayTarget = 'post' | 'expanded';

export type PlayDevice = {
  // `context.client` of Devvit: set in the Android and iOS apps, undefined on the web.
  nativeClient: boolean;
  userAgent: string;
  maxTouchPoints: number;
};

export function playTarget(device: PlayDevice): PlayTarget {
  if (device.nativeClient) return 'expanded';
  if (/Android|iPhone|iPad|iPod|Mobile/i.test(device.userAgent)) return 'expanded';
  // iPadOS Safari reports a Mac; a Mac has no touch points.
  if (/Macintosh/.test(device.userAgent) && device.maxTouchPoints > 1) return 'expanded';
  return 'post';
}
