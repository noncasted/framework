import { reddit } from '@devvit/web/server';

// The id of a Reddit user in a body: t2_ and base 36.
export const userIdPattern = /^t2_[0-9a-z]{1,16}$/;

// A Reddit user as a game shows him: the id (t2_...), the name without u/, the snoovatar (undefined without one).
export type RedditUser = {
  userId: string;
  name: string;
  avatar: string | undefined;
};

// The Reddit API of the users, behind a type for the tests (`devvitUsers` is the real one).
export type RedditUsers = {
  // The user of the request.
  current(userId: string): Promise<RedditUser>;
};

export const devvitUsers: RedditUsers = {
  async current(userId) {
    const name = await reddit.getCurrentUsername();

    if (!name) throw new Error(`No name of the Reddit user ${userId}`);

    return { userId, name, avatar: await reddit.getSnoovatarUrl(name) };
  },
};
