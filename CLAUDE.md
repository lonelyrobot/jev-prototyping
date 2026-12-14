# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Overview

CategoryApi is a prototype .NET 10 Minimal API. Its main endpoint, `POST /category`, sends an uploaded image to TypeSafe's Jev model and returns which thrift-store section the item in it belongs in and what type of item it is, each with its probabilities, as JSON. The sections and item types are a two-level tree in `CategoryApi/taxonomy.json`. Only signed-in Google accounts on an allowlist can use it. The code is in `CategoryApi/`, and the unit tests are in `CategoryApi.Tests/`. `web/` is a React SPA for trying the API: sign in, drop in an image and see the results. It shares only the HTTP contract with the API, so it can move to its own repo later with `git subtree split --prefix=web`.

## Commands

Run these from the repo root. `dotnet run` needs `TYPESAFE_API_KEY`, `GOOGLE_CLIENT_ID`, `GOOGLE_CLIENT_SECRET` and `AUTH_ALLOWED_EMAILS` (comma-separated), set in the environment or in a `.env` file; a real environment variable takes precedence. `test-images.sh` only needs `TYPESAFE_API_KEY`.

```bash
dotnet build CategoryApi           # no API call
dotnet test CategoryApi.Tests      # unit tests; no API key or API calls
dotnet run --project CategoryApi   # start the API; uploads need a signed-in session, so use the UI
CategoryApi/test-images.sh         # start the API and run all test images (two API calls per image, currently 28)

npm --prefix web install          # first run only
(cd web && npx playwright install chromium)   # first run only, for test:e2e
npm --prefix web run dev          # start the UI; each image dropped makes two API calls
npm --prefix web test             # component tests; no API key or API calls
npm --prefix web run test:e2e     # real UI and API with stub auth and classifier; no API key or credits
npm --prefix web run build        # type-check and build
npm --prefix web run lint         # lint the UI; lint:fix applies automatic fixes

docker build -t categoryapi .     # the deployed image: API plus built UI on port 8080
```

To run a single unit test, use `dotnet test CategoryApi.Tests --filter <TestName>`.

`web/` is linted with oxlint (`web/.oxlintrc.json`), and warnings fail the run. The .NET code has no linter. `web/` doesn't use ESLint with `typescript-eslint` because that package requires `typescript <6.1.0` and this project is on TypeScript 7, so check its peer range before switching.

`dotnet run` only finds `.env` if it's in the current directory or a parent, so run from `CategoryApi/` if that's where it is.

Port 5000 is the API's default, and macOS's AirPlay Receiver can also listen on it. If the UI reports it can't reach the API, use another port:

```bash
dotnet run --project CategoryApi --urls http://localhost:5098
API_URL=http://localhost:5098 npm --prefix web run dev
```

Google only redirects back to registered URIs, so the Google OAuth client must list `http://localhost:<ui-port>/signin-oidc` for the port Vite runs on (5173 by default).

## How it works

