#!/bin/bash
# Builds the vendored MediaRemote adapter (src/QNotch.Mac/Vendor/mediaremote-adapter, BSD-3-Clause)
# into an app bundle: Contents/Frameworks/MediaRemoteAdapter.framework (loaded by /usr/bin/perl,
# never linked by QNotch), Contents/Helpers/MediaRemoteAdapterTestClient (only for the adapter's
# `test` command) and Contents/Resources/mediaremote-adapter.pl. The source list comes from the
# adapter's CMakeLists.txt, so no CMake is needed. Usage: build-mediaremote-adapter.sh <QNotch.app>
set -euo pipefail
repo_root="$(cd "$(dirname "$0")/../.." && pwd)"
app="${1:?Pass the app bundle}"
vendor="$repo_root/src/QNotch.Mac/Vendor/mediaremote-adapter"
[[ -f "$vendor/bin/mediaremote-adapter.pl" ]] || { echo "The MediaRemote adapter source is missing: $vendor" >&2; exit 1; }
flags=(-arch arm64 -mmacosx-version-min=13.0 -fobjc-arc -fvisibility=default -O2 -w -I"$vendor/include" -I"$vendor/src")

sources=()
while IFS= read -r source; do sources+=("$vendor/$source"); done < <(sed -n '/^set(ADAPTER_SOURCES/,/)/p' "$vendor/CMakeLists.txt" | grep -o 'src/[A-Za-z_/]*\.m')
[[ ${#sources[@]} -ge 10 ]] || { echo 'Could not read the adapter source list from CMakeLists.txt.' >&2; exit 1; }

framework="$app/Contents/Frameworks/MediaRemoteAdapter.framework"
rm -rf "$framework"
mkdir -p "$framework/Versions/A/Resources"
xcrun clang -dynamiclib "${flags[@]}" "${sources[@]}" -framework Foundation -framework AppKit -framework UniformTypeIdentifiers \
    -install_name @rpath/MediaRemoteAdapter.framework/Versions/A/MediaRemoteAdapter -o "$framework/Versions/A/MediaRemoteAdapter"
cat > "$framework/Versions/A/Resources/Info.plist" <<'PLIST'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>CFBundleExecutable</key><string>MediaRemoteAdapter</string>
    <key>CFBundleIdentifier</key><string>com.vandenbe.MediaRemoteAdapter</string>
    <key>CFBundleName</key><string>MediaRemoteAdapter</string>
    <key>CFBundlePackageType</key><string>FMWK</string>
    <key>CFBundleShortVersionString</key><string>0.9.1</string>
    <key>CFBundleVersion</key><string>0.9.1</string>
</dict>
</plist>
PLIST
ln -s A "$framework/Versions/Current"
ln -s Versions/Current/MediaRemoteAdapter "$framework/MediaRemoteAdapter"
ln -s Versions/Current/Resources "$framework/Resources"

mkdir -p "$app/Contents/Helpers"
xcrun clang "${flags[@]}" "$vendor/src/test/main.m" "$vendor/src/test/NowPlayingTest.m" -I"$vendor/src/test" \
    -framework Foundation -framework MediaPlayer -o "$app/Contents/Helpers/MediaRemoteAdapterTestClient"

mkdir -p "$app/Contents/Resources"
cp "$vendor/bin/mediaremote-adapter.pl" "$app/Contents/Resources/mediaremote-adapter.pl"
cp "$repo_root/src/QNotch.Mac/Resources/THIRD-PARTY-NOTICES.txt" "$app/Contents/Resources/THIRD-PARTY-NOTICES.txt"
