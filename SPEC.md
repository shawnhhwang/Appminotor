# AppMonitor 軟體規格書

> **文件版本**：v1.1.0  
> **目標平台**：.NET 8.0 (`net8.0-windows`) — Windows 10 / 11 / Windows Server 2019+  
> **應用程式類型**：Windows Forms (WinForms) 系統匣常駐監控程式（一般使用者權限 / 同登入使用者）

---

## 1. 專案概述與目標

### 1.1 核心目標
**AppMonitor** 是一支持續常駐於 Windows 系統匣（System Tray）的輕量級監控程式，以**一般使用者權限**運行於目前登入使用者的 Session 中，負責依設定週期（預設 **每 60 秒**）檢查：
1. **本機常駐程式（Process）**：涵蓋 **GUI 桌面程式**與 **本機 `.NET Web API / Console` 程式**；確認是否正在執行且有回應，若未啟動、當掉或無回應，自動強制終止並重新啟動。
2. **特定 API 端點（HTTP / HTTPS Health Check）**：確認本機或遠端 API 是否正常回應、符合預期狀態碼與內容關鍵字，並支援「異常時連動重啟對應本機程式」或「僅記錄錯誤日誌並更新 UI 燈號」。
3. **日誌紀錄**：所有狀態變化、異常原因與重啟紀錄皆統一寫入**每日滾動文字日誌**（第一版不整合外部告警通知管道，以保持程式輕量單純）。

### 1.2 適用情境
- 產線、POS、Kiosk、辦公機等需確保桌面程式或背景工具 24/7 不中斷執行的環境。
- 尚未包裝成 Windows Service 的本機 .NET Web API / Worker / Console 常駐程式。
- 需要統一監控多個本機程式與內部/外部關鍵 API 健康狀態的單機維運情境。

---

## 2. 核心功能規格

### 2.1 處理程序（Process）監控與自動恢復

| 功能項目 | 規格說明 |
|---|---|
| **精準程序比對** | 支援三種比對條件（可組合使用）：<br>1. `ProcessName`：比對執行檔名稱（不含 `.exe`）。<br>2. `ExecutablePath`：比對完整執行檔路徑（避免同名程式誤判）。<br>3. `CommandLineContains`：比對啟動參數關鍵字（適用於多個 `dotnet.exe` / `node.exe` / `python.exe` 共用同執行檔名的情境，透過 WMI / `System.Management` 查詢 `Win32_Process`）。<br>**同使用者過濾**：列舉程序時若遇 `SYSTEM` 或其他使用者之程序，存取 `MainModule` 或 `CommandLine` 可能回傳 `AccessDenied` 或 `null`，須安全捕捉並略過，不影響同登入使用者程序之比對。 |
| **存活狀態檢查** | 檢查是否存在符合條件且 `HasExited == false` 的執行個體。若不存在，判定為 **NotRunning**，觸發啟動流程。 |
| **無回應偵測** | - **GUI 視窗程式**：透過 `Process.Responding` 檢查視窗訊息迴圈是否正常回應（可設定連續無回應次數閾值，避免瞬間 I/O 卡頓誤殺）。<br>- **重要限制**：`Process.Responding` 僅對具有訊息迴圈（Message Loop）的 GUI 程式有效。對於 Console、無介面背景程式或 Web API，`MainWindowHandle` 通常為 `IntPtr.Zero`，`Responding` 可能永遠回傳 `true` 或無法反映真實卡死狀態。因此 **Console / Web API 程式應停用 `CheckResponding`，改搭配 API 健康檢查（或 TCP Port 檢查）判定是否無回應**。 |
| **強制終止（Kill）** | 判定當掉或無回應時，先嘗試溫和關閉（GUI 可選擇 `CloseMainWindow()` 等待數秒），超時或失敗後呼叫 `Process.Kill(entireProcessTree: true)` 強制終止整個程序樹（避免子程序殘留佔用 Port 或檔案鎖定），並等待最多 `KillTimeoutSeconds` 確認完全退出。 |
| **重新啟動（Start）** | 透過 `ProcessStartInfo` 啟動程式，支援設定：<br>- `ExecutablePath`（必填）<br>- `Arguments`（命令列參數）<br>- `WorkingDirectory`（工作目錄，未指定時預設取執行檔所在目錄）<br>- `WindowStyle`（`Normal` / `Minimized` / `Maximized` / `Hidden`）<br>- `UseShellExecute`（依需求控制環境與關聯開啟）<br>啟動後進入 **啟動寬限期（StartupGracePeriodSeconds）**，避免慢啟動程式在初始化期間被重複誤殺。 |
| **多開防呆（可選）** | 若偵測到同一個監控目標意外存在多個實例，依設定決定「僅記錄警告」或「保留 PID 較新/較舊者，其餘略過」（預設不自動砍除多餘實例，以確保安全）。 |

