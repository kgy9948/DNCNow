// 변환 페이지: 파일 추가 → 형식 고르기 → 변환 시작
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
        static readonly HashSet<string> MediaExt = new HashSet<string>(("mp4 m4v mkv webm mov avi wmv flv ts mts m2ts mpg mpeg vob 3gp 3g2 ogv asf rm rmvb divx f4v mxf y4m gif " +
            "mp3 m4a aac wav wave ogg oga opus flac wma aif aiff aifc alac ape wv tta ac3 eac3 dts mka amr au caf mp2 mpc dsf dff m4b spx tak").Split(' ').Select(x => "." + x), StringComparer.OrdinalIgnoreCase);
        static readonly int[] CvHeights = { 0, 2160, 1440, 1080, 720, 480, 360 };
        static readonly int[] CvFps = { 0, 60, 30, 24, 15 };
        static readonly int[] CvRates = { 0, 48000, 44100, 32000, 22050, 96000 };
        static readonly string[] Codecs = { "auto", "h264", "hevc", "av1" };
        static readonly string[] Encs = { "auto", "cpu" };

        Control BuildConvert()
        {
            var list = JobList(true, out var tools, out var status);
            var head = Head();
            Header(head, "변환", "가진 파일이나 받은 파일을 다른 형식으로 바꿉니다. 원본은 그대로 두고 새 파일을 만듭니다.");

            var add = new TButton("파일 추가…", BtnKind.Normal, "\uE8E5"); add.Click += (s, e) =>
            {
                using (var d = new OpenFileDialog { Multiselect = true, Title = I18n.T("변환할 파일을 고르세요"), Filter = I18n.T("영상 · 음원") + "|" + string.Join(";", MediaExt.Select(x => "*" + x)) + "|" + I18n.T("모든 파일") + "|*.*" })
                    if (d.ShowDialog(this) == DialogResult.OK) AddFiles(d.FileNames);
            };
            var dir = new TButton("폴더 추가…", BtnKind.Normal, "\uE8F4"); dir.Click += (s, e) => { var d = PickFolder(this, Opt.DlDir); if (d != null) AddFiles(new[] { d }); };
            var go = new TButton("변환 시작", BtnKind.Primary, "\uE768");
            go.Click += (s, e) => StartConvert(list.SelectedRows.Select(r => (Job)r.Tag).ToList());
            head.Controls.Add(Line(add, dir, go));

            bool video = Kit.GetBool("cv.video", false);
            Action redraw = () => BeginInvoke(new Action(RefreshPage));
            var seg = new TSegment("음원으로", "영상으로") { SelectedIndex = video ? 1 : 0 };
            seg.SelectedIndexChanged += (s, e) => { Kit.Set("cv.video", seg.SelectedIndex == 1); redraw(); };
            var o = new List<Control> { seg };
            if (!video)
            {
                string f = Kit.Get("cv.afmt", "mp3");
                o.Add(Combo(170, Fmt.CvAudio.Select(x => x.id).ToList(), k => Fmt.CvAudio.First(x => x.id == k).name, "cv.afmt", "mp3", redraw));
                if (!Fmt.Lossless(f)) o.Add(Combo(140, Fmt.Rates.Select(x => x.k).ToList(), k => Fmt.Rates.First(x => x.k == k).name, "cv.kbps", 0));
            }
            else
            {
                string f = Kit.Get("cv.vfmt", "mp4");
                o.Add(Combo(190, Fmt.CvVideo.Select(x => x.id).ToList(), k => Fmt.CvVideo.First(x => x.id == k).name, "cv.vfmt", "mp4", redraw));
                o.Add(Combo(140, CvHeights, h => h == 0 ? (f == "gif" ? "480p" : "원본 크기") : Fmt.HeightName(h), "cv.height", 0));
                if (f != "gif") o.Add(Combo(150, new[] { 0, 1, 2 }, q => q == 0 ? "화질 높게" : q == 1 ? "화질 보통" : "크기 작게", "cv.quality", 1));
            }
            var more = new TButton(MoreText, BtnKind.Normal, "\uE713"); more.Click += (s, e) => { ConvertMore(); more.Text = MoreText; };
            o.Add(more);
            head.Controls.Add(Line(o.ToArray()));

            Func<string> where = () => Opt.CvDir.Length == 0 ? I18n.T("원본 파일 옆") : Opt.CvDir;
            var path = ReadOnlyPath(where(), 400);
            var ch = new TButton("바꾸기…", BtnKind.Normal, "\uE8B7") { Name = "dir" }; ch.Click += (s, e) => { var d = PickFolder(this, Opt.CvDir.Length > 0 ? Opt.CvDir : Opt.DlDir); if (d != null) { Opt.CvDir = d; path.Text = where(); } };
            var beside = new TButton("원본 옆에", BtnKind.Normal); beside.Click += (s, e) => { Opt.CvDir = ""; path.Text = where(); };
            head.Controls.Add(Line(Lbl("저장 위치"), path, ch, beside));

            return Frame(head, list, tools, status, w => path.Width = Math.Max(T.Dpi(200), Math.Min(T.Dpi(560), w - ch.Width - beside.Width - T.Dpi(110))));
        }
        static string MoreText => Kit.Get("cv.start").Length > 0 || Kit.Get("cv.end").Length > 0 ? "자세히… (구간 켜짐)" : "자세히…";

        void AddFiles(string[] paths)
        {
            var files = new List<string>();
            foreach (var p in paths)
            {
                if (File.Exists(p)) files.Add(Path.GetFullPath(p));
                else if (Directory.Exists(p)) try { files.AddRange(Directory.EnumerateFiles(p, "*", SearchOption.AllDirectories).Where(f => MediaExt.Contains(Path.GetExtension(f)) && f.IndexOf("\\.dncnow-", StringComparison.OrdinalIgnoreCase) < 0).OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase).Take(5000)); } catch (Exception ex) { Dialogs.Error(this, "폴더를 읽지 못했습니다: " + ex.Message); }
            }
            var have = new HashSet<string>(Jobs.List(true).Where(j => j.State == JobState.Ready).Select(j => j.Source), StringComparer.OrdinalIgnoreCase);
            var js = files.Where(f => have.Add(f)).Select(f => new Job { Convert = true, Source = f, Title = Path.GetFileName(f), State = JobState.Ready }).ToList();
            if (js.Count == 0) { if (files.Count == 0) Dialogs.Info(this, "영상이나 음원 파일이 없습니다."); return; }
            Jobs.Add(js);
            // 정보(크기 · 코덱 · 길이)를 뒤에서 채움
            if (Tools.Have(Tool.Ffmpeg)) Task.Run(() => { foreach (var j in js.Take(500)) { if (j.State != JobState.Ready) continue; try { j.Detail = Media.Probe(j.Source, CancellationToken.None).Describe(); } catch (UserError ex) { j.Detail = ex.Message; } catch { } j.Touch(); } });
        }

        void StartConvert(List<Job> sel)
        {
            var js = Jobs.List(true).Where(j => j.State == JobState.Ready).ToList();
            if (sel.Any(j => j.State == JobState.Ready)) js = js.Where(sel.Contains).ToList();
            if (js.Count == 0) { Dialogs.Info(this, "먼저 변환할 파일을 추가하세요."); return; }
            if (!Ready(Tool.Ffmpeg)) return;
            Opt o;
            try { o = Opt.Convert(); CvTimes(o); } catch (UserError ex) { Dialogs.Info(this, ex.Message); return; }
            foreach (var j in js) j.Opt = o.Copy();
            foreach (var j in js) Jobs.Retry(j);
        }
        static void CvTimes(Opt o)
        {
            double? s = Fmt.Time(Kit.Get("cv.start")), e = Fmt.Time(Kit.Get("cv.end"));
            if (s != null && e != null && e <= s) throw new UserError("끝 시간은 시작 시간보다 뒤여야 합니다.");
            if (s != null) o.Set("start", s); if (e != null) o.Set("end", e);
        }

        void ConvertMore()
        {
            bool video = Kit.GetBool("cv.video", false); string f = Kit.Get("cv.vfmt", "mp4");
            Dialogs.Custom(this, "변환 자세히", "여기서 바꾼 것은 다음에 시작하는 변환부터 적용됩니다.", new[] { "닫기" }, b =>
            {
                Action<Control> add = c => b.Body.Controls.Add(c);
                Action<string> h = s => add(new Label { Text = s, AutoSize = true, Font = T.Cur.Bold, ForeColor = T.Cur.Text, BackColor = Color.Transparent, Margin = new Padding(0, T.Dpi(8), 0, T.Dpi(2)) });
                add(Check("바꿀 필요가 없으면 다시 압축하지 않고 그대로 옮기기 (빠르고 화질 그대로)", "cv.copy", true));
                if (video && f != "gif")
                {
                    h("영상");
                    if (f == "mp4" || f == "mkv" || f == "mov") add(L.Row(Lbl("영상 코덱"), Combo(220, Codecs, c => c == "auto" ? "자동 (H.264)" : c == "h264" ? "H.264" : c == "hevc" ? "HEVC (H.265)" : "AV1", "cv.codec", "auto")));
                    add(L.Row(Lbl("인코딩"), Combo(280, Encs, c => c == "auto" ? "GPU 를 쓰고, 안 되면 CPU" : "CPU 만 (느리지만 크기가 작음)", "cv.enc", "auto")));
                }
                if (video) add(L.Row(Lbl("초당 장면 수"), Combo(150, CvFps, c => c == 0 ? (f == "gif" ? "15" : "원본대로") : c.ToString(), "cv.fps", 0)));
                if (!video || f != "gif")
                {
                    h("소리");
                    if (video) add(L.Row(Lbl("음질"), Combo(150, Fmt.Rates.Select(x => x.k).ToList(), k => k == 0 ? "자동" : Fmt.Rates.First(x => x.k == k).name, "cv.kbps", 0)));
                    add(L.Row(Lbl("샘플 레이트"), Combo(150, CvRates, c => c == 0 ? "원본대로" : (c / 1000.0).ToString("0.###") + " kHz", "cv.rate", 0)));
                    add(L.Row(Lbl("채널"), Combo(150, new[] { 0, 2, 1 }, c => c == 0 ? "원본대로" : c == 2 ? "스테레오" : "모노", "cv.ch", 0)));
                }
                h("일부만 변환");
                var st = new TInput(90); var en = new TInput(90); st.Text = Kit.Get("cv.start"); en.Text = Kit.Get("cv.end");
                st.Box.TextChanged += (s, e) => Kit.Set("cv.start", st.Text.Trim()); en.Box.TextChanged += (s, e) => Kit.Set("cv.end", en.Text.Trim());
                add(L.Row(Lbl("시작"), st, Lbl("끝"), en, Lbl("예: 1:30 (비우면 처음 · 끝까지)")));
                if (Labs.On("target") && video && (f == "mp4" || f == "mkv" || f == "mov"))
                {
                    h("목표 크기");
                    var mb = new TNumber(0, 100000, 100) { Value = (decimal)Kit.GetNum("cv.targetmb", 0) };
                    mb.ValueChanged += (s, e) => Kit.Set("cv.targetmb", (int)mb.Value);
                    add(L.Row(mb, Lbl("MB (0 = 쓰지 않음)")));
                }
                if (Labs.On("loud")) add(new Label { Text = "실험실의 '소리 크기 고르게 맞추기' 가 켜져 있습니다.", AutoSize = true, ForeColor = T.Cur.SubText, BackColor = Color.Transparent, Margin = new Padding(0, T.Dpi(8), 0, 0) });
                b.CanClose = r => { try { CvTimes(new Opt()); return true; } catch (UserError ex) { Dialogs.Info(b, ex.Message); return false; } };
            }, 600);
        }
    }
}
