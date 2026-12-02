# B518 Monitor WPF 骨架（#224）

獨立 C# status 用戶端，目標為已批准的 .NET 10 與 Windows 11。
SDK 實測版本 `10.0.404`，局部 `global.json` 固定此版本；從 repo 根目錄下指令時，先以 `dotnet --version` 確認版本（SDK 選擇從工作目錄向上找 global.json）。
使用 `dotnet` CLI；編輯器可用 `ms-dotnettools.csharp`，不使用 Visual Studio Community 或 C# Dev Kit。

## 還原、建置與測試

於 repo 根目錄執行：

```bash
DOTNET_ROOT=/home/box/.dotnet PATH=/home/box/.dotnet:$PATH DOTNET_CLI_HOME=/tmp/kvm224-dotnet NUGET_PACKAGES=/tmp/kvm224-nuget dotnet restore monitor-wpf/Monitor.sln -p:EnableWindowsTargeting=true
DOTNET_ROOT=/home/box/.dotnet PATH=/home/box/.dotnet:$PATH DOTNET_CLI_HOME=/tmp/kvm224-dotnet NUGET_PACKAGES=/tmp/kvm224-nuget dotnet build monitor-wpf/Monitor.sln --no-restore -p:EnableWindowsTargeting=true
DOTNET_ROOT=/home/box/.dotnet PATH=/home/box/.dotnet:$PATH DOTNET_CLI_HOME=/tmp/kvm224-dotnet NUGET_PACKAGES=/tmp/kvm224-nuget dotnet test monitor-wpf/Monitor.Common.Tests/Monitor.Common.Tests.csproj --no-build --no-restore
```

Linux 使用可寫入的 `DOTNET_CLI_HOME`，避免 SDK 首次啟動寫入唯讀的 `/home/box/.dotnet`。
本輪還原一次退出碼 1、無診斷輸出，未產生 assets；未重試或另行下載套件。
build／test 待呼叫者在沙箱外執行，不能宣稱編譯或測試通過。

Windows 11 已安裝 SDK `10.0.404` 後，在 repo 根目錄執行：

```powershell
dotnet restore monitor-wpf/Monitor.sln
dotnet build monitor-wpf/Monitor.sln --no-restore
dotnet test monitor-wpf/Monitor.Common.Tests/Monitor.Common.Tests.csproj --no-build --no-restore
dotnet run --project monitor-wpf/Monitor.Wpf/Monitor.Wpf.csproj
```

正式交付方向為 self-contained ZIP、不簽章、無安裝精靈。本票沒有正式打包與 CI，也未驗證 publish 或可部署性。

## 畫面與設定

啟動維持「尚未連線／無可用狀態」，顯示已載入的 Core 位址，沒有設備資料或連線按鈕。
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
- logger 失敗直接顯示，不遞迴記錄；關閉時記錄關閉事件，沒有持續持有的檔案、socket 或背景工作。

`ClientPaths` 可注入完整根目錄；所有測試用唯一臨時目錄，清除後不污染使用者資料。不使用 Core 的設定或記錄目錄。

## 專案與測試邊界

`Monitor.sln` 為傳統 .sln，含 `Monitor.Wpf`（net10.0-windows／UseWPF）、`Monitor.Common`（net10.0，僅 BCL）與 `Monitor.Common.Tests`（net10.0 xUnit）。
測試涵蓋預設／缺檔、保存重讀與正規化、損壞設定、非法位址／埠、保留先前設定、注入路徑、記錄追加、讀寫與目錄失敗。
失敗以檔案佔用目錄路徑或目錄佔用檔案路徑穩定重現，不依賴 chmod 或非 root 權限。

不做清單（依交辦單把關補充的已查證邊界）：

- #225：TCP、ping／core_status 輪詢、envelope、重連、逾時、Core 重啟偵測。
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
| [xunit](https://www.nuget.org/packages/xunit/2.9.3) | 2.9.3 | xunit 套件目前穩定版本；頁面標示已停止維護，授權與傳遞套件待還原後逐項核對，不能視為已完成授權驗收 |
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
