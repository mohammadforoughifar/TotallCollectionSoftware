#!/usr/bin/env bash
# HRM-GitHub push helper — NO token is stored in this file.
# Usage:  GH_TOKEN=ghp_xxx ./push-to-github.sh "commit message"
# Or run interactively and paste the token when prompted.
set -euo pipefail

REPO_SLUG="mohammadforoughifar/TotallCollectionSoftware"
BRANCH="${BRANCH:-arena/hrm-advanced-2026-12-05}"
MSG="${1:-feat(hrm): سنوات، تضمین قراردادی/طب کار و ناوبری ۱۶ بخشی}"

if [ -z "${GH_TOKEN:-}" ]; then
  read -r -s -p "GitHub token: " GH_TOKEN; echo
fi

cd "$(dirname "$0")"
git add -A
git -c user.name="mohammadforoughifar" \
    -c user.email="75264376+mohammadforoughifar@users.noreply.github.com" \
    commit -m "$MSG" --allow-empty

# push using an ephemeral credential helper so the token never lands in .git/config
git -c credential.helper='!f(){ echo "username=mohammadforoughifar"; echo "password=$GH_TOKEN"; }; f' \
    push "https://github.com/${REPO_SLUG}.git" "HEAD:refs/heads/${BRANCH}"

echo "Pushed to branch: ${BRANCH}"
echo "Open a PR: https://github.com/${REPO_SLUG}/compare/main...${BRANCH}?expand=1"