### 2.2 特定 API 健康檢查

| 功能項目 | 規格說明 |
|---|---|
| **HTTP 方法與內容** | 支援 `GET`、`POST`、`HEAD`；可自訂 `Headers`（例如 `Authorization: Bearer ...`、`X-API-Key`）與 `RequestBody`（含 `ContentType`，預設 `application/json`）。 |
| **逾時控制** | 每個 API 目標可獨立設定 `TimeoutSeconds`（預設 10 秒），避免單一慢回應阻塞整批檢查。 |
| **預期結果驗證** | - `ExpectedStatusCodes`：允許的 HTTP 狀態碼清單（預設 `[200]`，例如可設 `[200, 204]`）。<br>- `ExpectedResponseContains`（選填）：驗證回應 Body 是否包含指定字串（例如 `"Healthy"` 或 `"status":"ok"`）。 |
| **憑證選項** | `IgnoreSslErrors`（預設 `false`）：支援內網環境使用自簽憑證的 HTTPS 端點。 |
| **回應延遲監控** | 記錄每次檢查耗時（毫秒）。若請求成功但耗時超過 `LatencyWarningMs`（例如 3000 ms），標記為 **Degraded（回應緩慢）**，不觸發重啟但於 UI 顯示黃燈並寫入 Warning 日誌。 |
| **兩種運作模式** | 1. **綁定本機 Process（`ProcessAndApi`）**：同時設定 `Process` 與 `ApiCheck` 區塊。若 Process 不存在則直接啟動；若 Process 存在但 API 連續失敗達 `ConsecutiveFailureThreshold` 次，強制終止並重啟該 Process。<br>2. **純遠端 / 外部 API 監控（`ApiOnly`）**：僅設定 `ApiCheck`，失敗達閾值時標記異常（UI 亮紅燈）並記錄 Error 日誌，不執行重啟動作。 |

### 2.3 監控狀態機（State Machine）

每個監控項目獨立維護以下狀態：

```mermaid
stateDiagram-v2
    [*] --> Healthy: 初始檢查正常
    [*] --> Failing: 初始檢查失敗

    Healthy --> Degraded: API 成功但延遲超標
    Degraded --> Healthy: API 延遲恢復正常
    Degraded --> Failing: 檢查失敗 / 無回應
    Healthy --> Failing: 未執行 / 無回應 / API 失敗

    Failing --> Failing: 未達連續失敗閾值 (計數 +1)
    Failing --> Restarting: 達失敗閾值 且為 Process 類型 且未熔斷
    Failing --> CircuitOpen: 重啟次數超過時間窗上限

    Restarting --> Cooldown: 啟動完成 (進入寬限期)
    Restarting --> CircuitOpen: 啟動失敗且達熔斷上限
    Cooldown --> Healthy: 寬限期後檢查通過
    Cooldown --> Failing: 寬限期後仍失敗

    CircuitOpen --> Healthy: 人工重試/重置成功
    CircuitOpen --> Cooldown: 達自動重置時間 (選填)

    Healthy --> Paused: 手動暫停 / 維護模式
    Degraded --> Paused: 手動暫停 / 維護模式
    Failing --> Paused: 手動暫停 / 維護模式
    CircuitOpen --> Paused: 手動暫停 / 維護模式
    Paused --> Healthy: 恢復監控且檢查通過
    Paused --> Failing: 恢復監控且檢查失敗
```

