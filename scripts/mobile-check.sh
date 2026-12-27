#!/bin/bash
# Local checks only. No store upload or account changes.
set -euo pipefail
cd "$(dirname "$0")/.."
export ANDROID_HOME="${ANDROID_HOME:-$HOME/Library/Android/sdk}"
export AURAFALL_SIMULATOR="${AURAFALL_SIMULATOR:-iPhone 17}"
unset AURAFALL_IOS_HOST AURAFALL_MAC AURAFALL_CODE AURAFALL_E2E
mkdir -p build
plutil -lint iOS/App/PrivacyInfo.xcprivacy
(cd Android/Jarvis && ./gradlew --no-configuration-cache --max-workers=2 testDebugUnitTest lintRelease bundleRelease)
project=(-project iOS/Jarvis.xcodeproj -scheme Jarvis -jobs 2)
xcodebuild "${project[@]}" -configuration Release -destination 'generic/platform=iOS' \
  -archivePath "$PWD/build/Jarvis-$(date +%Y%m%d-%H%M%S).xcarchive" CODE_SIGNING_ALLOWED=NO archive
xcodebuild "${project[@]}" test -destination "platform=iOS Simulator,name=$AURAFALL_SIMULATOR" \
  -parallel-testing-enabled NO -only-testing:JarvisTests -skip-testing:JarvisTests/RealMacTests
AURAFALL_E2E=1 swift test -j 2 --no-parallel --filter 'e2eIOSApp|e2eAndroidApp'
