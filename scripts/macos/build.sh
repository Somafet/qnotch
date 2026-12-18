#!/bin/bash
set -euo pipefail
repo_root="$(cd "$(dirname "$0")/../.." && pwd)"
source "$repo_root/scripts/macos/toolchain.sh"
if [[ "$(uname -s)" != Darwin || "$(uname -m)" != arm64 ]]; then
    echo 'This milestone supports building and running on Apple silicon macOS only.' >&2
    exit 1
fi
package="$repo_root/src/QNotch.Mac"
xcrun swift build --package-path "$package" -c release --arch arm64 -Xswiftc -warnings-as-errors
binary_dir="$(xcrun swift build --package-path "$package" -c release --arch arm64 --show-bin-path)"
app="$repo_root/dist/macos/QNotch.app"
mkdir -p "$app/Contents/MacOS"
# Replace the inode atomically: overwriting a mapped, ad hoc signed Mach-O can invalidate
# the kernel's cached signature and kill a subsequent launch while an old instance runs.
temporary_executable="$(mktemp "$app/Contents/MacOS/.QNotch.XXXXXX")"
cp "$binary_dir/QNotch" "$temporary_executable"
chmod +x "$temporary_executable"
mv -f "$temporary_executable" "$app/Contents/MacOS/QNotch"
# Sparkle (updates). QNotch is not sandboxed, so Sparkle's XPC services are unused and removed;
# release.sh signs what remains (Autoupdate, Updater.app, the framework) inside out.
frameworks="$app/Contents/Frameworks"
rm -rf "$frameworks"
mkdir -p "$frameworks"
ditto "$binary_dir/Sparkle.framework" "$frameworks/Sparkle.framework"
rm -rf "$frameworks/Sparkle.framework/Versions/B/XPCServices" "$frameworks/Sparkle.framework/XPCServices"
# Now playing from any app (spec/media.md): the vendored MediaRemote adapter, built from source.
# /usr/bin/perl loads the framework; QNotch never links it. release.sh signs it with the app.
bash "$repo_root/scripts/macos/build-mediaremote-adapter.sh" "$app"
cp "$package/Info.plist" "$app/Contents/Info.plist"
# SwiftPM resources must live inside the app for Finder launches and signed releases.
analytics_bundle="$binary_dir/QNotchMac_QNotchMac.bundle"
[[ -f "$analytics_bundle/analytics-config.json" ]] || { echo 'The analytics resource bundle is missing from the Swift build.' >&2; exit 1; }
mkdir -p "$app/Contents/Resources"
ditto "$analytics_bundle" "$app/Contents/Resources/QNotchMac_QNotchMac.bundle"
# The calculator engine's catalogs (units, currencies, time zones, …).
calculator_bundle="$binary_dir/QNotchCalculator_CalculatorEngine.bundle"
[[ -d "$calculator_bundle" ]] || { echo 'The calculator resource bundle is missing from the Swift build.' >&2; exit 1; }
rm -rf "$app/Contents/Resources/QNotchCalculator_CalculatorEngine.bundle"
ditto "$calculator_bundle" "$app/Contents/Resources/QNotchCalculator_CalculatorEngine.bundle"
# Interface text (spec/localization.md): the shared catalogs and the Mac ones, from the repository's locales/.
locales="$app/Contents/Resources/locales"
rm -rf "$locales"
mkdir -p "$locales/shared" "$locales/macos"
cp "$repo_root/locales/shared/"*.json "$locales/shared/"
cp "$repo_root/locales/macos/"*.json "$locales/macos/"
[[ -f "$locales/shared/en.json" && -f "$locales/macos/en.json" ]] || { echo 'The English catalogs are missing from locales/.' >&2; exit 1; }
# The built-in styles (spec/themes.md), the files both apps share.
themes="$app/Contents/Resources/themes"
rm -rf "$themes"
mkdir -p "$themes"
cp "$repo_root/themes/"*.json "$themes/"
for style in midnight lagoon ember orchid graphite frost; do
    [[ -f "$themes/$style.json" ]] || { echo "The $style style is missing from themes/." >&2; exit 1; }
done
# The debug channel's headphones-event takes these broadcast fixtures by name (spec/headphones.md, Diagnostics).
mkdir -p "$app/Contents/Resources/diagnostics"
cp "$repo_root/tests/fixtures/headphones/proximity-pairing.json" "$app/Contents/Resources/diagnostics/headphones-fixtures.json"
# The release workflow passes the tag's version and a monotonic build number.
if [[ -n "${QNOTCH_VERSION:-}" ]]; then
    /usr/libexec/PlistBuddy -c "Set :CFBundleShortVersionString $QNOTCH_VERSION" "$app/Contents/Info.plist"
    # Analytics reports release builds as the direct channel; other builds report source.
    /usr/libexec/PlistBuddy -c "Add :QNotchReleaseBuild bool true" "$app/Contents/Info.plist"
fi
if [[ -n "${QNOTCH_BUILD_NUMBER:-}" ]]; then
    /usr/libexec/PlistBuddy -c "Set :CFBundleVersion $QNOTCH_BUILD_NUMBER" "$app/Contents/Info.plist"
fi
# The app icon is generated from Resources/AppIcon.svg by scripts/macos/make-icon.swift and committed.
cp "$package/Resources/AppIcon.icns" "$app/Contents/Resources/AppIcon.icns"
# The yr.no weather symbols (github.com/metno/weathericons, MIT), the same files Windows ships.
icons="$app/Contents/Resources/WeatherIcons"
rm -rf "$icons"
mkdir -p "$icons"
cp "$repo_root/src/QNotch/Modules/Weather/Icons/"*.png "$repo_root/src/QNotch/Modules/Weather/Icons/LICENSE" "$icons/"
/usr/libexec/PlistBuddy -c "Add :QNotchSourceRevision string $(git -C "$repo_root" rev-parse HEAD)" "$app/Contents/Info.plist"
source_dirty=false
if [[ -n "$(git -C "$repo_root" status --porcelain --untracked-files=normal)" ]]; then source_dirty=true; fi
/usr/libexec/PlistBuddy -c "Add :QNotchSourceDirty bool $source_dirty" "$app/Contents/Info.plist"
plutil -lint "$app/Contents/Info.plist"
# No Developer ID, provisioning profile, signing secret, or publication in development builds.
echo "Built $app"
