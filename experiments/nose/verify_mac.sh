#!/bin/bash
# Run from a clean checkout after A0.5 lands in dev. No new Unity project.
set -euo pipefail
cd "$(dirname "$0")/../.."
version=6000.3.31f1
blender=${BLENDER:-/Applications/Blender.app/Contents/MacOS/Blender}
unity=${UNITY_EDITOR:-/Applications/Unity/Hub/Editor/$version/Unity.app/Contents/MacOS/Unity}
src="$PWD/experiments/nose"
face="$PWD/Game/Assets/Blackheads/Face"
mkdir -p "$PWD/Game/Logs"
out=$(mktemp -d "$PWD/Game/Logs/A05-mac.XXXXXX")
echo "Output $out"

git rev-parse HEAD
grep -Fx "m_EditorVersion: $version" Game/ProjectSettings/ProjectVersion.txt
"$blender" --version | grep -F 'Blender 5.2.6'
"$unity" -version | grep -F "$version"
if [[ -f Game/Temp/UnityLockfile ]]; then
    echo "Close the Unity Editor for Game first" >&2
    exit 1
fi

run_blender() {
    "$blender" -b --factory-startup --python-exit-code 1 "$@"
}
run_blender "$src/nose.blend" -P "$src/check_skin.py" -P "$src/check_scene.py"
run_blender "$src/nose.blend" -P "$src/check_export.py" -- --views "$out"
for pass in 1 2; do
    run_blender "$src/nose.blend" -P "$src/export_face.py" -- --face "$out/export-$pass"
    run_blender "$src/nose.blend" -P "$src/check_export.py" -- --face "$out/export-$pass"
done
for file in Nose.fbx Anchors.json Maps/{Albedo,Normal,MicroHeight,Surface,Zones}.png; do
    cmp "$out/export-1/$file" "$out/export-2/$file"
    if ! cmp -s "$face/$file" "$out/export-1/$file"; then
        echo "Compare Windows and macOS output for $file" >&2
    fi
done
shasum -a 256 "$face/Nose.fbx" "$out/export-1/Nose.fbx"
run_blender -P "$src/build.py" -- --output "$out/build" --face "$out/rebuilt"
run_blender "$out/build/nose.blend" -P "$src/check_skin.py" -P "$src/check_scene.py" \
    -P "$src/check_export.py" -- --face "$out/rebuilt"
expected=$(grep -F '"meshVersion":' "$face/Anchors.json")
actual=$(grep -F '"meshVersion":' "$out/rebuilt/Anchors.json")
if [[ "$expected" != "$actual" ]]; then
    echo "Rebuilt mesh differs. Expected $expected got $actual" >&2
fi

# Check the actual committed assets, never replace them with a fresh bake.
xml="$out/FaceScaleTests.xml"
"$unity" -batchmode -projectPath "$PWD/Game" -runTests -testPlatform EditMode \
    -testFilter Blackheads.Tests.FaceScaleTests -testResults "$xml" -logFile "$out/tests.log"
result=$(xmllint --xpath 'string(/test-run/@result)' "$xml")
passed=$(xmllint --xpath 'string(/test-run/@passed)' "$xml")
echo "FaceScaleTests $result ($passed passed)"
[[ "$result" == Passed && "$passed" -eq 9 ]]
BLACKHEADS_PREVIEW_DIR="$out" "$unity" -batchmode -projectPath "$PWD/Game" -quit \
    -executeMethod Blackheads.Face.Editor.NosePreview.Render -logFile "$out/preview.log"
run_blender -P "$src/review_export.py" -- --views "$out" --rebuilt "$out/build" --unity
run_blender "$src/nose.blend" -P "$src/measure_views.py" -- --views "$out" | tee "$out/views.log"
git status --short -- Game
echo "Review $out/unity-comparison.png and $xml"
# Report differences after collecting the independent Unity evidence.
diff -u "$face/Anchors.json" "$out/rebuilt/Anchors.json"
