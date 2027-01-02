#!/usr/bin/env bash
set -euo pipefail

RUNTIME="win-x64"
CONFIGURATION="Release"
OUTPUT_DIR=""
SKIP_TESTS=false

usage() {
  cat <<'EOF'
用法：./build-standalone.sh [選項]

建置不需安裝 .NET 8 Runtime 的 Windows 獨立單檔執行檔（Self-Contained Single-File）。

選項：
  -r, --runtime <RID>       目標平台（預設：win-x64，可選 win-x64 / win-x86 / win-arm64 / all）
  -c, --config <CONFIG>     建置組態（預設：Release，可選 Debug）
  -o, --output <DIR>        輸出目錄（單一平台預設：publish/<runtime>-standalone；
                            all 模式預設：publish/<rid>-standalone）
      --skip-tests          略過單元測試
  -h, --help                顯示此說明
EOF
}

while [[ $# -gt 0 ]]; do
  case "$1" in
    -r|--runtime)
      RUNTIME="${2:?缺少 --runtime 參數值}"
      shift 2
      ;;
    -c|--config)
      CONFIGURATION="${2:?缺少 --config 參數值}"
      shift 2
      ;;
    -o|--output)
      OUTPUT_DIR="${2:?缺少 --output 參數值}"
      shift 2
      ;;
    --skip-tests)
      SKIP_TESTS=true
      shift
      ;;
    -h|--help)
      usage
      exit 0
      ;;
    *)
      echo "錯誤：未知參數 $1" >&2
      usage >&2
      exit 1
      ;;
  esac
done

case "$RUNTIME" in
  win-x64) RIDS=("win-x64") ;;
  win-x86) RIDS=("win-x86") ;;
  win-arm64) RIDS=("win-arm64") ;;
  all) RIDS=("win-x64" "win-x86" "win-arm64") ;;
  *)
    echo "錯誤：不支援的 Runtime '$RUNTIME'（僅支援 win-x64、win-x86、win-arm64、all）。" >&2
    exit 1
    ;;
esac

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PROJECT_PATH="$REPO_ROOT/src/AppMonitor.UI/AppMonitor.UI.csproj"
SOLUTION_PATH="$REPO_ROOT/AppMonitor.sln"

if [[ -z "$OUTPUT_DIR" ]]; then
  BASE_OUTPUT_DIR="$REPO_ROOT/publish"
elif [[ "$OUTPUT_DIR" != /* ]]; then
  BASE_OUTPUT_DIR="$REPO_ROOT/$OUTPUT_DIR"
else
  BASE_OUTPUT_DIR="$OUTPUT_DIR"
fi

if ! command -v dotnet >/dev/null 2>&1; then
  echo "錯誤：找不到 dotnet SDK，請先安裝 .NET 8.0 SDK。" >&2
  exit 1
fi

echo "=== AppMonitor 獨立執行檔建置 ==="
echo "Runtime       : ${RIDS[*]}"
echo "Configuration : $CONFIGURATION"
echo "BaseOutputDir : $BASE_OUTPUT_DIR"
echo

if [[ "$SKIP_TESTS" == false ]]; then
  echo "[1/2] 執行單元測試..."
  dotnet test "$SOLUTION_PATH" -c "$CONFIGURATION" --nologo
else
  echo "[1/2] 已略過單元測試。"
fi

echo "[2/2] 開始發佈單檔獨立執行檔（免安裝 .NET Runtime）..."
RESULTS=()

for RID in "${RIDS[@]}"; do
  if [[ "$RUNTIME" == "all" || -z "$OUTPUT_DIR" ]]; then
    TARGET_DIR="$BASE_OUTPUT_DIR/${RID}-standalone"
  else
    TARGET_DIR="$BASE_OUTPUT_DIR"
  fi

  echo
  echo "--- 發佈 $RID -> $TARGET_DIR ---"
  rm -rf "$TARGET_DIR"

  dotnet publish "$PROJECT_PATH" \
    -c "$CONFIGURATION" \
    -r "$RID" \
    --self-contained true \
    -p:PublishSingleFile=true \
    -p:IncludeNativeLibrariesForSelfExtract=true \
    -p:EnableCompressionInSingleFile=true \
    -p:DebugType=none \
    -p:DebugSymbols=false \
    -o "$TARGET_DIR"

  EXE_PATH="$TARGET_DIR/AppMonitor.exe"
  CONFIG_PATH="$TARGET_DIR/appsettings.json"

  if [[ ! -f "$EXE_PATH" ]]; then
    echo "錯誤：發佈 $RID 完成但找不到執行檔：$EXE_PATH" >&2
    exit 1
  fi
  if [[ ! -f "$CONFIG_PATH" ]]; then
    echo "錯誤：發佈 $RID 完成但找不到設定檔：$CONFIG_PATH" >&2
    exit 1
  fi

  SIZE="$(ls -lh "$EXE_PATH" | awk '{print $5}')"
  RESULTS+=("$RID"$'\t'"$SIZE"$'\t'"$EXE_PATH")
done

echo
echo "=== 建置成功 ==="
printf '%-12s %-10s %s\n' "Runtime" "Size" "Executable"
for ROW in "${RESULTS[@]}"; do
  IFS=$'\t' read -r R S P <<< "$ROW"
  printf '%-12s %-10s %s\n' "$R" "$S" "$P"
done
echo "直接將對應平台的資料夾複製到目標 Windows 主機即可執行，無需安裝 .NET Runtime。"
