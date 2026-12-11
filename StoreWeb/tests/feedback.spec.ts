import { expect, test, type Page } from './fixtures';

/** The feedback page: /api/feedback is stubbed, so nothing reaches the real backend. */

type Sent = Record<string, unknown>;

const answer = (page: Page, status: number, body: unknown, sent: Sent[] = []) =>
  page.route('**/api/feedback', async (route) => {
    sent.push(route.request().postDataJSON() as Sent);
    await route.fulfill({ status, contentType: 'application/json', body: JSON.stringify(body) });
  });

test.describe('Feedback page', () => {
  test('prefilled from a product link', async ({ page }) => {
    await page.goto('/feedback?type=app&id=9NKSQGP7F2NH&name=WhatsApp');
    await expect(page.getByRole('heading', { level: 1, name: 'Send feedback' })).toBeVisible();
    await expect(page.getByRole('button', { name: 'Report a problem' })).toHaveAttribute('aria-pressed', 'true');
    await expect(page.getByText('About WhatsApp')).toBeVisible();
    for (const reason of ['It won’t install', 'The information is wrong', 'It looks harmful or fake', 'Something else']) {
      await expect(page.getByRole('radio', { name: reason })).toBeVisible();
    }
  });

  test('sends and thanks', async ({ page }) => {
    const sent: Sent[] = [];
    await answer(page, 200, { ok: true, grouped: false }, sent);
    await page.goto('/feedback?type=app&id=9NKSQGP7F2NH&name=WhatsApp');
    await page.getByRole('radio', { name: 'It won’t install' }).check();
    await page.getByLabel('What happened?').fill('It stops at forty percent every time.');
    await page.getByLabel(/Your email/).fill('me@example.com');
    await page.getByRole('button', { name: 'Send', exact: true }).click();
    await expect(page.getByText('Thanks, your message is on its way.')).toBeVisible();
    expect(sent).toHaveLength(1);
    expect(sent[0]).toMatchObject({
      kind: 'app-report',
      reason: 'wont-install',
      productId: '9NKSQGP7F2NH',
      appName: 'WhatsApp',
      message: 'It stops at forty percent every time.',
      contact: 'me@example.com',
      source: 'web',
      website: '',
    });
    expect(String(sent[0].reportId)).toMatch(/^[0-9a-f-]{36}$/);
  });

  test('suggest an app is prefilled from a search and sends the name', async ({ page }) => {
    const sent: Sent[] = [];
    await answer(page, 200, { ok: true, grouped: false }, sent);
    await page.goto('/feedback?type=suggest&q=Notepad%2B%2B');
    await expect(page.getByRole('button', { name: 'Suggest an app' })).toHaveAttribute('aria-pressed', 'true');
    await expect(page.getByLabel('App name')).toHaveValue('Notepad++');
    await page.getByLabel('Why would you like it?').fill('A small, fast text editor.');
    await page.getByRole('button', { name: 'Send', exact: true }).click();
    await expect(page.getByText('Thanks, your message is on its way.')).toBeVisible();
    expect(sent[0]).toMatchObject({ kind: 'app-suggestion', appName: 'Notepad++' });
  });

  test('shows WhatsApp fallback on 503 not-set-up', async ({ page }) => {
    await answer(page, 503, { error: 'not-set-up', message: 'Reports are not set up yet.' });
    await page.goto('/feedback?type=idea');
    await expect(page.getByRole('button', { name: 'Suggest an idea' })).toHaveAttribute('aria-pressed', 'true');
    await page.getByLabel('Your idea').fill('Show the file size before I download.');
    await page.getByRole('button', { name: 'Send', exact: true }).click();
    await expect(page.getByRole('alert')).toHaveText('We couldn’t send it just now. You can try again, or send it on WhatsApp instead.');
    await expect(page.getByRole('button', { name: 'Try again' })).toBeVisible();
    const link = page.getByRole('link', { name: 'Send on WhatsApp' });
    await expect(link).toHaveAttribute('href', /^https:\/\/wa\.me\/254715417220\?text=/);
    const href = (await link.getAttribute('href')) ?? '';
    expect(decodeURIComponent(href)).toContain('Show the file size before I download.');
  });

  test('offline has its own words: Try again, and no WhatsApp, which needs a connection too', async ({ page }) => {
    let online = false;
    const sent: Sent[] = [];
    await page.route('**/api/feedback', async (route) => {
      if (!online) return route.abort('internetdisconnected');
      sent.push(route.request().postDataJSON() as Sent);
      await route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify({ ok: true }) });
    });
    await page.goto('/feedback');
    await page.getByLabel('What happened?').fill('The list stays empty for me.');
    await page.getByRole('button', { name: 'Send', exact: true }).click();
    await expect(page.getByRole('alert')).toHaveText('You seem to be offline. Check your connection and try again.');
    await expect(page.getByRole('link', { name: 'Send on WhatsApp' })).toHaveCount(0);
    await expect(page.locator('form').getByText(/WhatsApp/)).toHaveCount(0);

    online = true;
    await page.getByRole('button', { name: 'Try again' }).click();
    await expect(page.getByText('Thanks, your message is on its way.')).toBeVisible();
    expect(sent).toHaveLength(1);
  });

  test('a message under 10 characters says so under the box, and Send waits', async ({ page }) => {
    const sent: Sent[] = [];
    await answer(page, 200, { ok: true }, sent);
    await page.goto('/feedback');
    const box = page.getByLabel('What happened?');
    const send = page.getByRole('button', { name: 'Send', exact: true });
    const tooShort = page.getByText('Please write at least 10 characters.');
    await expect(tooShort).toHaveCount(0); // nothing typed yet: nothing to say
    await expect(send).toBeDisabled();

    await box.fill('broken');
    await expect(tooShort).toBeVisible();
    await expect(box).toHaveAccessibleDescription(/Please write at least 10 characters\./);
    await expect(send).toBeDisabled();

    await box.fill('  123456789  '); // spaces don't count, as on the server
    await expect(tooShort).toBeVisible();
    await expect(send).toBeDisabled();

    await box.fill('1234567890');
    await expect(tooShort).toHaveCount(0);
    await expect(send).toBeEnabled();
    expect(sent).toHaveLength(0);
  });

  test('a refusal shows the server’s plain words', async ({ page }) => {
    await answer(page, 400, { error: 'invalid', message: 'Please choose what you’d like to send.' });
    await page.goto('/feedback');
    await page.getByLabel('What happened?').fill('It is broken again today.');
    await page.getByRole('button', { name: 'Send', exact: true }).click();
    await expect(page.getByRole('alert')).toHaveText('Please choose what you’d like to send.');
    // The words stay, so nothing needs typing again; there is no WhatsApp detour for a refusal.
    await expect(page.getByLabel('What happened?')).toHaveValue('It is broken again today.');
    await expect(page.getByRole('link', { name: 'Send on WhatsApp' })).toHaveCount(0);
  });

  test('the footer’s Send feedback starts a plain form, forgetting the app it was opened for', async ({ page }) => {
    const sent: Sent[] = [];
    await answer(page, 200, { ok: true }, sent);
    await page.goto('/feedback?type=app&id=9NKSQGP7F2NH');
    await expect(page.getByText('About this app')).toBeVisible();

    await page.getByRole('contentinfo').getByRole('link', { name: 'Send feedback' }).click();
    await expect(page).toHaveURL(/\/feedback$/);
    await expect(page.getByText(/^About /)).toHaveCount(0);
    await expect(page.getByRole('radio')).toHaveCount(0);
    await expect(page.getByRole('button', { name: 'Report a problem' })).toHaveAttribute('aria-pressed', 'true');

    await page.getByLabel('What happened?').fill('The home page is slow for me.');
    await page.getByRole('button', { name: 'Send', exact: true }).click();
    await expect(page.getByText('Thanks, your message is on its way.')).toBeVisible();
    expect(sent[0]).toMatchObject({ kind: 'problem' });
    expect(sent[0]).not.toHaveProperty('productId');
    expect(sent[0]).not.toHaveProperty('reason');
  });

  test('keeps the honeypot out of sight and empty', async ({ page }) => {
    await page.goto('/feedback');
    const trap = page.locator('input[name="website"]');
    await expect(trap).toHaveValue('');
    expect(await trap.evaluate((el) => el.getBoundingClientRect().right)).toBeLessThan(0);
  });

  test('the choices switch the form', async ({ page }) => {
    await page.goto('/feedback');
    await expect(page.getByRole('button', { name: 'Report a problem' })).toHaveAttribute('aria-pressed', 'true');
    await page.getByRole('button', { name: 'Suggest an app' }).click();
    await expect(page.getByLabel('App name')).toBeVisible();
    await page.getByRole('button', { name: 'Suggest an idea' }).click();
    await expect(page.getByLabel('Your idea')).toBeVisible();
    await expect(page.getByLabel('App name')).toHaveCount(0);
  });

  test('a very long paste is not cut, and cannot be sent', async ({ page }) => {
    const sent: Sent[] = [];
    await answer(page, 200, { ok: true }, sent);
    await page.goto('/feedback');
    await page.getByLabel('What happened?').fill('a'.repeat(50000));
    await expect(page.getByLabel('What happened?')).toHaveValue('a'.repeat(50000));
    await expect(page.getByText('Please keep your message under 4,000 characters (you have 50,000).')).toBeVisible();
    await expect(page.getByRole('button', { name: 'Send', exact: true })).toBeDisabled();
    expect(sent).toHaveLength(0);
    await page.getByLabel('What happened?').fill('a'.repeat(4000));
    await expect(page.getByRole('button', { name: 'Send', exact: true })).toBeEnabled();
  });

  test('a double click sends once', async ({ page }) => {
    let requests = 0;
    await page.route('**/api/feedback', async (route) => {
      requests += 1;
      await new Promise((resolve) => setTimeout(resolve, 400));
      await route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify({ ok: true }) });
    });
    await page.goto('/feedback');
    await page.getByLabel('What happened?').fill('Something is wrong with the list.');
    await page.getByRole('button', { name: 'Send', exact: true }).dblclick();
    await expect(page.getByRole('button', { name: 'Sending…' })).toBeDisabled();
    await expect(page.getByText('Thanks, your message is on its way.')).toBeVisible();
    expect(requests).toBe(1);
  });

  test('the WhatsApp link follows edits made after a failure, and one message shows', async ({ page }) => {
    await answer(page, 502, { error: 'Bad Gateway', message: 'The backend is unreachable (it may be waking up).' });
    await page.goto('/feedback?type=idea');
    await page.getByLabel('Your idea').fill('First version of the idea.');
    await page.getByRole('button', { name: 'Send', exact: true }).click();
    await expect(page.getByRole('alert')).toHaveText('We couldn’t send it just now. You can try again, or send it on WhatsApp instead.');
    await expect(page.getByText('backend')).toHaveCount(0);
    await page.getByLabel('Your idea').fill('Second version of the idea.');
    const href = (await page.getByRole('link', { name: 'Send on WhatsApp' }).getAttribute('href')) ?? '';
    expect(decodeURIComponent(href)).toContain('Second version of the idea.');
    await expect(page.getByRole('button', { name: 'Try again' })).toBeVisible();
  });

  test('the three choices fit on one row on a phone', async ({ page }) => {
    await page.setViewportSize({ width: 390, height: 844 });
    await page.goto('/feedback');
    const tops = await page.getByRole('group', { name: 'What would you like to send?' }).getByRole('button').evaluateAll((els) =>
      els.map((el) => Math.round(el.getBoundingClientRect().top)),
    );
    expect(tops).toHaveLength(3);
    expect(new Set(tops).size).toBe(1);
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(390);
  });

  test('on a 360 px phone every choice shows its whole label, chosen or not', async ({ page }) => {
    await page.setViewportSize({ width: 360, height: 740 });
    await page.goto('/feedback');
    const group = page.getByRole('group', { name: 'What would you like to send?' });
    const choices = group.getByRole('button');
    await expect(choices).toHaveCount(3);
    for (const label of ['Report a problem', 'Suggest an app', 'Suggest an idea']) {
      // Chosen, a label is bold and so a little wider.
      await group.getByRole('button', { name: label }).click();
      const looks = await choices.evaluateAll((els) =>
        els.map((el) => {
          const range = document.createRange();
          range.selectNodeContents(el);
          const text = range.getBoundingClientRect();
          const box = el.getBoundingClientRect();
          return {
            label: el.textContent,
            top: Math.round(box.top),
            fits: el.scrollWidth <= el.clientWidth && text.left >= box.left - 0.5 && text.right <= box.right + 0.5,
          };
        }),
      );
      for (const look of looks) expect(look.fits, `“${look.label}” with “${label}” chosen`).toBe(true);
      expect(new Set(looks.map((l) => l.top)).size).toBe(1);
    }
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(360);
  });
});
