#!/usr/bin/env bash
# Creates the Google Cloud resources for CategoryApi, once, by hand. Safe to re-run: existing
# resources are kept, and the Cloud Run service is updated to the settings here.
#
#   gcloud auth login
#   deploy/bootstrap.sh <project-id>
#
# Use the project that has the Google OAuth client, with billing linked. The script asks for any
# secret that doesn't exist yet. The service starts on Google's placeholder image; the GitHub deploy
# workflow replaces it. See docs/plans/deployment.md.

set -euo pipefail

PROJECT=${1:?usage: deploy/bootstrap.sh <project-id>}
REGION=${REGION:-us-central1}
GITHUB_REPO=${GITHUB_REPO:-lonelyrobot/jev-prototyping}
SERVICE=categoryapi
REPO=categoryapi                    # Artifact Registry repository
BUCKET=${BUCKET:-$PROJECT-categoryapi-keys}
POOL=github
PROVIDER=jev-prototyping
RUN_SA=categoryapi-run@$PROJECT.iam.gserviceaccount.com
DEPLOY_SA=categoryapi-deploy@$PROJECT.iam.gserviceaccount.com
APP_UID=1654                        # the non-root user in the .NET images
SECRETS=(typesafe-api-key google-client-secret auth-allowed-emails)

step() { printf '\n== %s\n' "$*"; }
exists() { "$@" >/dev/null 2>&1; }
# For calls on something just created or enabled, which Google can take a few minutes to accept.
retry() { for _ in {1..17}; do "$@" 2>/dev/null && return; sleep 10; done; "$@"; }

gcloud config set project "$PROJECT" >/dev/null
PROJECT_NUMBER=$(gcloud projects describe "$PROJECT" --format='value(projectNumber)')
BILLING=$(gcloud billing projects describe "$PROJECT" --format='value(billingAccountName)')
[[ -n $BILLING ]] || { echo "Link a billing account to $PROJECT first." >&2; exit 1; }

step "Enabling APIs"
gcloud services enable run.googleapis.com artifactregistry.googleapis.com secretmanager.googleapis.com \
  iam.googleapis.com iamcredentials.googleapis.com sts.googleapis.com storage.googleapis.com \
  billingbudgets.googleapis.com
# A newly enabled API can take a few minutes to work, even though the enable call has returned.
for _ in {1..30}; do
  exists gcloud artifacts repositories list --location="$REGION" && break
  echo "Waiting for the newly enabled APIs to start working..."
  sleep 10
done

step "Artifact Registry repository, keeping the 10 newest images"
exists gcloud artifacts repositories describe "$REPO" --location="$REGION" ||
  gcloud artifacts repositories create "$REPO" --location="$REGION" --repository-format=docker
policy=$(mktemp)
trap 'rm -f "$policy"' EXIT
cat >"$policy" <<'EOF'
[
  {"name": "keep-newest", "action": {"type": "Keep"}, "mostRecentVersions": {"keepCount": 10}},
  {"name": "delete-older", "action": {"type": "Delete"}, "condition": {"olderThan": "30d"}}
]
EOF
gcloud artifacts repositories set-cleanup-policies "$REPO" --location="$REGION" --policy="$policy" --no-dry-run

step "Private bucket for session keys"
exists gcloud storage buckets describe "gs://$BUCKET" ||
  gcloud storage buckets create "gs://$BUCKET" --location="$REGION" \
    --uniform-bucket-level-access --public-access-prevention

step "Service accounts"
exists gcloud iam service-accounts describe "$RUN_SA" ||
  gcloud iam service-accounts create categoryapi-run --display-name="CategoryApi runtime"
exists gcloud iam service-accounts describe "$DEPLOY_SA" ||
  gcloud iam service-accounts create categoryapi-deploy --display-name="CategoryApi deploys from GitHub"

step "Secrets"
for name in "${SECRETS[@]}"; do
  if ! exists gcloud secrets describe "$name"; then
    read -rsp "Value for $name: " value && echo
    [[ -n $value ]] || { echo "$name can't be empty." >&2; exit 1; }
    printf '%s' "$value" | gcloud secrets create "$name" --replication-policy=automatic --data-file=-
  fi
  gcloud secrets add-iam-policy-binding "$name" --member="serviceAccount:$RUN_SA" \
    --role=roles/secretmanager.secretAccessor --condition=None >/dev/null
done
# Pinned to numbered versions, as Google advises. To change one, add a version and re-run this.
latest() { gcloud secrets versions list "$1" --filter=state=enabled --sort-by=~createTime --limit=1 --format='value(name)' | sed 's#.*/##'; }

gcloud storage buckets add-iam-policy-binding "gs://$BUCKET" --member="serviceAccount:$RUN_SA" \
  --role=roles/storage.objectUser >/dev/null

# The client ID isn't secret: from the environment, else the local .env, else asked for.
CLIENT_ID=${GOOGLE_CLIENT_ID:-}
env_file=$(dirname "$0")/../CategoryApi/.env
if [[ -z $CLIENT_ID && -f $env_file ]]; then
  CLIENT_ID=$(sed -n 's/^GOOGLE_CLIENT_ID=//p' "$env_file" | head -1)
fi
if [[ -z $CLIENT_ID ]]; then
  read -rp "Google OAuth client ID: " CLIENT_ID
fi

