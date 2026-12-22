// 받기 페이지: 링크 칸 · 형식 · 저장 위치 · 대기열, 재생목록 고르기, 정보 · 형식 직접 고르기
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using NowKit;
using NowKit.UI;

namespace DNCNow
{
    partial class MainForm
    {
        Control BuildDownload()
        {
            var t = T.Cur;
            var list = JobList(false, out var tools, out var status);
            var head = Head();
            Header(head, "받기", "유튜브를 비롯해 yt-dlp 가 지원하는 1,000곳이 넘는 사이트의 링크를 받습니다. 받아도 되는 콘텐츠만 받으세요.");

            var url = new TInput(500) { Height = T.Fh(54), Name = "url" };
            url.Box.Multiline = true; url.Box.AcceptsReturn = false; url.Box.Height = T.Fh(40); url.Box.MaxLength = 200000; url.Box.Text = _urlText;
            url.Box.TextChanged += (s, e) => _urlText = url.Box.Text;
            var paste = new TButton("붙여넣기", BtnKind.Normal, "\uE77F") { Height = T.Fh(54) };
            var go = new TButton("받기", BtnKind.Primary, "\uE896") { Height = T.Fh(54) };
            Action start = () =>
            {
                var u = Fetch.Urls(url.Box.Text);
                if (u.Count == 0) { Dialogs.Info(this, url.Box.Text.Trim().Length == 0 ? "먼저 링크를 붙여 넣으세요." : "올바른 링크가 아닙니다. https:// 로 시작하는 주소를 붙여 넣으세요."); return; }
                if (AddUrls(u)) url.Box.Text = "";
            };
            url.Box.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter && !e.Shift) { e.SuppressKeyPress = true; start(); } };
            go.Click += (s, e) => start();
            paste.Click += (s, e) => { try { if (Clipboard.ContainsText()) { var x = Clipboard.GetText(); url.Box.Text = (url.Box.Text.Trim().Length > 0 ? url.Box.Text.TrimEnd() + "\r\n" : "") + x.Trim(); url.Box.SelectionStart = url.Box.TextLength; url.Box.Focus(); } } catch { } };
            head.Controls.Add(Line(url, paste, go));

            bool audio = Kit.GetBool("dl.audio", false);
            var seg = new TSegment("영상", "음원") { SelectedIndex = audio ? 1 : 0 };
            seg.SelectedIndexChanged += (s, e) => { Kit.Set("dl.audio", seg.SelectedIndex == 1); BeginInvoke(new Action(RefreshPage)); };
            var opts = new List<Control> { seg };
            if (audio)
            {
                opts.Add(Combo(140, Fmt.DlAudio.Select(x => x.id).ToList(), k => Fmt.DlAudio.First(x => x.id == k).name, "dl.afmt", "mp3", () => BeginInvoke(new Action(RefreshPage))));
                string f = Kit.Get("dl.afmt", "mp3");
                if (!Fmt.Lossless(f) && f != "orig") opts.Add(Combo(120, Fmt.Rates.Select(x => x.k).ToList(), k => Fmt.Rates.First(x => x.k == k).name, "dl.kbps", 0));
            }
            else
            {
                opts.Add(Combo(120, Fmt.Heights, Fmt.HeightName, "dl.height", 0));
                opts.Add(Combo(140, Fmt.DlVideo.Select(x => x.id).ToList(), k => Fmt.DlVideo.First(x => x.id == k).name, "dl.vfmt", "mp4"));
            }
            var more = new TButton(SectionOn ? "자세히… (구간 켜짐)" : "자세히…", BtnKind.Normal, "\uE713"); more.Click += (s, e) => { DownloadMore(); more.Text = SectionOn ? "자세히… (구간 켜짐)" : "자세히…"; };
            var info = new TButton("정보 · 형식 고르기", BtnKind.Normal, "\uE946");
            info.Click += (s, e) => { var u = Fetch.Urls(url.Box.Text); if (u.Count != 1) { Dialogs.Info(this, "링크 하나를 넣고 누르세요."); return; } if (ShowInfo(u[0])) url.Box.Text = ""; };
            opts.Add(more); opts.Add(info);
            opts.Add(Check("재생목록 전체", "dl.playlist", false));
            head.Controls.Add(Line(opts.ToArray()));

