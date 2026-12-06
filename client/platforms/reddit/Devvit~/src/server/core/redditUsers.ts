import { reddit } from '@devvit/web/server';

// The id of a Reddit user in a body: t2_ and base 36.
export const userIdPattern = /^t2_[0-9a-z]{1,16}$/;

// A Reddit user as a game shows him: the id (t2_...), the name without u/, the snoovatar (undefined without one).
export type RedditUser = {
  userId: string;
  name: string;
  avatar: string | undefined;
};

// A Reddit user found by an id or a name: the name is undefined for a deleted account known by its id only.
export type NamedUser = { userId: string; name: string | undefined };

// The Reddit API of the users, behind a type for the tests (`devvitUsers` is the real one).
export type RedditUsers = {
  // The user of the request.
  current(userId: string): Promise<RedditUser>;
  // A user by a t2_ id or a name; undefined when Reddit knows no user of that name. An unknown t2_ id is a deleted
  // account: it is returned with no name.
  find(idOrName: string): Promise<NamedUser | undefined>;
};

export const devvitUsers: RedditUsers = {
  async current(userId) {
    const name = await reddit.getCurrentUsername();

    if (!name) throw new Error(`No name of the Reddit user ${userId}`);

    return { userId, name, avatar: await reddit.getSnoovatarUrl(name) };
  },

  async find(idOrName) {
    const isId = idOrName.startsWith('t2_');
    const user = isId ? await reddit.getUserById(idOrName as `t2_${string}`) : await reddit.getUserByUsername(idOrName);

    if (user) return { userId: user.id, name: user.username };

    return isId ? { userId: idOrName, name: undefined } : undefined;
  },
};
