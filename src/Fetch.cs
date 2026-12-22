// 다운로드: yt-dlp 를 두 단계로 부름 — ① 정보 읽기(-J) ② 그 정보로 받기(--load-info-json, 사이트를 두 번 읽지 않음)
// DRM 이 걸린 콘텐츠는 yt-dlp 가 거절하며, DNCNow 는 그것을 푸는 옵션을 쓰지 않는다.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using NowKit;

namespace DNCNow
{
    public sealed class Info
    {
        public Dictionary<string, object> Raw;
        public string Json;
        public string Title => MiniJson.Str(Raw, "title") ?? MiniJson.Str(Raw, "id") ?? "";
        public string Site => MiniJson.Str(Raw, "extractor_key") ?? "";
        public string Id => MiniJson.Str(Raw, "id") ?? "";
        public string Who => MiniJson.Str(Raw, "uploader") ?? MiniJson.Str(Raw, "channel") ?? "";
        public double Duration => MiniJson.Num(Raw, 0, "duration");
        public bool IsPlaylist => MiniJson.Str(Raw, "_type") == "playlist" || MiniJson.Str(Raw, "_type") == "multi_video";
        public List<Entry> Entries;
        public List<Dictionary<string, object>> Formats => (MiniJson.Arr(MiniJson.Get(Raw, "formats")) ?? new List<object>()).Select(MiniJson.Obj).Where(x => x != null).ToList();
    }
    public sealed class Entry { public string Url, Title, Key; public double Duration; public int Index; }

    public static class Fetch
    {
        // ── 링크 ──
        /// <summary>붙여 넣은 글에서 링크만 (http · https). 'youtu.be/…' 처럼 앞이 빠진 것도</summary>
        public static List<string> Urls(string text)
        {
            var r = new List<string>();
            foreach (var w in Regex.Split(text ?? "", @"[\s<>""]+"))
            {
                var s = w.Trim();
                if (s.Length == 0) continue;
                if (!Regex.IsMatch(s, @"^https?://", RegexOptions.IgnoreCase))
                {
                    if (!Regex.IsMatch(s, @"^([\w\-]+\.)+[a-zA-Z]{2,}/\S*$")) continue;
                    s = "https://" + s;
                }
                if (Uri.TryCreate(s, UriKind.Absolute, out var u) && (u.Scheme == "http" || u.Scheme == "https") && u.Host.Contains(".") && !r.Contains(s)) r.Add(s);
            }
            return r;
        }
        public static string Host(string url) { try { var h = new Uri(url).Host; return h.StartsWith("www.") ? h.Substring(4) : h; } catch { return ""; } }

        // ── 공통 인자 ──
        static List<string> Common(string work)
        {
            var a = new List<string> { "--ignore-config", "--encoding", "utf-8", "--no-color", "--newline", "--socket-timeout", "20", "--retries", "5", "--extractor-retries", "2",
                "--cache-dir", Path.Combine(Kit.Portable ? Kit.DataDir : Path.GetDirectoryName(Tools.Root), "cache") };
            var js = Tools.Path_(Tool.Deno);
            if (js != null) { a.Add("--js-runtimes"); a.Add(Path.GetFileNameWithoutExtension(js).ToLowerInvariant() + ":" + js); }
            var ff = Tools.Path_(Tool.Ffmpeg);
            if (ff != null) { a.Add("--ffmpeg-location"); a.Add(Path.GetDirectoryName(ff)); }
            var ck = Kit.Get("dl.cookies");
            if (Labs.On("cookies") && ck.Length > 0)
            {
                if (!File.Exists(ck)) throw new UserError("쿠키 파일을 찾지 못했습니다. 실험실에서 다시 고르거나 끄세요.");
                // yt-dlp 는 쿠키 파일을 고쳐 쓰므로 사본을 줌 (작업이 끝나면 작업 폴더와 함께 지워짐)
                var copy = Path.Combine(work, ".cookies.txt"); File.Copy(ck, copy, true);
                a.Add("--cookies"); a.Add(copy);
            }
            return a;
        }

