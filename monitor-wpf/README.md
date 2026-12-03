# B518 Monitor WPF status 用戶端（#224／#225／#226）

目標為 .NET 10、Windows 11。SDK `10.0.404`，沿用 global.json、既有 Common 與 xUnit，不新增套件。Core 保留 Python；WPF 只觀測 `core_status`，明確測試連線才送 `ping`。不提供預覽、操作、HID、inspect、解除凍結、故障復位或 Core 管理。

## 執行與設定

先把 .NET 10 SDK 加入 PATH，在 repo 根目錄執行：

```bash
dotnet restore monitor-wpf/Monitor.sln -p:EnableWindowsTargeting=true
dotnet build monitor-wpf/Monitor.sln --no-restore -p:EnableWindowsTargeting=true
dotnet test monitor-wpf/Monitor.sln --no-restore -p:EnableWindowsTargeting=true
```

Windows 啟動：`dotnet run --project monitor-wpf/Monitor.Wpf/Monitor.Wpf.csproj`。工具鏈為 dotnet CLI 與 VS Code `ms-dotnettools.csharp`，不使用 Visual Studio Community／C# Dev Kit。

設定在 `%LOCALAPPDATA%/B518/MonitorWpf/settings.json`，記錄在同目錄的 `logs/client.log`；畫面列出實際路徑。預設 `127.0.0.1:5000`，只接受 127.0.0.1 或 localhost（正規化為 IPv4）；埠為 1–65535。設定錯誤時不啟動輪詢，保存成功才重新連線。JSON 的 Host／Port 型別嚴格驗證，未知欄位拒絕；保存採同目錄暫存檔替換。未預期 UI 例外寫 log 後沿用 WPF 預設結束行為，不設定 Handled=true。

## 畫面與狀態

預設 English，可切換繁體中文；現有列、tooltip、警示、統計、設定標籤與提示區同步切換。設備完全來自 Core stations[]，沒有固定 8 列或空位補列。合成 8 台案例為 DFU-01～06、FCT-01、BT-01；另測空、3、14 台。設備 ID 與站別保留原值。

`StatusPresentation` 是不依賴 WPF 的 Common 投影：凍結 > 心跳停止 > 找不到心跳框 > 連線／busy > 失敗 > 重試／倒數 > fallback。凍結、busy 與 KVM 燈分別只讀布林欄位；已連線忽略殘留失敗資料。重試分子分母取自 Core，null 保留未知。倒數僅做顯示，不發動 KVM 重連。

Core 不可用時全列灰底「未連線」、KVM N/A，清除即時 tooltip、倒數及統計，不顯示 Last status。內部保留成功快照只供設備身分與 uptime 比較。已知設備橫幅為 #37474F、左側 #FFB300，文案「Core 未啟動／請按「重新連線」；仍失敗請通知 TE」；failed／invalid_host 隱藏該橫幅。空清單離線為「⚠ 未連上服務／請按 🔄 重試」。失敗只表示連線不可用，不據此斷言程序、port 或設定檔根因。只有有效匹配的成功 core_status 恢復即時資料，ping 不恢復設備狀態。

讀取統計列出影格尺寸、比例、小格像素、最近原因／年齡、可靠比例／樣本數及影格／解碼色彩空間；明示為既有觀察，輪詢不讀影格、不觀察 PTS、不清 latch，不代表 Log READY、產品 PASS 或監控就緒。

## 視覺來源與時間

依 repo 外 Cruella machine-status spec v5.6／style.css 採用 960×1040、52px 頂列、200px 狀態面板、12px 間距、728px 清單上限、56px 列高、22px Consolas 設備 ID、16px 狀態及 Microsoft JhengHei 字型；右欄配置讀取統計、連線設定與日誌，去除預覽／操作／conn window。logo 使用 repo 既有 FOXLINK 資源連結，未複製外部設計稿。

警示為 #B71C1C 紅底白字，僅 Connection failure 列以 0.5 秒紅／0.5 秒 #6A0F0F 深紅交替（1Hz）；其餘紅列不閃。警示橫幅 120px、40px 主文、20px 清單／提示。清單保留捲軸槽，畫面外異常有紅色刻度及文字提示，不自動捲動。Core 離線全灰以 spec 0005 第 11 項覆蓋設計稿保留紅列的歷史內容。

