import { HttpError } from '../core/httpError';
import type { Journeys } from '../core/journeys';
import type { PlatformDeps } from '../core/platformDeps';
import type { RedditUser, RedditUsers } from '../core/redditUsers';
import type { Social } from '../core/social';
import { MemoryStore } from './memoryStore';

// PlatformDeps of a test: a store in memory, a user (`t2_alice` until `signIn` / `signOut`) and a clock the test moves by
// hand; every `t2_<name>` is the Reddit user `<name>` with a snoovatar (`users.find` knows every name but `nobody`), the subreddit `kit_test`. The Journeys and the Reddit social actions are
// recorded as lines of text (`journeyLog`, `redditLog`), the flairs as the last text of every name; the journeys are `j1`,
// `j2`, ..., the posts `t3_p1`, ..., the comments `t1_c1`, .... A game extends it with its own deps.
export class TestDeps implements PlatformDeps {
  readonly store = new MemoryStore();
  readonly journeyLog: string[] = [];
  readonly redditLog: string[] = [];
  readonly flairs = new Map<string, string>();
  flairRefused = false;
  subscribeRefused = false;
  post: string | undefined = 't3_post';
  private user: string | undefined = 't2_alice';
  private time = 1_763_000_000;
  private journeysStarted = 0;
  private comments = 0;
  private posts = 0;

  readonly journeys: Journeys = {
    appReady: async () => {
      this.journeyLog.push('app-ready');
    },
    start: async () => {
      this.journeysStarted++;
      const journeyId = `j${this.journeysStarted}`;
      this.journeyLog.push(`start ${journeyId}`);
      return journeyId;
    },
    progress: async (journeyId, progress, action, actionDetails) => {
      this.journeyLog.push(`progress ${journeyId} ${progress} ${action} ${actionDetails}`);
    },
    interaction: async (journeyId, action, actionDetails) => {
      this.journeyLog.push(`interaction ${journeyId} ${action} ${actionDetails}`);
    },
    end: async (journeyId, complete, game) => {
      const score = game ? ` ${game.win ? 'win' : 'loss'} ${game.score}` : '';
      this.journeyLog.push(`end ${journeyId} ${complete ? 'complete' : 'abandoned'}${score}`);
    },
  };

  readonly social: Social = {
    postId: () => this.post,
    setFlair: async (username, text, style) => {
      if (this.flairRefused) return false;

      this.flairs.set(username, text);
      this.redditLog.push(`flair ${username} ${text} (${style.backgroundColor} ${style.textColor})`);
      return true;
    },
    createPost: async (title) => {
      this.posts++;
      this.redditLog.push(`post t3_p${this.posts} ${title}`);
      return `t3_p${this.posts}`;
    },
    createSticky: async (postId, text) => this.comment(`sticky ${postId} ${text}`),
    commentAsUser: async (parentId, text) => this.comment(`comment ${this.userId()} ${parentId} ${text}`),
    subscribe: async () => {
      if (this.subscribeRefused) throw new Error('refused by the test');

      this.redditLog.push(`subscribe ${this.userId()}`);
    },
    removeFlair: async (username) => {
      this.flairs.delete(username);
      this.redditLog.push(`unflair ${username}`);
    },
    subredditName: () => 'kit_test',
  };

  readonly users: RedditUsers = {
    current: async (userId) => this.redditUser(userId),
    find: async (idOrName) => {
      if (idOrName.startsWith('t2_')) return { userId: idOrName, name: idOrName.slice('t2_'.length) };

      return idOrName === 'nobody' ? undefined : { userId: `t2_${idOrName}`, name: idOrName };
    },
  };

  signIn(user: string): void {
    this.user = user;
  }

  signOut(): void {
    this.user = undefined;
  }

  // Moves the clock by seconds; `setTime` puts it at a moment (an ISO time).
  advance(seconds: number): void {
    this.time += seconds;
  }

  setTime(iso: string): void {
    this.time = Date.parse(iso) / 1000;
  }

  maybeUserId(): string | undefined {
    return this.user;
  }

  userId(): string {
    if (!this.user) throw new HttpError(401, 'no logged in Reddit user');

    return this.user;
  }

  now(): number {
    return this.time;
  }

  private comment(line: string): string {
    this.comments++;
    this.redditLog.push(line);
    return `t1_c${this.comments}`;
  }

  private redditUser(userId: string): RedditUser {
    const name = userId.slice('t2_'.length);
    return { userId, name, avatar: `https://snoo.test/${name}.png` };
  }
}
