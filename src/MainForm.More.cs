// 도구 · 실험실 · 설정에 더하는 카드
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using NowKit;
using NowKit.UI;

namespace DNCNow
{
    partial class MainForm
    {
        // ── 도구 ──
        void BuildTools(FlowLayoutPanel f)
        {
            var t = T.Cur;
            Header(f, "도구", "DNCNow 는 이름난 오픈소스 도구로 받고 바꿉니다. 공식 GitHub 배포처에서만 받고, SHA-256 값이 맞을 때만 설치합니다.");
            foreach (var x in Tools.All)
            {
                var c = new TCard(Tools.Name(x), Tools.What(x));
                string ver = Tools.Version(x), nu = Tools.NewVersion(x), path = Tools.Path_(x);
                bool mine = Tools.Managed(x);
                Full(c, L.Color_(mine ? I18n.F("설치됨: {0}", ver ?? "?") + (nu != null ? " → " + I18n.F("새 버전 {0}", nu) : "") : path != null ? I18n.F("PC 에 있는 것을 쓰는 중 ({0})", Path.GetFileName(path)) : "아직 없음", mine || path != null ? t.Good : t.Warn, true));
                if (path != null) { var pb = ReadOnlyPath(path, 620); Full(c, pb); }
                var get = new TButton(mine ? (nu != null ? "업데이트" : "다시 받기") : I18n.F("받기 ({0} MB)", Tools.SizeMb(x)), !Tools.Have(x) || nu != null ? BtnKind.Primary : BtnKind.Normal, "\uE896") { Name = "get-" + x };
                get.Click += (s, e) => { InstallTools(new[] { x }); RefreshPage(); };
                var home = new TButton("배포처", BtnKind.Normal, "\uE774"); home.Click += (s, e) => Kit.Open(Tools.Home(x));
                var row = new List<Control> { get, home };
                if (mine) { var del = new TButton("지우기", BtnKind.Normal, "\uE74D"); del.Click += (s, e) => { if (Jobs.RunningCount > 0) { Dialogs.Info(this, "받기나 변환이 끝난 뒤에 도구를 바꿀 수 있습니다."); return; } if (Dialogs.Confirm(this, I18n.F("{0} 을(를) 지울까요? 필요하면 다시 받을 수 있습니다.", Tools.Name(x)), "지우기")) { Tools.Remove(x); ToolBanner(); } }; row.Add(del); }
                row.Add(new Label { Text = I18n.T("라이선스") + ": " + Tools.Licence(x), AutoSize = true, ForeColor = t.SubText, BackColor = Color.Transparent });
                Full(c, L.Row(row.ToArray()));
                f.Controls.Add(c);
            }
            var u = new TCard("새 버전", "사이트는 자주 바뀝니다. 갑자기 받아지지 않으면 yt-dlp 부터 업데이트하세요.");
            Full(u, Check("하루에 한 번 새 버전 확인 (받기 전에 물어봄)", "tool.autocheck", true));
            var chk = new TButton("지금 확인", BtnKind.Normal, "\uE895");
            chk.Click += (s, e) =>
            {
                bool any = false;
                if (!Tools.All.Any(Tools.Managed)) { Dialogs.Info(this, "DNCNow 가 받은 도구가 아직 없습니다."); return; }
                if (!Dialogs.Progress(this, "새 버전 확인", async (p, ct) => { p(-1, "확인 중…"); any = await Tools.Check(ct); })) return;
                RefreshPage(); if (any) ToolBanner(); else Dialogs.Info(this, "모두 최신 버전입니다.");
            };
            Full(u, L.Row(chk)); f.Controls.Add(u);

            var n = new TCard("오픈소스 고지");
            Full(n, Sub("도구마다 자기 라이선스가 있습니다. DNCNow 는 도구를 고치지 않고 따로 실행만 합니다."));
            var nb = new TButton("고지 보기", BtnKind.Normal, "\uE8A5"); nb.Click += (s, e) => ShowNotices();
            Full(n, L.Row(nb)); f.Controls.Add(n);
        }
        public static string Notices() { using (var r = new StreamReader(typeof(MainForm).Assembly.GetManifestResourceStream("notices.txt"), Encoding.UTF8)) return r.ReadToEnd(); }
        void ShowNotices() => Dialogs.Custom(this, "오픈소스 고지", "DNCNow 가 함께 쓰는 도구와 라이선스입니다.", new[] { "닫기" }, b =>
        {
            var x = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.FixedSingle, BackColor = T.Cur.Input, ForeColor = T.Cur.InputText, Font = T.Cur.Font, Width = T.Dpi(640), Height = T.Dpi(420), Text = Notices().Replace("\r", "").Replace("\n", "\r\n") };
            b.Body.Controls.Add(x); b.Shown += (s, e) => x.Select(0, 0);
        }, 700);

