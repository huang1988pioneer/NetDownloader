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
- 在 macOS 執行 `sh scripts/mac.sh` 建置自含式單一執行檔並自動安裝至桌面，使用 `open ~/Desktop/NetDownloader.app` 啟動。避免重複開啟多個實例。

## 每次更新自動發布 GitHub Releases

除非使用者另有指示，從下一次專案更新起，每次完成更新並成功推送後，自動發布正式版至 [GitHub Releases](https://github.com/huang1988pioneer/NetDownloader/releases)，無需再次詢問。

1. 確認遠端分支與本次提交的完整 SHA 一致。查詢現有標籤及 Releases，沿用使用者指定的版本，未指定時預設遞增修訂號（例如 v1.1.0 → v1.1.1）。同一提交已發布完整版本時跳過重複發布，不覆寫既有版本。
2. 從該提交的乾淨工作目錄，以相同版本號建置兩個 Release 自含式單一執行檔，均內含 .NET 執行環境和專屬圖標。
   - macOS Apple Silicon（`osx-arm64`）將 NetDownloader.app 設定正確版本並簽署，保留應用程式目錄結構，壓縮為 `NetDownloader-macOS-arm64.zip`。解壓後驗證簽章。
   - Windows x64（`win-x64`）提供可直接執行的 `NetDownloader.exe`，確認為 x64 GUI 執行檔。
3. 執行適用測試，為兩個下載檔產生 `SHA256SUMS.txt`。以該提交的完整 SHA 為目標建立 Release 草稿，附上繁體中文更新摘要、平台與安裝說明、簽署及實機測試限制。
4. 上傳以上三個檔案，核對遠端檔名及 SHA-256。兩個平台均驗證通過後才公開發布，確認正式版與下載連結可用。失敗時保留草稿供重試，回報原因，避免發布缺少任一平台的版本。
5. 回報版本號、Release 頁面、macOS 和 Windows 的直接下載連結，以及尚未完成的驗證。
