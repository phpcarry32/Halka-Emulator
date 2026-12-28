#!/usr/bin/env bash
# Builds the package for the Microsoft Store into dist/store. Runs on Windows (Git Bash) with the .NET 10 SDK and the Windows SDK.
# It is not signed: Microsoft signs it after the review.
set -euo pipefail
cd "$(dirname "$0")"
VERSION="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Directory.Build.props)"
. store/identity.sh
# The Store takes no version that begins with 0, so its first number is always one higher: Halka 0.3.20 is 1.3.20 there.
STORE_VERSION="$((${VERSION%%.*} + 1)).${VERSION#*.}"
export MSYS2_ARG_CONV_EXCL='*'
kits="$(ls -d "/c/Program Files (x86)/Windows Kits/10/bin/"10.*/x64 | sort -V | tail -n 1)"
rm -rf dist/store dist/store-app; mkdir -p dist/store
for project in Halka.Cli Halka.App; do
  dotnet publish "src/$project" -c Release -r win-x64 --self-contained \
    -p:Version="$VERSION" -p:PublishReadyToRun=true -p:DebugType=none -o dist/store-app
done
cp -r store/Assets dist/store-app/
sed -e "s/@NAME@/$STORE_NAME/; s/@PUBLISHER@/$STORE_PUBLISHER/; s/@PUBLISHER_NAME@/$STORE_PUBLISHER_NAME/; s/@VERSION@/$STORE_VERSION/" \
  store/AppxManifest.xml > dist/store-app/AppxManifest.xml
# The index of the icons in all their sizes.
"$kits/makepri.exe" createconfig /cf 'dist\store\pri.xml' /dq en-us /o > /dev/null
sed -i '/<packaging>/,/<\/packaging>/d' dist/store/pri.xml
"$kits/makepri.exe" new /pr 'dist\store-app' /cf 'dist\store\pri.xml' /mn 'dist\store-app\AppxManifest.xml' /of 'dist\store-app\resources.pri' /o > dist/store/makepri.txt || { cat dist/store/makepri.txt; exit 1; }
"$kits/makeappx.exe" pack /o /h SHA256 /d 'dist\store-app' /p "dist\\store\\HalkaEmulator-$STORE_VERSION-store.msix" > dist/store/makeappx.txt || { tail -n 20 dist/store/makeappx.txt; exit 1; }
rm dist/store/pri.xml dist/store/*.txt
ls -la dist/store
