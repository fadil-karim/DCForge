#!/usr/bin/env bash
# The words a release is published with: release.txt at the repository root,
# in the shape CLAUDE.md gives ("Release flow") -
#
#   Tag: v1.4  -  Title: <the release's name>
#   Description: <its text; published as one paragraph, however it is wrapped>
#
#   tools/release-text.sh            check it and say what it holds
#   tools/release-text.sh --title    print the title
#   tools/release-text.sh --body     print the description
#
# The tag has to be the version in version.txt: a version raised without new
# words, or new words without the version, stops here and not on the release
# page. tools/check.sh runs the check, so every push is held to it.
set -u
cd "$(dirname "$0")/.."

bad() {
  echo "Release text: $1" >&2
  [ "${GITHUB_ACTIONS:-}" = "true" ] && echo "::error file=release.txt::$1"
  exit 1
}

[ -f release.txt ] || bad "release.txt is missing"
version=$(tr -d ' \r\n' < version.txt)
first=$(sed -n '1p' release.txt | tr -d '\r')
rest=$(sed '1d' release.txt | tr -d '\r')

case "$first" in
  "Tag: "*"Title:"*) ;;
  *) bad "line 1 of release.txt has to read 'Tag: <version>  -  Title: <title>'" ;;
esac
tag=$(printf '%s\n' "$first" | awk '{ print $2 }')
# everything after the first "Title:", without the spaces around it
title=$(printf '%s\n' "$first" \
  | awk '{ i = index($0, "Title:"); s = substr($0, i + 6); gsub(/^[ \t]+|[ \t]+$/, "", s); print s }')

case "$rest" in
  "Description: "*) ;;
  *) bad "line 2 of release.txt has to start with 'Description: '" ;;
esac
# one paragraph: wrapped lines are joined, blank ones dropped
body=$(printf '%s\n' "${rest#Description: }" \
  | awk 'NF { $1 = $1; printf "%s%s", sep, $0; sep = " " } END { if (sep != "") print "" }')

[ "$tag" = "$version" ] \
  || bad "release.txt is for $tag but version.txt says $version - the two change together"
[ -n "$title" ] || bad "release.txt has no title"
[ -n "$body" ] || bad "release.txt has no description"

case "${1:-}" in
  --title) printf '%s\n' "$title" ;;
  --body) printf '%s\n' "$body" ;;
  "") echo "Release text: ok ($tag - $title)" ;;
  *) echo "usage: tools/release-text.sh [--title | --body]" >&2; exit 2 ;;
esac