        // ── ① 정보 ──
        public static Info Read(string url, bool playlist, string work, CancellationToken ct)
        {
            Tools.Need(Tool.YtDlp);
            if (Urls(url).Count != 1) throw new UserError("올바른 링크가 아닙니다. https:// 로 시작하는 주소를 붙여 넣으세요.");
            var a = Common(work);
            a.AddRange(new[] { "-J", "--flat-playlist", playlist ? "--yes-playlist" : "--no-playlist", "--", url });
            int code = Proc.Capture(Tools.Path_(Tool.YtDlp), a, work, out var o, out var err, ct);
            string line = o.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.StartsWith("{"));
            Dictionary<string, object> d = null;
            if (line != null) try { d = MiniJson.Obj(MiniJson.Parse(line)); } catch { }
            if (d == null) throw Explain(err, code);
            var inf = new Info { Raw = d, Json = line };
            if (inf.IsPlaylist)
            {
                inf.Entries = new List<Entry>(); int n = 0;
                foreach (var x in MiniJson.Arr(MiniJson.Get(d, "entries")) ?? new List<object>())
                {
                    n++;
                    var e = MiniJson.Obj(x); if (e == null) continue;
                    string u = MiniJson.Str(e, "url") ?? MiniJson.Str(e, "webpage_url");
                    if (MiniJson.Str(e, "_type") == null) u = MiniJson.Str(e, "webpage_url") ?? u;   // 이미 다 읽은 항목이면 페이지 주소
                    if (u == null || Urls(u).Count != 1) continue;
                    inf.Entries.Add(new Entry { Url = u, Title = MiniJson.Str(e, "title") ?? u, Duration = MiniJson.Num(e, 0, "duration"), Index = n, Key = (MiniJson.Str(e, "ie_key") ?? MiniJson.Str(e, "extractor_key") ?? inf.Site) + " " + (MiniJson.Str(e, "id") ?? u) });
                }
                // 한 쪽에 여러 영상이 있는데 주소가 모두 같은 사이트: 따로 넣으면 같은 것만 되풀이되므로 묶어서 한 작업으로
                if (inf.Entries.Count > 1 && inf.Entries.Select(e => e.Url).Distinct().Count() == 1) inf.Entries = null;
                if (inf.Entries != null && inf.Entries.Count == 0) throw new UserError("재생목록에 받을 수 있는 영상이 없습니다.");
            }
            else
            {
                var live = MiniJson.Str(d, "live_status");
                if (live == "is_live") throw new UserError("지금 방송 중인 실시간 영상입니다. 방송이 끝난 뒤에 받을 수 있습니다.");
                if (live == "is_upcoming") throw new UserError("아직 공개되지 않은 예정 영상입니다.");
            }
            return inf;
        }

