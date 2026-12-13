# Deployment to Google Cloud Run

**Status:** Repo changes implemented on the `deployment` branch (2026-12-12). Not yet deployed: `bootstrap.sh` hasn't been run, because `gcloud` isn't installed yet. The plan below is the original, so where it and the source differ, the source is correct. Differences:

- `ForwardedHeaders` was already done in the Google sign-in work.
- `bootstrap.sh` creates the service on Google's placeholder image (`us-docker.pkg.dev/cloudrun/container/hello`), so the first deploy needs no local Docker build, and the service URL exists before the first real deploy for the redirect URI. Re-running it reapplies the settings and keeps the current image.
- It asks for missing secrets, takes the client ID from the environment or `CategoryApi/.env`, and mounts the key bucket with `uid`/`gid` 1654, the .NET images' non-root user, so the app can write keys.
- `deploy.yml` runs on `workflow_run` after CI succeeds on a push to `main`, deploys the exact commit CI tested, and is skipped while `vars.GCP_WIF_PROVIDER` is unset, which is the "disabled until bootstrap" switch. The deploy settings are repository variables (`GCP_PROJECT_ID`, `GCP_REGION`, `GCP_WIF_PROVIDER`, `GCP_DEPLOY_SA`); none are secret.
- Static files get `Cache-Control: no-cache` for `index.html` and a year, immutable, for hashed `/assets`, so a deploy never leaves browsers on old assets.
- `HostingTests.cs` covers serving the UI, the cache headers and writing keys to `DATA_PROTECTION_KEYS_PATH`.
- Not verified until it runs against Google Cloud: the `gcloud` flags in `bootstrap.sh` (written from docs, not run), the narrower Cloud Run Developer role, and writing keys through the Cloud Storage mount.

## Context

CategoryApi has no CI or deployment, and it gets only occasional traffic. This plan keeps the code on GitHub, adds CI, and deploys the API and UI as one container on Cloud Run, which charges only while handling requests.

**Order:** merge `google-sso.md` before the first deploy, so the public URL never serves an open `/category`. This plan then supplies the production URL that the Google client needs.

## GitHub or GitLab: stay on GitHub

GitLab has no advantage that matters here, and moving would cost more CI allowance and migration work.

| | GitHub (current) | GitLab.com |
|---|---|---|
| CI cost for this repo | Standard runners free on public repos | 400 compute minutes/month on Free (secondary sources) |
| If the repo goes private | About 2,000 Linux minutes/month on Free | Same 400 minutes; 5-user limit in a top-level group |
| Paid tier | Team, about $4/user/month (secondary sources) | Premium, $29/user/month (secondary sources) |
| Keyless Google Cloud deploys | Official `google-github-actions/auth` and `deploy-cloudrun` actions | Workload Identity Federation, with hand-written token exchange |
| Migration | None | Move repo, remote and PR history, and learn a new CI syntax |

GitLab's stronger points are self-hosting and an all-in-one DevOps suite, and this project needs neither. Revisit if an employer or client requires it. The app and Dockerfile don't depend on the CI system, so only the workflow files and the federation trust settings would change.

## Hosting: Cloud Run

| Setting | Value | Why |
|---|---|---|
| Region | `us-central1` | The deploy action's default, and a low-cost region |
| Billing | Request-based, min instances 0 | Scales to zero when idle |
| Max instances | 2 | Limits runaway cost |
| CPU and memory | 1 vCPU, 1 GiB | Check against large images during rollout |
| Concurrency | 4 | Each upload is buffered in memory and decoded, so the default of 80 could run an instance out of memory |
| Startup CPU boost | On | Shortens .NET cold starts |
| Access | `--allow-unauthenticated` | The app enforces sign-in itself, so Cloud Run must let browsers reach it |

**Upload size:** Cloud Run's 32 MiB HTTP/1 request limit covers the 20 MiB limit plus form overhead.

**Expected cost: about $0-2/month at prototype traffic.** These figures are from memory, because Google's pricing pages didn't load in research, so check them when setting up billing:

- **Cloud Run:** about 180,000 vCPU-seconds, 360,000 GiB-seconds and 2 million requests free each month.
- **Artifact Registry:** about $0.10/GB/month after 0.5 GB free. A cleanup policy keeps only recent images.
- **Secret Manager:** about 6 active versions free, then $0.06 each per month. This plan uses 4, and old versions should be destroyed when values rotate.
- **Cloud Storage:** pennies at most for the small session key files.

A billing account is required even at $0. Add a budget alert at $10. It only notifies you and doesn't stop charges, so max instances is the actual limit.

**Cold starts:** the first request after an idle period will take a few seconds longer. That's accepted for a prototype. Setting min instances to 1 removes the delay but gives up most of the savings.

## Changes to the repo

1. **`Dockerfile` (repo root, multi-stage):**
   - Build `web/` with Node and publish `CategoryApi` with the .NET 10 SDK.
   - Copy `web/dist` into `wwwroot` on `mcr.microsoft.com/dotnet/aspnet:10.0`.
   - Use the standard Ubuntu image rather than chiseled, because Magick.NET has native libraries.
   - Run as non-root on port 8080, Cloud Run's default.
2. **`.dockerignore`:** exclude `.env`, `bin/`, `obj/`, `node_modules/` and `CategoryApi/test-files/`. The `.env` entry is essential, because `Env.TraversePath()` would load one if it ended up in the image.
3. **`CategoryApi/Program.cs`:**
   - Add `UseDefaultFiles` and `UseStaticFiles` so the API serves the UI from one origin. The existing `/category` calls keep working, and the UI still shares only its HTTP contract with the API.
   - Configure `ForwardedHeaders` for `X-Forwarded-Proto` only, clearing known networks, because Google's front end has no fixed address list. Cloud Run keeps the original `Host`, so the redirect URI needs nothing else. The service is reachable only through that front end.
   - If `DATA_PROTECTION_KEYS_PATH` is set, call `PersistKeysToFileSystem` with it, so sessions survive new instances and deploys. No new package is needed.
4. **`deploy/bootstrap.sh` (run once by hand with `gcloud`):** creates the resources below. A short script avoids having to host Terraform state for one service.
   - Enables the required APIs.
   - Artifact Registry repository with a cleanup policy.
   - Private Cloud Storage bucket for session keys, with public access prevented.
   - Runtime and deploy service accounts.
   - Workload Identity pool and GitHub provider.
   - The Cloud Run service with the settings above, its secrets and its bucket mounted at `/keys`.
   - The budget alert.
5. **`.github/workflows/ci.yml`:** runs on PRs and `main`, with no secrets, so fork PRs are safe. Jobs:
   - .NET: `dotnet test`.
   - Web: lint, `test`, `build`.
   - E2E: Playwright against the stubs.
   - Docker: build the image only.
6. **`.github/workflows/deploy.yml`:** runs on `main` after CI passes, in a `production` GitHub Environment. It authenticates with `google-github-actions/auth@v3`, pushes the image tagged with the commit SHA, deploys with `google-github-actions/deploy-cloudrun@v3` passing only the image, so settings from bootstrap are kept, and runs the smoke test.
7. **Docs:** add deploy steps, a rollback section and the Docker build to `CLAUDE.md` and `README.md`. Note in "Changes that span files" that moving `web/` to its own repo would still need a same-origin proxy because of the cookie, and that Cloud Run reserves some paths ending in `z`.

## Security

- **CI credentials:** no stored Google keys. The Workload Identity provider accepts tokens only from `lonelyrobot/jev-prototyping` in the `production` environment. The deploy service account gets:
  - Artifact Registry Writer on this repository.
  - Cloud Run Developer on this service. The action's docs list Cloud Run Admin, which also allows changing who can invoke the service, so try the narrower role first.
  - Service Account User on the runtime account only.
