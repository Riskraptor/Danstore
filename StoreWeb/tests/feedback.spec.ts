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
    await expect(page.getByText('Thanks, it’s on its way to the DanStore team.')).toBeVisible();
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
    await page.getByLabel('Why would it be a good fit?').fill('A small, fast text editor.');
    await page.getByRole('button', { name: 'Send', exact: true }).click();
    await expect(page.getByText('Thanks, it’s on its way')).toBeVisible();
    expect(sent[0]).toMatchObject({ kind: 'app-suggestion', appName: 'Notepad++' });
  });

  test('shows WhatsApp fallback on 503 not-set-up', async ({ page }) => {
    await answer(page, 503, { error: 'not-set-up', message: 'Reports are not set up yet.' });
    await page.goto('/feedback?type=idea');
    await expect(page.getByRole('button', { name: 'Suggest an idea' })).toHaveAttribute('aria-pressed', 'true');
    await page.getByLabel('Your idea').fill('Show the file size before I download.');
    await page.getByRole('button', { name: 'Send', exact: true }).click();
    await expect(page.getByText('We couldn’t send it right now. You can send it on WhatsApp instead')).toBeVisible();
    const link = page.getByRole('link', { name: 'Send on WhatsApp' });
    await expect(link).toHaveAttribute('href', /^https:\/\/wa\.me\/254715417220\?text=/);
    const href = (await link.getAttribute('href')) ?? '';
    expect(decodeURIComponent(href)).toContain('Show the file size before I download.');
  });

  test('too short message shows the server’s plain words', async ({ page }) => {
    await answer(page, 400, { error: 'invalid', message: 'Please write a little more, at least 10 characters.' });
    await page.goto('/feedback');
    await page.getByLabel('What happened?').fill('broken');
    await page.getByRole('button', { name: 'Send', exact: true }).click();
    await expect(page.getByRole('alert')).toHaveText('Please write a little more, at least 10 characters.');
    // The words stay, so nothing needs typing again; there is no WhatsApp detour for a refusal.
    await expect(page.getByLabel('What happened?')).toHaveValue('broken');
    await expect(page.getByRole('link', { name: 'Send on WhatsApp' })).toHaveCount(0);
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
});
