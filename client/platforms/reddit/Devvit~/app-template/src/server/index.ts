// The server of the game: the platform routes of the kit, the routes of the game, the internal endpoints of devvit.json.
import { context, createServer, getServerPort, type TaskResponse } from '@devvit/web/server';
import type { TriggerResponse, UiResponse } from '@devvit/web/shared';
import { serve } from '@hono/node-server';
import { Hono } from 'hono';
import { devvitDeps, type DailyPostTexts, ensureDailyPost, gameDays, isoDate, platformRoutes } from '@noncasted/devvit-kit/server';

// Day 1 of the game; the texts of the post of the day are the game's.
const days = gameDays('2026-12-05');
const dailyTexts: DailyPostTexts = async () => {
  const now = devvitDeps.now();
  return { title: `My Game - Run of the Day #${days.number(now)} (${isoDate(now)})`, sticky: 'Reply here with your result.' };
};

const app = new Hono();
app.route('/api/platform', platformRoutes(devvitDeps));
// app.route('/api/daily', dailyRoutes(gameDeps)); the routes of the game

const internal = new Hono();

// The post of the day by hand: the first day, a playtest, a missed run of the scheduler. The post made before is opened.
internal.post('/menu/daily-post', async (c) => {
  const post = await ensureDailyPost(devvitDeps, dailyTexts);

  if (!post) return c.json<UiResponse>({ showToast: 'The post of the day is being made, try again in a minute' });

  return c.json<UiResponse>({ navigateTo: `https://reddit.com/r/${context.subredditName}/comments/${post.postId}` });
});

// The cron task `daily-post`: a failure is logged and answered ok (no storm of retries; a moderator makes it from the menu).
internal.post('/scheduler/daily-post', async (c) => {
  try {
    const post = await ensureDailyPost(devvitDeps, dailyTexts);
    console.log(`[Daily] ${post ? `${post.made ? 'made' : 'already'} ${post.postId}` : 'being made'}`);
  } catch (error) {
    console.error('[Daily] the post of the day failed', error);
  }

  return c.json<TaskResponse>({ status: 'ok' });
});

internal.post('/triggers/on-app-install', async (c) => {
  const post = await ensureDailyPost(devvitDeps, dailyTexts);
  return c.json<TriggerResponse>({ status: 'success', message: `post of the day: ${post?.postId ?? 'being made'}` });
});

app.route('/internal', internal);

serve({ fetch: app.fetch, createServer, port: getServerPort() });
