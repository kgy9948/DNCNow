// 메인 창: 받기 · 변환 · 도구 · 실험실 · 설정
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using NowKit;
using NowKit.UI;

namespace DNCNow
{
    public sealed partial class MainForm : KitForm
    {
        static string _urlText = "";          // 창을 다시 만들어도 적던 링크가 남게
        readonly System.Windows.Forms.Timer _tick = new System.Windows.Forms.Timer { Interval = 250 };
        int _seen = -1;
        Action _refresh;                      // 지금 페이지의 목록 갱신
        static bool _quitOk;

        public MainForm() : base(1100, 740)
        {
            AddFillPage("download", "받기", "\uE896", BuildDownload);
            AddFillPage("convert", "변환", "\uE895", BuildConvert);
            AddPage("tools", "도구", "\uE90F", BuildTools);
            ExtraSettings = BuildMore;
            AddSep();
            AddPage("labs", "실험실", "\uE9CA", BuildLabs);
            AddSettingsPage();
            AllowDrop = true;
            DragEnter += (s, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.UnicodeText)) e.Effect = DragDropEffects.Copy; };
            DragDrop += (s, e) => Dropped(e.Data);
            _tick.Tick += (s, e) => { if (Jobs.Version != _seen) { _seen = Jobs.Version; _refresh?.Invoke(); AskChoices(); } };
            if (!DevShot.On) _tick.Start();
            Jobs.AllDone += OnAllDone; Tools.Changed += OnToolsChanged;
            Shown += async (s, e) =>
            {
                if (DevShot.On) return;
                if (!Kit.GetBool("firstrun.done", false)) { FirstRun(); return; }
                ToolBanner();
                if (Tools.CheckDue) { try { await Task.Run(() => Tools.Check(CancellationToken.None)); } catch (Exception ex) { Kit.Log("도구 확인 실패: " + ex.GetBaseException().Message); } if (!IsDisposed) ToolBanner(); }
            };
            FormClosing += (s, e) =>
            {
                if (Rebuilding || _quitOk || DevShot.On || e.CloseReason != CloseReason.UserClosing) return;
                int n = Jobs.ActiveCount;
                if (n > 0 && !Dialogs.Confirm(this, I18n.F("작업 {0}개가 아직 끝나지 않았습니다. 멈추고 끝낼까요?\n\n받던 것은 다음에 '다시 시도' 로 이어받을 수 있습니다.", n), "끝내기", "계속하기")) { e.Cancel = true; return; }
                _quitOk = true;
            };
            FormClosed += (s, e) => { _tick.Dispose(); Jobs.AllDone -= OnAllDone; Tools.Changed -= OnToolsChanged; if (IsHandleCreated) RemoveClipboardFormatListener(Handle); };
        }

        public override string UpdateBlock => Jobs.ActiveCount > 0 ? I18n.F("작업 {0}개가 끝나지 않았습니다", Jobs.ActiveCount) : null;
        protected override void OnLeavePage(string key) { _refresh = null; }

        void Ui(Action a) { try { if (!IsDisposed && IsHandleCreated) BeginInvoke(a); } catch { } }
        void OnToolsChanged() => Ui(() => { if (Page == "tools") RefreshPage(); });

        // ── 다 끝나면 작업 표시줄 깜빡임 (다른 창을 쓰고 있을 때만) ──
        [StructLayout(LayoutKind.Sequential)] struct FLASH { public int Size; public IntPtr H; public uint Flags, Count, Timeout; }
        [DllImport("user32.dll")] static extern bool FlashWindowEx(ref FLASH f);
        [DllImport("user32.dll")] static extern bool AddClipboardFormatListener(IntPtr h);
        [DllImport("user32.dll")] static extern bool RemoveClipboardFormatListener(IntPtr h);
        void OnAllDone() => Ui(() =>
        {
            if (Form.ActiveForm != null) return;
            if (Kit.GetBool("notify", true)) { var f = new FLASH { Size = Marshal.SizeOf(typeof(FLASH)), H = Handle, Flags = 3 | 12, Count = 3 }; FlashWindowEx(ref f); }
        });

        // ── 🧪 복사한 링크 알아채기 ──
        string _clipSeen;
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); if (Labs.On("clip") && !DevShot.On) AddClipboardFormatListener(Handle); }
        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg != 0x031D || !Labs.On("clip")) return;
            try
            {
                if (Form.ActiveForm == this || !Clipboard.ContainsText()) return;
                var text = Clipboard.GetText();
                if (text.Length > 2000 || text == _clipSeen) return;
                _clipSeen = text;
                var u = Fetch.Urls(text);
                if (u.Count == 0 || text.Trim().Contains(" ")) return;
                Banner(I18n.F("복사한 링크: {0}", u.Count == 1 ? Fetch.Host(u[0]) : I18n.F("{0}개", u.Count)), ("받기", () => { Banner(null); AddUrls(u); if (Page != "download") ShowPage("download"); }, true), ("닫기", () => Banner(null), false));
            }
            catch { }
        }

        void Dropped(IDataObject d)
        {
            if (d.GetData(DataFormats.FileDrop) is string[] f && f.Length > 0) { BeginInvoke(new Action(() => { if (Page != "convert") ShowPage("convert"); AddFiles(f); })); return; }
            var u = Fetch.Urls(d.GetData(DataFormats.UnicodeText) as string);
            if (u.Count > 0) BeginInvoke(new Action(() => { if (Page != "download") ShowPage("download"); AddUrls(u); }));
        }

        // ── 도구 알림 ──
        void ToolBanner()
        {
            if (Updater.Pending != null) return;
            var miss = Tools.Missing;
            if (miss.Count > 0) { Banner(I18n.F("처음 한 번 필요한 도구를 받아야 합니다: {0}", string.Join(", ", miss.Select(Tools.Name))), ("도구 받기", () => InstallTools(miss), true)); return; }
            var nu = Tools.All.Where(t => t != Tool.Ffmpeg && Tools.NewVersion(t) != null).ToList();
            if (nu.Count > 0) Banner(I18n.F("도구 새 버전이 있습니다: {0}", string.Join(", ", nu.Select(t => Tools.Name(t) + " " + Tools.NewVersion(t)))), ("업데이트", () => InstallTools(nu), true), ("나중에", () => Banner(null), false));
        }
        bool InstallTools(IList<Tool> ts)
        {
            if (Jobs.RunningCount > 0) { Dialogs.Info(this, "받기나 변환이 끝난 뒤에 도구를 바꿀 수 있습니다."); return false; }
            Jobs.Frozen = true;   // 바꿔 끼우는 동안 새 작업을 시작하지 않음
            bool ok;
            try { ok = Dialogs.Progress(this, "도구 받기", async (p, ct) => { foreach (var t in ts) await Tools.Install(t, p, ct); }); }
            finally { Jobs.Frozen = false; }
            Banner(null); if (Tools.Missing.Count > 0) ToolBanner();
            Jobs.Pump();
            return ok;
        }
        /// <summary>도구가 없으면 물어보고 받음</summary>
        bool Ready(params Tool[] need)
        {
            var miss = need.Where(t => !Tools.Have(t)).ToList();
            if (miss.Count == 0) return true;
            if (!Dialogs.Confirm(this, I18n.F("이 일을 하려면 도구를 받아야 합니다: {0} (약 {1} MB)\n\n공식 GitHub 배포처에서 받아 SHA-256 값을 확인한 뒤 설치합니다.", string.Join(", ", miss.Select(Tools.Name)), miss.Sum(Tools.SizeMb)), "받기", "취소")) return false;
            return InstallTools(miss) && need.All(Tools.Have);
        }

        void FirstRun()
        {
            TInput path = null;
            var miss = Tools.Missing;
            string dir = Opt.DlDir;
            int r = Dialogs.Custom(this, "DropIn 시작하기", "링크를 붙여 넣으면 영상 · 음원을 받고, 가진 파일은 다른 형식으로 바꿔 줍니다.", miss.Count > 0 ? new[] { "도구 받고 시작", "나중에" } : new[] { "시작" }, b =>
            {
                var t = T.Cur;
                b.Body.Controls.Add(Rights());
                b.Body.Controls.Add(new Label { Text = "저장 위치", AutoSize = true, Font = t.Bold, ForeColor = t.Text, BackColor = Color.Transparent, Margin = new Padding(0, T.Dpi(8), 0, T.Dpi(4)) });
                path = ReadOnlyPath(dir, 360);
                var ch = new TButton("바꾸기…"); ch.Click += (s, e) => { var d = PickFolder(b, dir); if (d != null) path.Text = dir = d; };
                b.Body.Controls.Add(L.Row(path, ch));
                if (miss.Count > 0)
                {
                    b.Body.Controls.Add(new Label { Text = "필요한 도구", AutoSize = true, Font = t.Bold, ForeColor = t.Text, BackColor = Color.Transparent, Margin = new Padding(0, T.Dpi(12), 0, T.Dpi(2)) });
                    foreach (var x in miss) b.Body.Controls.Add(new Label { Text = Tools.Name(x) + " (" + Tools.SizeMb(x) + " MB, " + Tools.Licence(x) + ") — " + I18n.T(Tools.What(x)), AutoSize = true, ForeColor = t.Text, BackColor = Color.Transparent, Margin = new Padding(0, T.Dpi(2), 0, 0) });
                    b.Body.Controls.Add(new Label { Text = "각각 공식 GitHub 배포처에서 받고, SHA-256 값이 맞을 때만 설치합니다.", AutoSize = true, ForeColor = t.SubText, BackColor = Color.Transparent, Margin = new Padding(0, T.Dpi(6), 0, 0) });
                }
            }, 600);
            Kit.Set("firstrun.done", true);
            Opt.DlDir = dir;
            if (Page == "download") RefreshPage();
            if (r == 0 && miss.Count > 0) InstallTools(miss); else ToolBanner();
        }
        static Label Rights()
        {
            var t = T.Cur;
            return new Label { Text = "내가 만들었거나, 받아도 된다고 허락받은 콘텐츠만 받으세요. 저작권 보호(DRM)가 걸린 것은 받지 않습니다.", AutoSize = true, ForeColor = t.Warn, BackColor = Color.Transparent, Margin = new Padding(0, T.Dpi(2), 0, T.Dpi(6)) };
        }

        // ── 공용 조각 ──
        /// <summary>경로 칸: 읽기 전용 입력 칸 (번역 조각이 폴더 이름을 바꾸지 않게 글자 칸을 씀)</summary>
        static TInput ReadOnlyPath(string text, int width) { var i = new TInput(width); i.Box.ReadOnly = true; i.Box.BackColor = T.Cur.Input; i.Box.Text = text; i.Box.TabStop = false; return i; }

        [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")] class FileOpenDialogRCW { }
        [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileDialog
        {
            [PreserveSig] int Show(IntPtr parent); void a1(); void a2(); void a3(); void a4(); void a5(); void SetOptions(uint o); void GetOptions(out uint o); void SetDefaultFolder(IShellItem f); void SetFolder(IShellItem f);
            void b1(); void b2(); void b3(); void b4(); void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string t); void b6(); void b7(); void GetResult(out IShellItem i);
        }
        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem { void a1(); void a2(); void GetDisplayName(uint f, [MarshalAs(UnmanagedType.LPWStr)] out string n); }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)] static extern void SHCreateItemFromParsingName(string p, IntPtr b, [MarshalAs(UnmanagedType.LPStruct)] Guid id, out IShellItem i);
        /// <summary>폴더 고르기 (Windows 의 새 창). 취소 = null</summary>
        static string PickFolder(IWin32Window owner, string start)
        {
            try
            {
                var d = (IFileDialog)new FileOpenDialogRCW();
                d.GetOptions(out var o); d.SetOptions(o | 0x20 | 0x40 | 0x800);   // 폴더 · 파일 시스템만 · 있는 곳만
                d.SetTitle(I18n.T("저장할 폴더를 고르세요"));
                if (Directory.Exists(start)) { SHCreateItemFromParsingName(start, IntPtr.Zero, typeof(IShellItem).GUID, out var it); d.SetFolder(it); }
                if (d.Show(owner?.Handle ?? IntPtr.Zero) != 0) return null;
                d.GetResult(out var r); r.GetDisplayName(0x80058000, out var p); return p;
            }
            catch (Exception ex)
            {
                Kit.Log("폴더 창 실패: " + ex.Message);
                using (var f = new FolderBrowserDialog { SelectedPath = start }) return f.ShowDialog(owner) == DialogResult.OK ? f.SelectedPath : null;
            }
        }
        static TCombo Combo<TK>(int w, IList<TK> keys, Func<TK, string> name, string key, TK def, Action changed = null)
        {
            var c = new TCombo(w, keys.Select(k => (object)I18n.T(name(k))).ToArray());
            TK cur = typeof(TK) == typeof(int) ? (TK)(object)(int)Kit.GetNum(key, (int)(object)def) : (TK)(object)Kit.Get(key, (string)(object)def);
            c.SelectedIndex = Math.Max(0, keys.IndexOf(cur)); c.Margin = new Padding(0, 0, T.Dpi(6), 0);
            c.SelectedIndexChanged += (s, e) => { Kit.Set(key, keys[c.SelectedIndex]); changed?.Invoke(); };
            return c;
        }
        static TCheck Check(string text, string key, bool def, Action changed = null)
        {
            var c = new TCheck(text) { Checked = Kit.GetBool(key, def) };
            c.CheckedChanged += (s, e) => { Kit.Set(key, c.Checked); changed?.Invoke(); };
            return c;
        }
        static Label Lbl(string s) => new Label { Text = s, AutoSize = true, ForeColor = T.Cur.SubText, BackColor = Color.Transparent, Margin = new Padding(0, T.Dpi(8), T.Dpi(8), 0) };

        // ── 목록 (받기 · 변환 공용) ──
        TList JobList(bool convert, out FlowLayoutPanel tools, out Label status)
        {
            var list = new TList { Sortable = false, BarColumn = 1 };
            list.Col(convert ? "파일" : "제목", 200).Col("상태", 160).Col("속도", 84, 1).Col("남은 시간", 76, 1).Col(convert ? "형식" : "형식 · 화질", 140).Col("결과", 180);
            // 제목과 결과가 남은 폭을 6:4 로 나눠 가짐 (가로 스크롤 없이)
            list.Resize += (s, e) => { int rest = list.ClientSize.Width - T.Dpi(160 + 84 + 76 + 140); int w = Math.Max(T.Dpi(150), Math.Min(rest * 6 / 10, rest - T.Dpi(142))); if (w != list.Columns[0].Width) list.Columns[0].Width = w; };
            list.SetRowHeight(34);
            var tl = tools = new FlowLayoutPanel { AutoSize = true, WrapContents = true, BackColor = T.Cur.Window, Margin = Padding.Empty };
            var st = status = new Label { Dock = DockStyle.Bottom, Height = T.Fh(30), ForeColor = T.Cur.SubText, BackColor = T.Cur.Window, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };

            Func<List<Job>> sel = () => list.SelectedRows.Select(r => (Job)r.Tag).ToList();
            var cancel = new TButton("취소", BtnKind.Normal, "\uE711"); cancel.Click += (s, e) => { var x = sel(); foreach (var j in (x.Count > 0 ? x : Jobs.List(convert)).Where(j => j.Active)) Jobs.Cancel(j); };
            var retry = new TButton("다시 시도", BtnKind.Normal, "\uE72C"); retry.Click += (s, e) => { var x = sel(); foreach (var j in (x.Count > 0 ? x : Jobs.List(convert)).Where(j => j.State == JobState.Failed || j.State == JobState.Cancelled && x.Count > 0)) Jobs.Retry(j); };
            var clear = new TButton("끝난 것 지우기", BtnKind.Normal, "\uE74D"); clear.Click += (s, e) => Jobs.Remove(Jobs.List(convert).Where(j => j.State == JobState.Done || j.State == JobState.Cancelled));
            tl.Controls.Add(cancel); tl.Controls.Add(retry); tl.Controls.Add(clear);

            list.RowActivated += r => Open((Job)r.Tag);
            list.KeyDown += (s, e) => { if (e.KeyCode == Keys.Delete) Jobs.Remove(sel().Where(j => !j.Active)); };
            list.RowMenu = r => RowMenu(sel().Count > 0 ? sel() : new List<Job> { (Job)r.Tag });
            _refresh = () =>
            {
                var js = Jobs.List(convert);
                js.Reverse();   // 새로 넣은 것이 위
                js = js.OrderBy(j => j.State == JobState.Running ? 0 : j.State == JobState.Waiting ? 1 : 2).ToList();
                if (list.Rows.Count == js.Count && js.Select((j, i) => ReferenceEquals(list.Rows[i].Tag, j)).All(x => x)) { for (int i = 0; i < js.Count; i++) Fill(list.Rows[i], js[i]); list.RefreshRows(); }
                else list.SetRows(js.Select(j => Fill(new TRow(j, new string[6]), j)));
                int run = js.Count(j => j.State == JobState.Running), wait = js.Count(j => j.State == JobState.Waiting), done = js.Count(j => j.State == JobState.Done), bad = js.Count(j => j.State == JobState.Failed);
                st.Text = js.Count == 0 ? (convert ? "파일을 추가하거나 이 창에 끌어다 놓으세요." : "링크를 붙여 넣고 '받기' 를 누르세요. 여러 개도 한 번에 넣을 수 있습니다.")
                    : I18n.F("진행 {0} · 대기 {1} · 끝남 {2} · 실패 {3}", run, wait, done, bad);
                cancel.Enabled = run + wait > 0; retry.Enabled = js.Any(j => j.State == JobState.Failed || j.State == JobState.Cancelled); clear.Enabled = js.Any(j => j.State == JobState.Done || j.State == JobState.Cancelled);
            };
            return list;
        }
        static TRow Fill(TRow r, Job j)
        {
            var t = T.Cur; var c = r.Cells;
            c[0] = j.Title.Length > 0 ? j.Title : j.Convert ? Path.GetFileName(j.Source) : j.Source;
            bool run = j.State == JobState.Running;
            c[1] = run ? I18n.T(j.Stage) + (j.Frac > 0.001 ? "  " + (j.Frac * 100).ToString("0") + "%" : "") : I18n.T(j.Choices != null ? "고르기를 기다림" : j.State == JobState.Ready ? "준비됨" : j.State == JobState.Waiting ? "기다리는 중" : j.State == JobState.Done ? "끝남" : j.State == JobState.Failed ? "실패" : "취소함");
            c[2] = run && j.Speed > 0 ? Kit.Size(j.Speed) + "/s" : run && j.Speed < 0 ? (-j.Speed).ToString("0.0") + "x" : "";
            c[3] = run && j.Eta >= 0 ? Fmt.Clock(j.Eta) : "";
            c[4] = I18n.T(j.Detail);
            c[5] = j.Choices != null ? I18n.T("두 번 눌러서 고르세요") : j.State == JobState.Failed ? I18n.T(j.Error).Replace("\n", " ") : j.State == JobState.Done && j.Outputs.Count > 0 ? j.Outputs[0] : j.Convert ? "" : j.Site;
            r.Bar = run ? j.Frac : 0;
            r.Fore = j.State == JobState.Failed ? t.Danger : j.State == JobState.Done ? (Color?)t.Good : j.State == JobState.Cancelled ? (Color?)t.SubText : null;
            return r;
        }
        void Open(Job j)
        {
            if (j.Choices != null) { Choose(j); return; }
            if (j.State == JobState.Failed) { ShowError(j); return; }
            if (j.Outputs.Count > 0) { if (File.Exists(j.Outputs[0])) Kit.Open(j.Outputs[0]); else Dialogs.Info(this, "파일을 찾지 못했습니다. 옮겼거나 지웠을 수 있습니다."); }
        }
        void ShowError(Job j)
        {
            int r = Dialogs.Custom(this, "오류 자세히", j.Error, new[] { "다시 시도", "닫기" }, b =>
            {
                if (string.IsNullOrWhiteSpace(j.ErrorDetail)) return;
                var x = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.FixedSingle, BackColor = T.Cur.Input, ForeColor = T.Cur.InputText, Font = T.Cur.Small, Width = T.Dpi(540), Height = T.Dpi(150), Text = j.ErrorDetail.Replace("\r", "").Replace("\n", "\r\n") };
                b.Body.Controls.Add(x);
                b.Shown += (s, e) => x.Select(0, 0);
            }, 600);
            if (r == 0) Jobs.Retry(j);
        }
        ContextMenuStrip RowMenu(List<Job> js)
        {
            var m = new ContextMenuStrip(); var j = js[0]; string f = j.Outputs.FirstOrDefault(File.Exists);
            Action<string, bool, Action> add = (t, on, a) => { var i = m.Items.Add(t); i.Enabled = on; i.Click += (s, e) => a(); };
            add("열기", js.Count == 1 && f != null, () => Kit.Open(f));
            add("폴더에서 보기", js.Count == 1 && f != null, () => Reveal(f));
            if (j.Choices != null) add("재생목록에서 고르기…", true, () => Choose(j));
            if (js.Any(x => x.Outputs.Any(File.Exists))) add("변환하기…", true, () => { var fs = js.SelectMany(x => x.Outputs.Where(File.Exists).Take(1)).ToArray(); ShowPage("convert"); AddFiles(fs); });
            m.Items.Add(new ToolStripSeparator());
            add("취소", js.Any(x => x.Active), () => { foreach (var x in js) Jobs.Cancel(x); });
            add("다시 시도", js.Any(x => x.State == JobState.Failed || x.State == JobState.Cancelled), () => { foreach (var x in js.Where(x => x.State == JobState.Failed || x.State == JobState.Cancelled)) Jobs.Retry(x); });
            if (js.Count == 1 && j.State == JobState.Failed) add("오류 자세히…", true, () => ShowError(j));
            if (!j.Convert) add("링크 복사", true, () => { try { _clipSeen = string.Join("\r\n", js.Select(x => x.Source)); Clipboard.SetText(_clipSeen); } catch { } });
            m.Items.Add(new ToolStripSeparator());
            add("목록에서 지우기", true, () => Jobs.Remove(js));
            return m;
        }
        static void Reveal(string f) { try { Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + f + "\"") { UseShellExecute = false }); } catch { } }
        void OpenDir(string d) { try { Directory.CreateDirectory(d); Kit.Open(d); } catch (Exception ex) { Dialogs.Error(this, "폴더를 열지 못했습니다: " + ex.Message); } }

        /// <summary>목록 페이지 틀</summary>
        Panel Frame(FlowLayoutPanel head, TList list, FlowLayoutPanel tools, Label status, Action<int> fit)
        {
            var t = T.Cur;
            var p = new Panel { BackColor = t.Window, Padding = new Padding(T.Dpi(28), T.Dpi(18), T.Dpi(20), T.Dpi(8)) };
            tools.Margin = new Padding(0, T.Dpi(8), 0, T.Dpi(8)); head.Controls.Add(tools);
            var frame = new Panel { Dock = DockStyle.Fill, BackColor = t.Border, Padding = new Padding(1) };
            list.Dock = DockStyle.Fill; frame.Controls.Add(list);
            p.Controls.Add(frame); p.Controls.Add(status); p.Controls.Add(head);
            Action re = () => { int w = Math.Max(T.Dpi(500), p.ClientSize.Width - p.Padding.Horizontal); foreach (Control c in head.Controls) if (c is FlowLayoutPanel fl) fl.MaximumSize = new Size(w, 0); fit(w); };
            p.Resize += (s, e) => re(); p.Tag = re;
            _refresh(); _seen = Jobs.Version;
            return p;
        }
        static FlowLayoutPanel Head() => new FlowLayoutPanel { Dock = DockStyle.Top, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, BackColor = T.Cur.Window };
        static FlowLayoutPanel Line(params Control[] cs)
        {
            var f = new FlowLayoutPanel { AutoSize = true, WrapContents = true, BackColor = T.Cur.Window, Margin = new Padding(0, 0, 0, 0) };
            foreach (var c in cs) { if (!(c is Label)) c.Margin = new Padding(0, T.Dpi(3), T.Dpi(6), T.Dpi(3)); f.Controls.Add(c); }
            return f;
        }
    }
}
