# B518 Monitor WPF status 用戶端（#224／#225）

獨立 C# status 用戶端，目標為已批准的 .NET 10 與 Windows 11。
SDK 實測版本 `10.0.404`，局部 `global.json` 以此版本為基準，允許同一 feature band 的較新修補版（`latestPatch`），維持 .NET 10.0；從 repo 根目錄下指令時，先以 `dotnet --version` 確認版本（SDK 選擇從工作目錄向上找 global.json）。
使用 `dotnet` CLI；編輯器可用 `ms-dotnettools.csharp`，不使用 Visual Studio Community 或 C# Dev Kit。

## 還原、建置與測試

先將 .NET 10 SDK 加入 `PATH`，再於 repo 根目錄執行（Linux 使用 `EnableWindowsTargeting=true`）：

```bash
dotnet restore monitor-wpf/Monitor.sln -p:EnableWindowsTargeting=true
dotnet build monitor-wpf/Monitor.sln --no-restore -p:EnableWindowsTargeting=true
dotnet test monitor-wpf/Monitor.Common.Tests/Monitor.Common.Tests.csproj --no-build --no-restore
```

Linux 僅能建置與跑 Monitor.Common.Tests；WPF 畫面必須在 Windows 11 驗證。#224 的歷史結果為 SDK 10.0.404、40 passed；**本輪 #225 未執行 build/test，不沿用舊結果宣稱新程式通過**。

Windows 11 已安裝符合 `global.json` 的 .NET 10 SDK 並加入 `PATH` 後，在 repo 根目錄執行：

```powershell
dotnet restore monitor-wpf/Monitor.sln
dotnet build monitor-wpf/Monitor.sln --no-restore
dotnet test monitor-wpf/Monitor.Common.Tests/Monitor.Common.Tests.csproj --no-build --no-restore
dotnet run --project monitor-wpf/Monitor.Wpf/Monitor.Wpf.csproj
```

正式交付方向為 self-contained ZIP、不簽章、無安裝精靈。本票沒有正式打包與 CI，也未驗證 publish 或可部署性。

## 畫面與設定

成功載入有效設定後，自動啟動 core_status 輪詢，顯示目前 Core 位址；未成功前不虛構設備。提供「測試連線」（ping）與「🔄 重連」。設定載入失敗時，必須保存成功才啟動連線。
可編輯 host／port 並保存；預設 `127.0.0.1:5000`。
僅接受文字 `127.0.0.1` 或不分大小寫的 `localhost`（移除首尾空白後固定轉為 IPv4 `127.0.0.1`）；不做 DNS 或網路探測。
`::1`、`127.0.0.2`、遠端 IP／主機名稱均拒絕並提示「Core 僅接受本機連線」。
埠限十進位整數 `1–65535`。不修改 Core 監聽政策。

資料根目錄是 `Environment.SpecialFolder.LocalApplicationData` 加上 `B518/MonitorWpf`，一般 Windows 路徑如下；畫面會顯示實際完整路徑：

- 設定：`%LOCALAPPDATA%\B518\MonitorWpf\settings.json`。
- 用戶端記錄：`%LOCALAPPDATA%\B518\MonitorWpf\logs\client.log`，UTF-8、UTC 時間、每次追加；本票未做輪替，需自行管理容量。
- 設定 JSON 必須有 `Host` 字串、`Port` 整數，未知欄位拒絕。
- 設定不存在才使用預設值；損壞或無法讀取時提示錯誤，編輯欄呈現預設值並標示尚無有效已載入設定，保留原檔直到使用者明確保存。
- 保存先寫同目錄唯一暫存檔再移至目的設定檔；成功後才更新畫面目前位址。讀寫、驗證與記錄錯誤都留在可複製的提示區，包含操作、目標及原因。
- logger 失敗直接顯示，不遞迴記錄；關閉時停止 timer、取消 I/O、釋放自身 socket、解除事件訂閱並觀察背景工作，不接觸 Core 行程。

`ClientPaths` 可注入完整根目錄；所有測試用唯一臨時目錄，清除後不污染使用者資料。不使用 Core 的設定或記錄目錄。

## 專案與測試邊界