            var path = ReadOnlyPath(Opt.DlDir, 400);
            var ch = new TButton("바꾸기…", BtnKind.Normal, "\uE8B7") { Name = "dir" }; ch.Click += (s, e) => { var d = PickFolder(this, Opt.DlDir); if (d != null) { Opt.DlDir = d; path.Text = d; } };
            var op = new TButton("폴더 열기", BtnKind.Normal, "\uE838"); op.Click += (s, e) => OpenDir(Opt.DlDir);
            head.Controls.Add(Line(Lbl("저장 위치"), path, ch, op));

            return Frame(head, list, tools, status, w =>
            {
                url.Width = Math.Max(T.Dpi(200), w - paste.Width - go.Width - T.Dpi(24));
                path.Width = Math.Max(T.Dpi(200), Math.Min(T.Dpi(560), w - ch.Width - op.Width - T.Dpi(110)));
            });
        }

        bool AddUrls(List<string> urls, Action<Opt> tweak = null, Info info = null)
        {
            try { SectionTimes(new Opt()); } catch (UserError ex) { Dialogs.Info(this, ex.Message); return false; }
            if (!Ready(Tool.YtDlp, Tool.Ffmpeg)) return false;
            if (!Tools.Have(Tool.Deno) && urls.Any(u => Fetch.Host(u).EndsWith("youtube.com") || Fetch.Host(u) == "youtu.be")) Ready(Tool.Deno);   // 없어도 받을 수는 있음 (화질이 빠질 수 있음)
            Jobs.Add(urls.Select(u => { var o = Opt.Download(); SectionTimes(o); tweak?.Invoke(o); return new Job { Source = u, Opt = o, Info = info, Title = info?.Title ?? "", Site = info?.Site ?? Fetch.Host(u) }; }).ToList());
            return true;
        }

        // ── 자세히 ──
        void DownloadMore()
        {
            TInput langs = null, st = null, en = null;
            Dialogs.Custom(this, "받기 자세히", "여기서 바꾼 것은 다음에 넣는 링크부터 적용됩니다.", new[] { "닫기" }, b =>
            {
                Action<Control> add = c => b.Body.Controls.Add(c);
                Action<string> h = s => add(new Label { Text = s, AutoSize = true, Font = T.Cur.Bold, ForeColor = T.Cur.Text, BackColor = Color.Transparent, Margin = new Padding(0, T.Dpi(8), 0, T.Dpi(2)) });
                h("파일");
                add(L.Row(Lbl("파일 이름"), Combo(240, Fmt.Names.Select(x => x.id).ToList(), k => Fmt.Names.First(x => x.id == k).name, "dl.name", "title")));
                add(Check("제목 · 올린 사람 · 챕터 정보를 파일에 넣기", "dl.tags", true));
                add(Check("표지 그림을 파일에 넣기 (MP4 · MKV · MP3 · M4A · OGG · Opus · FLAC)", "dl.cover", true));
                add(Check("표지 그림을 따로 저장 (JPG)", "dl.thumbfile", false));
                add(Check("재생목록은 제목으로 폴더를 만들어 담기", "dl.plfolder", true));
                h("영상");
                add(Check("H.264 를 먼저 고르기 (오래된 기기용, 유튜브는 1080p 까지)", "dl.h264", false));
                add(Check("자막 받기", "dl.subs", false));
                langs = new TInput(160); langs.Text = Kit.Get("dl.sublangs", "ko,en"); langs.Box.TextChanged += (s, e) => Kit.Set("dl.sublangs", langs.Text.Trim());
                add(L.Row(Lbl("자막 언어 (쉼표로 나눔)"), langs));
                add(Check("자동으로 만든 자막도", "dl.autosubs", false));
                add(Check("자막을 영상 안에 넣기 (끄면 SRT 파일로)", "dl.subembed", true));
                if (Labs.On("section"))
                {
                    h("일부 구간만 받기");
                    st = new TInput(90); en = new TInput(90); st.Text = Kit.Get("dl.start"); en.Text = Kit.Get("dl.end");
                    st.Box.TextChanged += (s, e) => Kit.Set("dl.start", st.Text.Trim()); en.Box.TextChanged += (s, e) => Kit.Set("dl.end", en.Text.Trim());
                    add(L.Row(Lbl("시작"), st, Lbl("끝"), en, Lbl("예: 1:30 (비우면 처음 · 끝까지)")));
                }
                b.CanClose = r => { try { SectionTimes(new Opt()); return true; } catch (UserError ex) { Dialogs.Info(b, ex.Message); return false; } };
            }, 560);
        }
        static bool SectionOn => Labs.On("section") && (Kit.Get("dl.start").Length > 0 || Kit.Get("dl.end").Length > 0);
        static void SectionTimes(Opt o)
        {
            if (!Labs.On("section")) return;
            double? s = Fmt.Time(Kit.Get("dl.start")), e = Fmt.Time(Kit.Get("dl.end"));
            if (s != null && e != null && e <= s) throw new UserError("끝 시간은 시작 시간보다 뒤여야 합니다.");
            if (s != null) o.Set("start", s); if (e != null) o.Set("end", e);
        }

        // ── 재생목록 고르기 ──
        bool _choosing;
        void AskChoices()
        {
            if (_choosing || !Visible || Form.ActiveForm != this || Page != "download") return;
            var j = Jobs.List(false).FirstOrDefault(x => x.Choices != null && !x.Opt.B("asked"));
            if (j != null) Choose(j);
        }
        void Choose(Job j)
        {
            if (_choosing) return; _choosing = true;
            try
            {
                j.Opt.Set("asked", true);
                var es = j.Choices; TList l = null;
                int r = Dialogs.Custom(this, "재생목록에서 고르기", "받지 않을 것은 체크를 끄세요.", new[] { "고른 것 받기", "취소" }, b =>
                {
                    l = new TList { Checkable = true, Sortable = false, Width = T.Dpi(640), Height = T.Dpi(380) };
                    l.Col("번호", 60).Col("길이", 80, 1).Col("제목", 440); l.SetRowHeight(28);
                    l.SetRows(es.Select(e => new TRow(e, e.Index.ToString(), Fmt.Clock(e.Duration), e.Title) { Checked = true }));
                    var all = new TButton("모두 고르기"); all.Click += (s, e) => l.CheckAll(true);
                    var none = new TButton("모두 빼기"); none.Click += (s, e) => l.CheckAll(false);
                    b.Body.Controls.Add(L.Row(all, none, Lbl(I18n.F("{0}개", es.Count))));
                    l.Margin = new Padding(0, T.Dpi(8), 0, 0); b.Body.Controls.Add(l);
                }, 700);
                if (r != 0) return;
                var pick = l.CheckedRows.Select(x => (Entry)x.Tag).ToList();
                if (pick.Count == 0) return;
                Jobs.Expand(j, j.ChoiceTitle ?? "", pick);
                Jobs.Remove(new[] { j });
            }
            finally { _choosing = false; }
        }

        // ── 정보 · 형식 직접 고르기 ──
        bool ShowInfo(string url)
        {
            if (!Ready(Tool.YtDlp, Tool.Ffmpeg)) return false;
            Info inf = null; string work = Path.Combine(Path.GetDirectoryName(Tools.Root), "work-" + Guid.NewGuid().ToString("N").Substring(0, 6));
            Directory.CreateDirectory(work);
            bool ok;
            try { ok = Dialogs.Progress(this, "정보 읽기", (p, ct) => Task.Run(() => { p(-1, "정보 읽는 중…"); inf = Fetch.Read(url, false, work, ct); }, ct)); }
            finally { Files.Drop(work); }
            if (!ok || inf == null) return false;
            if (inf.IsPlaylist) { if (Dialogs.Confirm(this, I18n.F("재생목록입니다 ({0}개). 고르러 갈까요?", inf.Entries?.Count ?? 0), "고르기", "취소")) return AddUrls(new List<string> { url }, null, inf); return false; }
            TList l = null; string pick = null; bool onlyAudio = false;
            int r = Dialogs.Custom(this, "정보 · 형식 고르기", "아무것도 고르지 않으면 지금 설정대로 받습니다. 영상 하나와 소리 하나까지 고를 수 있습니다.", new[] { "받기", "닫기" }, b =>
            {
                var t = T.Cur;
                var title = ReadOnlyPath(inf.Title, 700); title.Box.Font = t.Bold; b.Body.Controls.Add(title);
                b.Body.Controls.Add(new Label { Text = string.Join(" · ", new[] { inf.Site, Fmt.Clock(inf.Duration) }.Where(x => x.Length > 0)), AutoSize = true, ForeColor = t.SubText, BackColor = Color.Transparent, Margin = new Padding(0, T.Dpi(4), 0, T.Dpi(4)) });
                l = new TList { Checkable = true, Sortable = false, Width = T.Dpi(700), Height = T.Dpi(330) };
                l.Col("종류", 105).Col("화질", 100).Col("코덱", 120).Col("비트레이트", 80, 1).Col("크기", 80, 1).Col("비고", 150); l.SetRowHeight(28);
                l.SetRows(inf.Formats.Where(f => MiniJson.Str(f, "ext") != "mhtml").Reverse().Select(f =>
                {
                    string vc = MiniJson.Str(f, "vcodec") ?? "", ac = MiniJson.Str(f, "acodec") ?? ""; bool v = vc != "none", a = ac != "none";
                    double sz = MiniJson.Num(f, 0, "filesize"); bool ap = sz <= 0; if (ap) sz = MiniJson.Num(f, 0, "filesize_approx");
                    double br = MiniJson.Num(f, 0, "tbr"), h = MiniJson.Num(f, 0, "height"), fps = MiniJson.Num(f, 0, "fps");
                    return new TRow(f, I18n.T(v && a ? "영상+소리" : v ? "영상만" : "소리만"), v ? (h > 0 ? h + "p" + (fps > 30 ? " " + fps.ToString("0") + "fps" : "") : "") + ((MiniJson.Str(f, "dynamic_range") ?? "SDR") != "SDR" ? " HDR" : "") : (MiniJson.Num(f, 0, "asr") / 1000).ToString("0.#") + " kHz",
                        string.Join(" + ", new[] { v ? Fetch.Codec(vc) : "", a ? Fetch.Codec(ac) : "" }.Where(x => x.Length > 0)), br > 0 ? br.ToString("0") + "k" : "", sz > 0 ? (ap ? "~" : "") + Kit.Size(sz) : "", (MiniJson.Str(f, "ext") ?? "") + " · " + (MiniJson.Str(f, "format_note") ?? "") + " · " + (MiniJson.Str(f, "format_id") ?? ""));
                }));
                b.Body.Controls.Add(l);
                b.CanClose = x =>
                {
                    if (x != 0) return true;
                    var c = l.CheckedRows.Select(y => (Dictionary<string, object>)y.Tag).ToList(); pick = null;
                    if (c.Count == 0) return true;
                    Func<Dictionary<string, object>, string, bool> has = (f, k) => (MiniJson.Str(f, k) ?? "") != "none";
                    var vs = c.Where(f => has(f, "vcodec")).ToList(); var au = c.Where(f => !has(f, "vcodec")).ToList();
                    if (vs.Count > 1 || au.Count > 1 || vs.Count == 1 && au.Count == 1 && has(vs[0], "acodec")) { Dialogs.Info(b, "영상 하나와 소리 하나까지만 고를 수 있습니다."); return false; }
                    onlyAudio = vs.Count == 0;
                    pick = string.Join("+", vs.Concat(au).Select(f => MiniJson.Str(f, "format_id")));
                    if (vs.Count == 1 && au.Count == 0 && !has(vs[0], "acodec")) pick += "+ba/" + pick;
                    return true;
                };
            }, 760);
            if (r != 0) return false;
            return AddUrls(new List<string> { url }, o => { if (pick != null) o.Set("format", pick).Set("audio", onlyAudio); }, inf);
        }
    }
}