- **Healthy（正常 / 綠燈）**：Process 存活且回應正常（若有 API 則狀態碼與關鍵字皆符合且未超遲）。
- **Degraded（緩慢 / 黃燈）**：檢查成功但 API 回應時間超過 `LatencyWarningMs`。
- **Failing（異常 / 橘燈或紅燈）**：偵測到失敗，尚未達連續失敗閾值（或為 `ApiOnly` 模式已記錄異常）。
- **Restarting（重啟中 / 藍燈）**：正在執行強制終止與重新啟動程序。
- **Cooldown（冷卻 / 啟動寬限中 / 紫燈）**：剛啟動完成，暫不判定失敗，等待程式完成初始化。
- **CircuitOpen（熔斷停止自動重啟 / 紅燈警示）**：短時間內重啟過於頻繁，停止自動重啟並寫入 Fatal/Error 日誌，避免無限重啟風暴消耗系統資源。
- **Paused（暫停 / 灰燈）**：使用者手動暫停或處於維護模式，略過檢查與重啟。

---

## 3. 輔助功能規劃（系統穩定與維運必備）

### 3.1 防重啟風暴與熔斷機制（Anti-Flapping & Circuit Breaker）
- **連續失敗確認（`ConsecutiveFailureThreshold`）**：預設 `2` 次（對於「程式根本不在執行中」可選擇立即啟動 `RestartImmediatelyWhenNotRunning: true`，而對「無回應」或「API 失敗」則須連續失敗達閾值才強制重啟，避免瞬間卡頓誤殺）。
- **啟動寬限期（`StartupGracePeriodSeconds`）**：重啟或首次拉起後，預設等待 `30` 秒才開始進行無回應與 API 健康檢查。
- **時間窗重啟上限（`MaxRestartsInWindow` / `RestartWindowMinutes`）**：例如 10 分鐘內最多自動重啟 `3` 次。超過上限後狀態轉為 `CircuitOpen`，停止自動重啟並寫入錯誤日誌與更新 UI 警示狀態，等待人工介入（亦支援設定 `CircuitResetMinutes` 到期後自動再試一次）。
- **重啟冷卻間隔（`MinRestartCooldownSeconds`）**：兩次重啟動作之間強制間隔至少數秒（預設 15 秒）。

### 3.2 日誌與稽核記錄策略（Serilog 文字日誌）
> [!NOTE]
> 第一版（v1）依需求僅採用**文字日誌**作為紀錄與事後稽核依據，不納入外部告警通知管道（如 Email / 即時通訊軟體推播）。若未來有需要再行擴充。

- 使用 **Serilog** 進行結構化文字日誌記錄：
  - **文字檔案輸出**：每日滾動（`RollingInterval.Day`），預設儲存於執行目錄 `./logs/appmonitor-YYYYMMDD.log`，並設定保留天數（預設 30 天）避免塞滿硬碟。
  - **記錄層級與內容**：
    - `Information`：監控啟動/停止、設定檔載入/熱重載、偵測到未執行並拉起、恢復正常、使用者手動操作（稽核）。
    - `Warning`：API 回應緩慢（`Degraded`）、單次失敗尚未達閾值、略過無權限存取之他使用者程序。
    - `Error` / `Fatal`：連續失敗觸發強制重啟、啟動失敗、API 異常、進入熔斷狀態（`CircuitOpen`）、設定檔格式錯誤、未預期例外。
  - **防洗版考量**：正常（`Healthy`）的例行檢查結果預設僅於 `Debug` 層級記錄（可透過設定切換），避免每日產生過大文字日誌。
  - **UI 即時日誌檢視**：主視窗底部提供最新 N 筆（例如 500 筆）即時捲動日誌，支援依層級篩選與一鍵開啟日誌資料夾。

