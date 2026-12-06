// The server side of the kit: `@noncasted/devvit-kit/server`. A game mounts `platformRoutes(devvitDeps)` at /api/platform
// and builds its own routes over the core and the daily kit.
export { limitBody, emptyBodyLimit } from './core/bodyLimit';
export { unixNow, utcDay } from './core/clock';
export { devvitDeps } from './core/devvitDeps';
export { dayNumber, gameDays, isoDate, nextDayAt, secondsPerDay, type GameDays } from './core/gameDay';
export { hash32 } from './core/hash32';
export { badRequest, errorResponse, HttpError } from './core/httpError';
export { devvitJourneys, lastJourney, lastJourneyKey, rememberJourney, type Journeys } from './core/journeys';
export * from './core/json';
export type { PlatformDeps } from './core/platformDeps';
export { profileKey, readProfiles, saveProfile, touchOwnProfile, type Profile } from './core/profiles';
export { devvitUsers, userIdPattern, type NamedUser, type RedditUser, type RedditUsers } from './core/redditUsers';
export { redisStore } from './core/redisStore';
export { requestUserId } from './core/requestUser';
export { devvitSocial, type FlairStyle, type Social } from './core/social';
export type { HashFields, HashWrite, ScoredMember, Store } from './core/store';
export { maxTries, transactIfChanged, transactRetry } from './core/transactRetry';
export { boardSummary, dailyBoardDays, dailyBoardKey, standing, submitBest, top, type DailyEntry, type DailyStanding } from './daily/dailyBoard';
export { dailyPostKey, ensureDailyPost, type DailyPostTexts } from './daily/dailyPost';
export { flairKey, refreshFlair } from './daily/flair';
export { ensureSticky, stickyKey } from './daily/sticky';
export { loadStreak, parseStreak, recordStreakDay, streakKey, type Streak } from './daily/streak';
export { platformRoutes } from './platform/platformRoutes';
export { saveKey, savesLimitBytes } from './platform/savesRoutes';
export { socialKey } from './platform/socialRoutes';
