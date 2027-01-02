# AppMonitor 使用者說明書

> 適用版本：`v1.1.0`  
> 適用平台：Windows 10 / 11 / Windows Server 2019+（.NET 8.0 Desktop Runtime 或 Self-Contained 部署）  
> 權限需求：**一般使用者權限即可（無需系統管理員 / 不會跳出 UAC）**

---

## 1. 軟體簡介

**AppMonitor** 是一支輕量級、常駐於 Windows 系統匣的監控工具，會依設定週期（預設 **每 60 秒**）自動檢查：
- **桌面 GUI 程式**：確認程式是否有在執行、視窗是否正常回應；若未啟動、當掉或凍結無回應，自動強制終止（含子程序樹）並重新啟動。
- **本機 `.NET Web API` / Console 程式**：搭配 HTTP/HTTPS 健康檢查；若程序不在或 API 連續異常，自動強制重啟。
- **外部 / 遠端 API**：僅做健康檢查與延遲監控，異常時亮紅燈並寫入文字日誌（不執行重啟）。
- **防重啟風暴保護**：具備啟動寬限期、連續失敗確認、重啟冷卻時間與時間窗熔斷機制（`CircuitOpen`），避免異常程式無限重啟拖慢系統。

---

## 2. 系統需求與權限說明

### 2.1 執行環境
- **使用 Framework-Dependent 版本部署時**：目標電腦需安裝 **.NET 8.0 Desktop Runtime (x64)**。
- **使用 Self-Contained 單檔版本部署時**：目標電腦**不需**額外安裝 .NET Runtime，解壓縮即可直接執行。

### 2.2 無管理員權限（同登入使用者）注意事項
- 本程式啟動時採用 `asInvoker`，**不會要求管理員權限**。
- 只要被監控的程式也是由**同一個登入使用者**開啟，即可正常進行程序偵測、`CommandLineContains` 比對、視窗無回應偵測、強制終止與重新啟動。
- 若主機上同時存在 `SYSTEM` 或其他使用者的同名程序，AppMonitor 會自動略過這些無權限存取的程序，不會發生當機。
- **日誌寫入位置**：優先寫入程式目錄下的 `logs\`；若安裝於唯讀目錄（例如受限的 `Program Files`），會自動改寫入 `%LOCALAPPDATA%\AppMonitor\logs\`。
- **單一實例**：同一登入使用者只能開啟一個 AppMonitor（重複點擊會提示已在執行）；多人共用同一台主機時，各登入使用者互不干擾。

---

## 3. 取得、建置與發佈

### 3.1 直接編譯執行
`AppMonitor.UI.csproj` 已預設啟用 **Self-Contained Single-File（`win-x64`，免安裝 .NET Runtime）**：
```powershell
dotnet build AppMonitor.sln -c Release
```
編譯完成後，執行檔位於：
`src\AppMonitor.UI\bin\Release\net8.0-windows\win-x64\AppMonitor.exe`

直接執行不帶額外參數的發佈指令，也會產出獨立單檔執行包（位於 `src\AppMonitor.UI\bin\Release\net8.0-windows\win-x64\publish\`）：
```powershell
dotnet publish src\AppMonitor.UI\AppMonitor.UI.csproj -c Release
```

### 3.2 使用指令碼批次發佈（建議）

直接使用專案根目錄的編譯指令碼，會自動執行單元測試並產出只含 `AppMonitor.exe` 與 `appsettings.json` 的部署資料夾（`publish\<rid>-standalone\`）：
```powershell
# Windows PowerShell
.\build-standalone.ps1

# 或直接雙擊 / CMD 執行
.\build-standalone.bat

