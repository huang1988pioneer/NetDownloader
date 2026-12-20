# NetDownloader

繁體中文的 HTTP / HTTPS 下載管理器，支援多連線下載、暫停和跨次啟動續傳。

## 安裝

從 [GitHub Releases](https://github.com/huang1988pioneer/NetDownloader/releases/latest) 下載對應版本。兩個版本都已內含 .NET 執行環境。

- **macOS Apple Silicon**　解壓縮 `NetDownloader-macOS-arm64.zip`，將 `NetDownloader.app` 移到「應用程式」或桌面。此版本採本機簽署，未經 Apple 公證。
- **Windows x64**　下載並開啟 `NetDownloader.exe`。此版本未簽署。

## 下載與續傳

1. 複製檔案的直接連結，在主視窗按下「新增下載」、⌘V（macOS）或 Ctrl+V（Windows）。
2. 確認網址、儲存位置與連線數。檔名留空時會自動取得。若已有同名檔案，會在檔名後加上序號。
3. 想稍後再下載時，取消勾選「立即開始下載」。在「等待中」分頁按「開始」即可啟動。
4. 用狀態分頁查看任務。「全部繼續」只會啟動已暫停的任務。「清除已完成」會保留下載的檔案。

關閉時仍在進行的下載與先前失敗的任務，會在下次開啟時自動嘗試繼續。手動暫停和等待中的任務會保持原狀。

- 若伺服器支援 HTTP Range，下載器會記錄每個分段的進度。若伺服器不支援、暫存檔遺失或遠端檔案的長度或版本標記改變，會從頭下載。
- 下載過程中請保留儲存資料夾裡的 `.part` 檔。確認移除未完成的任務時，會一併刪除其暫存檔。
- 未完成任務的網址、儲存路徑和進度保存在本機使用者資料目錄的 `NetDownloader/Pending` 下。網址可能包含私人下載憑證，請勿公開分享紀錄檔。

## 本機開發

使用 .NET 10 SDK 在專案根目錄執行下列指令。測試使用暫存資料夾、模擬回應和本機 HTTP 伺服器。

```sh
dotnet build
dotnet test Tests -c Release
dotnet run
```
