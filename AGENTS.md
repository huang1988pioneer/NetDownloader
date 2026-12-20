# NetDownloader

## 自動提交與推送

除非使用者另有指示，每次完成專案修改後，請自動執行以下步驟。

1. 檢查 Git 差異，執行適用的建置與測試。驗證失敗時先修正，無法修正時回報原因。
2. 只暫存本次任務相關的變更，排除機密、建置產物及其他人的無關修改。
3. 執行 `git diff --cached --check`，確認通過後以清楚描述變更的訊息提交。沒有變更時略過提交。
4. 確認 origin 指向 https://github.com/huang1988pioneer/NetDownloader 後，執行 `git push origin HEAD`，將目前分支推送至遠端同名分支。禁止強制推送。
5. 回報分支、提交雜湊及推送結果。推送失敗時保留本機提交並說明原因。

## 應用程式圖標與視窗

- 保留專屬 App 圖標，主視窗、頁首、Windows 執行檔、macOS Finder 和 Dock 應使用同一設計。修改圖標後在 macOS 執行 `sh scripts/icons.sh`，一併提交產生的 PNG、ICO 和 ICNS。
- 啟動只顯示一個主視窗，不開啟終端機、主控台或額外背景視窗。關閉主視窗後結束應用程式。
- `sh scripts/mac.sh` 會直接安裝到桌面，僅供本機開發使用。正式發布時在暫存目錄打包，待發布成功後再更新桌面版。

## 每次更新自動發布 GitHub Releases

除非使用者另有指示，從下一次專案更新起，每次完成更新並成功推送後，自動發布正式版至 [GitHub Releases](https://github.com/huang1988pioneer/NetDownloader/releases)，無需再次詢問。

1. 確認遠端分支與本次提交的完整 SHA 一致。查詢現有標籤及 Releases，沿用使用者指定的版本，未指定時預設遞增修訂號（例如 v1.1.0 → v1.1.1）。同一提交已發布完整版本時跳過重複發布，不覆寫既有版本。
2. 從該提交的乾淨工作目錄，以相同版本號建置兩個 Release 自含式單一執行檔，均內含 .NET 執行環境和專屬圖標。
   - macOS Apple Silicon（`osx-arm64`）將 NetDownloader.app 設定正確版本並簽署，保留應用程式目錄結構，壓縮為 `NetDownloader-macOS-arm64.zip`。解壓後驗證簽章。
   - Windows x64（`win-x64`）提供可直接執行的 `NetDownloader.exe`，確認為 x64 GUI 執行檔。
3. 執行適用測試，為兩個下載檔產生 `SHA256SUMS.txt`。以該提交的完整 SHA 為目標建立 Release 草稿，附上繁體中文更新摘要、平台與安裝說明、簽署及實機測試限制。
4. 上傳以上三個檔案，核對遠端檔名及 SHA-256。兩個平台均驗證通過後才公開發布，確認正式版與下載連結可用。失敗時保留草稿供重試，回報原因，避免發布缺少任一平台的版本。
5. 回報版本號、Release 頁面、macOS 和 Windows 的直接下載連結，以及尚未完成的驗證。

## 每次正式發布後自動更新並重新開啟桌面版

每次 GitHub 正式版發布成功後，除非使用者另有指示，立即完成以下步驟，無需再次詢問。草稿、預覽版及發布失敗時保留原桌面版。

1. 取得本次發布的 macOS ZIP，可直接使用與遠端 SHA-256 相符的本機發布檔。解壓至暫存目錄，驗證簽章、Bundle ID（`com.huang1988pioneer.NetDownloader`）和版本號與本次標籤相符。
2. 若 `~/Desktop/NetDownloader.app` 正在執行，正常要求它退出並等待進度保存完成，禁止強制終止。若無法正常退出或同名項目屬於其他應用程式，保留原狀並回報。
3. 備份桌面舊版，再將已驗證的 App 安裝至 `~/Desktop/NetDownloader.app`。保留下載紀錄、設定和未完成的檔案。
4. 即使原本未執行，也要用 `open ~/Desktop/NetDownloader.app` 啟動。核對桌面版版本號和執行路徑，確認只有一個實例持續運行。若安裝或啟動失敗，安全還原舊版並回報原因。
5. 隨發布結果一併回報桌面版版本號、更新及啟動狀態。
