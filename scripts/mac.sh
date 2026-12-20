#!/bin/sh
set -eu
cd "$(dirname "$0")/.."
dest="$HOME/Desktop/NetDownloader.app"
mkdir -p bin
tmp=$(mktemp -d "$PWD/bin/mac.XXXXXX")
trap 'rm -rf "$tmp"' EXIT
app="$tmp/NetDownloader.app"
mkdir -p "$app/Contents/Resources"
dotnet publish -c Release -r "osx-$(uname -m | sed s/x86_64/x64/)" --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -o "$app/Contents/MacOS"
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
codesign --verify --deep "$app"
if [ -e "$dest" ]; then
    test "$(plutil -extract CFBundleIdentifier raw "$dest/Contents/Info.plist")" = com.huang1988pioneer.NetDownloader
    if pgrep -f "^$dest/Contents/MacOS/NetDownloader" >/dev/null; then
        echo "請先結束桌面版 NetDownloader 再更新" >&2
        exit 1
    fi
    mv "$dest" "$tmp/previous.app"
fi
if ! mv "$app" "$dest"; then
    if [ -d "$tmp/previous.app" ]; then mv "$tmp/previous.app" "$dest"; fi
    exit 1
fi
