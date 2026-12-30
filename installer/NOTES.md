# NosMania 安裝器

新玩家拿到的那一支。27 KB，按下去就會把遊戲和製譜器裝好並打開。

`.nospatch` 是給**已經有遊戲的人**升級用的（`install()` 會比對現役 DLL 的
sha256，不在 `game_bases` 裡就整包拒裝），新玩家那條路走不通，所以才有這支。

## 玩家看到的

1. 下載 `NosMania-Setup.exe`（27 KB），按兩下。
2. 一個視窗：安裝位置（預設 `%LOCALAPPDATA%\Programs\NosMania`）、要不要製譜器、要不要桌面捷徑。
3. 按「安裝」，看進度條，裝完遊戲自己開起來。

第一次進遊戲會先問語言、再問名字 —— 安裝器刻意**不寫** `language`，就是為了讓這一步出現。

曲庫是空的，所以會跳出「這裡還沒有曲目」那張卡：玩家可以指一座曲庫包，也可以直接用製譜器自己做譜。
**曲庫不走 Release** —— 1.25 GB 的包另外提供（見下）。

## 裝出來的樣子

```
<安裝位置>\
├── Nos Chart Maker 1.9.1.exe          製譜器
├── UserSongs\                         曲庫（空的）
│   └── library.json
└── Nos-clone 2.0 遊戲本體\
    ├── Nos-clonev1.exe
    └── nosmania_launcher.json         library_root 指回上面那座 UserSongs
```

**那個 json 不能少。** 遊戲的 `ExternalSongLibrary.LauncherLibraryRoot()` 讀它；少了它，
遊戲會退到 `Nos-clonev1_Data\..\UserSongs`，也就是在遊戲資料夾裡自己建**第二座**曲庫。
製譜器的 `song_library.bundled_root()` 找的是自己同一層那座，兩邊就看不到彼此，
製譜器存的譜進不了遊戲。

## 編譯

```sh
./build.sh
```

不需要安裝任何東西 —— 用的是 Windows 自己帶的
`C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`。因此目標是
**.NET Framework 4.8**（Windows 10／11 內建，玩家不用裝 runtime），
代價是原始碼只能用 **C# 5** 的語法：沒有字串插值、沒有 `?.`、沒有 `nameof`。

`Setup.cs` 必須是 **UTF-8 with BOM**，否則那支 csc 會照系統 codepage 讀，中文全變亂碼。
`build.sh` 每次都會補 BOM。

## 發布

安裝器抓的是這個固定網址，所以**發新版只要換 Release 的資產，安裝器不用重發**：

```
https://github.com/xu3545k7/release/releases/latest/download/NosMania-Game-Windows.zip
https://github.com/xu3545k7/release/releases/latest/download/NosMania-ChartMaker-Windows.exe
```

一次發布要做的事：

1. 在 `xu3545k7/release` 開一個 Release（不能勾 pre-release，否則 `latest` 指不到它）。
2. 上傳三個資產，**檔名要完全一樣**：
   - `NosMania-Game-Windows.zip`
   - `NosMania-ChartMaker-Windows.exe`
   - `NosMania-Setup.exe`（玩家下載的那一支）

   `latest/download/` **只看最新那一個 Release**。所以之後只改了遊戲、開新 Release 時，
   製譜器那支也要一起傳進去，否則安裝器抓不到它。
3. 公開 repo 的 Release 資產下載不計流量，單檔上限 2 GB。

資產做法見 `../dist_build/Release/`（遊戲 zip 排除了 `.nos-backup-*`、
`Nos-clonev1_BurstDebugInformation_DoNotShip` 和你本機的 `nosmania_launcher.json`）。

## 曲庫包

曲庫**不在 Release 上**（1.25 GB，使用者另外給）。所以安裝器的視窗上沒有曲庫選項，
程式裡的支援留著：加 `--songs` 就會去抓 `NosMania-Songs-Windows.zip`，哪天丟上去不必重發安裝器。

產生方式：

```sh
python tools/pack_library.py --out <某處>/NosMania-Songs-Windows --zip \
       --ffmpeg "C:/Program Files/Cooler Master/MasterControl/ffmpeg-cli/ffmpeg.exe"
python tools/verify_library_pack.py <某處>/NosMania-Songs-Windows \
       --src "D:/Nostalgia/NosMania 2.0 分開版/UserSongs"
```

13.6 GB 的來源壓成 1.9 GB 資料夾／1.25 GB zip（wav→ogg q4）。**打包時不要同時開著製譜器** ——
一次實測就撞上：打包在 23:01:08 寫出 register，使用者 23:01:52 存檔加了一個難度，
那個難度就沒進包。驗證器看得出來（「難度數 2 → 1」），但只有拿來源比對才看得出來。

zip 的根目錄直接是一顆顆曲目資料夾（不再包一層 `UserSongs`），所以安裝器解到
`<安裝位置>\UserSongs\` 就位。包裡自帶 `library.json` 和 `songlist.json`
（`write_index` 只列打包到的曲目），這很重要 —— **遊戲啟動時不會自動索引曲庫**，
只有開遊戲內的曲庫管理面板才會跑 `EnsureCreated()`。索引沒跟著來，選曲畫面就是空的。

## 測試

不必先上傳就能跑完整條路：

```sh
"./NosMania-Setup.exe" --source <放著兩個資產的資料夾> --silent <安裝到哪> --no-launch --no-shortcut
```

`--silent` 走的是和視窗完全相同的 `Installer.Run`，結果寫在安裝資料夾的 `setup.log`。
其他參數：`--no-maker`、`--no-shortcut`、`--no-launch`、`--songs`。

已經驗過：佈局正確、兩邊指向同一座曲庫（拿製譜器真的 `find_library_folder` 跑）、
重裝保留玩家的歌和 `library.json`、來源缺檔時 exit 1 並寫明原因、
zip 裡的 `..\` 路徑穿越被擋、桌面捷徑指對位置。

## 還沒解決的

**SmartScreen。** 沒有程式碼簽章的新 exe，從網路下載後第一次執行會跳
「Windows 已保護您的電腦」，玩家要按「其他資訊 → 仍要執行」。這支和那支 510 MB 的
單一 exe 都一樣擋。要消掉只能買簽章憑證（EV 憑證才立刻有聲譽，一般憑證要累積下載量）。
