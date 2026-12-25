#!/bin/bash
# Runs every test on its own, with a time limit. A test that hangs is stopped and shows where it was stuck.
# Use: DROP_PEER=path/to/Drop.Tests.dll ios/run-tests.sh
cd "$(dirname "$0")" || exit 1
limit=${LIMIT:-90}; bad=0; log=$(mktemp)
swift build --build-tests || exit 1
for t in $(grep -oE 'func test[A-Za-z]+' Tests/DropCoreTests/DropCoreTests.swift | cut -c6-); do
  swift test --skip-build --filter "DropCoreTests/$t\$" </dev/null >"$log" 2>&1 & pid=$!; s=0
  while kill -0 $pid 2>/dev/null && [ $s -lt "$limit" ]; do sleep 1; s=$((s + 1)); done
  if kill -0 $pid 2>/dev/null; then
    bad=1; echo "HANG $t (over $limit s)"; cat "$log"; ps -axo pid,ppid,etime,command | grep -E 'xctest|swift-test|swiftpm|Drop.Tests' | grep -v grep
    for p in $(pgrep -f 'DropCoreTests|DropPackageTests|swiftpm-testing'); do echo "--- where $p is stuck"; sample "$p" 2 2>/dev/null | sed -n '/Call graph/,/Total number/p' | head -80; done
    pkill -9 -f 'Drop.Tests.dll peer'; pkill -9 -f 'DropCoreTests|DropPackageTests|swiftpm-testing'; kill -9 $pid 2>/dev/null; wait $pid 2>/dev/null
  elif wait $pid && grep -qE 'Executed 1 test' "$log"; then echo "ok   $t (${s} s)"
  else bad=1; echo "FAIL $t"; cat "$log"; fi
done
[ $bad = 0 ] && echo "ALL PASSED"; exit $bad
