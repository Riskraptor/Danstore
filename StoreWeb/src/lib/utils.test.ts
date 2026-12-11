import { describe, expect, it } from 'vitest';
import { copyToClipboard } from './utils';
import { takeNotices } from './notify';

describe('copyToClipboard', () => {
  // Here (Node) there is no clipboard and no page, as when a browser refuses.
  it('says plainly what to do when the copy doesn’t work', async () => {
    takeNotices();
    expect(await copyToClipboard('9NKSQGP7F2NH')).toBe(false);
    expect(takeNotices()).toEqual([{ kind: 'error', title: 'Couldn’t copy. Select the text and copy it yourself.' }]);
  });
});