`Monitor.sln` 為傳統 .sln，含 `Monitor.Wpf`（net10.0-windows／UseWPF）、`Monitor.Common`（net10.0，僅 BCL）與 `Monitor.Common.Tests`（net10.0 xUnit）。
測試涵蓋預設／缺檔、保存重讀與正規化、損壞設定、非法位址／埠、保留先前設定、注入路徑、記錄追加、讀寫與目錄失敗。
失敗以檔案佔用目錄路徑或目錄佔用檔案路徑穩定重現，不依賴 chmod 或非 root 權限。

不做清單（依交辦單把關補充的已查證邊界）：

- #225 本輪新增上述 status channel 與必要 WPF 接線；驗證狀態見下方對照表。
- #226：完整 status 畫面、雙語、Cruella 視覺、警示優先序、tooltip、倒數／閃爍與統計。
- #227：Windows CI、self-contained ZIP 正式打包／發布／退回流程。
- #228：Windows 11／8 台實機、DPI、斷線恢復、LabVIEW 並用與長跑。
- 不連 KVM，不做 stream／snapshot／inspect／HID，不啟動或管理 Core，不送 shutdown，不淘汰 Tk。
- 不改 Python、既有測試、PROTOCOL、Log Solution 顯示契約或既有 workflow。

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

## Windows 驗證清單

Windows 啟動畫面：**not verified；not met／待 Windows 驗證**。

- [ ] 顯示尚未連線／無可用狀態、正確位址且沒有虛構設備。
- [ ] 保存後關閉重開，host／port 正確讀回。
- [ ] 非本機、損壞 JSON、設定／log 檔案無法存取時，畫面提示有操作、實際路徑與原因。
- [ ] 關閉 WPF 不啟動、重啟或停止 Core。

Linux build 即使成功也不能替代上述驗證，不宣稱整體 spec 0005 完成。

## #225 行為與驗收對照（本輪未執行）

`StatusProtocol.cs` 驗證完整 envelope，外層 status 與 data.status 分開；嚴格 UTF-8、LF，拒絕空行、半行 EOF、額外／舊行及錯誤型別。多行回覆逐行核對，額外回覆不會供下一筆請求使用，沒有 pipeline。`CoreSnapshot.Data`／Stations 保留全部 Core 原始欄位（含 kvm_pool、freeze_guard、重連、兩種心跳、讀取統計），null 不轉為零或正常。完整有效 core_status 才原子更新成功快照／時間；錯誤及 ping 都不會更新。

`StatusClient.cs` 使用一條 status socket 與 SemaphoreSlim；timer 每 1.5 秒觸發，忙碌時直接略過，不排隊；測試連線忙碌時提示重試。建連最多 2 秒，讀寫合計 2 秒，均使用真正非同步取消。失敗清線，下次 timer 重建；重連／設定切換增加世代、取消在途工作，若 channel 仍忙，下次排程取得新 core_status。從未成功時 30 秒內 starting、之後 waiting、超過 120 秒 stopped_long（紅色），持續重試。曾成功後中斷再恢復，或 uptime 減少，提供 Core 重啟／恢復提示，不宣稱設備修復。

UI 使用 Dispatcher 且套用前檢查世代／關閉狀態。離線時所有已知列改灰底「未連線」、KVM N/A、Current=null，沒有 Last status 或舊倒數；清單空白時「⚠ 未連上服務／請按 🔄 重試」，有列時「Core 未啟動」。內部 SuccessfulSnapshot 僅供診斷與 uptime 比較，UI 只綁 Rows。完整視覺與倒數由 #226 完成。

`App.xaml.cs` 在視窗初始化前掛 DispatcherUnhandledException，使用 ExceptionLogging 將 Exception.ToString 寫至既有 client.log；logger 失敗直接顯示路徑及原因、不遞迴、不再拋出。**不設 Handled=true，保留 WPF 預設結束行為**。背景 I/O 邊界自行捕捉例外、記錄並轉為中斷；正常取消不記錄崩潰。

