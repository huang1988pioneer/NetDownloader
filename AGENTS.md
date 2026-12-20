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
