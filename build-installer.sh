#!/usr/bin/env bash
# Builds the Windows x64 installer into dist/. Works on Windows (Git Bash), Linux and macOS.
# Needs the .NET 10 SDK and:  dotnet tool install -g vpk --version 1.2.161
set -euo pipefail
cd "$(dirname "$0")"
VERSION="${1:-0.3.16}"
VPK="${VPK:-vpk}"
rm -rf dist/app dist/installer
for project in Halka.Cli Halka.App; do
  dotnet publish "src/$project" -c Release -r win-x64 --self-contained \
    -p:Version="$VERSION" -p:PublishReadyToRun=true -p:DebugType=none -o dist/app
done
case "$(uname -s)" in MINGW*|MSYS*|CYGWIN*) target=() ;; *) target=("[win]") ;; esac
"$VPK" "${target[@]}" pack --packId HalkaEmulator --packTitle "Halka Emulator" --packAuthors "phpcarry32 and the Halka Emulator contributors" \
  --packVersion "$VERSION" --packDir dist/app --mainExe HalkaEmulator.exe \
  --icon src/Halka.App/Assets/halka.ico --outputDir dist/installer --runtime win-x64
