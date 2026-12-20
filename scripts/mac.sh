#!/bin/sh
set -eu
cd "$(dirname "$0")/.."
app="$PWD/bin/NetDownloader.app"
mkdir -p "$app/Contents/Resources"
dotnet publish -c Release -r "osx-$(uname -m | sed s/x86_64/x64/)" --self-contained true -o "$app/Contents/MacOS"
cp Assets/App.icns "$app/Contents/Resources/"
cat > "$app/Contents/Info.plist" <<'PLIST'
<?xml version="1.0" encoding="UTF-8"?>
<plist version="1.0"><dict>
<key>CFBundleIdentifier</key><string>com.huang1988pioneer.NetDownloader</string>
<key>CFBundleName</key><string>NetDownloader</string>
<key>CFBundleExecutable</key><string>NetDownloader</string>
<key>CFBundlePackageType</key><string>APPL</string>
<key>CFBundleIconFile</key><string>App.icns</string>
<key>CFBundleVersion</key><string>1</string>
<key>NSHighResolutionCapable</key><true/>
</dict></plist>
PLIST
codesign --force --deep --sign - "$app"
