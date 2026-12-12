# Google SSO

**Status:** Implemented on the `google-sso` branch (2026-12-09). The real Google round trip was verified by hand on 2026-12-12. The plan below is the original, so where it and the source differ, the source is correct. Differences:

- The upload route is `POST /category`, from the item-categories change, rather than `/color`, and the e2e file is `category.spec.ts`.
- The auth setup is in `ColorApi/Auth.cs`, so `Program.cs` only calls `AddAppAuth()` and `MapAuthEndpoints()`.
- `StubAuthHandler` signs in only loopback requests, as a safeguard if `E2E` or `ImageCheck` is ever deployed. `UseForwardedHeaders` trusts only `X-Forwarded-Proto`, so the client IP can't be spoofed past that check.
- In `Testing`, the app registers its real cookie scheme, and the tests make a header-driven `TestAuthHandler` the default for authentication only. Challenges and forbids still go through the cookie events, so the tests cover the real 401/403 behavior.
- The Google settings are read through `IConfiguration`, which still includes the environment and `.env`. That lets the tests pass them with `UseSetting` instead of changing process-wide environment variables while tests run in parallel.
- The auth tests are in `ColorApi.Tests/AuthTests.cs`. The UI's upload logic moved from `App.tsx` to `Classifier.tsx`, and `App.tsx` gained an error view with "Try again" for when the session check can't reach the API.
- `/health` returns the text `ok`.
- Vite turns on `changeOrigin` when a proxy target is a plain string, which made the redirect URI use the API's port. `vite.config.ts` sets `changeOrigin: false` explicitly.
- Publishing the consent screen requires a home page, privacy policy and authorized domain, so local development stays in Testing with test users added. Publish when deploying.

Verified: 47 unit tests, 25 component tests, 3 Playwright tests, lint and build pass, and `test-images.sh` passes 7/7 through `ImageCheck`. With placeholder Google settings, `/auth/login` redirects to Google with PKCE and `scope=openid email`, signed-out uploads get 401 with no redirect, and missing settings stop startup.

## Context

ColorApi has no authentication, CI or deployment. `POST /color` is open, and each call spends TypeSafe credits, so it can't go on the internet as it is. This plan limits access to a named list of Google accounts. `deployment.md` covers CI and hosting on Cloud Run.

**Order:** merge this before the first deploy in `deployment.md`, so the public URL never serves an open `/color`. That plan then supplies the production URL that the Google client needs.

## Decisions

- **Login handled in the app, with a cookie session:** ASP.NET Core runs the OIDC authorization-code flow against Google using `Microsoft.AspNetCore.Authentication.OpenIdConnect`, and tokens never reach the browser. This depends on the UI and API sharing an origin, which `deployment.md` provides.
- **Allowlist in one place:** an `AllowedUser` policy requires a verified email (`email_verified=true`) that is on `AUTH_ALLOWED_EMAILS`, compared case-insensitively. Any Google account can complete login, but only listed ones can use the API.
- **Allowlist kept out of git:** the repo is public and the list holds personal email addresses, so it comes from the environment.
- **Scopes:** `openid email` only. Google doesn't show the unverified-app warning for basic scopes.
- **Consent screen:** External and In production. Testing status would expire each authorization after 7 days, and the allowlist already controls access.

## API changes (`ColorApi/Program.cs`)

Follow the existing `TYPESAFE_API_KEY` pattern: read `GOOGLE_CLIENT_ID`, `GOOGLE_CLIENT_SECRET` and `AUTH_ALLOWED_EMAILS`, and stop at startup if any is missing or the list is empty. Skip this check where stub auth is used.

| Route | Access | Behavior |
|---|---|---|
| `GET /auth/login` | Anonymous | Starts the Google challenge and always returns to `/`, so there's no open redirect |
| `GET /signin-oidc` | Handler | The OIDC callback |
| `GET /auth/me` | Authenticated | `200 {email, allowed}`, or 401 when signed out |
| `POST /auth/logout` | Authenticated | Clears the cookie |
| `POST /color` | `AllowedUser` | Otherwise unchanged |
| `GET /health` | Anonymous | 200, for the deploy smoke test. Not `/healthz`, because Cloud Run reserves some paths ending in `z` |

Details that are easy to get wrong:

