# Code signing

DanStore's programs are signed with a code-signing certificate (Authenticode)
when one is set up. Signing changes three things:

- The Windows prompts name DanStore's publisher instead of "Unknown publisher".
- Smart App Control, which blocks unsigned programs it doesn't know, lets
  DanStore run.
- A signed DanStore only installs an update signed by the same publisher.
  This is on top of the release key and SHA-256 checks, which stay as they are.

SmartScreen's "Windows protected your PC" warning also depends on how many
people have downloaded the program. Signing lets that reputation build up for
the publisher, and it carries over to each new version. The first downloads of
a newly signed release can still see the warning for a while.

## What gets signed

For each release and each architecture (x64 and arm64), `scripts/package.ps1`
signs:

- `DanStore.exe`, and any library in the app folder that its makers didn't
  sign (today `av_libglesv2.dll`; SkiaSharp's are already signed by Microsoft);
- the setup program;
- its uninstaller, `unins000.exe`. Inno Setup signs it once and reuses it for
  the second architecture.

That is 7 signatures per release. Each is timestamped, so it stays valid after
the certificate expires.

Pull requests and other non-release builds are signed with a throwaway test
certificate on the CI runner. That tests the same steps without using any real
signatures.

## Getting a certificate (done once, by the owner)

Microsoft's own signing service (Azure Artifact Signing) only takes individual
developers in the United States and Canada, so DanStore uses an OV or IV
code-signing certificate from SSL.com with **eSigner** cloud signing. The key
stays in SSL.com's cloud, and the release workflow signs through it with no
hardware token.

1. Buy an **IV (individual) or OV (organisation) code-signing certificate** at
   ssl.com, and choose **eSigner** as the key storage.
2. Complete SSL.com's identity check. It needs your government ID, and the
   name on it becomes the publisher name Windows shows.
3. Turn on eSigner for the certificate:
   - In the SSL.com account, open the certificate order.
   - Set an eSigner PIN.
   - When it shows the QR code for two-step sign-in, also copy the **secret
     code** shown with it. That code is `ESIGNER_TOTP_SECRET`. Scan the QR code
     into an authenticator app too, so you can sign in yourself.
4. Note the certificate's **Credential ID** from the order page
   (`ESIGNER_CREDENTIAL_ID`).
5. Choose an eSigner plan. Tier 1 (20 signatures a month) covers two releases
   a month. Unused signatures carry over.

## Adding it to GitHub

In the repository: **Settings → Secrets and variables → Actions → New
repository secret**. Add:

| Secret | What it is |
|---|---|
| `ESIGNER_USERNAME` | the SSL.com account's username |
| `ESIGNER_PASSWORD` | the SSL.com account's password |
| `ESIGNER_TOTP_SECRET` | the secret code from step 3 |
| `ESIGNER_CREDENTIAL_ID` | the Credential ID from step 4 |

That's all. The next release (raising `<Version>` in
`Desktop/Directory.Build.props` and merging to `master`) is signed, and the
release build checks that the setup and everything it installs carries a valid
signature.

Until the secrets exist, releases go out without a code signature, as before.
Once they exist, a release that can't be signed fails instead of going out
unsigned.

**Keep the publisher name.** A renewed certificate in the same name is fine.
If the name ever changes, for example moving from an individual certificate to
a company one, signed copies won't update themselves to the new name. Each
user would have to install the new setup from the website once.

## Signing on your own PC

`scripts/sign-code.ps1` signs files on your own PC too:

- **eSigner:** set the four `ESIGNER_*` values as environment variables.
- **A certificate in this PC's certificate store** (a USB token, or a cloud key
  that shows up as a certificate): set `DANSTORE_SIGN_THUMBPRINT` to its SHA-1
  thumbprint. `signtool.exe` from the Windows SDK does the signing.

`./scripts/package.ps1` then signs as it builds. Add `-RequireCodeSignature` to
fail if no certificate is set up.