### 3.3 單一實例與開機自動啟動（一般使用者權限）
- **單一實例防護**：啟動時建立**當前登入 Session 專用**的具名 `Mutex`（`Local\AppMonitor_SingleInstance`）。
  - 使用 `Local\` 而非 `Global\`，確保無管理員權限的使用者不會因全域命名空間 ACL 限制而失敗，且多人共用同一台主機時各登入使用者互不衝突。
  - 若偵測到已有實例執行中，提示訊息後直接退出，避免重複拉起程式互相干擾。
- **開機 / 登入自動啟動（可設定）**：
  - 寫入當前使用者登錄檔 **`HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Run`**。
  - 此路徑**不需要系統管理員權限**，也不會觸發 UAC 提示，完全符合「同一登入使用者開啟」的使用情境。

### 3.4 維護模式、手動控制與設定熱重載
- **全域暫停 / 維護模式**：一鍵暫停所有監控（可選擇「直到手動恢復」或「暫停 15 / 30 / 60 分鐘後自動恢復」），方便人工進行版本更新或部署。
- **單項手動操作**：於清單中對任一項目執行「立即檢查」、「立即強制重啟」、「暫停 / 恢復」、「重置熔斷」。
- **`appsettings.json` 熱重載**：透過 `IOptionsMonitor<T>` 監聽設定檔變更，儲存後自動驗證設定格式並套用（若 JSON 格式錯誤，保留舊設定繼續運作並記錄錯誤日誌，絕不崩潰）。

---

## 4. 使用者介面（WinForms UI）規劃

### 4.1 系統匣（NotifyIcon）行為
- 啟動時可設定是否預設最小化至系統匣（`StartMinimizedToTray`）。
- 點擊主視窗右上角關閉按鈕（`X`）時，**不結束程式**，而是隱藏視窗並縮至系統匣。
- **圖示狀態反映**：依整體健康度切換系統匣圖示顏色（綠：全部正常、黃：有項目 Degraded、紅：有項目 Failing 或 CircuitOpen、灰：已暫停）。
- **雙擊系統匣圖示**：顯示並還原主視窗至前景。
- **右鍵選單項目**：
  - 顯示主視窗
  - 立即全部檢查
  - 暫停監控（子選單：暫停 15 分鐘 / 30 分鐘 / 60 分鐘 / 持續暫停）或恢復監控
  - 開啟設定檔（`appsettings.json`）
  - 開啟日誌資料夾
  - 結束 AppMonitor（跳出確認對話框後真正結束程式）

### 4.2 主視窗佈局（線框概念）

```text
+---------------------------------------------------------------------------------+
| AppMonitor - 系統監控工具                                             [_][□][X] |
+---------------------------------------------------------------------------------+
| [▶ 立即全部檢查] [⏸ 暫停監控 v] [⚙ 開啟設定檔] [📂 開啟日誌]  | 狀態: 監控中   |
+---------------------------------------------------------------------------------+
| 監控項目清單 (DataGridView)                                                      |
|---------------------------------------------------------------------------------|
| 狀態 | 名稱          | 類型         | PID   | 延遲   | 失敗/重啟 | 最後檢查 | 備註 |
|------+---------------+--------------+-------+--------+-----------+----------+------|
| ● 綠 | POS 主程式    | Process      | 14220 | -      | 0 / 0     | 13:02:00 | 正常 |
| ● 綠 | Order API     | Process+API  | 8812  | 42 ms  | 0 / 1     | 13:02:01 | 200  |
| ● 黃 | Payment API   | ApiOnly      | -     | 3250ms | 0 / 0     | 13:02:02 | 緩慢 |
| ● 紅 | Legacy Sync   | Process      | -     | -      | 3 / 3     | 13:02:02 | 熔斷 |
+---------------------------------------------------------------------------------+
| [▲/▼ 即時日誌]  [層級: 全部 v]  [清空畫面]                                       |
| 13:02:01 [INF] Order API 健康檢查通過 (HTTP 200, 42ms)                           |
| 13:02:02 [WRN] Payment API 回應緩慢 (HTTP 200, 3250ms > 3000ms)                 |
| 13:02:02 [ERR] Legacy Sync 10 分鐘內已重啟 3 次，進入熔斷狀態 (CircuitOpen)        |
+---------------------------------------------------------------------------------+
| 監控中: 4 項 (正常 2 / 緩慢 1 / 異常 1)          | 下次檢查倒數: 48 秒 | v1.1.0   |
+---------------------------------------------------------------------------------+
```

- **右鍵選單（針對選取的資料列）**：立即檢查此項、強制重啟此項、暫停/恢復此項、重置熔斷、開啟目標所在資料夾、複製最後錯誤訊息。
- **底部狀態列**：顯示總覽統計與距離下次自動檢查的倒數秒數。

---

## 5. 設定檔規格（`appsettings.json`）

### 5.1 完整設定檔範例

```json
{
  "MonitorSettings": {
    "CheckIntervalSeconds": 60,
    "StartMinimizedToTray": true,
    "AutoStartOnBoot": false,
    "LogRetentionDays": 30,
    "LogHealthyChecks": false,
    "MaxUiLogLines": 500,
    "Defaults": {
      "ConsecutiveFailureThreshold": 2,
      "RestartImmediatelyWhenNotRunning": true,
      "StartupGracePeriodSeconds": 30,
      "KillTimeoutSeconds": 10,
      "MinRestartCooldownSeconds": 15,
      "MaxRestartsInWindow": 3,
      "RestartWindowMinutes": 10,
      "CircuitResetMinutes": 0
    }
  },
  "Targets": [
    {
      "Id": "pos-client",
      "Name": "POS 桌面主程式",
      "Enabled": true,
      "Type": "Process",
      "Process": {
        "ProcessName": "PosClient",
        "ExecutablePath": "C:\\Apps\\PosClient\\PosClient.exe",
        "CommandLineContains": null,
        "WorkingDirectory": "C:\\Apps\\PosClient",
        "Arguments": "--minimized",
        "WindowStyle": "Normal",
        "CheckResponding": true,
        "TryGracefulCloseFirst": true,
        "GracefulCloseTimeoutSeconds": 5
      }
    },
    {
      "Id": "order-api",
      "Name": "Order 本機 Web API",
      "Enabled": true,
      "Type": "ProcessAndApi",
      "ConsecutiveFailureThreshold": 2,
      "StartupGracePeriodSeconds": 45,
      "Process": {
        "ProcessName": "dotnet",
        "ExecutablePath": "C:\\Program Files\\dotnet\\dotnet.exe",
        "CommandLineContains": "OrderApi.dll",
        "StartExecutablePath": "C:\\Program Files\\dotnet\\dotnet.exe",
        "WorkingDirectory": "C:\\Apps\\OrderApi",
        "Arguments": "OrderApi.dll --urls http://localhost:5100",
        "WindowStyle": "Hidden",
        "CheckResponding": false
      },
      "ApiCheck": {
        "Url": "http://localhost:5100/health",
        "Method": "GET",
        "TimeoutSeconds": 10,
        "Headers": {
          "X-Health-Key": "${ORDER_API_HEALTH_KEY}"
        },
        "ExpectedStatusCodes": [ 200 ],
        "ExpectedResponseContains": "Healthy",
        "IgnoreSslErrors": false,
        "LatencyWarningMs": 2000
      }
    },
    {
      "Id": "external-payment-api",
      "Name": "外部金流 API",
      "Enabled": true,
      "Type": "ApiOnly",
      "ConsecutiveFailureThreshold": 3,
      "ApiCheck": {
        "Url": "https://payment.internal.local/api/ping",
        "Method": "POST",
        "TimeoutSeconds": 10,
        "ContentType": "application/json",
        "RequestBody": "{\"source\":\"AppMonitor\"}",
        "Headers": {
          "Authorization": "Bearer ${PAYMENT_API_TOKEN}"
        },
        "ExpectedStatusCodes": [ 200, 204 ],
        "ExpectedResponseContains": "ok",
        "IgnoreSslErrors": true,
        "LatencyWarningMs": 3000
      }
    }
  ]
}
```

### 5.2 主要欄位說明

| 區段 / 欄位 | 型別 | 預設值 | 說明 |
|---|---|---|---|
| `MonitorSettings.CheckIntervalSeconds` | `int` | `60` | 全域監控輪詢間隔（秒），最小建議值 `5` |
| `MonitorSettings.StartMinimizedToTray` | `bool` | `true` | 啟動時是否直接縮至系統匣 |
| `MonitorSettings.AutoStartOnBoot` | `bool` | `false` | 是否寫入 `HKCU\...\Run` 登入自動啟動 |
| `MonitorSettings.LogRetentionDays` | `int` | `30` | 文字日誌檔案保留天數 |
| `MonitorSettings.LogHealthyChecks` | `bool` | `false` | 是否將每次「正常」檢查結果寫入文字日誌（關閉可避免洗版） |
| `MonitorSettings.Defaults.ConsecutiveFailureThreshold` | `int` | `2` | 連續失敗幾次後才觸發重啟或正式判定異常 |
| `MonitorSettings.Defaults.RestartImmediatelyWhenNotRunning` | `bool` | `true` | Process 完全不存在時是否跳過失敗次數累計並立即啟動 |
| `MonitorSettings.Defaults.StartupGracePeriodSeconds` | `int` | `30` | 啟動/重啟後的寬限期（秒），期間不進行無回應或 API 失敗判定 |
| `MonitorSettings.Defaults.MaxRestartsInWindow` | `int` | `3` | 時間窗內允許的最大自動重啟次數 |
| `MonitorSettings.Defaults.RestartWindowMinutes` | `int` | `10` | 防重啟風暴的時間窗長度（分鐘） |
| `MonitorSettings.Defaults.CircuitResetMinutes` | `int` | `0` | 熔斷後自動重置等待分鐘數（`0` 表示需人工重置） |
| `Targets[].Type` | `string` | 必填 | `Process` / `ProcessAndApi` / `ApiOnly` |
| `Targets[].Process.ProcessName` | `string` | 必填 | 執行檔名稱（不含 `.exe`），用以縮小搜尋範圍 |
| `Targets[].Process.ExecutablePath` | `string` | 選填 | 用於比對執行個體完整路徑，亦作為預設啟動路徑 |
| `Targets[].Process.StartExecutablePath` | `string` | 選填 | 若啟動執行檔與比對路徑不同時指定（選填，否則回退至 `ExecutablePath`） |
| `Targets[].Process.CommandLineContains` | `string` | 選填 | 命令列參數關鍵字比對（如 `OrderApi.dll`） |
| `Targets[].Process.CheckResponding` | `bool` | `true` | 是否檢查 GUI 視窗回應（Console / Web API 請設為 `false`） |
| `Targets[].ApiCheck.ExpectedStatusCodes` | `int[]` | `[200]` | 判定為成功的 HTTP 狀態碼清單 |
| `Targets[].ApiCheck.ExpectedResponseContains` | `string` | 選填 | 回應內容需包含的字串（區分大小寫可固定忽略大小寫） |
| `Targets[].ApiCheck.LatencyWarningMs` | `int` | `3000` | 回應時間超過此毫秒數時標記為 `Degraded` |

> [!TIP]
> API Token 等敏感值（如 `${ORDER_API_HEALTH_KEY}`）支援於載入設定後從使用者環境變數展開替換，避免機密直接以明碼寫入版控檔案。

---

## 6. 技術架構與專案結構（.NET 8.0）

### 6.1 建議技術棧與套件

| 用途 | 套件 / 技術 |
|---|---|
| 執行平台 | .NET 8.0 SDK (`net8.0-windows`, `UseWindowsForms=true`) |
| 主機與設定綁定 | `Microsoft.Extensions.Hosting`、`Microsoft.Extensions.Options.ConfigurationExtensions`（支援 `IOptionsMonitor<T>` 熱重載） |
| HTTP 健康檢查 | `Microsoft.Extensions.Http`（`IHttpClientFactory` 管理連線池，避免 Socket Exhaustion） |
| 日誌框架 | `Serilog`、`Serilog.Sinks.File`、自訂記憶體 Sink 推送至 UI |
| 命令列比對 | `System.Management`（僅在設定 `CommandLineContains` 時透過 WMI 查詢 `Win32_Process`） |
| 單元測試 | `xUnit`、`Moq`（或 `NSubstitute`） |

### 6.2 分層專案結構

```text
AppMonitor/
├── AppMonitor.sln
├── src/
│   ├── AppMonitor.Core/                    # 核心邏輯層 (不直接依賴 WinForms，便於測試)
│   │   ├── Configuration/                  # MonitorOptions, TargetConfig, 設定驗證器
│   │   ├── Models/                         # TargetState, TargetRuntimeStatus, HealthCheckResult
│   │   └── Services/
│   │       ├── IProcessMonitorService.cs   # 程序搜尋、存活/回應檢查、Kill/Start
│   │       ├── ProcessMonitorService.cs
│   │       ├── IApiHealthCheckService.cs   # HTTP/HTTPS 檢查與延遲量測
│   │       ├── ApiHealthCheckService.cs
│   │       └── MonitorOrchestrator.cs      # 背景 PeriodicTimer 排程、狀態機、防風暴與熔斷
│   │
│   └── AppMonitor.UI/                      # WinForms 介面層 (net8.0-windows)
│       ├── app.manifest                    # 設定 requestedExecutionLevel level="asInvoker"
│       ├── Program.cs                      # Local\ Mutex 單一實例檢查、Host/DI 建立、Serilog 初始化
│       ├── appsettings.json                # 預設設定檔（輸出目錄複製保留）
│       ├── Forms/
│       │   └── MainForm.cs                 # 主視窗 DataGridView、工具列、即時日誌、狀態列
│       ├── Services/
│       │   ├── TrayIconService.cs          # NotifyIcon、圖示狀態切換、右鍵選單
│       │   ├── StartupManager.cs           # 開機自啟設定 (HKCU\...\Run)
│       │   └── UiLogSink.cs                # Serilog 自訂 Sink，透過事件推播至 UI
│       └── Resources/                      # 綠/黃/紅/灰系統匣圖示檔 (.ico)
│
└── tests/
    └── AppMonitor.Tests/                   # 單元測試 (net8.0)
        ├── StateMachineTests.cs            # 連續失敗、寬限期、熔斷、重置邏輯測試
        ├── ApiHealthCheckTests.cs          # 狀態碼、關鍵字、延遲、Timeout 測試
        └── ConfigValidationTests.cs        # 設定檔驗證與環境變數展開測試
