import { context, reddit } from '@devvit/web/server';

// The look of a user flair: its background and a dark or light text (the colours of the game).
export type FlairStyle = {
  backgroundColor: string;
  textColor: 'dark' | 'light';
};

// The Reddit side of the social features, behind a type for the tests (`devvitSocial` is the real one): the user flair,
// the posts of the app, the stickied comment of a post, the comment of the user, the subscription.
export type Social = {
  // The post of the request; undefined outside of a post (a menu of the subreddit, the scheduler).
  postId(): string | undefined;
  // False when Reddit refused (no flair rights of the app, flair off in the subreddit): the caller tries again later.
  setFlair(username: string, text: string, style: FlairStyle): Promise<boolean>;
  // A post of the game by the app (the entry `default` of devvit.json). Its id (t3_).
  createPost(title: string): Promise<string>;
  // A comment of the app on the post, distinguished and stickied: the parent of the score comments. Its id (t1_).
  createSticky(postId: string, text: string): Promise<string>;
  // A reply of the user (runAs USER) to the comment `parentId`. Its id (t1_).
  commentAsUser(parentId: string, text: string): Promise<string>;
  subscribe(): Promise<void>;
  // Takes the flair of the user off. Throws when Reddit refuses (no flair, flair off): the caller decides if it matters.
  removeFlair(username: string): Promise<void>;
  // The subreddit of the request (the link to a post of a menu answer); throws outside of a subreddit.
  subredditName(): string;
};

function currentSubreddit(): string {
  const name = context.subredditName;

  if (!name) throw new Error('No subreddit in the context');

  return name;
}

function asT3(id: string): `t3_${string}` {
  if (!id.startsWith('t3_')) throw new Error(`Not a post id: ${id}`);

  return id as `t3_${string}`;
}

function asT1(id: string): `t1_${string}` {
  if (!id.startsWith('t1_')) throw new Error(`Not a comment id: ${id}`);

  return id as `t1_${string}`;
}

export const devvitSocial: Social = {
  postId: () => context.postId,

  async setFlair(username, text, style) {
    try {
      await reddit.setUserFlair({ subredditName: currentSubreddit(), username, text, ...style });
      return true;
    } catch (error) {
      console.error(`[Flair] ${username}: refused`, error);
      return false;
    }
  },

  async createPost(title) {
    return (await reddit.submitCustomPost({ title, entry: 'default' })).id;
  },

  async createSticky(postId, text) {
    const comment = await reddit.submitComment({ id: asT3(postId), text, runAs: 'APP' });
    await comment.distinguish(true);
    return comment.id;
  },

  async commentAsUser(parentId, text) {
    const comment = await reddit.submitComment({ id: asT1(parentId), text, runAs: 'USER' });
    return comment.id;
  },

  subscribe: () => reddit.subscribeToCurrentSubreddit(),

  removeFlair: (username) => reddit.removeUserFlair(currentSubreddit(), username),

  subredditName: currentSubreddit,
};
