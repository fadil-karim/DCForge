#!/usr/bin/env bash
# Publish this commit as its GitHub release. The build workflow runs it as
# the last step of a push to main, once the build, the tests, the dialog
# check and the installer trial of that run have passed (CLAUDE.md, "Release
# flow"):
#
#   tag     the version in version.txt, put on this commit
#   words   release.txt (tools/release-text.sh)
#   files   dist/DCAutomate-Setup.exe and dist/DCAutomate.zip - the ones this run
#           built and tried out - and dist/DCAccelerate.zip and
#           dist/DCForge.zip, the package once more under each name copies
#           installed before the renames look for
#
#   tools/publish-release.sh            publish
#   tools/publish-release.sh --dry-run  everything but the publishing; the
#                                       workflow does this on every other branch
#
# Needs gh with GH_TOKEN, and GITHUB_REPOSITORY and GITHUB_SHA, as a workflow
# job has them.
set -u
cd "$(dirname "$0")/.."

dry=0
case "${1:-}" in
  "") ;;
  --dry-run) dry=1 ;;
  *) echo "usage: tools/publish-release.sh [--dry-run]" >&2; exit 2 ;;
esac

stop() {
  echo "$1" >&2
  [ "${GITHUB_ACTIONS:-}" = "true" ] && echo "::error::$1"
  exit 1
}
say() {
  echo "$1"
  [ "${GITHUB_ACTIONS:-}" = "true" ] && echo "::notice::$1"
  return 0
}

repo="${GITHUB_REPOSITORY:?GITHUB_REPOSITORY is not set}"
sha="${GITHUB_SHA:?GITHUB_SHA is not set}"
tag=$(tr -d ' \r\n' < version.txt)

tools/release-text.sh || exit 1
title=$(tools/release-text.sh --title)
body=$(mktemp)
trap 'rm -f "$body"' EXIT
tools/release-text.sh --body > "$body"

for f in dist/DCAutomate-Setup.exe dist/DCAutomate.zip dist/DCAccelerate.zip dist/DCForge.zip; do
  [ -s "$f" ] || stop "$f is not there - the builds of this run were not fetched"
done
for f in dist/DCAccelerate.zip dist/DCForge.zip; do
  cmp -s dist/DCAutomate.zip "$f" \
    || stop "$f is not the same package as dist/DCAutomate.zip"
done

# Is this version out already? Its tag names the commit it was published from.
tagged=""
if out=$(gh api "repos/$repo/git/ref/tags/$tag" 2>&1); then
  tagged=$(gh api "repos/$repo/commits/tags/$tag" --jq .sha) \
    || stop "Could not read the commit tag $tag points at"
elif ! printf '%s' "$out" | grep -q "HTTP 404"; then
  stop "Could not ask GitHub about tag $tag: $out"
fi

if [ -n "$tagged" ] && [ "$tagged" != "$sha" ]; then
  if [ $dry -eq 1 ]; then
    echo "Nothing to publish from here: $tag is out already (from ${tagged:0:7})."
    echo "The next push to main needs the next version in version.txt and release.txt."
    exit 0
  fi
  stop "version.txt still says $tag, which was released from ${tagged:0:7}. A push to main needs the next version in version.txt and release.txt."
fi

if [ -n "$tagged" ] && gh api "repos/$repo/releases/tags/$tag" >/dev/null 2>&1; then
  say "Release $tag is out already, from this commit - nothing to publish."
  exit 0
fi

if [ $dry -eq 1 ]; then
  echo "Would publish $tag - $title"
  echo
  cat "$body"
  echo
  ls -l dist/DCAutomate-Setup.exe dist/DCAutomate.zip dist/DCAccelerate.zip dist/DCForge.zip
  exit 0
fi

# A run that stopped half way leaves a draft behind; start clean.
for id in $(gh api "repos/$repo/releases?per_page=100" \
              --jq ".[] | select(.draft and .tag_name == \"$tag\") | .id"); do
  gh api -X DELETE "repos/$repo/releases/$id" >/dev/null \
    || stop "Could not remove the unfinished draft of $tag"
done

# gh keeps the release a draft until the files are up, so it is never seen
# without them; Install Update offers it from that moment.
gh release create "$tag" dist/DCAutomate-Setup.exe dist/DCAutomate.zip dist/DCAccelerate.zip dist/DCForge.zip \
    --repo "$repo" --target "$sha" --title "$title" --notes-file "$body" \
  || stop "Publishing $tag failed - run the failed job again, or publish it by hand (the release workflow then attaches the files)"

attached=$(gh api "repos/$repo/releases/tags/$tag" --jq '[.assets[].name] | sort | join(", ")') \
  || stop "Release $tag was created but cannot be read back"
[ "$attached" = "DCAccelerate.zip, DCAutomate-Setup.exe, DCAutomate.zip, DCForge.zip" ] \
  || stop "Release $tag is out but carries '$attached' instead of the setup and the package under its three names"
say "Published $tag - $title ($attached)"