| 條件 | 新增 xUnit 具體名稱（均未執行／待外部驗證） |
| --- | --- |
| 1 | RequestsUseOnlyAllowedCommonFieldsAndUniqueIds；PollingAndManualActionsShareOneSerializedStatusChannel；PollingSkipsBusyTicksWithoutQueuingRequests |
| 2 | RequestsAreUtf8WithoutBomAndLfTerminated；FragmentedReplyIsAppliedOnlyAfterLf；CoalescedReplyLinesAreFramedAndValidatedIndividually；PartialLineEofAndEmptyLineInvalidateConnection |
| 3 | MismatchedEnvelopeNeverUpdatesSuccessfulSnapshot；MalformedReplyNeverUpdatesSuccessfulSnapshot；EnvelopeStatusWinsOverPayloadStatusAndMessage；NonOkAndInconsistentErrorRepliesAreRejected |
| 4 | EveryCoreFailureMakesAllKnownRowsOfflineWithNaLights；LateReplyFromCancelledConnectionCannotOverwriteNewSnapshot；ReconnectUsesFreshSocketAndFreshCoreStatus；RecoveryAndLowerUptimeReportCoreRestartWithoutRepairClaims；PingSuccessDoesNotRestoreLiveDeviceState；InitialUnavailableStateHasNoInventedDevices；CoreIndicatorUsesThirtySecondGraceAndOverOneHundredTwentySecondRedThreshold；ProductionPollingAndIoTimeoutsMatchTkParameters；ClosingCancelsPendingIoAndStopsFurtherTraffic |
| 5 | PythonCoreSamplesRoundTripThroughLoopback（先擷取 python-core.json）；EmptyEightAndVariableStationListsFollowCoreExactly；NullableRetryAndUnreadReadingFieldsRemainUnknown；StationFlagsRemainIndependentOfStatusText |
| 6 | TrafficContainsOnlyScheduledCoreStatusAndExplicitPing；EightDevicesUseOneStatusConnection；ClosingClientLeavesFakeCoreServingOtherClients |
| PR #230 建議 8 | UnexpectedExceptionIsWrittenToClientLogWithStackTrace；ExceptionLogFailureIsReportedWithoutRecursiveLogging（Common 測試不代表 Dispatcher 已驗證） |

本輪新增 29 個 xUnit 測試方法，可展開 51 個案例（Python Core 案例需先擷取樣本，已移除 Skip）；此為原始碼盤點，不是執行結果。

FakeCore 是真實 TcpListener 127.0.0.1:0，記錄 socket、bytes、時間及每次回覆片段；情境以同步訊號控制，timer 忙碌測試使用可控制 TimeProvider，不實等 30／120 秒。I/O timeout 測試仍使用實際 2 秒及 loopback。樣本來源、流量輸出與擷取方法見 [Fixtures/README.md](Monitor.Common.Tests/Fixtures/README.md)。**本輪沒有實際 transcript／通過數／退出碼可宣稱。**

外部先執行 `capture_core_samples.py` 擷取 Python 樣本（空清單使用 server 預設空 registry，詳見 Fixtures 說明），再於 repo 根目錄執行（沿用已還原套件）：

```bash
/home/box/.dotnet/dotnet build monitor-wpf/Monitor.sln --no-restore -p:EnableWindowsTargeting=true
/home/box/.dotnet/dotnet test monitor-wpf/Monitor.sln --no-restore -p:EnableWindowsTargeting=true --logger "console;verbosity=detailed"
PYTHONPATH=host-app /workspace/.venv-kvm-tk/bin/python -m pytest tests/test_core_protocol.py tests/test_protocol_envelope.py tests/test_tcp_server.py -q
git diff --check
git diff --name-only
```

本輪未執行上述 build/test（交辦單規定由外部執行），不宣稱新測試通過或 Python 122 passed。原 40 案例、既有 Python 測試及套件版本均未改。Windows 11 仍需驗證等待／逾時／重連／關閉時可操作、Dispatcher 注入例外寫 log、全灰 N/A 與恢復提示。#227 承接 Windows CI／publish／ZIP；#228 承接八台與 LabVIEW 隔離、Core 10 秒／KVM 30 秒各三次、watchdog 額外耗時、兩小時長跑及後續完整畫面的 DPI。測試站名與 Cruella 原稿仍依 spec 留待後續，不阻擋本輪連線實作。
