#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
export ANDROID_HOME="${ANDROID_HOME:-$HOME/Library/Android/sdk}"
gradle="${GRADLE_BIN:-gradle}"
if ! command -v "$gradle" >/dev/null; then
  for path in "$HOME"/.gradle/wrapper/dists/gradle-8.7-bin/*/gradle-8.7/bin/gradle; do
    if [[ -x "$path" ]]; then gradle="$path"; break; fi
  done
fi
args=(--no-daemon)
if [[ "${OFFLINE:-0}" = 1 ]];then args+=(--offline);fi
"$gradle" -p android "${args[@]}" :app:assembleDebug :app:assembleRelease
"$ANDROID_HOME/build-tools/34.0.0/apksigner" verify --verbose android/app/build/outputs/apk/debug/app-debug.apk
