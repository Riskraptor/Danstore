# Ko-fi donations: setup guide

DanStore accepts support through [Ko-fi](https://ko-fi.com). Money never
touches DanStore: visitors pay on ko-fi.com (opened in a new tab from the
support popup), Ko-fi calls the backend webhook, and the backend keeps a
verified ledger that powers the totals, goal progress, supporter wall and
the live "thank you" on the donate page.

```
visitor ──pays──▶ ko-fi.com ──webhook POST──▶ StoreAPI /api/donate/kofi/webhook
                                                     │  verifies token, de-dupes,
                                                     │  appends to donations.jsonl
/donate page ◀── polls GET /api/donate/supporters ◀──┘
```

## 1. Ko-fi account

1. Create or sign in at <https://ko-fi.com>.
2. Pick your page URL. The part after `ko-fi.com/` is your **username**
   (letters, digits, `_`, `.` and `-` only).
3. Optional: under *Settings → Payment options* enable card, PayPal,
   Apple Pay and Google Pay so supporters can tip in one step.

## 2. Backend (Render) environment variables

Set these on the **backend** service (Render → your service → Environment):

| Variable | Required | What it does |
|---|---|---|
| `DANSTORE_KOFI_USERNAME` | yes | Your Ko-fi handle. Donations are disabled until set. Accepts `name`, `@name` or the full `https://ko-fi.com/name` link. |
| `DANSTORE_KOFI_VERIFICATION_TOKEN` | yes for live confirmation | The token shown on Ko-fi's webhooks page. Deliveries whose token does not match are rejected with 401. |
| `DANSTORE_KOFI_CURRENCY` | no | ISO-4217 code your page charges in (default `USD`). Goal, milestones and the "raised" total use it. |
| `DANSTORE_ADMIN_TOKEN` | for the status endpoint | Owner-only token for `GET /api/donate/webhook/status`, sent as `X-DanStore-Admin-Token`. Unset means the endpoint answers 404 to everyone. |
| `DANSTORE_DATA_DIR` | recommended | Directory for `donations.jsonl`. See *Persistence* below. |
| `DANSTORE_DONATION_GOAL_AMOUNT` / `DANSTORE_DONATION_GOAL_TITLE` | no | Progress bar on the donate page. |
| `DANSTORE_MILESTONE_n_{AMOUNT,TITLE,DESC,ICON}` (n = 1..6) | no | Milestone list, shown when no goal is set. |
| `DANSTORE_DONATION_MESSAGE` | no | A short personal note shown on the donate page. |

Redeploy after changing them. Optionally set `VITE_KOFI_USERNAME` on the
Vercel project too, so the donate page can still link to Ko-fi while the
backend is cold-starting.

## 3. Register the webhook in Ko-fi

1. Open <https://ko-fi.com/manage/webhooks> (Ko-fi → *Settings* → *API /
   Webhooks*).
2. **Webhook URL**: paste the backend's URL, **not** the Vercel site:

   ```
   https://danstore-218d.onrender.com/api/donate/kofi/webhook
   ```

   (The Vercel proxy only forwards same-origin browser requests, so a
   webhook pointed at `danstore.kavangi.co.ke` would be rejected.)
3. Copy the **Verification token** shown under *Advanced* into
   `DANSTORE_KOFI_VERIFICATION_TOKEN` and redeploy the backend.
4. Click **Send single donation** (or any of the test buttons). Ko-fi's
   test payload is recognised and acknowledged but never counted as money.
5. Confirm it arrived (set `DANSTORE_ADMIN_TOKEN` on Render first; the
   status endpoint answers 404 to anyone without it):

   ```
   curl -H "X-DanStore-Admin-Token: <your DANSTORE_ADMIN_TOKEN>" \
     https://danstore-218d.onrender.com/api/donate/webhook/status
   ```

   `configured` should be `true`, `testDeliveries` ≥ 1 and `lastTestAtUtc`
   set. If `rejectedToken` climbs instead, the token in Render does not
   match the one on Ko-fi's page.

## What the webhook does

Ko-fi sends `POST` with `Content-Type: application/x-www-form-urlencoded`
and a single `data` field holding JSON:

