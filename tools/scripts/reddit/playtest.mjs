// A part of reddit-check.mjs and drive.mjs, not a command of its own.
import fs from 'node:fs';
import path from 'node:path';

// A wrong command line: the tools print it with their usage and exit with 2.
export class UsageError extends Error {}

// The playtest url of a Devvit app: its devvit.json names the app and the subreddit of its playtests (dev.subreddit).
export function playtestUrl(appDir) {
    const file = path.join(appDir, 'devvit.json');
    if (!fs.existsSync(file))
        throw new UsageError(`--app ${appDir}: no devvit.json`);
    const config = JSON.parse(fs.readFileSync(file, 'utf8'));
    if (!config.name || !config.dev?.subreddit)
        throw new UsageError(`${file}: no name or dev.subreddit`);
    return `https://www.reddit.com/r/${config.dev.subreddit}/?playtest=${config.name}`;
}