輪詢 1.5 秒、建連最多 2 秒、讀寫共 2 秒；starting 30 秒，其後 waiting，超過 120 秒轉紅。門檻、倒數與事件保留皆用 TimeProvider 單調時間，UTC 僅供記錄。恢復／uptime 減少提示保留 15 秒（集中於 StatusClient.NoticeDuration，為本票可讀性選擇，並非設計稿要求）；手動重連只說恢復，只有 uptime 減少提示重啟證據，不宣稱設備已修復。

相同持續失敗只記首次或原因改變，恢復後重置去重；狀態鎖外寫 log，同一檔案跨 ClientStorage instance 序列化追加。FeedbackBuffer 保留最多 16000 字元；不新增 log 輪替。Closing 防重入、取消顯示 timer、解除訂閱，等待 StatusClient 取消 I/O、釋放 socket 後才真正關閉；不控制 Core。

## 本輪實際驗證（2026-12-03）

呼叫者於 2026-12-03（Asia/Taipei）在 sandbox 外實際執行；dotnet 命令在 `monitor-wpf/` 執行：

- `dotnet test -p:EnableWindowsTargeting=true`：135 passed、0 failed、0 skipped，exit 0；包含 `PythonCoreSamplesRoundTripThroughLoopback`。
- `dotnet build -p:EnableWindowsTargeting=true`：0 warning、0 error。
- `PYTHONPATH=host-app python -m pytest tests/test_core_protocol.py tests/test_protocol_envelope.py tests/test_tcp_server.py -q`：122 passed。
- `python monitor-wpf/capture_core_samples.py`：已重取 `python-core.json`，來源 commit `b04e33d`，8 台為 DFU-01～06、FCT-01、BT-01；由真實 Python handler 經 loopback、OfflinePool 產生，非實機資料。

原 126 案例保留，新增 9 案例，共 135，正式 testhost 全數通過；包含 TCP、恢復、提示保留與樣本往返，無刪除或 Skip。時間測試使用單調 clock 並驗證牆上時間偏移；timer／關閉測試使用可控 clock 及同步訊號。新增非 null 統計與重試仍為明示合成案例。

## 未執行與不做

Windows 11 實際畫面比對、100%／125%／150% DPI、8 台真實設備、Core 10 秒／KVM 30 秒各三次恢復、watchdog 獨立恢復、LabVIEW 並用、兩小時長跑：not verified；deferred to #227/#228。設計稿已取得，不以 Linux 建置宣稱完整視覺符合。

watchdog 在 Core 被關後另有 5～20 秒退避；合成測試只確認 20 秒後仍能恢復，不管理 watchdog、不將此當實機證據、不放寬正常 Core 10 秒門檻。

#227：Windows CI、restore/build/test/publish、self-contained ZIP（含 .NET、不簽章）、發布與退回說明。#228：Win11 現場操作、實機與長跑。議題存檔已指定預定 L 線第一台 205-207 工站，到場仍須確認電腦名稱／IP、Windows 與 Core 配置，不自創站名。

Tk／WPF 各自捷徑，一次只開一個；Core 單獨啟動。WPF 出問題時關 WPF 改開 Tk，實機通過且使用者確認後才淘汰 Tk。WPF status 不取代完整 Tk。未改 Python Core、PROTOCOL、Log Solution 顯示契約、LabVIEW 或既有 workflow；transport buffer／掃描效能另留 #225。

## 版本及授權核對（2026-12-03）

