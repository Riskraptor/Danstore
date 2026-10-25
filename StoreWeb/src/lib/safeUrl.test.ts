import { describe, expect, it } from 'vitest';
import { safeMultilineText, safeText, sizedImageUrl } from './safeUrl';

describe('safeMultilineText', () => {
  // WhatsApp's Store description, as Microsoft sends it.
  const whatsapp =
    'It’s simple, reliable, and private, with no subscription fees*.\r\n\r\nPrivate messaging across the world\r\n\r\n' +
    'Your personal messages are end-to-end encrypted.\r\n\r\n*Data charges may apply.\r\n\r\n' +
    '---------------------------------------------------------\r\n\r\nIf you have any feedback, go to WhatsApp > Settings > Help';

  it('keeps paragraphs and drops divider lines', () => {
    expect(safeMultilineText(whatsapp, 6000)).toBe(
      'It’s simple, reliable, and private, with no subscription fees*.\n\nPrivate messaging across the world\n\n' +
        'Your personal messages are end-to-end encrypted.\n\n*Data charges may apply.\n\n' +
        'If you have any feedback, go to WhatsApp > Settings > Help',
    );
  });

  it('accepts old Mac line endings and single line breaks', () => {
    expect(safeMultilineText('First line\rSecond line\nThird')).toBe('First line\nSecond line\nThird');
  });

  it('still strips bidi overrides and other control characters', () => {
    expect(safeMultilineText('Setup‮exe.txt\u0007\nNext')).toBe('Setupexe.txt\nNext');
  });

  it('caps the length', () => {
    expect(safeMultilineText('a'.repeat(20), 10)).toBe(`${'a'.repeat(10)}…`);
  });

  it('is undefined for empty or divider-only text', () => {
    expect(safeMultilineText('  \r\n=====\r\n ')).toBeUndefined();
    expect(safeMultilineText(null)).toBeUndefined();
  });
});

describe('safeText', () => {
  it('flattens line breaks to spaces', () => {
    expect(safeText('One\r\nTwo\tThree')).toBe('One Two Three');
  });
});

describe('sizedImageUrl', () => {
  it('scales an already-sized icon down to the size shown', () => {
    expect(sizedImageUrl('https://store-images.s-microsoft.com/image/apps.1.2?w=160&h=160', 72)).toBe(
      'https://store-images.s-microsoft.com/image/apps.1.2?w=72&h=72',
    );
  });

  it('never asks for more than the link already does', () => {
    const url = 'https://store-images.s-microsoft.com/image/apps.1.2?w=160&h=160';
    expect(sizedImageUrl(url, 640)).toBe(url);
  });

  it('adds a width to unsized Store images only', () => {
    expect(sizedImageUrl('//store-images.s-microsoft.com/image/apps.1.2', 640)).toBe('https://store-images.s-microsoft.com/image/apps.1.2?w=640');
    expect(sizedImageUrl('https://example.com/a.png', 640)).toBe('https://example.com/a.png');
  });
});
