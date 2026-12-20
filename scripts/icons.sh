#!/bin/sh
set -eu
cd "$(dirname "$0")/.."
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
icons="$tmp/App.iconset"
mkdir "$icons"
swift scripts/icon.swift "$icons"
iconutil -c icns "$icons" -o Assets/App.icns
cp "$icons/icon_256x256.png" Assets/App.png
python3 - "$icons" <<'PY'
import pathlib, struct, sys
root = pathlib.Path(sys.argv[1])
sizes = [16, 32, 64, 128, 256]
offset = 6 + 16 * len(sizes)
with open('Assets/App.ico','wb') as out:
    out.write(struct.pack('<HHH',0,1,len(sizes)))
    images = []
    for size in sizes:
        name = 'icon_32x32@2x.png' if size == 64 else f'icon_{size}x{size}.png'
        data = (root / name).read_bytes()
        images.append(data)
        out.write(struct.pack('<BBBBHHII',size%256,size%256,0,0,1,32,len(data),offset))
        offset += len(data)
    out.write(b''.join(images))
PY
