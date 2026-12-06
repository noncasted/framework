// The functions of the page the jslib plugins of the platform reddit call (globalThis.devvit*, RedditPage.jslib): the
// effects of Devvit only the page can run (forms, the share sheet, the login prompt, navigation). The effects are passed
// in, so tests run them without a webview.

import type { navigateTo, showForm, ShareSheetOpts, showToast } from '@devvit/web/client';

declare global {
  // The share sheet of Reddit (native on mobile, a copied link on desktop) for the current post; `data` (<= 1024
  // characters, empty: none) comes back to the page that opens the shared link as devvitShareData().
  var devvitShare: (title: string, text: string, data: string) => Promise<void>;
  // The `data` of the shared link this page was opened from; null: not opened from a share.
  var devvitShareData: () => string | null;
  // The login / sign-up prompt of Reddit; the page reloads after a login (the game keeps nothing in memory across it).
  var devvitLogin: () => void;
  // A short text over the page: a request of the server failed where no window of the game shows it, a share failed.
  var devvitToast: (text: string) => void;
  // Opens a URL outside the game (Terms, Privacy, a subreddit): window.location is not available in a webview.
  var devvitOpenUrl: (url: string) => void;
  // The form that shows the text of the comment of a result before the server posts it in the name of the player; true:
  // accepted, false: canceled.
  var devvitConfirmComment: (text: string) => Promise<boolean>;
}

export type DevvitEffects = {
  showForm: typeof showForm;
  showShareSheet: (opts: Readonly<ShareSheetOpts>) => Promise<void>;
  getShareData: () => string | undefined;
  showLoginPrompt: () => void;
  showToast: typeof showToast;
  navigateTo: typeof navigateTo;
};

// The longest `data` of a share (maxShareParamUserDataChars of Devvit).
export const MAX_SHARE_DATA = 1024;

export function installBridge(effects: DevvitEffects): void {
  globalThis.devvitShare = async (title, text, data) => {
    if (data.length > MAX_SHARE_DATA) throw new Error(`devvitShare: data is ${data.length} characters, at most ${MAX_SHARE_DATA}`);
    await effects.showShareSheet({ title, text, ...(data.length > 0 ? { data } : {}) });
  };

  globalThis.devvitShareData = () => effects.getShareData() ?? null;

  globalThis.devvitLogin = () => effects.showLoginPrompt();

  globalThis.devvitToast = (text) => effects.showToast(text);

  globalThis.devvitOpenUrl = (url) => effects.navigateTo(url);

  globalThis.devvitConfirmComment = async (text) => {
    const result = await effects.showForm({
      title: 'Comment my result',
      description: 'This comment will be posted under your name in this post.',
      fields: [{ type: 'paragraph', name: 'text', label: 'Comment', defaultValue: text, disabled: true }],
      acceptLabel: 'Post',
      cancelLabel: 'Cancel',
    });

    return result.action === 'SUBMITTED';
  };
}
