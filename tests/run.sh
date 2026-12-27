#!/bin/sh
# Unityなしで計算部分を検証する（mono-mcs, mono-runtime が必要）
set -e
cd "$(dirname "$0")"
export LANG=C.UTF-8
out=$(mktemp -d)
mcs -langversion:7.2 -optimize+ -nowarn:0649,0660,0661,0067 -r:System.Core -out:"$out/t.exe" Stubs.cs Test.cs MotionTest.cs ../ClothFit/Editor/*.cs
mono "$out/t.exe" | tee "$out/log"
grep -q '^fails=0$' "$out/log"