        // ── 실험실 ──
        void BuildLabs(FlowLayoutPanel f)
        {
            var t = T.Cur;
            Header(f, "실험실", "아직 다듬는 중인 기능입니다. 모두 기본으로 꺼져 있고, 꺼 두면 DNCNow 동작에 아무 영향이 없습니다.");
            foreach (var (key, name, desc, risk) in Labs.All)
            {
                var c = new TCard(null);
                var on = new TCheck(name) { Checked = Labs.On(key), Font = t.Bold };
                on.CheckedChanged += (s, e) =>
                {
                    Labs.Set(key, on.Checked);
                    if (key == "clip") { if (on.Checked) AddClipboardFormatListener(Handle); else RemoveClipboardFormatListener(Handle); }
                    if (key == "cookies" || key == "skipdone") BeginInvoke(new Action(RefreshPage));
                };
                Full(c, on);
                Full(c, L.Text(desc, false, 900));
                var r = L.Text(risk, true, 900); r.ForeColor = t.Warn; Full(c, r);
                if (key == "cookies" && Labs.On(key))
                {
                    var p = ReadOnlyPath(Kit.Get("dl.cookies"), 420);
                    var ch = new TButton("파일 고르기…"); ch.Click += (s, e) => { using (var d = new OpenFileDialog { Filter = "cookies.txt|*.txt", Title = I18n.T("쿠키 파일을 고르세요") }) if (d.ShowDialog(this) == DialogResult.OK) { Kit.Set("dl.cookies", d.FileName); p.Text = d.FileName; } };
                    var no = new TButton("비우기"); no.Click += (s, e) => { Kit.Set("dl.cookies", null); p.Text = ""; };
                    Full(c, L.Row(p, ch, no));
                }
                if (key == "skipdone" && Labs.On(key))
                {
                    var cl = new TButton("기억 지우기"); var lb = new Label { Text = I18n.F("{0}개 기억함", Archive.Load().Count), AutoSize = true, ForeColor = t.SubText, BackColor = Color.Transparent };
                    cl.Click += (s, e) => { Archive.Clear(); lb.Text = I18n.F("{0}개 기억함", 0); };
                    Full(c, L.Row(cl, lb));
                }
                f.Controls.Add(c);
            }
        }

        // ── 설정 ──
        void BuildMore(FlowLayoutPanel f)
        {
            var c = new TCard("받기");
            Row(c, "동시에 받기", Combo(160, new[] { 1, 2, 3, 4, 5 }, n => I18n.F("{0}개", n), "dl.parallel", 2, Jobs.Pump));
            Row(c, "한 파일을 나눠 받기", Combo(160, new[] { 1, 2, 4, 8, 16 }, n => n == 1 ? "나누지 않음" : I18n.F("{0}조각", n), "dl.fragments", 4));
            Row(c, "속도 제한", Combo(160, new[] { 0, 1, 2, 5, 10, 20, 50 }, n => n == 0 ? "없음" : n + " MB/s", "dl.limit", 0));
            f.Controls.Add(c);
            var v = new TCard("변환");
            Row(v, "동시에 변환", Combo(160, new[] { 1, 2, 3, 4 }, n => I18n.F("{0}개", n), "cv.parallel", 1, Jobs.Pump));
            Full(v, Check("CPU 로 영상을 인코딩할 때 다른 프로그램에 양보하기 (낮은 우선순위)", "cv.low", true));
            f.Controls.Add(v);
            var o = new TCard("알림 · 기록");
            Full(o, Check("다 끝나면 작업 표시줄에서 깜빡이기", "notify", true));
            var cl = new TButton("받기 · 변환 기록 모두 지우기", BtnKind.Normal, "\uE74D");
            cl.Click += (s, e) => { foreach (bool b in new[] { false, true }) Jobs.Remove(Jobs.List(b).Where(j => !j.Active)); Dialogs.Info(this, "기록을 지웠습니다. 받은 파일은 그대로 있습니다."); };
            Full(o, L.Row(cl));
            Full(o, Rights());
            f.Controls.Add(o);
        }

        // ── (개발 · 검수용) 화면 찍기 ──
        public static void Demo()
        {
            Jobs.Frozen = true;
            Jobs.Add(new[]
            {
                new Job { Source = "https://example.com/1", Title = "예시 영상 · Sample clip 1", Site = "Youtube", Detail = "MP4 1080p H.264", State = JobState.Done, Outputs = { @"D:\Media\Sample clip 1.mp4" } },
                new Job { Source = "https://example.com/2", Title = "예시 영상 · Sample clip 2", Site = "Vimeo", State = JobState.Failed, Error = "비공개 영상입니다." },
                new Job { Source = "https://example.com/3", Title = "예시 음원 · Sample song", Site = "Soundcloud", Detail = "MP3 320k", State = JobState.Waiting },
                new Job { Source = "https://example.com/4", Title = "예시 영상 · Sample clip 3", Site = "Youtube", Detail = "MP4 2160p AV1", State = JobState.Running, Stage = "받는 중", Frac = 0.62, Speed = 11.4 * 1048576, Eta = 48 },
                new Job { Convert = true, Source = @"D:\Media\concert.flac", Title = "concert.flac", Detail = "OGG (Vorbis)", State = JobState.Done, Outputs = { @"D:\Media\concert.ogg" } },
                new Job { Convert = true, Source = @"D:\Media\travel.mov", Title = "travel.mov", Detail = "H.264 · GPU", State = JobState.Running, Stage = "변환 중", Frac = 0.37, Speed = -6.2, Eta = 73 },
                new Job { Convert = true, Source = @"D:\Media\talk.wav", Title = "talk.wav", Detail = "PCM_S16LE 48kHz · 3:21", State = JobState.Ready },
            });
        }
        public override IEnumerable<KeyValuePair<string, Action>> DevDialogs(string page)
        {
            foreach (var x in base.DevDialogs(page)) yield return x;
            if (page == "download") { yield return new KeyValuePair<string, Action>("more", DownloadMore); yield return new KeyValuePair<string, Action>("firstrun", FirstRun);
                yield return new KeyValuePair<string, Action>("choose", () => Choose(new Job { Source = "https://example.com/list", ChoiceTitle = "Sample playlist", Choices = Enumerable.Range(1, 12).Select(i => new Entry { Index = i, Title = "Sample track " + i, Duration = 150 + i * 7, Url = "https://example.com/" + i, Key = "x " + i }).ToList() })); }
            if (page == "convert") yield return new KeyValuePair<string, Action>("more", ConvertMore);
            if (page == "tools") yield return new KeyValuePair<string, Action>("notices", ShowNotices);
        }
    }
}
