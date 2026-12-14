#!/usr/bin/env bash
# Builds Siphon for Android. Output: app/build/outputs/apk/release/
# Needs JDK 17, Gradle 8.11.1 and the Android SDK. Point these at your own installs, or keep them in ~/AndroidBuild.
: "${ANDROID_BUILD:=$HOME/AndroidBuild}"
: "${JAVA_HOME:=$(ls -d "$ANDROID_BUILD"/jdk/jdk-17* 2>/dev/null | head -1)}"
: "${ANDROID_HOME:=$ANDROID_BUILD/sdk}"
: "${GRADLE:=$ANDROID_BUILD/gradle/gradle-8.11.1/bin/gradle}"
export JAVA_HOME ANDROID_HOME PATH="$JAVA_HOME/bin:$PATH"
cd "$(dirname "$0")"
"$GRADLE" --no-daemon "${@:-assembleRelease}"
