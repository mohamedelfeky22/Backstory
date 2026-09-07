#!/usr/bin/env bash
#
# File discipline guard. See the "File discipline" section of CLAUDE.md.
#
# Two checks, both cheap and both easy to violate without noticing:
#   1. No .go file exceeds the hard line limit. Past that, split by
#      responsibility -- never by line count.
#   2. No file carries a name that means "assorted things live here".
#      util.go and helpers.go are where unrelated code goes to hide.
#
# Exits non-zero on any violation so it can gate `make lint`.

set -euo pipefail

HARD_LIMIT=500
SOFT_LIMIT=300
BANNED_NAMES=(util.go utils.go helper.go helpers.go common.go misc.go shared.go)

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$repo_root"

violations=0
warnings=0

# --- 1. Size ---------------------------------------------------------------
while IFS= read -r file; do
    lines=$(wc -l < "$file" | tr -d '[:space:]')

    if [ "$lines" -gt "$HARD_LIMIT" ]; then
        printf 'ERROR  %s: %s lines (hard limit %s)\n' "$file" "$lines" "$HARD_LIMIT"
        printf '       Split by responsibility. A file whose name you cannot state\n'
        printf '       in one noun is doing too much.\n'
        violations=$((violations + 1))
    elif [ "$lines" -gt "$SOFT_LIMIT" ]; then
        printf 'warn   %s: %s lines (soft limit %s)\n' "$file" "$lines" "$SOFT_LIMIT"
        warnings=$((warnings + 1))
    fi
done < <(find . -type f -name '*.go' -not -path './vendor/*' -not -path './.git/*')

# --- 2. Names --------------------------------------------------------------
for banned in "${BANNED_NAMES[@]}"; do
    while IFS= read -r file; do
        printf 'ERROR  %s: banned filename "%s"\n' "$file" "$banned"
        printf '       Name the file after the one concept it holds.\n'
        violations=$((violations + 1))
    done < <(find . -type f -name "$banned" -not -path './vendor/*' -not -path './.git/*')
done

# --- Result ----------------------------------------------------------------
if [ "$warnings" -gt 0 ]; then
    printf '\n%s file(s) over the soft limit of %s lines.\n' "$warnings" "$SOFT_LIMIT"
fi

if [ "$violations" -gt 0 ]; then
    printf '\nFAILED: %s file discipline violation(s).\n' "$violations"
    exit 1
fi

printf 'File discipline: OK\n'
