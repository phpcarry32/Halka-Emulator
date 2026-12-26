#!/usr/bin/env bash
# Builds the Mac installers into dist/mac. Runs on a Mac only, because Apple's own tools sign and pack them.
# Needs the .NET 10 SDK and:  dotnet tool install -g vpk --version 1.2.161
# Usage: build-mac.sh [version] [arm64|x64]
set -euo pipefail
cd "$(dirname "$0")"
VERSION="${1:-$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Directory.Build.props)}"
ARCH="${2:-$([ "$(uname -m)" = arm64 ] && echo arm64 || echo x64)}"
rm -rf "dist/mac-app-$ARCH"; mkdir -p dist/mac
for project in Halka.Cli Halka.App; do
  dotnet publish "src/$project" -c Release -r "osx-$ARCH" --self-contained \
    -p:Version="$VERSION" -p:PublishReadyToRun=true -p:DebugType=none -o "dist/mac-app-$ARCH"
done
# "-" is a signature without a name: an Apple chip starts nothing that has none. A name needs a paid Apple developer account.
vpk pack --packId HalkaEmulator --packTitle "Halka Emulator" --packAuthors "phpcarry32 and the Halka Emulator contributors" \
  --packVersion "$VERSION" --packDir "dist/mac-app-$ARCH" --mainExe HalkaEmulator --bundleId io.github.phpcarry32.halka \
  --icon src/Halka.App/Assets/halka.icns --signAppIdentity "${SIGN:--}" \
  --outputDir dist/mac --runtime "osx-$ARCH" --channel "osx-$ARCH"
# For the person who opens it, not for the whole Mac: that needs no password, and Halka can replace itself later.
pkg="$PWD/dist/mac/HalkaEmulator-osx-$ARCH-Setup.pkg"
work="$(mktemp -d)"
pkgutil --expand "$pkg" "$work/pkg"
grep -q 'enable_localSystem="true"' "$work/pkg/Distribution"
sed -i '' 's/enable_localSystem="true"/enable_localSystem="false"/' "$work/pkg/Distribution"
rm "$pkg"; pkgutil --flatten "$work/pkg" "$pkg"; rm -rf "$work"
