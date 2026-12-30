// NosMania 安裝器 —— 新玩家的入口
//
// 玩家拿到的是這一支（約 26 KB）。按下去選個位置，它把遊戲本體和製譜器下載
// 下來、擺成兩邊看得到同一座曲庫的佈局，然後把遊戲打開。
//
// 為什麼不用 .NET 8：那要玩家自己先裝 runtime。這份編成 .NET Framework 4.8，
// Windows 10／11 內建，拿到就能跑 —— 代價是只能用 C# 5 的語法（Windows 內建的
// 那支 csc 不認得字串插值和 ?. ）。編譯方法見 build.sh。
//
// 刻意不寫 language：新玩家第一次進遊戲要自己選語言。
//
// 安裝邏輯全在 Installer，和視窗分開，所以 --silent 走的是同一條路（測試用的
// 也是這一條，不是另寫一份）。

using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace NosManiaSetup
{
    /// <summary>裝出來的資料夾長什麼樣子。</summary>
    internal static class Paths
    {
        //   <安裝位置>\
        //   ├── Nos Chart Maker 1.9.1.exe          製譜器
        //   ├── UserSongs\                         曲庫（空的，玩家自己填）
        //   │   └── library.json
        //   └── Nos-clone 2.0 遊戲本體\
        //       ├── Nos-clonev1.exe
        //       └── nosmania_launcher.json         把遊戲指回上面那座 UserSongs
        //
        // 這個擺法是兩邊都查過原始碼的：遊戲的 ExternalSongLibrary.LauncherLibraryRoot()
        // 讀 nosmania_launcher.json 的 library_root；製譜器的 song_library.bundled_root()
        // 先看自己同一層的 UserSongs。少了那個 json，遊戲會自己在
        // Nos-clonev1_Data\..\UserSongs 建第二座，製譜器存的譜就進不了遊戲。
        public const string GameFolder = "Nos-clone 2.0 遊戲本體";
        public const string GameExe = "Nos-clonev1.exe";
        public const string MakerExe = "Nos Chart Maker 1.9.1.exe";
        public const string LibraryFolder = "UserSongs";
        public const string LauncherJson = "nosmania_launcher.json";
        public const string IndexJson = "library.json";
    }

    /// <summary>要去哪裡拿檔案。發新版只換 Release 的資產，安裝器不用重發。</summary>
    internal static class Source
    {
        private const string Latest =
            "https://github.com/xu3545k7/release/releases/latest/download/";

        public const string GameAsset = "NosMania-Game-Windows.zip";
        public const string MakerAsset = "NosMania-ChartMaker-Windows.exe";
        /// <summary>曲庫包。Release 上目前沒有這個資產（另外給），所以要 --songs 才抓。</summary>
        public const string SongsAsset = "NosMania-Songs-Windows.zip";

        /// <summary>--source &lt;資料夾&gt; 可以指到本機，不必先上傳就能測整條路。</summary>
        public static string Base = Latest;

        public static bool IsLocal
        {
            get { return !Base.StartsWith("http", StringComparison.OrdinalIgnoreCase); }
        }

        public static string Of(string asset)
        {
            if (IsLocal) return Path.Combine(Base, asset);
            return Base.EndsWith("/") ? Base + asset : Base + "/" + asset;
        }
    }

    /// <summary>繁中／英文，照系統語言挑。遊戲自己會再問一次語言。</summary>
    internal static class L
    {
        private static readonly bool Zh =
            CultureInfo.CurrentUICulture.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase);

        public static string T(string tw, string en) { return Zh ? tw : en; }
    }

    /// <summary>安裝本身。和視窗無關，所以 UI 和 --silent 共用同一條路。</summary>
    internal static class Installer
    {
        /// <summary>進度：訊息，以及千分比（負數＝不定量）。</summary>
        public delegate void Report(string text, int permille);

        public static async Task Run(string target, bool withMaker, bool withSongs,
                                     bool withShortcut, bool launch, Report say,
                                     CancellationToken token)
        {
            Directory.CreateDirectory(target);
            CheckRoom(target, withMaker, withSongs);

            string staging = Path.Combine(target, ".download");
            Directory.CreateDirectory(staging);
            try
            {
                string zip = Path.Combine(staging, Source.GameAsset);
                await Fetch(Source.Of(Source.GameAsset), zip,
                            L.T("下載遊戲本體", "Downloading the game"), say, token);

                string gameDir = Path.Combine(target, Paths.GameFolder);
                await Task.Run(delegate {
                    Unpack(zip, gameDir, L.T("正在解壓遊戲本體", "Unpacking the game"), say, token);
                }, token);
                File.Delete(zip);

                if (withMaker)
                    await Fetch(Source.Of(Source.MakerAsset), Path.Combine(target, Paths.MakerExe),
                                L.T("下載製譜器", "Downloading the chart editor"), say, token);

                if (withSongs)
                {
                    // 曲庫包的 zip 根就是一顆顆曲目資料夾（pack_library 刻意不再包一層
                    // UserSongs），所以直接解到曲庫資料夾。
                    string songsZip = Path.Combine(staging, Source.SongsAsset);
                    await Fetch(Source.Of(Source.SongsAsset), songsZip,
                                L.T("下載曲庫", "Downloading the songs"), say, token);
                    string library = Path.Combine(target, Paths.LibraryFolder);
                    await Task.Run(delegate {
                        Unpack(songsZip, library, L.T("正在解壓曲庫", "Unpacking the songs"),
                               say, token);
                    }, token);
                    File.Delete(songsZip);
                }

                say(L.T("正在設定…", "Setting up…"), -1);
                await Task.Run(delegate { Wire(target, gameDir); }, token);

                if (withShortcut)
                    await Task.Run(delegate { MakeShortcuts(target, gameDir, withMaker); }, token);

                if (launch) Launch(gameDir);
            }
            finally
            {
                try { Directory.Delete(staging, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        private static void CheckRoom(string target, bool withMaker, bool withSongs)
        {
            // 下載的 zip 和解出來的檔案會同時存在，所以要 zip ＋ 解開 ＋ 一點餘裕。
            long need = (620L + 1150L + (withMaker ? 260L : 0)
                              + (withSongs ? 1300L + 1950L : 0) + 200L) * 1024 * 1024;
            try
            {
                string root = Path.GetPathRoot(Path.GetFullPath(target));
                var drive = new DriveInfo(root);
                if (drive.IsReady && drive.AvailableFreeSpace < need)
                    throw new IOException(string.Format(
                        L.T("{0} 的空間不夠：還要大約 {1} GB。",
                            "Not enough room on {0}: about {1} GB more is needed."),
                        root, ((need - drive.AvailableFreeSpace) / 1073741824.0)
                            .ToString("0.0", CultureInfo.InvariantCulture)));
            }
            catch (ArgumentException) { }
            catch (NotSupportedException) { }
        }

        private static async Task Fetch(string from, string to, string label,
                                        Report say, CancellationToken token)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to));

            if (Source.IsLocal)
            {
                say(label + "…", -1);
                if (!File.Exists(from))
                    throw new FileNotFoundException(string.Format(
                        L.T("找不到 {0}。", "{0} is missing."), Path.GetFileName(from)));
                await Task.Run(delegate { File.Copy(from, to, true); }, token);
                return;
            }

            using (var client = new HttpClient())
            {
                client.Timeout = TimeSpan.FromMinutes(90);
                client.DefaultRequestHeaders.Add("User-Agent", "NosMania-Setup");
                using (var response = await client.GetAsync(
                           from, HttpCompletionOption.ResponseHeadersRead, token))
                {
                    if (!response.IsSuccessStatusCode)
                        throw new IOException(string.Format(
                            L.T("下載失敗（{0}）。檔案可能還沒發佈。",
                                "Download failed ({0}). The file may not be published yet."),
                            (int)response.StatusCode));

                    long? total = response.Content.Headers.ContentLength;
                    var watch = Stopwatch.StartNew();
                    long got = 0;
                    long lastShown = -1;

                    using (var source = await response.Content.ReadAsStreamAsync())
                    using (var sink = new FileStream(to, FileMode.Create, FileAccess.Write,
                                                     FileShare.None, 1 << 16, true))
                    {
                        var buffer = new byte[1 << 16];
                        while (true)
                        {
                            int read = await source.ReadAsync(buffer, 0, buffer.Length, token);
                            if (read == 0) break;
                            await sink.WriteAsync(buffer, 0, read, token);
                            got += read;

                            if (lastShown >= 0 && watch.ElapsedMilliseconds - lastShown < 200) continue;
                            lastShown = watch.ElapsedMilliseconds;
                            double mbps = got / 1048576.0 / Math.Max(0.001, watch.Elapsed.TotalSeconds);
                            if (total.HasValue && total.Value > 0)
                                say(string.Format("{0}  {1} / {2} MB  ({3} MB/s)", label,
                                        got / 1048576, total.Value / 1048576,
                                        mbps.ToString("0.0", CultureInfo.InvariantCulture)),
                                    (int)(got * 1000 / total.Value));
                            else
                                say(string.Format("{0}  {1} MB", label, got / 1048576), -1);
                        }
                    }
                }
            }
        }

        private static void Unpack(string zip, string into, string label,
                                   Report say, CancellationToken token)
        {
            Directory.CreateDirectory(into);
            using (var archive = ZipFile.OpenRead(zip))
            {
                int count = archive.Entries.Count;
                int at = 0;
                string rootFull = Path.GetFullPath(into);
                if (!rootFull.EndsWith(Path.DirectorySeparatorChar.ToString()))
                    rootFull += Path.DirectorySeparatorChar;

                foreach (var entry in archive.Entries)
                {
                    token.ThrowIfCancellationRequested();
                    at++;

                    if (entry.FullName.EndsWith("/") || entry.FullName.EndsWith("\\")) continue;
                    string where = Path.GetFullPath(Path.Combine(into, entry.FullName));
                    // zip 裡寫 ..\ 的路徑不準跑到安裝資料夾外面去。
                    if (!where.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase)) continue;

                    Directory.CreateDirectory(Path.GetDirectoryName(where));
                    entry.ExtractToFile(where, true);

                    if (at % 25 == 0 || at == count)
                        say(string.Format("{0}  {1} / {2}", label, at, count),
                            (int)(at * 1000L / Math.Max(1, count)));
                }
            }
        }

        /// <summary>把遊戲、製譜器和那一座空曲庫接起來。</summary>
        public static void Wire(string target, string gameDir)
        {
            string library = Path.Combine(target, Paths.LibraryFolder);
            Directory.CreateDirectory(library);

            string index = Path.Combine(library, Paths.IndexJson);
            if (!File.Exists(index))
                File.WriteAllText(index, "{\n  \"songs\": [],\n  \"categories\": []\n}\n",
                                  new UTF8Encoding(false));

            // 只寫 library_root。不寫 language —— 新玩家第一次進遊戲要自己選。
            string json = "{\"library_root\": \"" +
                          library.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"}\n";
            File.WriteAllText(Path.Combine(gameDir, Paths.LauncherJson), json,
                              new UTF8Encoding(false));
        }

        private static void MakeShortcuts(string target, string gameDir, bool withMaker)
        {
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            Shortcut(Path.Combine(desktop, "NosMania.lnk"),
                     Path.Combine(gameDir, Paths.GameExe), gameDir);
            if (withMaker)
            {
                string maker = Path.Combine(target, Paths.MakerExe);
                if (File.Exists(maker))
                    Shortcut(Path.Combine(desktop,
                                 L.T("NosMania 製譜器.lnk", "NosMania Chart Maker.lnk")),
                             maker, target);
            }
        }

        private static void Shortcut(string lnk, string exe, string workingDir)
        {
            // WScript.Shell 是每一台 Windows 都有的；晚期繫結才不必參考 COM 組件。
            try
            {
                Type shell = Type.GetTypeFromProgID("WScript.Shell");
                if (shell == null) return;
                object host = Activator.CreateInstance(shell);
                object link = shell.InvokeMember("CreateShortcut",
                    System.Reflection.BindingFlags.InvokeMethod, null, host, new object[] { lnk });
                Type t = link.GetType();
                t.InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty,
                               null, link, new object[] { exe });
                t.InvokeMember("WorkingDirectory", System.Reflection.BindingFlags.SetProperty,
                               null, link, new object[] { workingDir });
                t.InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod,
                               null, link, new object[0]);
            }
            catch (Exception)
            {
                // 捷徑建不起來不算裝失敗。
            }
        }

        private static void Launch(string gameDir)
        {
            string exe = Path.Combine(gameDir, Paths.GameExe);
            if (!File.Exists(exe)) return;
            try
            {
                var info = new ProcessStartInfo(exe);
                info.WorkingDirectory = gameDir;
                info.UseShellExecute = true;
                Process.Start(info);
            }
            catch (Exception) { }
        }
    }

    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            string silentTarget = null;
            bool launch = true;
            bool withMaker = true;
            bool withSongs = false;
            bool withShortcut = true;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                bool hasNext = i + 1 < args.Length;
                if (string.Equals(a, "--source", StringComparison.OrdinalIgnoreCase) && hasNext)
                    Source.Base = args[++i];
                else if (string.Equals(a, "--silent", StringComparison.OrdinalIgnoreCase) && hasNext)
                    silentTarget = args[++i];
                else if (string.Equals(a, "--no-launch", StringComparison.OrdinalIgnoreCase))
                    launch = false;
                else if (string.Equals(a, "--no-maker", StringComparison.OrdinalIgnoreCase))
                    withMaker = false;
                else if (string.Equals(a, "--songs", StringComparison.OrdinalIgnoreCase))
                    withSongs = true;
                else if (string.Equals(a, "--no-shortcut", StringComparison.OrdinalIgnoreCase))
                    withShortcut = false;
            }

            // GitHub 只收 TLS 1.2 以上。4.8 預設就對，被舊設定壓過的機器要補。
            try
            {
                ServicePointManager.SecurityProtocol =
                    SecurityProtocolType.Tls12 | (SecurityProtocolType)12288; // ＋TLS 1.3
            }
            catch (NotSupportedException)
            {
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            }

            if (silentTarget != null)
                return Silent(silentTarget, withMaker, withSongs, withShortcut, launch);

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new SetupForm());
            return 0;
        }

        /// <summary>無人值守：裝完把結果寫在安裝資料夾的 setup.log 裡。</summary>
        private static int Silent(string target, bool withMaker, bool withSongs,
                                  bool withShortcut, bool launch)
        {
            string log = null;
            var lines = new StringBuilder();
            try
            {
                target = Path.GetFullPath(target);
                Directory.CreateDirectory(target);
                log = Path.Combine(target, "setup.log");
                Installer.Report say = delegate(string text, int permille)
                {
                    lines.AppendLine(DateTime.Now.ToString("HH:mm:ss") + "  " + text);
                };
                Installer.Run(target, withMaker, withSongs, withShortcut, launch, say,
                              CancellationToken.None).Wait();
                lines.AppendLine("OK");
                File.AppendAllText(log, lines.ToString(), new UTF8Encoding(false));
                return 0;
            }
            catch (Exception ex)
            {
                Exception real = ex is AggregateException && ex.InnerException != null
                    ? ex.InnerException : ex;
                lines.AppendLine("FAILED  " + real.GetType().Name + ": " + real.Message);
                try
                {
                    if (log != null) File.AppendAllText(log, lines.ToString(), new UTF8Encoding(false));
                }
                catch (IOException) { }
                return 1;
            }
        }
    }

    internal sealed class SetupForm : Form
    {
        private readonly TextBox pathBox;
        private readonly Button browseButton;
        private readonly CheckBox makerCheck;
        private readonly CheckBox shortcutCheck;
        private readonly Label sizeLabel;
        private readonly ProgressBar bar;
        private readonly Label statusLabel;
        private readonly Button goButton;
        private CancellationTokenSource cancel;
        private bool working;
        private bool done;

        public SetupForm()
        {
            Text = "NosMania";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(520, 320);
            BackColor = Color.FromArgb(28, 26, 32);
            ForeColor = Color.FromArgb(232, 228, 222);
            Font = new Font("Microsoft JhengHei UI", 9f);

            var title = new Label();
            title.Text = "NosMania";
            title.Font = new Font("Microsoft JhengHei UI", 20f, FontStyle.Bold);
            title.ForeColor = Color.FromArgb(226, 196, 122);
            title.SetBounds(28, 22, 300, 38);
            Controls.Add(title);

            var subtitle = new Label();
            subtitle.Text = L.T("鋼琴音樂遊戲 ‧ 附製譜器", "Piano rhythm game with its chart editor");
            subtitle.ForeColor = Color.FromArgb(150, 145, 140);
            subtitle.SetBounds(30, 62, 460, 20);
            Controls.Add(subtitle);

            var pathLabel = new Label();
            pathLabel.Text = L.T("安裝位置", "Install to");
            pathLabel.SetBounds(30, 100, 200, 18);
            Controls.Add(pathLabel);

            pathBox = new TextBox();
            pathBox.SetBounds(30, 120, 370, 24);
            pathBox.BackColor = Color.FromArgb(44, 41, 48);
            pathBox.ForeColor = Color.FromArgb(232, 228, 222);
            pathBox.BorderStyle = BorderStyle.FixedSingle;
            pathBox.Text = DefaultTarget();
            Controls.Add(pathBox);

            browseButton = new Button();
            browseButton.Text = L.T("瀏覽…", "Browse…");
            browseButton.SetBounds(410, 119, 80, 26);
            browseButton.FlatStyle = FlatStyle.Flat;
            browseButton.FlatAppearance.BorderColor = Color.FromArgb(78, 74, 82);
            browseButton.BackColor = Color.FromArgb(44, 41, 48);
            browseButton.Click += OnBrowse;
            Controls.Add(browseButton);

            makerCheck = new CheckBox();
            makerCheck.Text = L.T("一併安裝製譜器（可以自己做譜）",
                                  "Install the chart editor too (make your own charts)");
            makerCheck.Checked = true;
            makerCheck.SetBounds(28, 156, 460, 22);
            makerCheck.FlatStyle = FlatStyle.Flat;
            makerCheck.CheckedChanged += delegate { UpdateSize(); };
            Controls.Add(makerCheck);

            shortcutCheck = new CheckBox();
            shortcutCheck.Text = L.T("在桌面建立捷徑", "Put a shortcut on the desktop");
            shortcutCheck.Checked = true;
            shortcutCheck.SetBounds(28, 180, 460, 22);
            shortcutCheck.FlatStyle = FlatStyle.Flat;
            Controls.Add(shortcutCheck);

            sizeLabel = new Label();
            sizeLabel.ForeColor = Color.FromArgb(150, 145, 140);
            sizeLabel.SetBounds(30, 208, 460, 18);
            Controls.Add(sizeLabel);

            bar = new ProgressBar();
            bar.SetBounds(30, 238, 460, 10);
            bar.Style = ProgressBarStyle.Continuous;
            bar.Maximum = 1000;
            bar.Visible = false;
            Controls.Add(bar);

            statusLabel = new Label();
            statusLabel.SetBounds(30, 252, 460, 18);
            statusLabel.ForeColor = Color.FromArgb(185, 180, 174);
            Controls.Add(statusLabel);

            goButton = new Button();
            goButton.Text = L.T("安裝", "Install");
            goButton.SetBounds(360, 278, 130, 30);
            goButton.FlatStyle = FlatStyle.Flat;
            goButton.FlatAppearance.BorderColor = Color.FromArgb(226, 196, 122);
            goButton.BackColor = Color.FromArgb(58, 50, 40);
            goButton.ForeColor = Color.FromArgb(240, 222, 184);
            goButton.Click += OnGo;
            Controls.Add(goButton);
            AcceptButton = goButton;

            UpdateSize();
        }

        private static string DefaultTarget()
        {
            // %LOCALAPPDATA% 一定寫得進去，所以不必要求系統管理員 —— 遊戲自己也要
            // 能在曲庫資料夾裡寫東西。
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(local, "Programs", "NosMania");
        }

        private void UpdateSize()
        {
            int mb = 620 + (makerCheck.Checked ? 260 : 0);
            sizeLabel.Text = string.Format(
                L.T("需要下載約 {0} MB，裝好之後佔 {1} GB",
                    "About {0} MB to download, {1} GB once installed"),
                mb, (1.15 + (makerCheck.Checked ? 0.26 : 0))
                        .ToString("0.0", CultureInfo.InvariantCulture));
        }

        private void OnBrowse(object sender, EventArgs e)
        {
            using (var dialog = new FolderBrowserDialog())
            {
                dialog.Description = L.T("把 NosMania 裝到哪裡", "Where to install NosMania");
                dialog.ShowNewFolderButton = true;
                if (dialog.ShowDialog(this) != DialogResult.OK || dialog.SelectedPath.Length == 0)
                    return;

                // 選到空資料夾就直接用，否則在裡面開一個 NosMania。
                string picked = dialog.SelectedPath;
                bool empty = true;
                try { empty = Directory.GetFileSystemEntries(picked).Length == 0; }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                if (!empty &&
                    !string.Equals(Path.GetFileName(picked.TrimEnd(Path.DirectorySeparatorChar)),
                                   "NosMania", StringComparison.OrdinalIgnoreCase))
                    picked = Path.Combine(picked, "NosMania");
                pathBox.Text = picked;
            }
        }

        private async void OnGo(object sender, EventArgs e)
        {
            if (done) { Close(); return; }
            if (working) { if (cancel != null) cancel.Cancel(); return; }

            string target;
            try { target = Path.GetFullPath(pathBox.Text.Trim().Trim('"')); }
            catch (Exception) { Warn(L.T("這個路徑看不懂。", "That path is not valid.")); return; }
            if (target.Length == 0) { Warn(L.T("請先選個位置。", "Pick a location first.")); return; }

            if (Directory.Exists(Path.Combine(target, Paths.GameFolder)) &&
                MessageBox.Show(this,
                    L.T("這個位置已經有 NosMania 了，要覆蓋嗎？曲庫（UserSongs）會留著。",
                        "NosMania is already here. Overwrite it? Your songs (UserSongs) are kept."),
                    "NosMania", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
                return;

            SetWorking(true);
            cancel = new CancellationTokenSource();
            try
            {
                await Installer.Run(target, makerCheck.Checked, false,
                                    shortcutCheck.Checked, true, Say, cancel.Token);
                done = true;
                bar.Style = ProgressBarStyle.Continuous;
                bar.Value = bar.Maximum;
                statusLabel.ForeColor = Color.FromArgb(160, 214, 160);
                statusLabel.Text = L.T("裝好了，遊戲正在開。", "Done — the game is starting.");
                goButton.Text = L.T("關閉", "Close");
                goButton.Enabled = true;
            }
            catch (OperationCanceledException)
            {
                statusLabel.Text = L.T("已取消。", "Cancelled.");
                SetWorking(false);
            }
            catch (Exception ex)
            {
                statusLabel.ForeColor = Color.FromArgb(226, 140, 130);
                statusLabel.Text = Shorten(ex.Message);
                SetWorking(false);
                MessageBox.Show(this, ex.Message, L.T("裝不起來", "Install failed"),
                                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                if (cancel != null) { cancel.Dispose(); cancel = null; }
            }
        }

        private static string Shorten(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            string one = text.Replace("\r", " ").Replace("\n", " ");
            return one.Length > 90 ? one.Substring(0, 88) + "…" : one;
        }

        private void Warn(string text)
        {
            statusLabel.ForeColor = Color.FromArgb(226, 196, 122);
            statusLabel.Text = text;
        }

        private void SetWorking(bool busy)
        {
            working = busy;
            pathBox.Enabled = !busy;
            browseButton.Enabled = !busy;
            makerCheck.Enabled = !busy;
            shortcutCheck.Enabled = !busy;
            bar.Visible = busy;
            if (!busy)
            {
                bar.Style = ProgressBarStyle.Continuous;
                bar.Value = 0;
                statusLabel.ForeColor = Color.FromArgb(185, 180, 174);
            }
            goButton.Text = busy ? L.T("取消", "Cancel") : L.T("安裝", "Install");
        }

        private void Say(string text, int permille)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Installer.Report(Say), text, permille);
                return;
            }
            statusLabel.Text = text;
            if (permille < 0)
            {
                bar.Style = ProgressBarStyle.Marquee;
                bar.MarqueeAnimationSpeed = 30;
            }
            else
            {
                bar.Style = ProgressBarStyle.Continuous;
                bar.Value = Math.Max(0, Math.Min(bar.Maximum, permille));
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (working && !done)
            {
                if (MessageBox.Show(this,
                        L.T("安裝還沒做完，要停掉嗎？", "The install is not finished. Stop it?"),
                        "NosMania", MessageBoxButtons.OKCancel,
                        MessageBoxIcon.Question) != DialogResult.OK)
                {
                    e.Cancel = true;
                    return;
                }
                if (cancel != null) cancel.Cancel();
            }
            base.OnFormClosing(e);
        }
    }
}