# Linux / macOS 交叉編譯
./build-standalone.sh
```
常用參數：
- PowerShell：`.\build-standalone.ps1 -Runtime all`（一次產出 `win-x64`、`win-x86`、`win-arm64` 三個免 Runtime 版本）
- PowerShell：`.\build-standalone.ps1 -Runtime win-x86 -OutputDir D:\Deploy\AppMonitor -SkipTests`
- Bash：`./build-standalone.sh --runtime all`
- Bash：`./build-standalone.sh --runtime win-x86 --output ./out --skip-tests`

> 提醒：發佈後請確認資料夾內包含 `AppMonitor.exe` 與 `appsettings.json`。若只單獨複製 `AppMonitor.exe` 到新主機，首次啟動也會自動建立預設的 `appsettings.json`，再透過內建「系統設定」介面新增監控目標即可。

---

## 4. 設定檔說明（`appsettings.json`）

AppMonitor 會在程式目錄讀取 `appsettings.json`，並**支援熱重載**：修改儲存後立即套用，不需重新啟動 AppMonitor。  
> 若不慎存成無效 JSON 或設定驗證失敗，程式**不會當掉**，會保留上一份有效設定繼續運作，並將錯誤原因寫入日誌。

### 4.1 全域設定（`MonitorSettings`）

| 欄位 | 預設值 | 說明 |
|---|---|---|
| `CheckIntervalSeconds` | `60` | 檢查週期（秒），最小值 `5` |
| `MaxConcurrency` | `4` | 同時檢查的最大平行數量（1～32），建議維持 4 以保持低資源佔用 |
| `StartMinimizedToTray` | `false` | 啟動後是否直接隱藏至右下角系統匣 |
| `AutoStartOnBoot` | `false` | 是否寫入 `HKCU\...\Run` 讓當前使用者登入時自動啟動（免管理員權限） |
| `LogRetentionDays` | `30` | 文字日誌保留天數（超過自動清除） |
| `LogHealthyChecks` | `false` | 是否把每一次「正常」檢查也寫入文字檔（建議保持 `false` 避免檔案過大） |
| `MaxUiLogLines` | `500` | UI 即時日誌區最多保留行數 |

#### 預設防護參數（`MonitorSettings.Defaults`）
個別監控目標也可覆寫下列欄位：

| 欄位 | 預設值 | 說明 |
|---|---|---|
| `ConsecutiveFailureThreshold` | `2` | 連續失敗幾次後才強制重啟 |
| `RestartImmediatelyWhenNotRunning` | `true` | 若程式根本「不在執行中」，是否立即啟動而不需等滿失敗次數 |
| `StartupGracePeriodSeconds` | `30` | 啟動/重啟後的寬限期（秒），期間不判定失敗 |
| `KillTimeoutSeconds` | `10` | 強制終止程序時等待退出的逾時秒數 |
| `MinRestartCooldownSeconds` | `15` | 兩次重啟之間的最小間隔秒數 |
| `MaxRestartsInWindow` | `3` | 時間窗內最多允許自動重啟幾次 |
| `RestartWindowMinutes` | `10` | 防重啟風暴的時間窗（分鐘） |
| `CircuitResetMinutes` | `0` | 進入熔斷後自動重置等待分鐘數（`0` 代表需手動點擊「重置熔斷」） |

### 4.2 監控目標設定範例（`Targets`）

#### 範例 1：監控桌面 GUI 程式（`Process`）
```json
{
  "Id": "pos-client",
  "Name": "POS 桌面主程式",
  "Enabled": true,
  "Type": "Process",
  "Process": {
    "ProcessName": "PosClient",
    "ExecutablePath": "C:\\Apps\\PosClient\\PosClient.exe",
    "WorkingDirectory": "C:\\Apps\\PosClient",
    "Arguments": "",
    "WindowStyle": "Normal",
    "CheckResponding": true,
    "TryGracefulCloseFirst": true,
    "GracefulCloseTimeoutSeconds": 5
  }
}
```
> 提示：GUI 程式可開啟 `CheckResponding: true` 與 `TryGracefulCloseFirst: true`，凍結時會先嘗試溫和關閉，超時再強制終止整個程序樹。

#### 範例 2：監控本機 .NET Web API / Console 程式（`ProcessAndApi`）
```json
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
}
```
> **重要**：
> 1. Web API / Console 程式沒有視窗訊息迴圈，請務必將 `CheckResponding` 設為 `false`，改靠 `ApiCheck` 判定是否卡死。
> 2. 若同時有多個 `dotnet.exe` 執行中，請填入 `CommandLineContains`（例如 `"OrderApi.dll"`）以精準區分目標。
> 3. API Key 等機密可使用 `${環境變數名稱}` 語法從使用者環境變數自動帶入，避免明碼寫在設定檔中。

#### 範例 3：純遠端 / 外部 API 監控（`ApiOnly`）
```json
{
  "Id": "payment-api",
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
    "ExpectedStatusCodes": [ 200, 204 ],
    "ExpectedResponseContains": "ok",
    "IgnoreSslErrors": true,
    "LatencyWarningMs": 3000
  }
}
```
> `ApiOnly` 模式只檢查與記錄日誌／亮紅燈，**不會**執行任何程序重啟。內網自簽憑證可將 `IgnoreSslErrors` 設為 `true`。

---

## 5. 介面與操作說明

### 5.1 啟動 Loading 畫面
開啟 `AppMonitor.exe` 時會先顯示 **循序啟動 Loading 視窗**（顯示目前版本與架構），依序完成 5 個初始化步驟並即時更新進度條：
1. 初始化執行環境與日誌系統（若缺少 `appsettings.json` 會自動建立）
2. 載入並驗證設定檔 `appsettings.json`
3. 建立核心服務與監控排程器
4. 套用登入啟動設定並啟動背景引擎
5. 準備主視窗與系統匣介面

### 5.2 內建「系統設定」介面
可由工具列的「**系統設定**」或右鍵系統匣選單的「**系統設定**」開啟，無須手動編寫 JSON：
- **一般設定**：檢查週期、最大平行檢查數、啟動隱藏至系統匣、登入自啟（`HKCU\...\Run`）、日誌保留天數、正常檢查紀錄、UI 即時日誌行數上限。
- **預設防護與熔斷**：全域連續失敗閾值、未執行立即啟動、寬限期、強制終止逾時、冷卻時間、時間窗最大重啟次數與熔斷重置分鐘數。
- **監控目標管理**：新增、編輯（雙擊項目）、複製、刪除、上下移排序，支援以瀏覽對話框選取 `.exe` 與資料夾，並完整支援 `Process` / `ProcessAndApi` / `ApiOnly` 與進階防護覆寫。
- 儲存時會先執行驗證，並以**原子寫入**更新 `appsettings.json`（保留 `${ENV_VAR}` 佔位符），觸發熱重載立即生效；亦可隨時點「開啟原始 JSON」以文字編輯器檢視。

### 5.3 狀態燈號說明

| 燈號 | 狀態 | 說明 |
|---|---|---|
| 🟢 綠燈 | **正常 (Healthy)** | 程序存活且 API 健康檢查通過 |
| 🟡 黃燈 | **緩慢 (Degraded)** | 檢查成功但 API 回應耗時超過 `LatencyWarningMs`（不重啟） |
| 🔴 紅燈 | **異常 (Failing)** | 程序未啟動、無回應或 API 失敗 |
| 🔴 紅燈 | **熔斷 (CircuitOpen)** | 短時間內重啟次數達上限，已暫停自動重啟，等待人工確認 |
| 🔵 藍燈 | **重啟中 (Restarting)** | 正在終止舊程序並啟動新程序 |
| 🟣 紫燈 | **寬限中 (Cooldown)** | 剛啟動完成，等待程式完成初始化 |
| ⚪ 灰燈 | **暫停 (Paused)** | 已手動暫停、設定停用或處於維護模式 |

### 5.4 工具列與系統匣操作
- **關閉視窗（`X`）**：預設**縮小至右下角系統匣繼續監控**，不會關閉程式。
- **雙擊系統匣圖示**：還原顯示主視窗。
- **系統匣圖示顏色**：反映整體健康狀態（綠：全部正常、黃：有項目緩慢、紅：有異常/熔斷、灰：已暫停）。
- **右鍵系統匣選單**：
  - 顯示主視窗
  - 立即全部檢查
  - 暫停監控（15 / 30 / 60 分鐘自動恢復，或持續暫停）／恢復監控
  - 系統設定
  - 開啟設定檔（`appsettings.json`）
  - 開啟日誌資料夾
  - **結束 AppMonitor**（跳出確認視窗後才真正停止監控並結束）

### 5.5 單項右鍵操作（主視窗清單）
- **立即檢查此項**：不等倒數，立刻檢查該目標。
- **強制重啟此項**：立即執行強制終止與重新啟動（`ApiOnly` 無效）。
- **暫停 / 恢復此項**：單獨暫停某個正在更新或維護的程式。
- **重置熔斷**：當目標進入 `CircuitOpen` 且問題排除後，點此恢復自動監控。
- **開啟目標資料夾**：快速打開該程式的工作目錄。
- **複製最後錯誤訊息**：方便貼上回報或排查問題。

---

## 6. 日誌查詢說明

- 點擊工具列或系統匣的「**開啟日誌資料夾**」即可瀏覽每日文字檔 `appmonitor-YYYYMMDD.log`。
- **預設日誌層級**：
  - `INF`：啟動/停止、設定載入/熱重載、自動拉起、恢復正常、手動操作稽核。
  - `WRN`：API 回應緩慢、單次異常尚未達重啟閾值、略過無權限存取的程序。
  - `ERR` / `FTL`：強制重啟、啟動失敗、API 異常、進入熔斷、設定檔錯誤。
- 主視窗底部的 **即時日誌面板** 可隨時點擊「▲/▼ 即時日誌」折疊，並支援層級篩選與清空畫面；**視窗縮到系統匣時不會進行 UI 重繪**，以節省 CPU 與記憶體資源。

---

## 7. 常見問題（FAQ）

1. **為什麼重啟後顯示「啟動失敗：找不到執行檔」？**  
   請檢查 `Process.ExecutablePath`（或 `StartExecutablePath`）是否為正確的完整路徑，並確認該路徑在 JSON 中有使用雙反斜線 `\\`。
2. **為什麼程式明明有開著，AppMonitor 卻一直顯示「程序未執行」？**  
   - 請確認 `ProcessName` **不含 `.exe`**（例如填 `notepad` 而非 `notepad.exe`）。
   - 若被監控程式是用**系統管理員或其他使用者帳號**開啟的，一般權限的 AppMonitor 無法讀取其資訊，請確認兩者皆由同一登入使用者開啟。
   - 若設定了 `CommandLineContains`，請確認該關鍵字確實出現在目標啟動參數中（不分大小寫）。
3. **程式一直閃退導致進入「熔斷 (CircuitOpen)」怎麼辦？**  
   請先開啟日誌與該程式本身的錯誤日誌排查閃退原因。修正完成後，在主視窗清單對該項目按右鍵 →「**重置熔斷**」即可恢復自動監控。
4. **更新目標程式時不想被 AppMonitor 自動拉起來怎麼辦？**  
   於工具列或系統匣選擇「**暫停監控 → 暫停 15 / 30 / 60 分鐘**」，或對該單一項目按右鍵選擇「**暫停 / 恢復此項**」，更新完成後再恢復即可。
5. **怎麼把敏感的 API Key 從設定檔移除？**  
   在 Windows 的「使用者環境變數」設定例如 `ORDER_API_HEALTH_KEY`，然後在 `appsettings.json` 中寫入 `"X-Health-Key": "${ORDER_API_HEALTH_KEY}"` 即可。
