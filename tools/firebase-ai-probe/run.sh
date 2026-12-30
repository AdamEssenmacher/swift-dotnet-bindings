#!/bin/bash
# Pass the combined generator, official archive and platform. For iOS also pass a booted simulator UDID.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
generator=$(realpath "${1:?generator DLL}")
zip=$(realpath "${2:?Firebase.zip}")
platform=${3:?macos or ios}
case "$platform" in
    macos) slice=macos-arm64_x86_64 ;;
    ios) slice=ios-arm64_x86_64-simulator; device=${4:?booted simulator UDID} ;;
    *) exit 2 ;;
esac
work=$(mktemp -d)
echo "Output in $work"
cd "$work"
echo "b55d1263c8481136706eb17d447e791e5b3cc7cced99c3b4c1d55a7df4fed059  $zip" | shasum -a 256 -c -
unzip -q "$zip" 'Firebase/FirebaseAILogic/*' 'Firebase/FirebaseAnalytics/*'
# Keep search paths available to the wrapper recompilation pass as well.
for name in FirebaseCore FirebaseCoreInternal FirebaseInstallations GoogleUtilities FBLPromises nanopb; do
    ln -s "../FirebaseAnalytics/$name.xcframework" "Firebase/FirebaseAILogic/$name.xcframework"
done
source="$work/Firebase/FirebaseAILogic/FirebaseAILogic.xcframework"
export SWIFT_BINDINGS_STATIC_OBJECTS="$work/archives"
dotnet "$generator" --xcframework "$source" --platform "$platform" --platform-version 27.3 \
    --target-framework "net11.0-$platform"27.3 --swift-runtime-version 11.1.4 \
    --module-database "$here/FirebaseCoreDatabase.xml" -o "$work/generated" > generator.log 2>&1 || {
        tail -15 generator.log; exit 1;
    }
mkdir app
cp "$here"/{Program.cs,Probe.csproj} generated/*.cs app/
if [[ "$platform" == ios ]]; then cp "$here/Info.plist" app/; fi
# Prototype only. Replace this step with generator-level library routing before packaging.
sed -i '' 's/LibraryImport("FirebaseAILogicSwiftBindings"/LibraryImport("__Internal"/g;s/LibraryImport("FirebaseAILogic"/LibraryImport("__Internal"/g' app/FirebaseAILogic*.cs
cp archives/arm64-*/*.a app/
cp "$source/$slice/FirebaseAILogic.framework/FirebaseAILogic" app/libFirebaseAILogic.a
dotnet build app/Probe.csproj -p:ProbePlatform="$platform"
app=$(find app/bin -name Probe.app -type d | head -1)
binary="$app/Probe"
if [[ "$platform" == macos ]]; then binary="$app/Contents/MacOS/Probe"; fi
nm -m "$binary" > symbols.txt
for symbol in '_OBJC_CLASS_$_FIRApp' '_sDefaultApp'; do
    awk -v name="$symbol" '$NF == name && !/undefined/ { count++ } END { print name, count; exit count != 1 }' symbols.txt
done
if [[ "$platform" == macos ]]; then
    "$binary"
else
    id=org.example.bindingprobe20261230
    xcrun simctl install "$device" "$app"
    data=$(xcrun simctl get_app_container "$device" "$id" data)
    result="$data/Documents/result.txt"
    : > "$result"
    xcrun simctl launch --terminate-running-process "$device" "$id"
    for n in {1..30}; do
        if [[ -s "$result" ]]; then cat "$result"; grep -q '^PASS ' "$result"; exit; fi
        sleep 1
    done
    echo "No result from the probe" >&2
    exit 1
fi