正式程式無第三方 PackageReference，僅 .NET BCL／WPF；.NET 授權來源見 [dotnet/core](https://github.com/dotnet/core/blob/main/license-information.md)，MIT 及隨散布元件通知，正式 ZIP 仍需保留通知。
測試直接相依均固定明確版本，NuGet 官方頁查核如下：

| 套件 | 版本 | 查核結果 |
| --- | --- | --- |
| [xunit](https://www.nuget.org/packages/xunit/2.9.3) | 2.9.3 | 頁面標示已停止維護；已完成 restore 與 .nuspec 授權核對（Apache-2.0），傳遞相依僅 xunit.abstractions 2.0.3 待人工確認 |
| [Microsoft.NET.Test.Sdk](https://www.nuget.org/packages/Microsoft.NET.Test.Sdk/18.12.0) | 18.12.0 | 官方頁確認穩定版與 MIT |
| [xunit.runner.visualstudio](https://www.nuget.org/packages/xunit.runner.visualstudio/4.0.1) | 4.0.1 | 官方頁確認穩定版與 Apache-2.0；net8.0 群組無相依 |

已於 2026-12-03 在 Linux（SDK 10.0.404）成功 restore，依 `Monitor.Common.Tests/obj/project.assets.json` 與各套件 `.nuspec` 核對傳遞相依（皆僅測試專案使用，不進正式 ZIP）：

| 套件 | 版本 | 授權（nuspec） |
| --- | --- | --- |
| Microsoft.CodeCoverage／Microsoft.NET.Test.Sdk／Microsoft.TestPlatform.ObjectModel／Microsoft.TestPlatform.TestHost | 18.12.0 | MIT |
| xunit／xunit.core／xunit.assert／xunit.extensibility.core／xunit.extensibility.execution | 2.9.3 | Apache-2.0 |
| xunit.analyzers | 1.18.0 | Apache-2.0 |
| xunit.runner.visualstudio | 4.0.1 | Apache-2.0 |
| xunit.abstractions | 2.0.3 | 僅有 licenseUrl（指向 xunit 專案 license.txt），無 SPDX 表達式；待人工確認 |

xunit.abstractions 的授權為 nuspec 無法機器核對的唯一項目；它只在測試專案內，不影響正式 ZIP。

### #226 第 1 輪修正（2026-12-03）

關閉由 Common `CloseCoordinator` 協調，最終 Close 一律 Dispatcher 排程；設備列依 ID 原地更新，不以倒數替換容器。Core 離線摘要的即時數字顯示 `-`；KVM 文字雙語化、燈號依 nullable 語意，畫面不顯示 KVM IP。

呼叫者於 2026-12-03（Asia/Taipei）在 sandbox 外實際執行：`dotnet test -p:EnableWindowsTargeting=true` 為 135 passed、0 failed、0 skipped（exit 0）；`dotnet build` 為 0 warning、0 error；Python 三檔回歸為 122 passed。原 126 案例保留，新增 9 案，正式總數 135。

Windows Closing 三情境、tooltip、1Hz 閃爍、Expander、捲動、DPI 與實機仍 not verified；deferred to #227/#228。15 秒提示與未預期例外寫 log 後結束政策維持。

- 文件結果更新：Codex gpt-6.1-sol workspace-write；測試由呼叫者在 sandbox 外執行

## Windows CI 與打包（#227）

新增 `.github/workflows/monitor-wpf-windows.yml`，單一 `windows-latest` job，
只對 `monitor-wpf/**` 與 workflow 自身的 push／pull_request 觸發，另提供手動觸發。
權限僅 `contents: read`；checkout 不保存 credentials。所有 CLI 在本目錄使用 `global.json`
（SDK `10.0.404`、`latestPatch`），實際 SDK 寫入診斷及套件。

`package-windows.ps1` 依序對 solution restore／Release build／完整 test，
最後只 publish `Monitor.Wpf/Monitor.Wpf.csproj`：`-c Release -r win-x64 --self-contained true`。
publish 自行 restore RID assets；不簽章，不使用 single-file、trimming 或 Native AOT。
每次 dotnet 呼叫檢查 `$LASTEXITCODE`，失敗立即 throw；不使用 continue-on-error。
`artifacts/diagnostics` 的 transcript、SDK、binlog、TRX（可取得者）由 always 步驟保存，
正式 ZIP 僅在 publish 與內容檢查成功後上傳，缺檔使工作失敗。

打包完整 publish 目錄，檢查 exe、Common、相依清單、WindowsDesktop／.NET Runtime、
LICENSE.txt／THIRD-PARTY-NOTICES.TXT、內嵌 `assets/foxlink_logo.png` 及 ZIP 每個檔案；
測試輸出、個人設定與 Python Core 不進交付物。
名稱含完整建置 SHA、SDK、win-x64、CI run ID／attempt；內附 `build-info.json`
區分實際 checkout SHA（PR 通常為 merge commit）與 PR head SHA，並記錄 CI run URL。
Runtime 隨 publish 帶入的授權通知原樣保留，另從實際 ResolvedRuntimePack 複製各自 LICENSE／THIRD-PARTY-NOTICES 至 licenses/（.NET Runtime 包有 THIRD-PARTY-NOTICES，WindowsDesktop 包僅 LICENSE；缺 LICENSE 或全無通知即失敗），Actions 僅為 CI 工具、不進 ZIP。

完整部署、建立兩個捷徑、工作目錄、連線／記錄及切換退回步驟見 [DEPLOYMENT.md](DEPLOYMENT.md)，
該文件亦放入 ZIP。目標 Windows 11 x64，已含 .NET，不要求預裝 Runtime，無安裝精靈。
取得 artifact 後須解外層 artifact，再完整解壓內層交付 ZIP。

### Actions 來源與授權（2026-12-03 核對）

採官方 actions 組織，固定主版本；本輪讀取以下 v4 原始 LICENSE 確認均為 MIT：

| Action／來源 | 採用版本 | 授權證據 |
| --- | --- | --- |
| [actions/checkout](https://github.com/actions/checkout/tree/v4) | v4 | [LICENSE](https://raw.githubusercontent.com/actions/checkout/v4/LICENSE) |
| [actions/setup-dotnet](https://github.com/actions/setup-dotnet/tree/v4) | v4 | [LICENSE](https://raw.githubusercontent.com/actions/setup-dotnet/v4/LICENSE) |
| [actions/upload-artifact](https://github.com/actions/upload-artifact/tree/v4) | v4 | [LICENSE](https://raw.githubusercontent.com/actions/upload-artifact/v4/LICENSE) |

### 交付證據邊界

本輪本機實際結果如下；Windows CI／TRX／正式 ZIP 已驗證成功。
首次 run 47125835877 失敗：Windows build 0 warning、test 135 passed，但 package-windows.ps1 找不到 `ThirdPartyNotices*`；實際檔名為 `THIRD-PARTY-NOTICES.TXT`，WindowsDesktop runtime pack 只有 LICENSE。已於 commit `8196b9c` 修正。
修正後 [PR run 47126355040](https://github.com/Bowei1121/B518_KVM_Log/actions/runs/47126355040) 成功（push run 47126343373 也成功），Windows 上 135 passed，已上傳 ZIP artifact `monitor-wpf-win-x64-95d8d4d9152af57c3a4a11d0039751b74c9b6ed8-47126355040-1`（65083354 bytes）與 diagnostics artifact。
Windows 11 部署及無預裝 Runtime 啟動證據：deferred to #228。
#228 的真實設備、恢復、DPI、LabVIEW 並用與兩小時長跑另行驗證，CI 不代表現場驗收通過。


### #227 本輪本機結果（2026-12-03）

呼叫者於 2026-12-03（Asia/Taipei）在 sandbox 外取得實際結果：

- `cd monitor-wpf && dotnet test -p:EnableWindowsTargeting=true`：135 passed、0 failed、0 skipped、exit 0。
- 在 `monitor-wpf/` 執行 Linux `dotnet publish Monitor.Wpf -c Release -r win-x64 --self-contained true -p:EnableWindowsTargeting=true`：成功，259 個檔案。
- `PYTHONPATH=host-app python -m pytest tests/test_core_protocol.py tests/test_protocol_envelope.py tests/test_tcp_server.py -q`：122 passed。
- YAML `safe_load` 通過；觸發 push／pull_request（paths：`monitor-wpf/**` 與 `.github/workflows/monitor-wpf-windows.yml`）及 workflow_dispatch。
- 本機沒有 pwsh／actionlint，未執行本機 PowerShell 腳本與 actionlint。

CI 失敗修正與文件結果更新：Codex gpt-6.1-sol workspace-write（修正 commit 由 bot 手動套用 notice 檔名修正）
