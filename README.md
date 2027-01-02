# AppMonitor

基於 **.NET 8.0 WinForms** 的輕量級系統匣常駐監控工具，支援在**無系統管理員權限（同登入使用者）**下自動監控：
- 桌面 GUI 程式（存活與視窗無回應偵測、含子程序樹強制重啟）
- 本機 `.NET Web API` / Console 程式（`CommandLineContains` 精準比對 + HTTP/HTTPS 健康檢查連動重啟）
- 外部 / 遠端 API（僅檢查、亮燈與記錄日誌）

並內建防重啟風暴與熔斷機制（Circuit Breaker）、啟動寬限期、維護暫停模式、**循序啟動 Loading 畫面**、**內建「系統設定」圖形介面**、`appsettings.json` 缺失自動建立與熱重載、單一實例防護、使用者登入自啟（`HKCU\...\Run`）與 Serilog 每日滾動文字日誌。

## 文件
- 軟體規格書：[SPEC.md](./SPEC.md)
- 使用者說明書：[USER_GUIDE.md](./USER_GUIDE.md)

## 專案結構
```text
AppMonitor.sln
├── src/
│   ├── AppMonitor.Core/     # 監控排程、狀態機、程序與 API 健康檢查核心 (net8.0)
│   └── AppMonitor.UI/       # WinForms 介面、系統匣、即時日誌與啟動整合 (net8.0-windows)
└── tests/
    └── AppMonitor.Tests/    # xUnit 單元測試 (net8.0)
```

## 建置與測試
```bash
dotnet restore
dotnet build --configuration Release --no-restore
dotnet test --configuration Release --no-build
```

## Windows 發佈
`AppMonitor.UI.csproj` 已預設為 **Self-Contained Single-File（`win-x64`，免安裝 .NET Runtime）**，直接執行 `dotnet build -c Release` 或不帶參數的 `dotnet publish src\AppMonitor.UI\AppMonitor.UI.csproj -c Release` 即會產出獨立單檔執行檔。

```powershell
# 直接發佈（預設即為 win-x64 Self-Contained Single-File）
dotnet publish src\AppMonitor.UI\AppMonitor.UI.csproj -c Release

# 使用編譯指令碼（預設略過單元測試，直接產出免 Runtime 單檔，預設 win-x64）
.\build-standalone.ps1          # PowerShell（Windows）
.\build-standalone.bat          # CMD / 直接雙擊（Windows）
./build-standalone.sh           # Bash（Linux / macOS 交叉編譯）

# 一次編譯所有 Windows 平台（win-x64 / win-x86 / win-arm64）
.\build-standalone.ps1 -Runtime all
./build-standalone.sh --runtime all
```

預設發佈輸出位於 `src\AppMonitor.UI\bin\Release\net8.0-windows\win-x64\publish\`，使用指令碼則輸出至 `publish\<rid>-standalone\`，內含單一 `AppMonitor.exe` 與外部可熱重載的 `appsettings.json`（若僅複製 `AppMonitor.exe`，首次啟動亦會自動建立預設設定檔）。
