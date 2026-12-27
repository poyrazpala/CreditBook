#!/bin/bash
# packaging/macos/build-dmg.sh 1.3.3 : builds output/macos/PocketFull-<version>-macOS-Apple-Silicon.dmg.
# The app carries its own .NET, so nothing has to be installed. It is signed ad hoc, not notarized by Apple.
set -euo pipefail
cd "$(dirname "$0")/../.."
version="${1:?Sürüm verin, örneğin: packaging/macos/build-dmg.sh 1.3.3}"
[[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || { echo "Geçersiz sürüm: $version" >&2; exit 1; }
target="output/macos/PocketFull-$version-macOS-Apple-Silicon.dmg"
[[ ! -e "$target" ]] || { echo "Zaten var, üzerine yazılmadı: $target" >&2; exit 1; }

work="$(mktemp -d "${TMPDIR:-/tmp}/pocketfull-dmg.XXXXXX")"
echo "Çalışma klasörü: $work"
app="$work/dmg/PocketFull.app"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources" output/macos
dotnet publish PocketFull.UI/PocketFull.UI.csproj -c Release -r osx-arm64 --self-contained true \
  -p:DebugType=none -p:DebugSymbols=false -p:Version="$version" -o "$app/Contents/MacOS" -m:1 --disable-build-servers
cp packaging/macos/PocketFull.icns "$app/Contents/Resources/PocketFull.icns"
cat > "$app/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
  <key>CFBundleName</key><string>PocketFull</string>
  <key>CFBundleDisplayName</key><string>PocketFull</string>
  <key>CFBundleIdentifier</key><string>com.ppala.pocketfull</string>
  <key>CFBundleExecutable</key><string>PocketFull.UI</string>
  <key>CFBundleIconFile</key><string>PocketFull.icns</string>
  <key>CFBundleInfoDictionaryVersion</key><string>6.0</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>$version</string>
  <key>CFBundleVersion</key><string>$version</string>
  <key>LSMinimumSystemVersion</key><string>12.0</string>
  <key>NSHighResolutionCapable</key><true/>
  <key>NSLocalNetworkUsageDescription</key><string>Eşleştirdiğiniz telefonun bu bilgisayardaki deftere bağlanması için kullanılır.</string>
</dict></plist>
PLIST
plutil -lint "$app/Contents/Info.plist"
codesign --force --deep --sign - "$app"
codesign --verify --deep --strict "$app"
ln -s /Applications "$work/dmg/Applications"
hdiutil create -volname "PocketFull $version" -srcfolder "$work/dmg" -format UDZO "$target"
hdiutil verify "$target"
shasum -a 256 "$target"
