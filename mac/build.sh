#!/bin/sh
# 맥용 앱과 설치 파일(dmg)을 만든다. 애플 개발 도구(xcode-select --install)만 있으면 된다.
set -e
cd "$(dirname "$0")"
version=$(plutil -extract CFBundleShortVersionString raw Info.plist)
tmp=$(mktemp -d); app=$tmp/dmg/PitchTimer.app; dmg=PitchTimer-$version-mac.dmg; trap 'rm -rf "$tmp"' EXIT

swiftc -swift-version 5 TimerCore.swift test/main.swift -o "$tmp/test"; "$tmp/test"

# 애플 실리콘과 인텔 맥에서 모두 실행되는 앱
for arch in arm64 x86_64; do
  swiftc -swift-version 5 -O -wmo -target $arch-apple-macos12.0 -parse-as-library TimerCore.swift Painter.swift Bell.swift App.swift -o "$tmp/$arch" &
  jobs="$jobs $!"
done
for job in $jobs; do wait "$job"; done # 하나라도 실패하면 여기서 멈춘다.
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
lipo -create "$tmp/arm64" "$tmp/x86_64" -output "$app/Contents/MacOS/PitchTimer"; strip -x "$app/Contents/MacOS/PitchTimer"
cp Info.plist "$app/Contents/"; cp -R ko.lproj "$app/Contents/Resources/"; cp tray.png tray@2x.png "$app/Contents/Resources/"

mkdir "$tmp/icon.iconset"
for s in 16 32 128 256; do
  sips -z $s $s ../assets/icon.png --out "$tmp/icon.iconset/icon_${s}x$s.png" >/dev/null
  sips -z $((s * 2)) $((s * 2)) ../assets/icon.png --out "$tmp/icon.iconset/icon_${s}x$s@2x.png" >/dev/null
done
iconutil -c icns "$tmp/icon.iconset" -o "$app/Contents/Resources/icon.icns"
codesign --force --sign - "$app"; codesign --verify --strict "$app"

ln -s /Applications "$tmp/dmg/Applications"
hdiutil create -quiet -volname "발표 타이머" -srcfolder "$tmp/dmg" -format UDZO "$tmp/$dmg"

# 모두 만들어진 뒤에만 이전 결과를 바꾼다.
mkdir -p ../dist/mac; rm -rf ../dist/mac/PitchTimer.app; mv "$app" ../dist/mac/; mv -f "$tmp/$dmg" ../dist/
du -sh ../dist/mac/PitchTimer.app; ls -l "../dist/$dmg"
