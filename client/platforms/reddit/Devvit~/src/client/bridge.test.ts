import { beforeEach, describe, expect, it, vi } from 'vitest';
import { type DevvitEffects, installBridge, MAX_SHARE_DATA } from './bridge';

function effects(): DevvitEffects & { [K in keyof DevvitEffects]: ReturnType<typeof vi.fn> } {
  return {
    showForm: vi.fn(),
    showShareSheet: vi.fn(async () => {}),
    getShareData: vi.fn(() => undefined),
    showLoginPrompt: vi.fn(),
    showToast: vi.fn(),
    navigateTo: vi.fn(),
  } as never;
}

describe('the functions of the page for the game', () => {
  let devvit: ReturnType<typeof effects>;

  beforeEach(() => {
    devvit = effects();
    installBridge(devvit);
  });

  it('devvitShare opens the share sheet of the current post with the data', async () => {
    await globalThis.devvitShare('Run 12', 'I survived 1:23', '{"run":"r1"}');
    expect(devvit.showShareSheet).toHaveBeenCalledWith({ title: 'Run 12', text: 'I survived 1:23', data: '{"run":"r1"}' });
  });

  it('devvitShare leaves out empty data', async () => {
    await globalThis.devvitShare('t', 'x', '');
    expect(devvit.showShareSheet).toHaveBeenCalledWith({ title: 't', text: 'x' });
  });

  it('devvitShare rejects data longer than Devvit takes', async () => {
    await expect(globalThis.devvitShare('t', 'x', 'a'.repeat(MAX_SHARE_DATA + 1))).rejects.toThrow();
    expect(devvit.showShareSheet).not.toHaveBeenCalled();
  });

  it('devvitShare passes a failure of the share sheet to the game', async () => {
    devvit.showShareSheet.mockRejectedValueOnce(new Error('closed'));
    await expect(globalThis.devvitShare('t', 'x', '')).rejects.toThrow('closed');
  });

  it('devvitShareData is the data of the shared link or null', () => {
    expect(globalThis.devvitShareData()).toBeNull();
    devvit.getShareData.mockReturnValueOnce('{"run":"r1"}');
    expect(globalThis.devvitShareData()).toBe('{"run":"r1"}');
  });

  it('devvitLogin opens the login prompt, devvitOpenUrl navigates', () => {
    globalThis.devvitLogin();
    globalThis.devvitOpenUrl('https://www.reddit.com/r/example/wiki/terms');
    expect(devvit.showLoginPrompt).toHaveBeenCalledOnce();
    expect(devvit.navigateTo).toHaveBeenCalledWith('https://www.reddit.com/r/example/wiki/terms');
  });

  it('devvitToast shows the text over the page', () => {
    globalThis.devvitToast('No connection to the server. Try again later');
    expect(devvit.showToast).toHaveBeenCalledWith('No connection to the server. Try again later');
  });

  it('devvitConfirmComment shows the text read-only and tells an accept from a cancel', async () => {
    devvit.showForm.mockResolvedValueOnce({ action: 'SUBMITTED', values: { text: 'Depth 12' } });
    expect(await globalThis.devvitConfirmComment('Depth 12')).toBe(true);
    const form = devvit.showForm.mock.calls[0]![0];
    expect(form.description).toContain('under your name');
    expect(form.fields).toEqual([expect.objectContaining({ type: 'paragraph', defaultValue: 'Depth 12', disabled: true })]);

    devvit.showForm.mockResolvedValueOnce({ action: 'CANCELED' });
    expect(await globalThis.devvitConfirmComment('Depth 12')).toBe(false);
  });

  it('devvitConfirmComment passes a failure of the form to the game', async () => {
    devvit.showForm.mockRejectedValueOnce(new Error('no form'));
    await expect(globalThis.devvitConfirmComment('x')).rejects.toThrow('no form');
  });
});
