using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using NowKit;
using NowKit.UI;

namespace DNCNow
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            Kit.Meta = new AppMeta
            {
                Name = "DropIn", OldNames = new[] { "DNCNow" }, Repo = "kgy9948/DropIn", Brand = Color.FromArgb(0xD1, 0x36, 0x4A), BrandDark = Color.FromArgb(0xDF, 0x74, 0x82),
                DescKo = "영상 · 음원 다운로드와 변환", DescEn = "Download and convert video and audio",
                UpdateKo = "DropIn 창이 닫혔다가 다시 열립니다. 받기나 변환이 끝난 뒤에 하세요. 받아 둔 도구(yt-dlp · FFmpeg · Deno)는 그대로 씁니다.",
                UpdateEn = "The DropIn window closes and reopens. Do this after downloads and conversions finish. The tools you already have (yt-dlp, FFmpeg, Deno) are kept.",
                NeedsAdmin = false, ExtraThemes = false, Cli = true,
            };
            if (Updater.HandleApplyUpdate(args)) return 0;
            if (args.Length >= 2 && args[0] == "--shot") { DevShot.Run(args, () => { if (Jobs.List(false).Count == 0) MainForm.Demo(); return new MainForm(); }); return 0; }
            if (args.Length > 0 && args[0] == "--unregister")
            {
                // 제거할 때: 앱이 받은 도구 · 캐시 (%LOCALAPPDATA%\NAMU.LABS\DNCNow) 만 지움. 받은 영상은 그대로
                if (!Kit.Portable) Files.Drop(Path.GetDirectoryName(Tools.Root));
                return 0;
            }
            if (args.Length > 0 && (!args[0].StartsWith("--") || args[0] == "--help")) return CliMain(args);
            if (!Kit.SingleInstance()) return 0;
            Jobs.Load();
            Kit.RunGui(() => new MainForm());
            Jobs.Shutdown();
            return 0;
        }

        // ═══════════ CLI ═══════════
        static int CliMain(string[] argv)
        {
            Cli.Begin(); I18n.Init(Kit.Get("lang", "auto"));
            var a = Cli.Parse(argv);
            if (a.Count == 0) { Help(); return 0; }
            string cmd = a[0].ToLowerInvariant(); a.RemoveAt(0);
            var cts = new CancellationTokenSource();
            Console.CancelKeyPress += (s, e) => { e.Cancel = true; cts.Cancel(); };
            try
            {
                switch (cmd)
                {
                    case "get": case "download": return Get(a, cts.Token);
                    case "convert": case "cv": return ConvertCmd(a, cts.Token);
                    case "info": return InfoCmd(a, cts.Token);
                    case "tools": return ToolsCmd(a, cts.Token);
                    case "formats":
                        Cli.Out(I18n.T("받기 · 영상") + ": " + string.Join(" ", Fmt.DlVideo.Select(x => x.id))); Cli.Out(I18n.T("받기 · 음원") + ": " + string.Join(" ", Fmt.DlAudio.Select(x => x.id)));
                        Cli.Out(I18n.T("변환 · 영상") + ": " + string.Join(" ", Fmt.CvVideo.Select(x => x.id))); Cli.Out(I18n.T("변환 · 음원") + ": " + string.Join(" ", Fmt.CvAudio.Select(x => x.id))); return 0;
                    case "notices": Console.WriteLine(MainForm.Notices()); return 0;
                    case "version": Cli.Out("DropIn " + Kit.Version); return 0;
                    case "help": case "--help": Help(); return 0;
                    default: Cli.Err(I18n.F("알 수 없는 명령: {0}", cmd)); Help(); return 2;
                }
            }
            catch (OperationCanceledException) { Cli.ProgressEnd(); Cli.Err("취소했습니다"); return 130; }
            catch (UserError ex) { Cli.ProgressEnd(); Cli.Err(ex.Message); if (!string.IsNullOrEmpty(ex.Detail)) Console.Error.WriteLine("  " + ex.Detail.Trim().Replace("\n", "\n  ")); return 1; }
            catch (Exception ex) { Cli.ProgressEnd(); Cli.Err(ex.GetBaseException().Message); return 1; }
        }
        static void Help()
        {
            Cli.Out("DropIn " + Kit.Version + " — " + (I18n.En ? Kit.Meta.DescEn : Kit.Meta.DescKo));
            foreach (var (u, d) in new[] {
                ("dropin get <링크>... [-f mp4|mkv|webm|orig] [--res 1080] [-o 폴더] [--playlist]", "영상 받기"),
                ("dropin get <링크>... -a mp3|m4a|ogg|opus|flac|wav [-b 320] [-o 폴더]", "음원 받기"),
                ("dropin convert <파일>... -f mp3|mp4|wav|ogg|… [-b 192] [--res 720] [--from 0:10] [--to 1:20] [-o 폴더]", "변환 (원본은 그대로)"),
                ("dropin info <링크> [--json]", "제목 · 길이 · 받을 수 있는 형식"),
                ("dropin tools [install|update]", "도구 상태 · 받기 · 업데이트"),
                ("dropin formats", "쓸 수 있는 형식") }) { Cli.Out("  " + I18n.T(u)); Cli.Out("      " + I18n.T(d)); }
            Cli.Out("내가 만들었거나, 받아도 된다고 허락받은 콘텐츠만 받으세요. 저작권 보호(DRM)가 걸린 것은 받지 않습니다.");
        }
        static Fetch.Report Rep(string name) => (f, sp, eta, st) => Cli.Progress(I18n.T(st) + (f >= 0 ? " " + (f * 100).ToString("0") + "%" : "") + (sp > 0 ? " " + Kit.Size(sp) + "/s" : "") + "  " + name);

        static int Get(List<string> a, CancellationToken ct)
        {
            var o = Opt.Download();
            string af = Cli.Opt(a, "-a"), vf = Cli.Opt(a, "-f"), q = Cli.Opt(a, "--res"), kb = Cli.Opt(a, "-b"), dir = Cli.Opt(a, "-o");
            bool pl = Cli.Flag(a, "--playlist");
            if (af != null) { if (!Fmt.DlAudio.Any(x => x.id == af)) throw new UserError(I18n.F("모르는 형식입니다: {0}", af)); o.Set("audio", true).Set("afmt", af); }
            else { o.Set("audio", false); if (vf != null) { if (!Fmt.DlVideo.Any(x => x.id == vf)) throw new UserError(I18n.F("모르는 형식입니다: {0}", vf)); o.Set("vfmt", vf); } }
            if (q != null) o.Set("height", int.Parse(q.TrimEnd('p'))); if (kb != null) o.Set("kbps", int.Parse(kb.TrimEnd('k')));
            o.Set("dir", dir != null ? Path.GetFullPath(dir) : Environment.CurrentDirectory);
            var urls = a.SelectMany(Fetch.Urls).ToList();
            if (urls.Count == 0) throw new UserError("올바른 링크가 아닙니다. https:// 로 시작하는 주소를 붙여 넣으세요.");
            Tools.Need(Tool.YtDlp, Tool.Ffmpeg);
            int bad = 0; var res = new List<object>();
            var todo = new Queue<Job>(urls.Select(u => new Job { Source = u, Opt = o.Copy() }));
            while (todo.Count > 0)
            {
                var j = todo.Dequeue(); string work = Files.Work(j.Target, j.Id);
                try
                {
                    var inf = Fetch.Read(j.Source, pl && !j.Opt.B("single"), work, ct);
                    if (inf.IsPlaylist && inf.Entries != null)
                    {
                        if (!pl && inf.Entries.Count > 1) throw new UserError(I18n.F("재생목록입니다 ({0}개). 모두 받으려면 --playlist 를 붙이세요.", inf.Entries.Count));
                        foreach (var e in inf.Entries) todo.Enqueue(new Job { Source = e.Url, Opt = o.Copy().Set("single", true).Set("pltitle", inf.Entries.Count > 1 ? inf.Title : null).Set("plindex", inf.Entries.Count > 1 ? (object)(double)e.Index : null) });
                        continue;
                    }
                    if (inf.IsPlaylist) j.Opt.Set("multi", true).Set("pltitle", inf.Title);
                    var outs = Fetch.Download(j.Opt, inf, j.Source, work, j.Target, Rep(inf.Title), null, ct);
                    Cli.ProgressEnd(); res.AddRange(outs); if (!Cli.Json) foreach (var f in outs) Console.WriteLine("→ " + f);
                }
                catch (UserError ex) when (todo.Count > 0 || bad > 0) { bad++; Cli.ProgressEnd(); Cli.Err("! " + I18n.T(ex.Message)); }
                finally { Files.Drop(work); }
            }
            if (Cli.Json) Cli.JsonOut(res);
            return bad > 0 ? 3 : 0;
        }
        static int ConvertCmd(List<string> a, CancellationToken ct)
        {
            string f = Cli.Opt(a, "-f"), kb = Cli.Opt(a, "-b"), q = Cli.Opt(a, "--res"), dir = Cli.Opt(a, "-o"), from = Cli.Opt(a, "--from"), to = Cli.Opt(a, "--to"), codec = Cli.Opt(a, "--codec"), mb = Cli.Opt(a, "--mb");
            bool cpu = Cli.Flag(a, "--cpu"), re = Cli.Flag(a, "--reencode"), loud = Cli.Flag(a, "--loud");
            if (f == null || a.Count == 0) throw new UserError("변환할 파일과 형식을 주세요. 예: dropin convert 노래.flac -f mp3");
            if (!Fmt.IsCv(f)) throw new UserError(I18n.F("모르는 형식입니다: {0}", f));
            var o = new Opt().Set("fmt", f).Set("quality", 1).Set("copy", !re).Set("codec", codec ?? "auto").Set("enc", cpu ? "cpu" : "auto").Set("dir", dir != null ? Path.GetFullPath(dir) : "");
            if (kb != null) o.Set("kbps", int.Parse(kb.TrimEnd('k'))); if (q != null) o.Set("height", int.Parse(q.TrimEnd('p')));
            if (from != null) o.Set("start", Fmt.Time(from)); if (to != null) o.Set("end", Fmt.Time(to)); if (loud) o.Set("loud", true); if (mb != null) o.Set("targetmb", int.Parse(mb));
            Tools.Need(Tool.Ffmpeg);
            int bad = 0; var res = new List<object>();
            foreach (var x in a)
            {
                var j = new Job { Convert = true, Source = Path.GetFullPath(x), Opt = o }; string work = null, note = "";
                try
                {
                    if (!File.Exists(j.Source)) throw new UserError(I18n.F("찾을 수 없음: {0}", x));
                    work = Files.Work(j.Target, j.Id);
                    var r = Conv.Run(j.Source, o, work, j.Target, Rep(Path.GetFileName(x)), d => note = d, ct);
                    Cli.ProgressEnd(); res.Add(r); if (!Cli.Json) Console.WriteLine("→ " + r + "  [" + note + "]");
                }
                catch (UserError ex) { bad++; Cli.ProgressEnd(); Cli.Err("! " + I18n.T(ex.Message)); if (!string.IsNullOrEmpty(ex.Detail)) Console.Error.WriteLine("  " + ex.Detail.Trim()); }
                finally { Files.Drop(work); }
            }
            if (Cli.Json) Cli.JsonOut(res);
            return bad > 0 ? 3 : 0;
        }
        static int InfoCmd(List<string> a, CancellationToken ct)
        {
            if (a.Count != 1) throw new UserError("링크 하나를 주세요.");
            string work = Files.Work(Path.GetTempPath(), Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                var i = Fetch.Read(a[0], false, work, ct);
                if (Cli.Json) { Console.WriteLine(i.Json); return 0; }
                Console.WriteLine(i.Title); Console.WriteLine(i.Site + " · " + i.Who + " · " + Fmt.Clock(i.Duration));
                if (i.IsPlaylist) { foreach (var e in i.Entries ?? new List<Entry>()) Console.WriteLine("  " + e.Index + ". " + e.Title); return 0; }
                Cli.Table(new[] { "ID", "형식", "화질", "코덱", "크기" }, i.Formats.Select(f => (IList<string>)new[] { MiniJson.Str(f, "format_id"), MiniJson.Str(f, "ext"), MiniJson.Num(f, 0, "height") > 0 ? MiniJson.Num(f, 0, "height") + "p" : "-", Fetch.Codec(MiniJson.Str(f, "vcodec")) + " " + Fetch.Codec(MiniJson.Str(f, "acodec")), MiniJson.Num(f, 0, "filesize") > 0 ? Kit.Size(MiniJson.Num(f, 0, "filesize")) : "" }));
                return 0;
            }
            finally { Files.Drop(work); }
        }
        static int ToolsCmd(List<string> a, CancellationToken ct)
        {
            string s = a.Count > 0 ? a[0].ToLowerInvariant() : "status";
            if (s == "install" || s == "update")
            {
                var ts = s == "install" ? Tools.Missing : new List<Tool>();
                if (s == "update") { Tools.Check(ct).GetAwaiter().GetResult(); ts = Tools.All.Where(t => Tools.NewVersion(t) != null || !Tools.Have(t)).ToList(); }
                foreach (var t in ts) { Tools.Install(t, (f, m) => Cli.Progress(m), ct).GetAwaiter().GetResult(); Cli.ProgressEnd(); }
            }
            foreach (var t in Tools.All) Cli.Out(Tools.Name(t) + ": " + (Tools.Managed(t) ? Tools.Version(t) : Tools.Path_(t) != null ? I18n.T("PC 에 있는 것") + " (" + Tools.Path_(t) + ")" : I18n.T("없음")));
            return Tools.Missing.Count > 0 ? 1 : 0;
        }
    }
}