```

---

## 7. 權限、安全性與非功能性需求

### 7.1 一般使用者權限與同使用者運行（無需系統管理員）
- 本程式**不需要系統管理員權限**，將於 `app.manifest` 明確設定 `<requestedExecutionLevel level="asInvoker" uiAccess="false" />`，啟動時不會觸發 UAC 提示。
- **與同一登入使用者的相容性**：只要受監控的常駐程式也是由**同一個登入使用者**開啟（無提權），以下操作皆可在一般使用者權限下正常運作：
  - 列舉程序與檢查 `HasExited`
  - 讀取 `MainModule.FileName`（比對 `ExecutablePath`）
  - 透過 WMI `Win32_Process` 讀取 `CommandLine`（比對 `CommandLineContains`）
  - 檢查 GUI 視窗之 `Process.Responding`
  - 呼叫 `CloseMainWindow()` 與 `Kill(entireProcessTree: true)`
  - 啟動新程序（`Process.Start`）
  - 寫入 `HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Run` 登入自啟
  - 建立 `Local\AppMonitor_SingleInstance` 單一實例 `Mutex`
- **防呆與邊界處理**：若主機上同時存在 `SYSTEM`、背景服務或其他使用者的同名程序，存取其 `MainModule` 或 `CommandLine` 時會收到 `Win32Exception`（AccessDenied）、`UnauthorizedAccessException` 或 `null`；程式必須捕捉並安全略過該程序，避免中斷監控流程。若目標設定檔誤指派到高權限程序，應於 UI 備註欄與錯誤日誌明確提示權限不足。

### 7.2 安全性考量
- API Token 等機密資訊，建議透過使用者環境變數 `${ENV_VAR}` 注入，避免明碼寫入版控。
- `IgnoreSslErrors` 預設為 `false`，僅在明確指定之內網 API 目標才啟用，不應全域關閉 TLS 驗證。
- `ProcessStartInfo` 啟動參數嚴格依設定檔帶入，避免將外部不可信字串直接拼接至 Shell 指令。
- 日誌目錄（`./logs`）須位於當前使用者具有寫入權限的位置（若應用程式安裝於唯讀目錄，應改寫入 `%LOCALAPPDATA%\AppMonitor\logs`）。

### 7.3 效能與穩定性需求
- **非同步與不阻塞 UI**：所有監控輪詢、API 請求、程序終止等待皆須以 `async/await` 在背景執行，並透過 `BeginInvoke` 安全更新 WinForms UI 控制項。
- **防止檢查重入（Non-Overlapping）**：使用 `PeriodicTimer` 搭配 `SemaphoreSlim(1, 1)`，避免上一輪檢查尚未結束時下一輪已觸發重疊執行；同時支援多個目標以有限平行度檢查（例如 `MaxDegreeOfParallelism` 避免瞬間資源飆高）。
- **資源佔用目標**：閒置待機時 CPU 使用率 `< 1%`，記憶體佔用（Working Set）建議控制於 `< 100 MB`。
- **全域例外防護**：掛載 `Application.ThreadException` 與 `AppDomain.CurrentDomain.UnhandledException`，確保單一異常不會導致監控程式本身無預警關閉。

---

## 8. 實作路線圖與驗收標準

### 8.1 分階段實作計畫

| 階段 | 範圍 | 交付目標 |
|---|---|---|
| **Phase 1：MVP 核心與日誌** | - `AppMonitor.Core` 程序監控（存活、無回應、`CommandLineContains` WMI 比對與同使用者過濾、Kill/Start）<br>- API 健康檢查（GET/POST/HEAD、Status Code、關鍵字、延遲、Timeout）<br>- `appsettings.json` 讀取與驗證（含環境變數展開）<br>- WinForms 主視窗 + 系統匣常駐 + `Local\` 單一實例 Mutex + `asInvoker` Manifest<br>- Serilog 每日滾動文字日誌與 UI 即時檢視 | 可在無管理員權限下穩定常駐，每分鐘自動拉起/重啟異常程式、監控 API 並記錄完整文字日誌 |
| **Phase 2：穩定性強化與部署** | - 防重啟風暴與熔斷機制（`CircuitOpen`）<br>- `StartupGracePeriodSeconds` 啟動寬限期<br>- `appsettings.json` 熱重載與錯誤容錯<br>- 維護模式 / 暫停倒數、單項右鍵手動控制、`HKCU\...\Run` 登入自啟<br>- 單元測試與 Publish（Self-Contained / Framework-Dependent 部署選項） | 具備生產環境穩定度，不誤殺、不無限重啟、方便部署至多台一般權限主機 |

### 8.2 驗收標準（Acceptance Criteria）
1. **無管理員權限可用性**：在標準使用者帳號（無系統管理員權限）下啟動不跳 UAC 提示，可正常監控、比對 `CommandLineContains` 並重啟同使用者開啟之 GUI 與 Web API / Console 程式。
2. **未啟動自動拉起**：手動關閉受監控程式後，於下一次檢查週期（預設 ≤ 60 秒）內自動啟動該程式，狀態由異常恢復為正常並寫入日誌。
3. **崩潰 / 無回應自動重啟**：模擬程式崩潰或 GUI 凍結無回應達連續失敗閾值後，成功強制終止（無殘留子程序）並重新啟動。
4. **API 異常偵測與連動**：
   - `ProcessAndApi` 模式下，API 回傳錯誤狀態碼、逾時或缺少關鍵字達閾值時，自動重啟對應本機 Process。
   - `ApiOnly` 模式下，僅標記異常（UI 亮紅燈）並記錄 Error 日誌，不執行重啟動作。
5. **防重啟風暴**：若目標程式啟動後立即閃退，在 10 分鐘內重啟達 3 次後自動進入 `CircuitOpen` 狀態停止重啟並寫入 Error/Fatal 日誌。
6. **UI 與系統匣體驗**：點擊視窗 `X` 縮至系統匣且持續監控；雙擊還原視窗；右鍵結束需經確認；同一使用者重複執行第二次 `.exe` 不會開啟第二個實例。
7. **設定錯誤容錯**：修改 `appsettings.json` 為無效 JSON 並存檔時，程式不崩潰，保留前一份有效設定繼續監控並記錄錯誤日誌。
8. **日誌稽核**：所有偵測異常、重啟、熔斷、恢復與手動操作皆正確寫入每日滾動文字日誌檔，且例行正常檢查預設不洗版。
