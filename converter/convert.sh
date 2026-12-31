#!/bin/bash
fail() { echo "$1"; exit 1; }

[ $# -ge 1 ] || fail "Usage: ./convert.sh mod.xdelta [name]"
mod=$(readlink -f "$1")
[ -e "$mod" ] || fail "File not found: $1"
name=${2:-$(basename "${mod%.*}")}

cd "$(dirname "$(readlink -f "$0")")" || exit 1
cli=$(find utmt -maxdepth 2 -name UndertaleModCli -type f 2>/dev/null | head -1)
apk=$(find base -maxdepth 1 -iname '*.apk' | head -1)
[ -n "$cli" ] || fail "UndertaleModTool CLI is missing from the utmt folder."
[ -n "$apk" ] || fail "The port's APK is missing from the base folder."
[ -f base/data.win ] || fail "The original data.win is missing from the base folder."

export PT_APK="$PWD/$apk"
export PT_ORG="$PWD/base/data.win"
export PT_MOD="$mod"
export PT_NAME="$name"
export PT_OUT="$PWD/output/$name.bptmod"

mkdir -p output
rm -f "$PT_OUT"
chmod +x "$cli"
echo "Converting $name..."
"$cli" load "$PT_ORG" -s converter.csx < /dev/null 2>&1 |
    grep -vE '^(Trying to load|Loading|\[MESSAGE|\[WARNING|Loaded|Running|Finished|Script execution failed)'
[ -f "$PT_OUT" ] || fail "The mod was not converted."