- **`Program.cs`:** startup and the endpoint. It loads `taxonomy.json` at startup, runs `ImagePreparer`, calls the classifier, sorts both probability lists and maps errors to HTTP statuses. It also serves the built UI from `wwwroot` when present (only in the Docker image), with `no-cache` on `index.html` and long caching on hashed `/assets`, and stores cookie keys in `DATA_PROTECTION_KEYS_PATH` when set.
- **`Auth.cs`:** sign-in and access. Google OIDC (authorization code, `openid email` scopes) signs the user into an 8-hour session cookie. The `AllowedUser` policy requires a verified email on `AUTH_ALLOWED_EMAILS`, compared case-insensitively, and is checked on every request. Signed-out requests get 401 and unlisted users 403, never a redirect. It also maps `/auth/login`, `/auth/me`, `/auth/logout` and `/health`.
- **`StubAuthHandler.cs`:** signs loopback requests in as a fixed allowed user, so local test runs need no Google login.
- **`ImagePreparer.cs`:** treats uploads as untrusted. It checks the format and pixel count before decoding, auto-orients the image (Jev ignores EXIF), scales it to 280–1,568 px per side, and re-encodes it as PNG. It throws `BadImageException` if the aspect ratio is too extreme to fit both limits.
- **`Taxonomy.cs`:** loads and checks `taxonomy.json`: sections, each with item types, every key unique across the tree, filename-safe and without `__`, and 1–255 options per level (TypeSafe's Choice limit). A bad file stops the app at startup.
- **`JevClassifier.cs`:** implements `IImageClassifier` by walking the tree, as TypeSafe recommends: one Choice question over the sections, then one over the chosen section's items only, so two calls per image. Each option's text is `<label>: <description>`. Both calls send the image through `RequestOptions` to the pinned model (`Model` constant). It converts `TypeSafeApiException` to `ClassifierException`. The call itself is the virtual `AskAsync`, which `JevClassifierTests` overrides.
- **`StubClassifier.cs`:** returns a fixed result. `Program.cs` registers it instead of `JevClassifier` only when `ASPNETCORE_ENVIRONMENT=E2E`.
- **`web/`:** `App.tsx` checks the session and shows the signed-out, not-allowed or signed-in view. `Classifier.tsx` holds the upload state, `api.ts` the requests and error messages, and `DropZone.tsx` and `Results.tsx` the UI. `Results.tsx` shows the item and its section, then bars for the section's item types and for all sections. When results appear, `scroll.ts` scrolls them into view over about a second (not at all if already visible, instantly with reduced motion). In development, Vite proxies `/category`, `/auth` and `/signin-oidc` to the API (`API_URL`), so the API needs no CORS and the cookie is same-origin.

Each environment gets this sign-in and classifier. They're matched by exact name, so any other name gets Google.

| `ASPNETCORE_ENVIRONMENT` | Sign-in | Classifier | Used by |
|---|---|---|---|
| Production, Development | Google | Jev | Real use |
| `E2E` | Stub | Stub | Playwright |
| `ImageCheck` | Stub | Jev | `test-images.sh` |
| `Testing` | `TestAuthHandler` from the tests | Fake | Unit tests |

Never deploy with `E2E` or `ImageCheck`.

HTTP statuses: 200 ok, 400 bad image, 401 signed out, 403 not on the allowlist or email unverified, 413 upload over 20 MiB, 502 TypeSafe API error (details are only logged). A missing API key or Google setting stops the app at startup. `test-images.sh` exit codes: 0 all passed, 1 at least one wrong pick or error, 2 build or server startup failed.

## Deployment

One container (`Dockerfile`) on Google Cloud Run, serving the API and UI from one origin. See `docs/plans/deployment.md` for the reasoning.

- **`deploy/bootstrap.sh <project-id>`:** run once by hand with `gcloud`. Creates the registry, the session-key bucket (mounted at `/keys`), service accounts, secrets, keyless GitHub access and the service with all its settings. Re-running it keeps existing resources and reapplies the service settings.
- **`.github/workflows/ci.yml`:** .NET tests, web lint/test/build, Playwright and a Docker build, on PRs and `main`. No secrets.
- **`.github/workflows/deploy.yml`:** after CI passes on a push to `main`, builds and pushes the image, deploys only the image (other settings stay as bootstrap set them) and smoke-tests `/health`, `/` and a 401 from a signed-out `POST /category`. It's skipped until the `GCP_*` repository variables exist.
- **Secrets:** `TYPESAFE_API_KEY`, `GOOGLE_CLIENT_SECRET` and `AUTH_ALLOWED_EMAILS` are in Secret Manager, pinned to numbered versions. To change one, add a secret version and re-run `bootstrap.sh`, which deploys a revision using the newest versions.
- **Rollback:** `gcloud run services update-traffic categoryapi --region us-central1 --to-revisions <revision>=100`.
- The service must never set `ASPNETCORE_ENVIRONMENT`, so it runs as Production.

## Testing

- **Unit tests:** these replace `IImageClassifier` with `FakeClassifier` through `WebApplicationFactory`, so they never call TypeSafe. They generate images in memory and don't use `test-files/`. `TestAuthHandler` signs requests in from the `X-Test-Email` header, while challenges and forbids still go through the app's cookie rules, so the 401/403 behavior is what's tested. `CategoryApiFactory.CreateSignedInClient()` is an allowed user. Settings are passed with `UseSetting`, not environment variables, because tests run in parallel.
- **`test-images.sh`:** the only check of real Jev behavior, so results depend on the model. It runs in `ImageCheck`, needs `curl` and `jq`, and uses port 5099 unless `TEST_IMAGES_PORT` is set.
- **Component tests (`web/src/App.test.tsx`):** these mock `fetch`, routed by URL, so they can't catch a contract mismatch with the API.
- **Playwright (`web/e2e/`):** real UI, Vite proxy and API, with stub auth, `StubClassifier` and a dummy key. It uses ports 5097 and 5174 and never reuses a running server, so it fails if either port is in use. Drops are simulated, because Playwright can't drag from the operating system. The signed-out view is tested by faking `/auth/me` with `page.route`.
- **Hosting tests (`HostingTests.cs`):** a factory with a temporary `wwwroot` and key folder checks the UI is served with the right caching and that cookie keys are written to `DATA_PROTECTION_KEYS_PATH`.
- **Not covered automatically:** the real Google round trip and the upload size limit, a Kestrel setting that `WebApplicationFactory`'s test server doesn't apply. On Cloud Run, check both by hand, plus a session surviving a redeploy.

## Changes that span files

- **Response format:** `{section, item}`, each `{key, label, confidence, probabilities: [{key, label, probability}]}`. `test-images.sh` reads `.section.key`, `.item.key` and both confidences, and the endpoint tests check the same fields. `web/src/api.ts` and the Playwright tests also depend on them. Renaming a property of `ClassifiedItem`, `LevelResult` or `KeyProbability` can break all of these. Changing the route also means updating `web/vite.config.ts`.
- **Auth routes:** `web/src/api.ts` calls `/auth/me` (`{email, allowed}`, or 401) and `/auth/logout`, links to `/auth/login`, and treats a 401 from `/category` as an ended session. `web/vite.config.ts` proxies `/auth` and `/signin-oidc`, and `StubAuthHandler.Email` appears in the Playwright tests.
- **Sections and item types:** edit `CategoryApi/taxonomy.json`; the descriptions are what Jev sees, so a wrong pick usually means a description to sharpen. Test images are named `test-files/<section>__<item>.jpg` with keys from the file, and only `.jpg` files are picked up. `web/src/sections.ts` has an icon and accent color for each section key, and unknown keys get a neutral one; labels come from the API. `StubClassifier`'s keys and labels must exist in the file (`TaxonomyTests` checks this).
- **Upload limits:** the accepted formats and the 20 MiB limit are duplicated in `web/src/api.ts`. The server is the authority.
- **502 messages:** `web/src/api.ts` treats a 502 with a problem `detail` as a model error, and any other 502 as an unreachable API, because Vite's proxy returns 502 when the API is down. Keep the `detail` in the API's 502 response.
- **Deploy contract:** `deploy.yml`'s smoke test expects `/health` to return `ok`, `/` to contain `<div id="root">`, and a signed-out upload to get 401. The `Dockerfile` copies `web/dist` into `wwwroot`. Moving `web/` to its own repo would still need it served from the API's origin (or a same-origin proxy), because of the session cookie. Cloud Run reserves some paths ending in `z`, so don't add routes like `/healthz`.
- **Test images:** these aren't covered by the repo's MIT license. Credit any added image in `CategoryApi/test-files/ATTRIBUTION.md`.

## SDK caveats

- `tryAGI.TypeSafeAI` is a community SDK. SDK docs: https://tryagi.github.io/TypeSafeAI/
- The Web SDK imports `System.Net.Http.Json`, which also defines `JsonContent`, so `JevClassifier.cs` needs its alias for the TypeSafe type.
- Image input is experimental on TypeSafe's side ("danger zone"). The SDK sends the required opt-in header.