        // ── ② 받기 ──
        public static List<string> Args(Opt o, string work, string infoFile, string url)
        {
            var a = Common(work);
            a.AddRange(new[] { "--no-simulate", "--progress", "--no-mtime", "--no-overwrites", "--continue", "--concurrent-fragments", ((int)Math.Max(1, Math.Min(16, Kit.GetNum("dl.fragments", 4)))).ToString() });
            int lim = (int)Kit.GetNum("dl.limit", 0);   // MB/s
            if (lim > 0) { a.Add("--limit-rate"); a.Add(lim + "M"); }
            a.AddRange(new[] {
                "--progress-template", "download:DNCD|%(progress.status)s|%(progress.downloaded_bytes)s|%(progress.total_bytes)s|%(progress.total_bytes_estimate)s|%(progress.speed)s|%(progress.eta)s|%(info.format_id)s",
                "--progress-template", "postprocess:DNCP|%(progress.status)s|%(progress.postprocessor)s",
                "--print", "before_dl:DNCI|%(filesize,filesize_approx)s|%(requested_formats.:.format_id)j|%(height)s|%(vcodec)s|%(acodec)s|%(ext)s",
                "--print", "after_move:DNCF|%(filepath)s" });

            bool audio = o.B("audio"); int h = o.I("height"); string pick = o.S("format");
            if (audio)
            {
                string f = o.S("afmt", "mp3");
                a.Add("-f"); a.Add(pick.Length > 0 ? pick : f == "m4a" ? "ba[ext=m4a]/ba/b" : f == "opus" ? "ba[acodec^=opus]/ba/b" : f == "ogg" ? "ba[acodec^=vorbis]/ba/b" : "ba/b");
                a.Add("--extract-audio");
                if (f != "orig") { a.Add("--audio-format"); a.Add(f == "ogg" ? "vorbis" : f); }
                if (!Fmt.Lossless(f) && f != "orig") { a.Add("--audio-quality"); a.Add(o.I("kbps") > 0 ? o.I("kbps") + "K" : "0"); }
            }
            else
            {
                string f = o.S("vfmt", "mp4");
                a.Add("-f"); a.Add(pick.Length > 0 ? pick : f == "webm" ? "bv*[ext=webm]+ba[ext=webm]/b[ext=webm]/bv*+ba/b" : "bv*+ba/b");
                string res = h > 0 ? "res:" + h : "res";
                // 언어(원래 음성)를 먼저, 다음이 화질. MP4 는 같은 화질이면 어디서나 재생되는 H.264 + AAC 를 우선
                a.Add("-S"); a.Add(o.B("h264") ? "lang,vcodec:h264," + res + ",fps,acodec:aac" : f == "mp4" ? "lang," + res + ",fps,vcodec:h264,acodec:aac" : "lang," + res + ",fps");
                if (f == "mp4") a.AddRange(new[] { "--merge-output-format", "mp4", "--remux-video", "mp4" });
                else if (f == "mkv") a.AddRange(new[] { "--merge-output-format", "mkv", "--remux-video", "mkv" });
                else if (f == "webm") a.AddRange(new[] { "--merge-output-format", "webm/mkv" });
            }
            if (o.B("tags")) { a.Add("--embed-metadata"); if (!audio) a.Add("--embed-chapters"); }
            bool canCover = audio ? o.S("afmt") != "wav" && o.S("afmt") != "orig" : o.S("vfmt") == "mp4" || o.S("vfmt") == "mkv";
            if (o.B("cover") && canCover) a.Add("--embed-thumbnail");
            if (o.B("thumbfile")) a.Add("--write-thumbnail");
            if (o.B("thumbfile") || o.B("cover") && canCover) { a.Add("--convert-thumbnails"); a.Add("jpg"); }
            if (o.B("subs") && !audio)
            {
                string l = Regex.Replace(o.S("sublangs", "ko,en"), @"[^A-Za-z0-9,\-_*.]", "").Trim(',');
                a.AddRange(new[] { "--write-subs", "--sub-langs", l.Length == 0 ? "ko,en" : l, "--convert-subs", "srt", "--ignore-errors", "--sleep-subtitles", "1" });
                if (o.B("autosubs")) a.Add("--write-auto-subs");
                if (o.B("subembed") && o.S("vfmt") != "orig") a.Add("--embed-subs");
            }
            if (o.B("sponsor")) { a.Add("--sponsorblock-remove"); a.Add("sponsor,selfpromo,interaction"); }
            if (o.N("start") != null || o.N("end") != null)
            {
                a.Add("--download-sections"); a.Add("*" + Fmt.N(o.N("start") ?? 0) + "-" + (o.N("end") is double e ? Fmt.N(e) : "inf"));
                a.Add("--force-keyframes-at-cuts");
            }
            string tpl = Fmt.Names.FirstOrDefault(x => x.id == o.S("name")).tpl ?? Fmt.Names[0].tpl;
            if (o.I("plindex") > 0) tpl = o.I("plindex").ToString("000") + " - " + tpl;
            if (o.B("multi")) tpl = "%(playlist_index|)s - " + tpl;
            a.Add("-o"); a.Add(tpl + ".%(ext)s");
            if (infoFile != null) { a.Add("--load-info-json"); a.Add(infoFile); }
            else { a.Add(o.B("multi") ? "--yes-playlist" : "--no-playlist"); a.Add("--"); a.Add(url); }
            return a;
        }

