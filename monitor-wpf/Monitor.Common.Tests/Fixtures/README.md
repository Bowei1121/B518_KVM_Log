# #225 樣本來源

`FakeCore.Data`／`Envelope` 是依本地 `host-app/tcp_server.py` 的 `_handle_ping`、`_handle_core_status`、`_station_rows` 與 `reading_stats.empty_report` 手寫的**合成樣本**，不是實際 Python 輸出。使用文件保留 IP、變動筆數及同時成立的狀態旗標，沒有連接 KVM。

使用現有 Python 環境擷取實際回覆（僅綁定 loopback）：

```bash
/workspace/.venv-kvm-tk/bin/python monitor-wpf/capture_core_samples.py
```

腳本使用獨立 `127.0.0.1:0`、預設空 registry／8／3 台測試 registry 與完全沒有 KVM 網路能力的 OfflinePool，僅送 ping、core_status（含版本驗證錯誤），不接觸已運作 Core。輸出 `python-core.json` 記錄 commit、方式、動態欄位與完整 requests/replies；JSON 會複製到測試輸出目錄。需原有 Core 的 Python 相依，腳本本身不安裝套件。

空清單使用 `TcpJsonServer` 未傳入 `device_registry` 時的預設 `DeviceRegistry([])`，由真實 handler 產生 `stations=[]`。正式設備檔載入會拒絕空清單；此樣本代表 server 預設建構路徑，不代表正式 Core 可用空設備檔啟動。8／3 台經 `DeviceRegistry.from_text` 驗證。

`PythonCoreSamplesRoundTripThroughLoopback` 已移除 `Fact.Skip`，有樣本即直接執行；缺少 `python-core.json` 時明確失敗並提示先擷取，避免誤報通過。測試通過後才可宣稱現行 Core 相容性已驗證；此測試只替換 req_id 以配對新 loopback 請求，其餘 envelope、payload、nullable 原樣重播。原始 Python 測試中簡化 client 與「不含 null」通則未當作本票完整 envelope／§5.9 的驗證規則。

本輪沙箱試跑擷取腳本，已越過空 registry 建構，但 `asyncio.start_server` 無法綁定 `127.0.0.1:0`，最後 `TcpJsonServer.start()` 逾時，退出碼 1；未產生 `python-core.json`，須於外部執行上述指令後再跑 .NET 測試。

`TrafficContainsOnlyScheduledCoreStatusAndExplicitPing` 執行時會透過 xUnit output 輸出 JSONL：Socket、Direction、At、Base64。解碼 Base64 可逐筆查看實際 wire bytes；分段回覆也逐次記錄。請使用詳細 console logger 或 TRX 保存，不把本說明當作已跑的流量證據。
