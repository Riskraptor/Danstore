import { describe, expect, it } from 'vitest';
import { detectIdType, findProductId, formatIdType, isStoreLink, isWin32ProductId } from './storeIds';

describe('findProductId', () => {
  it.each([
    ['9WZDNCRFJ3TJ', '9WZDNCRFJ3TJ'],
    ['  9wzdncrfj3tj ', '9WZDNCRFJ3TJ'],
    ['https://apps.microsoft.com/detail/9NKSQGP7F2NH?hl=en-US&gl=US', '9NKSQGP7F2NH'],
    ['https://apps.microsoft.com/store/detail/whatsapp/9NKSQGP7F2NH', '9NKSQGP7F2NH'],
    ['ms-windows-store://pdp/?productid=9NBLGGH4NNS1', '9NBLGGH4NNS1'],
    ['XP9KHM4BK9FZ7Q', 'XP9KHM4BK9FZ7Q'],
    ['https://apps.microsoft.com/detail/xp9khm4bk9fz7q?hl=en-us', 'XP9KHM4BK9FZ7Q'],
    // Memberships (Microsoft 365, Game Pass): CFQ7TTC0 and four more.
    ['CFQ7TTC0K5BF', 'CFQ7TTC0K5BF'],
    ['https://apps.microsoft.com/detail/cfq7ttc0k5bf?hl=en-US&gl=KE', 'CFQ7TTC0K5BF'],
  ])('finds the ID in %s', (input, expected) => {
    expect(findProductId(input)).toBe(expected);
  });

  it.each(['', 'netflix', '9WZDNCRFJ3T', 'id9WZDNCRFJ3TJ', '9WZDNCRFJ3TJX', 'CFQ7TTC0K5B', 'CFQ7TTC0K5BFX', 'CFQ7TTC1K5BF'])('finds nothing in %j', (input) => {
    expect(findProductId(input)).toBeNull();
  });
});

describe('detectIdType', () => {
  it('recognises product IDs and Store links', () => {
    expect(detectIdType('9N0DX20HK701')).toBe('ProductId');
    expect(detectIdType('https://apps.microsoft.com/detail/9N0DX20HK701')).toBe('ProductId');
    expect(detectIdType('cfq7ttc0k5bf')).toBe('ProductId');
  });

  it('recognises package family names', () => {
    expect(detectIdType('Microsoft.WindowsTerminal_8wekyb3d8bbwe')).toBe('PackageFamilyName');
    expect(detectIdType('5319275A.WhatsAppDesktop_cv1g1gvanyjgm')).toBe('PackageFamilyName');
  });

  it('leaves ambiguous input alone', () => {
    expect(detectIdType('d9bdb5d4-1234-4c5d-8e9f-9abcdef01234')).toBeNull();
    expect(detectIdType('windows terminal')).toBeNull();
    expect(detectIdType('https://example.com/page')).toBeNull();
    expect(detectIdType('')).toBeNull();
  });
});

describe('link helpers', () => {
  it('only treats links with a product ID as Store links', () => {
    expect(isStoreLink('https://apps.microsoft.com/detail/9N0DX20HK701')).toBe(true);
    expect(isStoreLink('9N0DX20HK701')).toBe(false);
    expect(isStoreLink('https://example.com')).toBe(false);
  });

  it('recognises Win32 product IDs', () => {
    expect(isWin32ProductId('XP9KHM4BK9FZ7Q')).toBe(true);
    expect(isWin32ProductId('9N0DX20HK701')).toBe(false);
  });
});

describe('formatIdType', () => {
  it('splits words and keeps acronyms together', () => {
    expect(formatIdType('LegacyWindowsStoreProductId')).toBe('Legacy Windows Store Product ID');
    expect(formatIdType('SRAProductId')).toBe('SRA Product ID');
    expect(formatIdType('XboxTitleId')).toBe('Xbox Title ID');
  });
});