        public delegate void Report(double frac, double speed, double eta, string stage);

        /// <summary>받아서 저장 위치에 놓고 결과 파일 목록을 돌려줌 (첫 번째가 본 파일)</summary>
        public static List<string> Download(Opt o, Info inf, string url, string work, string target, Report rep, Action<string> detail, CancellationToken ct)
        {
            Tools.Need(Tool.YtDlp, Tool.Ffmpeg);
            string info = Path.Combine(work, ".info.json");
            File.WriteAllText(info, inf.Json, new UTF8Encoding(false));
            var done = new List<string>(); var err = new StringBuilder();
            double total = 0, before = 0, cur = 0; int parts = 1, part = 0; string fid = null;
            Action<string> line = l =>
            {
                if (l.StartsWith("DNCI|"))
                {
                    var p = l.Split('|');
                    double.TryParse(p[1], NumberStyles.Any, CultureInfo.InvariantCulture, out total);
                    try { parts = Math.Max(1, (MiniJson.Arr(MiniJson.Parse(p[2])) ?? new List<object>()).Count); } catch { parts = 1; }
                    before = cur = 0; part = 0; fid = null;
                    detail?.Invoke(Describe(o, p[3], p[4], p[5], p[6]));
                }
                else if (l.StartsWith("DNCD|"))
                {
                    var p = l.Split('|');
                    double got = D(p[2]), tot = D(p[3]) > 0 ? D(p[3]) : D(p[4]);
                    if (fid != null && fid != p[7]) { before += cur; part++; }
                    fid = p[7]; cur = got > 0 ? got : cur;
                    double f = total > 0 && parts > 1 ? (before + cur) / Math.Max(total, before + cur) : tot > 0 ? (Math.Min(part, parts - 1) + got / tot) / parts : -1;
                    double sp = D(p[5]), eta = total > 0 && parts > 1 && sp > 0 ? Math.Max(0, total - before - cur) / sp : D(p[6]);
                    rep(Math.Min(0.99, f), sp, eta, "받는 중");
                }
                else if (l.StartsWith("DNCP|started|"))
                {
                    string pp = l.Substring(13);
                    rep(0.99, 0, -1, pp.Contains("Merger") ? "영상 · 소리 합치는 중" : pp.Contains("ExtractAudio") ? "음원으로 바꾸는 중" : pp.Contains("Thumbnail") ? "표지 넣는 중" : pp.Contains("Subtitle") ? "자막 넣는 중" : pp.Contains("Remux") || pp.Contains("Convertor") ? "형식 맞추는 중" : pp.Contains("ModifyChapters") ? "구간 자르는 중" : "마무리 중");
                }
                else if (l.StartsWith("DNCF|")) lock (done) done.Add(l.Substring(5));
            };
            Opt cur_o = o;
            Func<bool, int> run = useInfo =>
            {
                err.Clear(); lock (done) done.Clear();
                return Proc.Run(Tools.Path_(Tool.YtDlp), Args(cur_o, work, useInfo ? info : null, url), work, line, l => { lock (err) if (err.Length < 60000) err.AppendLine(l); }, ct);
            };
            int code = run(!o.B("multi"));
            // 읽어 둔 주소가 막혔으면 (403 등) 처음부터 한 번 더
            if (done.Count == 0 && !o.B("multi") && Regex.IsMatch(err.ToString(), @"HTTP Error 4(03|10)|No video formats|Requested format is not available")) { rep(-1, 0, -1, "다시 시도하는 중"); code = run(false); }
            // 받기는 됐는데 그 형식에 담을 수 없는 코덱이면 (예: Theora → MP4): 원본 그대로 두고 DNCNow 가 다시 인코딩
            string toFmt = o.B("audio") ? o.S("afmt") : o.S("vfmt"); bool rescue = false;
            if (done.Count == 0 && toFmt != "orig" && Regex.IsMatch(err.ToString(), @"Postprocessing|Conversion failed", RegexOptions.IgnoreCase))
            {
                foreach (var f in Directory.GetFiles(work)) if (new FileInfo(f).Length == 0) File.Delete(f);
                cur_o = o.Copy().Set(o.B("audio") ? "afmt" : "vfmt", "orig").Set("cover", false).Set("tags", false); rescue = true;
                rep(-1, 0, -1, "형식 맞추는 중"); code = run(!o.B("multi"));
            }
            var main = done.Select(f => Path.IsPathRooted(f) ? f : Path.Combine(work, f)).Where(File.Exists).ToList();
            if (main.Count == 0) throw Explain(err.ToString(), code);

            bool dropSubs = o.B("subs") && o.B("subembed") && !o.B("audio") && o.S("vfmt") != "orig";
            var outs = new List<string>();
            foreach (var m in main)
            {
                string b = Path.GetFileNameWithoutExtension(m);
                var set = new List<string> { m };
                foreach (var f in Directory.GetFiles(work))
                {
                    string n = Path.GetFileName(f);
                    if (main.Contains(f) || n.StartsWith(".") && !b.StartsWith(".") || !n.StartsWith(b + ".", StringComparison.Ordinal)) continue;
                    if (Regex.IsMatch(n, @"\.(part|ytdl|temp|tmp|json)$|\.part-Frag|\.temp\.", RegexOptions.IgnoreCase)) continue;
                    if (Regex.IsMatch(n, @"\.(srt|vtt|ass|ttml|srv\d|json3)$", RegexOptions.IgnoreCase)) { if (dropSubs || !n.EndsWith(".srt", StringComparison.OrdinalIgnoreCase)) continue; }
                    else if (!Regex.IsMatch(n, @"\.(jpe?g|png|webp)$", RegexOptions.IgnoreCase) || !o.B("thumbfile")) continue;
                    set.Add(f);
                }
                if (rescue)
                {
                    string cvd = Path.Combine(work, "cv"); Directory.CreateDirectory(cvd);
                    set[0] = Conv.Run(m, new Opt().Set("fmt", toFmt).Set("copy", true).Set("quality", 0).Set("kbps", o.B("audio") ? o.I("kbps") : 0), cvd, Path.Combine(cvd, "out"), rep, detail, ct);
                }
                outs.AddRange(Files.Publish(set, b, target));
            }
            return outs;
        }
        static double D(string s) => double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var v) ? v : 0;
        static string Describe(Opt o, string h, string v, string ac, string ext)
        {
            if (o.B("audio")) return (o.S("afmt") == "orig" ? ext : o.S("afmt")).ToUpperInvariant() + (o.I("kbps") > 0 && !Fmt.Lossless(o.S("afmt")) && o.S("afmt") != "orig" ? " " + o.I("kbps") + "k" : "");
            return (o.S("vfmt") == "orig" ? ext : o.S("vfmt")).ToUpperInvariant() + (D(h) > 0 ? " " + h + "p" : "") + " " + Codec(v);
        }
        public static string Codec(string c)
        {
            c = (c ?? "").ToLowerInvariant();
            if (c.Length == 0 || c == "none" || c == "na" || c == "unknown") return "";
            return c.StartsWith("avc") || c.StartsWith("h264") ? "H.264" : c.StartsWith("hev") || c.StartsWith("hvc") || c.StartsWith("h265") ? "HEVC" : c.StartsWith("av01") || c == "av1" ? "AV1" : c.StartsWith("vp9") || c.StartsWith("vp09") ? "VP9" : c.StartsWith("vp8") ? "VP8" : c.StartsWith("mp4a") || c == "aac" ? "AAC" : c == "opus" ? "Opus" : c == "vorbis" ? "Vorbis" : c.StartsWith("pcm_") ? "PCM" : c.Split('.')[0];
        }

        // ── 오류 풀이 ──
        static readonly (string re, string msg)[] Known =
        {
            (@"DRM", "저작권 보호(DRM)가 걸린 콘텐츠라 받을 수 없습니다. DNCNow 는 보호를 풀지 않습니다."),
            (@"Unsupported URL", "지원하지 않는 사이트이거나, 이 페이지에서 영상을 찾지 못했습니다."),
            (@"is not a valid URL", "올바른 링크가 아닙니다. https:// 로 시작하는 주소를 붙여 넣으세요."),
            (@"confirm you.re not a bot", "사이트가 지금 이 인터넷 연결을 의심해 로그인을 요구합니다. 잠시 뒤 다시 시도하거나 'yt-dlp' 를 업데이트하세요."),
            (@"confirm your age|age.restricted|inappropriate for some users", "나이 확인이 필요한 영상이라 로그인 없이는 받을 수 없습니다."),
            (@"Private video|is private|video is private", "비공개 영상입니다."),
            (@"members.only|Join this channel|available to this channel's members", "채널 회원만 볼 수 있는 영상입니다."),
            (@"removed by the (uploader|user)|has been removed|account.*terminated|no longer available", "지워진 영상입니다."),
            (@"not (made this video )?available in your country|geo.?restrict|blocked it in your country|not available from your location", "이 나라에서는 볼 수 없게 막힌 영상입니다."),
            (@"(video|content) is (unavailable|not available)|Video unavailable|Incomplete \w+ ID", "영상을 찾을 수 없습니다. 지워졌거나 링크가 잘못됐습니다."),
            (@"HTTP Error 404|HTTP Error 410", "페이지를 찾을 수 없습니다 (404). 주소를 확인하세요."),
            (@"HTTP Error 429|Too Many Requests|rate.?limit", "사이트가 요청이 너무 많다고 막았습니다. 잠시 뒤 다시 시도하세요."),
            (@"HTTP Error 403|HTTP Error 401|Forbidden", "사이트가 다운로드를 거절했습니다 (403). 'yt-dlp' 를 업데이트하고 다시 시도하세요."),
            (@"login required|log ?in|Sign in|requires authentication|cookies", "로그인해야 볼 수 있는 콘텐츠입니다."),
            (@"getaddrinfo failed|Failed to resolve|Name or service|Network is unreachable|Temporary failure in name", "인터넷에 연결하지 못했거나 없는 주소입니다. 연결과 링크를 확인하세요."),
            (@"timed out|Connection (reset|refused|aborted)|Remote end closed|SSL|WinError 100", "사이트와의 연결이 끊겼습니다. 잠시 뒤 다시 시도하세요."),
            (@"No space left|WinError 112|Errno 28", "저장할 드라이브에 남은 공간이 없습니다."),
            (@"Permission denied|WinError 5\b|Errno 13", "저장 위치에 쓸 수 없습니다. 다른 폴더를 고르세요."),
            (@"Requested format is not available|No video formats", "고른 형식이 이 영상에 없습니다. 다른 화질이나 형식을 고르세요."),
            (@"ffmpeg|ffprobe|Postprocessing|Conversion failed", "받은 뒤 형식을 바꾸다가 실패했습니다. 다른 형식을 골라 다시 시도하세요."),
            (@"Unable to extract|please report this issue|JSONDecodeError|KeyError", "사이트가 바뀌어 읽지 못했습니다. '도구' 에서 yt-dlp 를 업데이트하고 다시 시도하세요."),
        };
        public static UserError Explain(string err, int code)
        {
            var errs = (err ?? "").Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("ERROR")).ToList();
            string all = errs.Count > 0 ? string.Join("\n", errs) : (err ?? "").Trim();
            string detail = all.Length > 1500 ? all.Substring(0, 1500) : all;
            foreach (var (re, msg) in Known) if (Regex.IsMatch(all, re, RegexOptions.IgnoreCase)) return new UserError(msg, detail);
            return new UserError(I18n.F("받지 못했습니다 (코드 {0}). 줄을 두 번 누르면 자세한 내용이 나옵니다.", code), detail);
        }
    }
}
