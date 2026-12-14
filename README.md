# CategoryApi

A prototype API that sends a photo of an item to TypeSafe's Jev model and asks which thrift-store
section it belongs in (one of 14, such as Kitchen and housewares or Toys and baby) and what type of
item it is (one of that section's 5–12 types, such as Pots and pans). Returns both picks with their
probabilities as JSON. The sections and item types are in
[`CategoryApi/taxonomy.json`](CategoryApi/taxonomy.json).

Each photo takes two TypeSafe API calls: the first picks the section, and the second picks the item
type from that section's types only.
Only Google accounts on an allowlist can use it. `web/` is a small React UI where you sign in,
drop in an image and see the results.

## Requirements

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- A TypeSafe API key
- A Google OAuth client (see below)
- `curl` and `jq`, for `test-images.sh`
- [Node.js](https://nodejs.org/), for the web UI

## Google sign-in setup

1. In [Google Cloud Console](https://console.cloud.google.com/), create a project.
2. Under **Google Auth Platform**, set up the consent screen as **External**. Leave it in
   **Testing** and add each account that will sign in under **Audience → Test users**. Publishing
   needs a home page, privacy policy and authorized domain, so do that when you deploy. The app
   only asks for `openid` and `email`, so Google doesn't require verification.
3. Create an OAuth client of type **Web application** with this authorized redirect URI, using the
   port the UI runs on:

   ```
   http://localhost:5173/signin-oidc
   ```

4. Put the client ID and secret, and the Google accounts allowed to use the app, in `CategoryApi/.env`.

## Setup

`dotnet run` restores the NuGet packages automatically.

```bash
cd CategoryApi
cat > .env <<'EOF'      # or export these; a real environment variable wins
TYPESAFE_API_KEY=...
GOOGLE_CLIENT_ID=....apps.googleusercontent.com
GOOGLE_CLIENT_SECRET=...
AUTH_ALLOWED_EMAILS=you@gmail.com,friend@example.com
EOF
dotnet run
```

The API stops at startup if any of these is missing. Emails are compared case-insensitively, and
an account must have a verified email. Changes to the list take effect on restart, even for people
already signed in.

## Web UI

With the API running, from the repo root in another terminal:

```bash
npm --prefix web install
npm --prefix web run dev
```

Open the URL it prints and sign in with Google. Each image you drop makes two TypeSafe API calls.
Vite proxies `/category`, `/auth` and `/signin-oidc` to `http://localhost:5000`. That port can
also be in use by macOS's AirPlay Receiver, so if the UI can't reach the API, use another one:

```bash
dotnet run --project CategoryApi --urls http://localhost:5098
API_URL=http://localhost:5098 npm --prefix web run dev
```

If Vite picks a port other than 5173, add that port's `/signin-oidc` URI to the Google client too.

## API

`POST /category` takes `multipart/form-data` with the file in a field named `image`. It needs a
session cookie for an allowed account, so use it through the UI. Uploads without one get 401.

Example response, with illustrative numbers:

```json
{
  "section": {
    "key": "kitchen",
    "label": "Kitchen and housewares",
    "confidence": 0.93,
    "probabilities": [
      { "key": "kitchen", "label": "Kitchen and housewares", "probability": 0.93 },
      { "key": "decor", "label": "Home decor", "probability": 0.04 }
    ]
  },
  "item": {
    "key": "pots_pans",
    "label": "Pots and pans",
    "confidence": 0.81,
    "probabilities": [
      { "key": "pots_pans", "label": "Pots and pans", "probability": 0.81 },
      { "key": "bakeware", "label": "Bakeware", "probability": 0.12 }
    ]
  }
}
```

`section.probabilities` lists all sections, and `item.probabilities` lists only the chosen section's
item types. Both are sorted highest first.

| Status | Meaning |
|---|---|
| 200 | Section and item type picked |
| 400 | Invalid or unsupported image, too many pixels, or missing `image` field |
| 401 | Not signed in, or the session has ended |
| 403 | Signed in, but the account isn't on the allowlist or its email isn't verified |
| 413 | Upload over 20 MiB |
| 502 | TypeSafe API error (details are only logged) |

Other routes:

| Route | Access | Purpose |
|---|---|---|
| `GET /auth/login` | Anyone | Signs in with Google, then returns to `/` |
| `GET /auth/me` | Signed in | `{ "email": "...", "allowed": true }`, or 401 |
| `POST /auth/logout` | Signed in | Ends the session (204) |
| `GET /health` | Anyone | 200, for uptime checks |

## Testing

```bash
dotnet test CategoryApi.Tests
```

Runs the unit tests, which need no API key or Google settings and make no API calls.

```bash
npm --prefix web test
```

Runs the UI's component tests, with `fetch` mocked.

```bash
npm --prefix web run lint
```

Lints the UI's code with oxlint.

```bash
(cd web && npx playwright install chromium)   # first run only
npm --prefix web run test:e2e
```

Runs the real UI against the real API, with sign-in and the Jev call stubbed, so it needs no API
key or Google settings and spends no credits.

```bash
CategoryApi/test-images.sh
```

Starts the API with a stub sign-in for local requests, uploads every image in `CategoryApi/test-files/`
and checks Jev's picks against the filename, `<section>__<item>.jpg`. Each result is `PASS` (both
right), `SECTION` (only the section right), `FAIL` (section wrong) or `ERROR`. This makes two
TypeSafe API calls per image, currently 28 in total. It needs only `TYPESAFE_API_KEY`.

Exit codes: 0 all passed, 1 at least one result that isn't `PASS`, 2 build or server startup failed.

## Deploying to Cloud Run

The `Dockerfile` builds one image with the API and the UI. GitHub Actions runs CI on every PR
(`.github/workflows/ci.yml`) and deploys `main` after CI passes (`deploy.yml`). Expect about
$0–2/month at prototype traffic; a $10 budget alert is set up.

One-time setup:

1. Install the [Google Cloud CLI](https://cloud.google.com/sdk/docs/install), run
   `gcloud auth login`, and link a billing account to the project that has the OAuth client.
2. Run `deploy/bootstrap.sh <project-id>`. It asks for the TypeSafe key, the Google client secret
   and the allowed emails the first time, and stores them in Secret Manager. The service starts
   on a placeholder image.
3. Add the printed `https://…run.app/signin-oidc` redirect URI to the Google OAuth client, and add
   each user as a test user on the consent screen.
4. Run the printed `gh variable set` commands, and create a `production` environment under the
   repository's **Settings → Environments**.
5. Push to `main`, or re-run the latest CI run on `main`. The deploy then builds the image, deploys
   it and checks that a signed-out upload gets 401.

To change a secret, such as the allowlist, add a version and re-run the bootstrap script:

```bash
printf '%s' 'you@gmail.com,friend@example.com' | gcloud secrets versions add auth-allowed-emails --data-file=-
deploy/bootstrap.sh <project-id>
```

To roll back, send traffic to an earlier revision:

```bash
gcloud run revisions list --service categoryapi --region us-central1
gcloud run services update-traffic categoryapi --region us-central1 --to-revisions <revision>=100
```

## Notes

- Accepts PNG, JPEG, WebP, GIF and BMP, up to 50 million pixels.
- Image is auto-oriented (Jev ignores EXIF), scaled into 280–1,568 px per side, re-encoded as PNG.
- Image input is experimental on TypeSafe's side ("danger zone"); the SDK sends the opt-in header.
- There's no rate limiting, so every allowed user can spend TypeSafe credits freely.
- Sessions last 8 hours. Outside Development, the session cookie is `Secure`, so the app must be served over HTTPS.

## License

The code is available under the [MIT License](LICENSE). This doesn't cover the images in
`CategoryApi/test-files/`, which keep their own licenses; see [ATTRIBUTION.md](CategoryApi/test-files/ATTRIBUTION.md).
