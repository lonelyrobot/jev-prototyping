#!/usr/bin/env bash
# Starts the API, uploads every test-files/<section>__<item>.jpg and checks that Jev picks both.
# Usage:  ./test-images.sh
# Requires curl and jq. Makes two TypeSafe API calls per image (section, then item). Needs no Google settings.
# Results: PASS both right, SECTION only the section right, FAIL section wrong, ERROR no answer.
# Exit codes: 0 all passed, 1 at least one non-PASS, 2 build or server startup failed.

set -u
cd "$(dirname "$0")" # the API looks for .env starting from the current directory

if ! build_output=$(dotnet build --nologo -v quiet 2>&1); then
    echo "$build_output" >&2
    exit 2
fi

port=${TEST_IMAGES_PORT:-5099}
url="http://127.0.0.1:$port"
server_log=$(mktemp)

# ImageCheck signs local requests in as a stub user, so this needs no Google login. Jev is still real.
ASPNETCORE_ENVIRONMENT=ImageCheck dotnet run --no-build --no-launch-profile --urls "$url" >"$server_log" 2>&1 &
server_pid=$!

cleanup() {
    kill "$server_pid" 2>/dev/null
    wait "$server_pid" 2>/dev/null
    rm -f "$server_log"
}
trap cleanup EXIT

# Any HTTP response means the server is up. GET on this POST-only route returns 405.
ready=false
for _ in $(seq 1 60); do
    if ! kill -0 "$server_pid" 2>/dev/null; then
        break
    fi
    if curl -s -o /dev/null "$url/category"; then
        ready=true
        break
    fi
    sleep 0.5
done

if [ "$ready" != true ]; then
    echo "Server didn't start:" >&2
    cat "$server_log" >&2
    exit 2
fi

passed=0
failed=0

for image in test-files/*.jpg; do
    [ -e "$image" ] || continue
    name=$(basename "$image" .jpg)
    expected_section=${name%%__*}
    expected_item=${name#*__}

    body=$(mktemp)
    status=$(curl -s -o "$body" -w '%{http_code}' -F "image=@$image" "$url/category")

    if [ "$status" = 200 ]; then
        section=$(jq -r .section.key "$body")
        item=$(jq -r .item.key "$body")
        if [ "$section" != "$expected_section" ]; then
            result=FAIL
        elif [ "$item" != "$expected_item" ]; then
            result=SECTION
        else
            result=PASS
        fi
        detail=$(jq -r '"\(.section.key) \(.section.confidence * 100 | round)%  /  \(.item.key) \(.item.confidence * 100 | round)%"' "$body")
    else
        result=ERROR
        detail="HTTP $status: $(jq -r '.detail // empty' "$body" 2>/dev/null)"
    fi
    rm -f "$body"

    printf '%-7s  %-40s  %s\n' "$result" "$name" "$detail"

    if [ "$result" = PASS ]; then
        passed=$((passed + 1))
    else
        failed=$((failed + 1))
    fi
done

total=$((passed + failed))
echo
echo "$passed/$total passed"

if grep -q '^fail:' "$server_log"; then
    echo
    echo "Server errors:" >&2
    grep -A 3 '^fail:' "$server_log" | cut -c1-400 >&2
fi

if [ "$total" -eq 0 ]; then
    echo "No images found in test-files/." >&2
    exit 1
fi

[ "$failed" -eq 0 ]
