# Windows 11 x64 部署、啟動與退回

交付為 .NET 10 self-contained ZIP，已含 .NET／WindowsDesktop Runtime，不要求預裝 Runtime。
無安裝精靈、不簽章。不要只搬走 exe，必須保留整份目錄（含 DLL、資源與授權通知）。

1. 到 GitHub Actions 的 **Monitor WPF Windows** 成功 run 下載 `monitor-wpf-win-x64-…` artifact。
   解開 GitHub 外層 artifact ZIP 後，再將其中 `MonitorWpf-net10-win-x64-…zip` 完整解壓到固定、可讀取的目錄。
   用內附 `build-info.json` 核對實際建置 commit、SDK、目標平台及 CI run URL；PR merge commit 與 PR head 分別記錄。
2. 保留既有 Tk 部署和捷徑。Core 照現行獨立方式啟動；WPF 不啟動或重啟 Core，不需安裝新排程。
3. 先關閉 Tk，再執行解壓目錄的 `Monitor.Wpf.exe`。Tk 與 WPF 一次只開一個。
4. 建立 WPF 捷徑：在 Windows 對 `Monitor.Wpf.exe` 按右鍵（必要時「顯示其他選項」）→「建立捷徑」，
   將捷徑放到桌面並命名為「Monitor WPF」。開啟捷徑「內容」，確認「目標」為解壓後 exe 的完整路徑，
   「開始位置」（工作目錄）為該 exe 所在資料夾，路徑含空白時加雙引號。
   Tk 使用另一個「Monitor Tk」捷徑，目標與工作目錄沿用現場既有 Tk 啟動程式與部署位置；不要改指向 WPF。
5. 連線設定沿用畫面上的設定 UI。預設 `127.0.0.1:5000`，只接受本機 `127.0.0.1`／`localhost`，埠為 1–65535。
   設定檔：`%LOCALAPPDATA%\B518\MonitorWpf\settings.json`。
   記錄：`%LOCALAPPDATA%\B518\MonitorWpf\logs\client.log`。
6. WPF 出問題時關掉 WPF，改開 Tk 捷徑即為退回。不用重啟 Core、不刪設定。
   更新 ZIP 前關閉 WPF，另解壓新版本到固定版本目錄，再更新 WPF 捷徑的目標與工作目錄；保留舊目錄可供比對。
   實機測試通過且使用者確認後才淘汰 Tk。

第一階段 WPF 只有 status，不取代 Tk 的完整 stream／inspect／HID 工作流程。
Windows CI 編譯與 ZIP 檢查不等於 Windows 11 部署成功。
Windows 11 實際取得 ZIP、無預裝 Runtime 啟動證據，以及 DPI、真實設備、恢復與長跑均 deferred to #228；
現場須記錄套件／Core 版本、Windows、DPI、設備配置與操作結果。
