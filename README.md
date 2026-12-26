# Backrooms Extraction

**後室搜打撤** · v0.3.1

保留原版冒險流程，加入格狀裝備、倉庫及撤離結算的單人模式。

[下載最新版](https://github.com/Hulin-Backrooms-Mods/backrooms-extraction/releases/latest)

## 功能

- 在大廳整理 10×50 倉庫，向商人購買補給。
- 拖曳物品、按 R 旋轉、Ctrl＋左鍵快移，右鍵查看詳情。
- 背包有不同隔間，最多套三層，另有 2×2 安全箱。
- 抵達結局或使用臨時撤離點可帶回物品。死亡時保留倉庫與安全箱。

## 遊戲截圖

### 搜打撤大廳

![搜打撤大廳](images/lobby.png)

### 戰局內的背包

![戰局內的背包](images/raid-inventory.png)

### 背包套背包

![背包套背包](images/nested-backpacks.png)


## 安裝

1. 安裝與遊戲相容的 BepInEx 5 Mono，啟動一次後關閉遊戲。
2. 從 [Releases](https://github.com/Hulin-Backrooms-Mods/backrooms-extraction/releases) 下載 BackroomsExtraction-0.3.1.zip。
3. 解壓縮至遊戲根目錄，合併 BepInEx/plugins。移除同模組的舊版 DLL 後再啟動。

## 注意事項

此模組以單人訪客模式為目標。多人連線尚未驗證。公開版已編譯，尚未在一般玩家環境實測。
遊戲更新可能改變內部欄位。回報問題時請附遊戲及模組版本和 BepInEx/LogOutput.log 的相關錯誤，並先移除私人資訊。
倉庫資料位於 BepInEx/config/BackroomsExtraction/，更新或移除前請備份。

## 原始碼

src 包含 C# 原始碼。編譯需使用合法安裝的遊戲及 BepInEx 參考組件。遊戲本體及素材的權利歸原權利人所有。

非官方模組。

## 版本驗證

離線測試副本保留 v0.3.1。格狀背包、容器與保留規則通過獨立測試，Steam Build 27684292 的完整撤離流程尚未實測。

