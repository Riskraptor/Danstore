# Setting up reports and suggestions

People send reports and suggestions from the website and the Windows app.
The backend files each one as an issue in a private GitHub repository. Until
you finish these steps, `POST /api/feedback` answers "not set up" and the
app keeps reports to send later.

## 1. Create the private repository

Create a **private** repository named `Riskraptor/danstore-feedback`. With
the GitHub command line:

```
gh repo create Riskraptor/danstore-feedback --private --description "DanStore reports and suggestions"
```

## 2. Make a token that reaches only that repository

1. On GitHub open Settings, Developer settings, Personal access tokens,
   Fine-grained tokens, then Generate new token.
2. Name it "DanStore feedback". Pick an expiry you will remember to renew.
3. Under Repository access choose **Only select repositories** and pick
   `danstore-feedback`.
4. Under Repository permissions set **Issues** to **Read and write**. Leave
   everything else off.
5. Generate the token and copy it. Don't paste it anywhere except Render.

## 3. Add both values on Render

In the DanStore API service on Render, open Environment and add:

| Name | Value |
|---|---|
| `DANSTORE_FEEDBACK_REPO` | `Riskraptor/danstore-feedback` |
| `DANSTORE_FEEDBACK_TOKEN` | the token from step 2 |

Save. Render restarts the service.

## 4. Check it works

Ask the site the way the app does, from PowerShell (opening the address in a
browser doesn't work: the site refuses direct visits to its API):

```powershell
curl.exe -A "DanStore/check" https://danstore.kavangi.co.ke/api/feedback/status
```

You should see:

```
{ "ready": true, "reason": "ok" }
```

Other reasons:

- `not-set-up`: one of the two values is missing on Render.
- `github-refused`: GitHub didn't accept the token. It may have expired, or
  it may not reach `danstore-feedback` with Issues read and write.
- `github-down`: GitHub didn't answer. Try again in a little while.

The API keeps its answer for 5 minutes (a failed check for 1 minute), so
after fixing the token, wait a minute or two before checking again. Each
visitor can ask 10 times a minute. When something goes wrong, the API's log
on Render says what GitHub answered (the status and GitHub's own message).

## What you will see

- Each report is an issue titled like "Report: WhatsApp (9NKSQGP7F2NH) won't
  install, 0x80073CFD", with labels for the kind, the reason and
  `from-app` or `from-web`.
- The same app report (same app, reason and error code) or the same app
  suggestion arriving again becomes a comment, "Seen again (4 reports in
  all)", on the open issue instead of a new issue.
- Ideas and problems are never grouped.
- Limits: 5 reports per person per hour, 20 per day, 300 in total per day.