- **Public repo hardening:** pin third-party actions to full commit SHAs, set `permissions` to the minimum per job, and protect `main` with a ruleset requiring CI.
- **Runtime secrets:** `TYPESAFE_API_KEY`, `GOOGLE_CLIENT_SECRET` and `AUTH_ALLOWED_EMAILS` live in Secret Manager and are exposed as environment variables, pinned to numbered versions as Google advises. `GOOGLE_CLIENT_ID` is a plain variable. CI and the repo never see the secrets.
- **Changing the allowlist:** add a secret version and update the service to it. Values are read when an instance starts, so a new revision is needed for a removal to take effect.
- **Runtime service account:** a dedicated account, not the Compute Engine default. It gets Secret Accessor on those three secrets and Storage Object User on the key bucket only.
- **Session keys:** these sit unencrypted at the app level in the bucket, protected by bucket access and Google's default encryption. ASP.NET Core logs a warning about this at startup, which is expected. Anyone who can read the bucket could forge a session, so nothing else gets access. Google's KMS package for this is still alpha, so it isn't used.
- **Environment guard:** the service must not set `ASPNETCORE_ENVIRONMENT`, so it defaults to Production and stub auth can't be enabled.

## Rollout

1. Merge `google-sso.md`, then the repo changes above, with the deploy workflow disabled.
2. Install `gcloud`, which isn't on this machine yet, then create the project, link billing and sign in with `gcloud auth login`. Use the same project as the Google OAuth client. Add the 3 secrets by hand.
3. Run `deploy/bootstrap.sh` to build the first image and create the service.
4. **Early check:** add `https://<service-url>/signin-oidc` to the Google client and sign in. Google's published rules allow this hostname, since `.app` is on the public suffix list, but this hasn't been tried. If it's refused, map a custom domain.
5. Enable the deploy workflow and merge a small change to prove the path.

## Verification

**Automatic smoke test in `deploy.yml`, using no TypeSafe credits:**
- `GET /health` returns 200.
- `GET /` returns the UI.
- `POST /category` with no session returns 401. **The deploy fails if it returns anything else**, which catches an open endpoint.

**Once by hand after the first deploy:**
- A listed account signs in and classifies an image in the browser.
- An unlisted account sees the not-allowed view.
- A session survives a redeploy, which proves key persistence. Cloud Storage FUSE isn't fully POSIX-compliant, so this also confirms key files write correctly through the mount. Each key has its own filename, so its last-write-wins behavior shouldn't affect them.
- A 19 MiB image succeeds and a 21 MiB image gets 413.
- A large image doesn't run the instance out of memory at 1 GiB (check Cloud Logging).
- A bad deploy rolls back with `gcloud run services update-traffic --to-revisions`, and traffic moves to the earlier revision.
- The first request after an idle period succeeds, and the delay is acceptable.

## Sources

- GitHub: [Actions billing](https://docs.github.com/en/billing/concepts/product-billing/github-actions), [`auth` action](https://github.com/google-github-actions/auth), [`deploy-cloudrun` action](https://github.com/google-github-actions/deploy-cloudrun)
- GitLab: [OIDC with Google Cloud](https://docs.gitlab.com/ci/cloud_services/google_cloud/). Pricing is from secondary sources, not GitLab's own page: [cicdcalculator](https://cicdcalculator.com/gitlab-ci-free-tier), [Activepieces](https://www.activepieces.com/blog/gitlab-pricing-in-2026-what-teams-pay)
- Google Cloud: [Cloud Run quotas](https://cloud.google.com/run/quotas), [known issues](https://docs.cloud.google.com/run/docs/known-issues), [secrets](https://docs.cloud.google.com/run/docs/configuring/services/secrets), [Cloud Storage volume mounts](https://docs.cloud.google.com/run/docs/configuring/services/cloud-storage-volume-mounts), [KMS data protection package](https://www.nuget.org/packages/Google.Cloud.AspNetCore.DataProtection.Kms)
- Google: [OAuth redirect URI rules](https://developers.google.com/identity/protocols/oauth2/web-server)
