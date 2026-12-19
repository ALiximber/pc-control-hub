#!/bin/bash
HOST_NAME=$(scutil --get ComputerName 2>/dev/null || hostname)
NOW_STR=$(date "+%Y-%m-%d %H:%M:%S")
LOG_DIR="$HOME/Downloads/PCControlHub"
mkdir -p "$LOG_DIR"
echo "[$NOW_STR] Macro ejecutada desde Android en $HOST_NAME" >> "$LOG_DIR/macro_macos_test.txt"

osascript -e "display notification \"Macro ejecutada a las $NOW_STR\" with title \"PC Control Hub (macOS)\" subtitle \"$HOST_NAME\""
