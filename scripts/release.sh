#!/bin/bash
# Build the same Unified app identity so upgrades keep its preferences.
set -euo pipefail
cd "$(dirname "$0")/.."
mkdir -p build
STAGE=$(mktemp -d build/.release.XXXXXX)
trap 'rm -rf "$STAGE"' EXIT
AURAFALL_OUTPUT_DIR="$STAGE" AURAFALL_APP_NAME=Aurafall AURAFALL_BUNDLE_ID=local.aurafall.unified scripts/bundle.sh
ditto -c -k --keepParent "$STAGE/Aurafall.app" "$STAGE/Aurafall.zip"
unzip -tq "$STAGE/Aurafall.zip"
ditto -x -k "$STAGE/Aurafall.zip" "$STAGE/check"
APP="$STAGE/check/Aurafall.app"
codesign --verify --strict --deep "$APP"
for item in Phone Assets/VoiceCheck.mlmodelc Assets/SpeechDetector.mlmodelc; do
    diff -qr "$item" "$APP/Contents/Resources/${item##*/}"
done
"$APP/Contents/MacOS/Aurafall" --check-bundle
# Keep each verified release together and leave earlier packages untouched.
DEST="build/Aurafall-$(date +%Y%m%d-%H%M%S)"
mkdir "$DEST"
mv "$APP" "$STAGE/Aurafall.zip" "$DEST/"
echo "Release: $DEST/Aurafall.zip"