```json
{
  "verification_token": "…",
  "message_id": "e6c2b1a4-…",
  "timestamp": "2022-08-21T13:04:30Z",
  "type": "Donation",
  "is_public": true,
  "from_name": "Jo Example",
  "message": "Good luck with the integration!",
  "amount": "3.00",
  "url": "https://ko-fi.com/Home/CoffeeShop?txid=…",
  "email": "jo.example@example.com",
  "currency": "USD",
  "is_subscription_payment": false,
  "is_first_subscription_payment": false,
  "kofi_transaction_id": "0a1fa1e5-…",
  "shop_items": null,
  "tier_name": null,
  "shipping": null
}
```

The endpoint (`StoreAPI/Program.cs`, `StoreAPI/Donations/*`):

- accepts the form encoding Ko-fi uses **and** raw JSON (handy for `curl`);
- refuses bodies over 64 KB (413), unparseable bodies (400) and a wrong or
  missing `verification_token` (401): Ko-fi shows those as failed
  deliveries so misconfiguration is visible;
- de-duplicates on `message_id` and `kofi_transaction_id`, answering
  `200 {"ok":true,"duplicate":true}` to Ko-fi's retries;
- handles `Donation`, `Subscription` (with tier), `Shop Order` and
  `Commission`;
- sanitises names/messages (length, control characters), keeps only
  `https://ko-fi.com/...` receipt URLs, and **never stores the email**;
  only a one-way hash is kept, to count distinct supporters;
- appends the record to the ledger *before* returning 200, so an
  acknowledged payment is never lost;
- responds in milliseconds, well inside Ko-fi's timeout.

Everything it accepts is written to disk and is the only source of the
numbers on the donate page. Nothing is self-reported by visitors.

## Persistence

The ledger is `donations.jsonl` (one JSON record per line) in
`DANSTORE_DATA_DIR`. Render's default filesystem is ephemeral, so:

- **Recommended:** Render → your service → *Disks* → add a disk (1 GB is
  plenty) mounted at `/var/data`, then set `DANSTORE_DATA_DIR=/var/data`.
- **Without a disk:** the ledger lives in the container and resets on each
  deploy or restart. The webhook keeps working and Ko-fi still has the full
  history; only the totals shown on the site start over.

`GET /api/donate/webhook/status` reports `persistent: true|false` so you
can tell which mode you are in.

## Public endpoints

| Endpoint | Purpose |
|---|---|
| `GET /api/donate` | Ko-fi links, currency, goal, milestones, whether live confirmation is available. Cached (60 s backend, 5 min edge). |
| `GET /api/donate/supporters?since=<ISO>&limit=12` | Verified totals, goal progress, public supporter wall, and, with `since`, payments confirmed after that instant. Cached 5 s. |
| `GET /api/donate/webhook/status` | Owner-only (needs `X-DanStore-Admin-Token`): operational counters for the webhook. 404 for everyone else. |
| `POST /api/donate/kofi/webhook` | Ko-fi only. |

Supporters who did **not** tick "public" on Ko-fi never appear by name:
their payment still counts towards totals and still triggers the
thank-you for the person paying, shown as "A supporter".

## Local testing

```sh
# Backend
export DANSTORE_API_SECRET=dev DANSTORE_KOFI_USERNAME=yourname \
       DANSTORE_KOFI_VERIFICATION_TOKEN=local-token DANSTORE_DATA_DIR=/tmp/danstore-data
dotnet run --project StoreAPI

# Simulate Ko-fi (form-encoded, exactly like the real thing)
curl -X POST http://localhost:5120/api/donate/kofi/webhook \
  --data-urlencode 'data={"verification_token":"local-token","message_id":"m-1","timestamp":"2026-01-01T00:00:00Z","type":"Donation","is_public":true,"from_name":"Ada","message":"Hi!","amount":"5.00","url":"https://ko-fi.com/Home/CoffeeShop?txid=1","email":"ada@example.org","currency":"USD","is_subscription_payment":false,"is_first_subscription_payment":false,"kofi_transaction_id":"t-1","shop_items":null,"tier_name":null,"shipping":null}'

curl http://localhost:5120/api/donate/supporters
```

More samples live in `StoreAPI/StoreAPI.http`. The automated tests in
`StoreAPI.Tests` host the API in-process and exercise the whole path
(form delivery → ledger → public feed), and run in CI on every PR.