- **401/403 instead of a redirect:** .NET 10 only skips the login redirect for known API endpoints, and `/color` uses `Results.Ok` with a form upload, so it may not qualify. Override `OnRedirectToLogin` and `OnRedirectToAccessDenied` to return the status codes, and cover both with tests.
- **Session cookie:** HttpOnly, SameSite=Lax, 8-hour lifetime. In production it is Secure with the `__Host-` prefix. Use `SameAsRequest` in Development, because local dev runs over HTTP.
- **Correlation and nonce cookies:** set both to SameSite=Lax with `ResponseMode=query`. The default of None is rejected on plain-HTTP localhost.
- **CSRF:** `/color` keeps `DisableAntiforgery()`. SameSite=Lax stops the cookie being sent on cross-site POSTs, and the code should say so in a comment.
- **Claims:** set `MapInboundClaims=false`, so `email` and `email_verified` keep their names.
- **Middleware order:** `UseForwardedHeaders` runs first so the redirect URI is `https` behind Cloud Run's front end, then `UseAuthentication`, `UseAuthorization`. Unauthenticated uploads are rejected before the body is read.
- **Removing someone:** the check runs on every request, so removal takes effect when the new list is deployed, even for live sessions.
- **Key persistence:** cookies must survive new instances and deploys. `deployment.md` covers this.

## Stub auth

- **`ColorApi/StubAuthHandler.cs`:** signs every request in as a fixed allowed user.
- **Where it's registered:** like `StubClassifier`, only under exact environment names.

| Environment | Auth | Classifier | Used by |
|---|---|---|---|
| Production, Development | Google | Jev | Real use |
| `E2E` | Stub | Stub | Playwright |
| `ImageCheck` (new) | Stub | Jev | `test-images.sh` |
| `Testing` | Test scheme from `ColorApi.Tests` | Fake | Unit tests |

Without `ImageCheck`, `test-images.sh`, the only check of real Jev behavior, would get a 401 on every image. The script sets `ASPNETCORE_ENVIRONMENT=ImageCheck` on its `dotnet run` line.

## UI changes (`web/`)

- **`src/api.ts`:** add `getSession()`. A 401 from `classify` throws a distinct `SignedOutError`.
- **`src/App.tsx`:** check `/auth/me` on load, then show one of: checking, signed out (a link to `/auth/login`), not allowed (the email, a message and sign out), or the current UI with the email and a sign-out button. `SignedOutError` returns to the signed-out view.
- **`vite.config.ts`:** also proxy `/auth` and `/signin-oidc`. Vite keeps the `Host` header by default, so the redirect URI should come out as `http://localhost:5173/signin-oidc`.

## Tests

- **`ColorEndpointTests.cs`:** add a test scheme to `ColorApiFactory`, driven by a request header, and make its default client an allowed user so existing tests keep their meaning. New cases:
  - No session gets 401, not a redirect.
  - An unlisted user gets 403.
  - A listed user with an unverified email gets 403.
  - Email case doesn't matter.
  - A rejected request never reaches `FakeClassifier`.
  - `/health` is anonymous.
- **`ClassifierRegistrationTests.cs`:** its Production and Development cases start the real host, so set the new variables in its constructor. Add a test that Production and Development use OIDC and never the stub, plus cases for missing config failing at startup.
- **`App.test.tsx`:** mock `/auth/me` and add a test per view, plus a session expiring during an upload.
- **`e2e/color.spec.ts`:** existing tests run through stub auth. Add a signed-out view test with `page.route`.

## Docs

Update `CLAUDE.md` and `README.md` with the new variables, environments, routes and statuses (401/403). Add `/auth` to the "Changes that span files" notes.

## Manual setup

In Google Cloud Console, create a project and a Web OAuth client with redirect URI `http://localhost:5173/signin-oidc`, then put the three values in `.env`. `deployment.md` adds the production URI.

## Verification

```bash
dotnet test ColorApi.Tests
npm --prefix web test && npm --prefix web run test:e2e && npm --prefix web run lint && npm --prefix web run build
ColorApi/test-images.sh    # 8 API calls, still passes without a Google login
```

Then by hand in the dev stack: sign in with a listed account and classify an image, sign in with an unlisted account and see the not-allowed view, and sign out. Also confirm `curl -F image=@ColorApi/test-files/red.jpg localhost:5000/color` returns 401.
