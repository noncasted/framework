import { telemetry } from '@devvit/analytics/server/reddit';
import type { Store } from './store';

// Devvit Journeys (the analytics of Reddit), sent by the server from checked results, not by the client: App.Ready, the
// start of a run, its progress, its end with the score, the interactions after it (comment, subscribe). Events are recorded
// only for an allowlisted app; the receipt tells what happened. A failure of the telemetry never fails a route: the real
// port logs it and goes on.
export type Journeys = {
  appReady(): Promise<void>;
  // The id of the new journey; '' when the platform started none.
  start(): Promise<string>;
  progress(journeyId: string, progress: number, action: string, actionDetails: string): Promise<void>;
  // An interaction after a run (comment, subscribe), in the journey of that run.
  interaction(journeyId: string, action: string, actionDetails: string): Promise<void>;
  end(journeyId: string, complete: boolean, game?: { win: boolean; score: number }): Promise<void>;
};

// The journey of the last run of a player (hash `journey:{userId}`, `journeyId`): the interactions after the run (the
// subscribe of /api/platform/subscribe, the comment of a game) go into it. The game remembers it when it starts a journey.
export const lastJourneyKey = (userId: string): string => `journey:${userId}`;

export async function rememberJourney(store: Store, userId: string, journeyId: string): Promise<void> {
  if (journeyId) await store.hSet(lastJourneyKey(userId), { journeyId });
}

export async function lastJourney(store: Store, userId: string): Promise<string | undefined> {
  return (await store.hGetAll(lastJourneyKey(userId))).journeyId;
}

type Receipt = { receipt: { status: string; message: string } };

async function logged<T extends Receipt>(what: string, send: () => Promise<T>): Promise<T | undefined> {
  try {
    const response = await send();

    if (response.receipt.status !== 'JOURNEY_RECEIPT_VALID')
      console.log(`[Journeys] ${what}: ${response.receipt.status} ${response.receipt.message}`);

    return response;
  } catch (error) {
    console.error(`[Journeys] ${what} failed`, error);
    return undefined;
  }
}

export const devvitJourneys: Journeys = {
  async appReady() {
    await logged('app-ready', () => telemetry.appReady());
  },

  async start() {
    return (await logged('start', () => telemetry.startJourney()))?.journeyId ?? '';
  },

  async progress(journeyId, progress, action, actionDetails) {
    await logged('progress', () => telemetry.journeyProgress({ journeyId, progress, action, actionDetails }));
  },

  async interaction(journeyId, action, actionDetails) {
    await logged('interaction', () => telemetry.journeyInteraction({ journeyId, action, actionDetails }));
  },

  async end(journeyId, complete, game) {
    await logged('end', () => telemetry.endJourney({ journeyId, complete, ...(game ? { game } : {}) }));
  },
};
