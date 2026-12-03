# #225 樣本來源

`FakeCore.Data`／`Envelope` 是依本地 `host-app/tcp_server.py` 的 `_handle_ping`、`_handle_core_status`、`_station_rows` 與 `reading_stats.empty_report` 手寫的**合成樣本**，不是實際 Python 輸出。使用文件保留 IP、變動筆數及同時成立的狀態旗標，沒有連接 KVM。

使用現有 Python 環境擷取實際回覆（僅綁定 loopback）：

```bash
python monitor-wpf/capture_core_samples.py
```

腳本使用獨立 `127.0.0.1:0`、預設空 registry／8／3 台測試 registry 與完全沒有 KVM 網路能力的 OfflinePool，僅送 ping、core_status（含版本驗證錯誤），不接觸已運作 Core。輸出 `python-core.json` 記錄 commit、方式、動態欄位與完整 requests/replies；JSON 會複製到測試輸出目錄。需原有 Core 的 Python 相依，腳本本身不安裝套件。

空清單使用 `TcpJsonServer` 未傳入 `device_registry` 時的預設 `DeviceRegistry([])`，由真實 handler 產生 `stations=[]`。正式設備檔載入會拒絕空清單；此樣本代表 server 預設建構路徑，不代表正式 Core 可用空設備檔啟動。8／3 台經 `DeviceRegistry.from_text` 驗證。

`PythonCoreSamplesRoundTripThroughLoopback` 已移除 `Fact.Skip`，有樣本即直接執行；缺少 `python-core.json` 時明確失敗並提示先擷取，避免誤報通過。測試通過後才可宣稱現行 Core 相容性已驗證；此測試只替換 req_id 以配對新 loopback 請求，其餘 envelope、payload、nullable 原樣重播。原始 Python 測試中簡化 client 與「不含 null」通則未當作本票完整 envelope／§5.9 的驗證規則。

呼叫者於 2026-12-03（Asia/Taipei）已在 sandbox 外重取 `python-core.json`，來源 commit `b04e33d`，8 台為 DFU-01～06、FCT-01、BT-01；真實 Python handler 經 loopback、OfflinePool 產生，非實機資料。`PythonCoreSamplesRoundTripThroughLoopback` 隨正式 126 案例通過（0 failed、0 skipped，exit 0）。

`PresentationTests.SyntheticNonNullStatisticsAreValidatedAndDisplayed` 為明確合成的非 null 統計／重試案例（ITU709／ITU601、影格尺寸、比例、樣本數、原因與年齡）；`FakeCore.Data(8)` 已對齊目標組成。兩者皆非實機資料。

`TrafficContainsOnlyScheduledCoreStatusAndExplicitPing` 執行時會透過 xUnit output 輸出 JSONL：Socket、Direction、At、Base64。解碼 Base64 可逐筆查看實際 wire bytes；分段回覆也逐次記錄。請使用詳細 console logger 或 TRX 保存，不把本說明當作已跑的流量證據。