step "Cloud Run service"
# Without ASPNETCORE_ENVIRONMENT, the app runs as Production, so stub sign-in can't be enabled.
image=$(gcloud run services describe "$SERVICE" --region="$REGION" \
  --format='value(spec.template.spec.containers[0].image)' 2>/dev/null || true)
gcloud run deploy "$SERVICE" --region="$REGION" \
  --image="${image:-us-docker.pkg.dev/cloudrun/container/hello}" \
  --service-account="$RUN_SA" \
  --allow-unauthenticated \
  --execution-environment=gen2 \
  --cpu=1 --memory=1Gi --concurrency=4 --min-instances=0 --max-instances=2 --cpu-boost \
  --port=8080 \
  --set-env-vars="GOOGLE_CLIENT_ID=$CLIENT_ID,DATA_PROTECTION_KEYS_PATH=/keys" \
  --set-secrets="TYPESAFE_API_KEY=typesafe-api-key:$(latest typesafe-api-key),GOOGLE_CLIENT_SECRET=google-client-secret:$(latest google-client-secret),AUTH_ALLOWED_EMAILS=auth-allowed-emails:$(latest auth-allowed-emails)" \
  --add-volume="name=keys,type=cloud-storage,bucket=$BUCKET,mount-options=uid=$APP_UID;gid=$APP_UID" \
  --add-volume-mount="volume=keys,mount-path=/keys"
URL=$(gcloud run services describe "$SERVICE" --region="$REGION" --format='value(status.url)')

step "GitHub Actions access (no stored keys)"
exists gcloud iam workload-identity-pools describe "$POOL" --location=global ||
  gcloud iam workload-identity-pools create "$POOL" --location=global --display-name="GitHub Actions"
# Only this repository's jobs in its production environment can get a token.
exists gcloud iam workload-identity-pools providers describe "$PROVIDER" --location=global --workload-identity-pool="$POOL" ||
  gcloud iam workload-identity-pools providers create-oidc "$PROVIDER" --location=global \
    --workload-identity-pool="$POOL" --display-name="$GITHUB_REPO" \
    --issuer-uri=https://token.actions.githubusercontent.com \
    --attribute-mapping='google.subject=assertion.sub,attribute.repository=assertion.repository,attribute.environment=assertion.environment' \
    --attribute-condition="assertion.repository == '$GITHUB_REPO' && assertion.environment == 'production'"
# The token's subject starts with repo:OWNER/REPO, or with OWNER@ID/REPO@ID when the repository uses
# GitHub's immutable subjects. Ask GitHub which, unless GITHUB_SUB_PREFIX is set.
SUB_PREFIX=${GITHUB_SUB_PREFIX:-$(gh api "repos/$GITHUB_REPO/actions/oidc/customization/sub" --jq ".sub_claim_prefix // \"repo:$GITHUB_REPO\"")} ||
  { echo "Can't read $GITHUB_REPO's token subject with gh. Set GITHUB_SUB_PREFIX, e.g. repo:$GITHUB_REPO." >&2; exit 1; }
retry gcloud iam service-accounts add-iam-policy-binding "$DEPLOY_SA" --role=roles/iam.workloadIdentityUser \
  --member="principal://iam.googleapis.com/projects/$PROJECT_NUMBER/locations/global/workloadIdentityPools/$POOL/subject/$SUB_PREFIX:environment:production" >/dev/null

# The narrowest roles that deploy: push to this repository, update this service, run it as RUN_SA.
gcloud artifacts repositories add-iam-policy-binding "$REPO" --location="$REGION" \
  --member="serviceAccount:$DEPLOY_SA" --role=roles/artifactregistry.writer >/dev/null
gcloud run services add-iam-policy-binding "$SERVICE" --region="$REGION" \
  --member="serviceAccount:$DEPLOY_SA" --role=roles/run.developer >/dev/null
gcloud iam service-accounts add-iam-policy-binding "$RUN_SA" \
  --member="serviceAccount:$DEPLOY_SA" --role=roles/iam.serviceAccountUser >/dev/null

step "Budget alert at \$10 (notifies only; max instances is the real limit)"
# Assigned first, so a failed lookup stops the script instead of creating a second budget.
budgets=$(retry gcloud billing budgets list --billing-account="${BILLING#billingAccounts/}" \
  --filter='displayName="CategoryApi"' --format='value(name)')
if [[ -z $budgets ]]; then
  gcloud billing budgets create --billing-account="${BILLING#billingAccounts/}" --display-name=CategoryApi \
    --budget-amount=10USD --filter-projects="projects/$PROJECT" \
    --threshold-rule=percent=0.5 --threshold-rule=percent=0.9 --threshold-rule=percent=1.0
fi

cat <<EOF

Done. Service: $URL

1. Add this redirect URI to the Google OAuth client:
     $URL/signin-oidc
2. Set the GitHub variables the deploy workflow uses (none are secret):
     gh variable set GCP_PROJECT_ID --body "$PROJECT"
     gh variable set GCP_REGION --body "$REGION"
     gh variable set GCP_WIF_PROVIDER --body "projects/$PROJECT_NUMBER/locations/global/workloadIdentityPools/$POOL/providers/$PROVIDER"
     gh variable set GCP_DEPLOY_SA --body "$DEPLOY_SA"
3. Create the "production" environment in the repository's settings, then push to main or
   re-run the latest CI run on main to deploy.
EOF
