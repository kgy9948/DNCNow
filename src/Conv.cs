// 변환: FFmpeg. 다시 인코딩하지 않아도 되면 그대로 옮겨 담고(빠름 · 화질 그대로), 필요하면 GPU → 안 되면 CPU 로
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
    public sealed class Media
    {
        public sealed class St
        {
            public int Index, W, H, Bits, Rate, Ch, Rot; public string Type, Codec, Pix, Prim, Trc, Space, Range; public bool Cover; public double Fps;
            public Dictionary<string, object> Tags;
        }
        public string Path, Container; public double Duration; public long Size;
        public List<St> Streams = new List<St>();
        public St Video => Streams.FirstOrDefault(s => s.Type == "video" && !s.Cover);
        public St Audio => Streams.FirstOrDefault(s => s.Type == "audio");
        public St Cover => Streams.FirstOrDefault(s => s.Type == "video" && s.Cover);
        public bool Hdr => Video != null && (Video.Trc == "smpte2084" || Video.Trc == "arib-std-b67");
        public string Describe()
        {
            var v = Video; var a = Audio; var p = new List<string>();
            if (v != null) p.Add((v.Rot % 180 != 0 ? v.H + "×" + v.W : v.W + "×" + v.H) + " " + Fetch.Codec(v.Codec));
            if (a != null) p.Add((Fetch.Codec(a.Codec) == a.Codec ? a.Codec.ToUpperInvariant() : Fetch.Codec(a.Codec)) + (v == null && a.Rate > 0 ? " " + (a.Rate / 1000.0).ToString("0.#") + "kHz" : ""));
            if (Duration > 0) p.Add(Fmt.Clock(Duration));
            return string.Join(" · ", p);
        }

        static double D(object o, double def = 0) => o is double d ? d : o is string s && double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var v) ? v : def;
        static double Frac(string s) { var p = (s ?? "").Split('/'); double a = D(p[0]), b = p.Length > 1 ? D(p[1], 1) : 1; return b > 0 ? a / b : 0; }

        public static Media Probe(string file, CancellationToken ct)
        {
            Tools.Need(Tool.Ffmpeg);
            if (!File.Exists(file)) throw new UserError("파일을 찾지 못했습니다. 옮겼거나 지웠을 수 있습니다.");
            file = System.IO.Path.GetFullPath(file);
            Proc.Capture(Tools.Ffprobe, new[] { "-v", "error", "-print_format", "json", "-show_format", "-show_streams", "-i", file }, null, out var o, out var err, ct);
            Dictionary<string, object> d = null; try { d = MiniJson.Obj(MiniJson.Parse(o)); } catch { }
            var arr = MiniJson.Arr(MiniJson.Get(d, "streams"));
            if (arr == null || arr.Count == 0) throw new UserError("영상이나 음원 파일이 아니거나 망가진 파일입니다.", err);
            var m = new Media { Path = file, Container = MiniJson.Str(d, "format", "format_name") ?? "", Duration = D(MiniJson.Get(d, "format", "duration")), Size = new FileInfo(file).Length };
            foreach (var x in arr.Select(MiniJson.Obj).Where(x => x != null))
            {
                var s = new St
                {
                    Index = (int)MiniJson.Num(x, 0, "index"), Type = MiniJson.Str(x, "codec_type") ?? "", Codec = MiniJson.Str(x, "codec_name") ?? "", W = (int)MiniJson.Num(x, 0, "width"), H = (int)MiniJson.Num(x, 0, "height"),
                    Pix = MiniJson.Str(x, "pix_fmt") ?? "", Prim = MiniJson.Str(x, "color_primaries"), Trc = MiniJson.Str(x, "color_transfer"), Space = MiniJson.Str(x, "color_space"), Range = MiniJson.Str(x, "color_range"),
                    Rate = (int)D(MiniJson.Get(x, "sample_rate")), Ch = (int)MiniJson.Num(x, 0, "channels"), Cover = MiniJson.Num(x, 0, "disposition", "attached_pic") > 0, Fps = Frac(MiniJson.Str(x, "avg_frame_rate")),
                    Tags = MiniJson.Obj(MiniJson.Get(x, "tags")),
                };
                s.Bits = (int)Math.Max(D(MiniJson.Get(x, "bits_per_raw_sample")), Regex.IsMatch(s.Pix, @"10(le|be)|p010|p210") ? 10 : Regex.IsMatch(s.Pix, @"12(le|be)|p012") ? 12 : 0);
                foreach (var sd in (MiniJson.Arr(MiniJson.Get(x, "side_data_list")) ?? new List<object>()).Select(MiniJson.Obj)) if (sd != null && sd.ContainsKey("rotation")) s.Rot = (int)Math.Abs(D(sd["rotation"]));
                if (m.Duration <= 0) m.Duration = D(MiniJson.Get(x, "duration"));
                m.Streams.Add(s);
            }
            if (m.Video == null && m.Audio == null) throw new UserError("영상이나 음원 파일이 아니거나 망가진 파일입니다.");
            return m;
        }
    }

    public static class Hw
    {
        /// <summary>실제로 몇 장을 인코딩해 보고 되는 것만 (드라이버 · 세대마다 다르므로). FFmpeg 가 바뀔 때까지 기억</summary>
        public static List<string> Available(CancellationToken ct)
        {
            string ff = Tools.Path_(Tool.Ffmpeg);
            string sig = ff + "|" + File.GetLastWriteTimeUtc(ff).Ticks;
            if (Kit.Get("hw.sig") == sig) return Kit.Get("hw.list").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            var ids = new[] { "h264_nvenc", "h264_amf", "h264_qsv", "hevc_nvenc", "hevc_amf", "hevc_qsv", "av1_nvenc", "av1_amf", "av1_qsv" };
            var ok = ids.AsParallel().AsOrdered().WithDegreeOfParallelism(3).Where(id =>
            {
                using (var c = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    c.CancelAfter(15000);
                    try { return Proc.Capture(ff, new[] { "-nostdin", "-v", "error", "-f", "lavfi", "-i", "color=c=gray:s=640x360:r=30:d=0.3", "-pix_fmt", "yuv420p", "-c:v", id, "-f", "null", "-" }, null, out _, out _, c.Token) == 0; }
                    catch (OperationCanceledException) { ct.ThrowIfCancellationRequested(); return false; }
                }
            }).ToList();
            Kit.Set("hw.list", string.Join(",", ok)); Kit.Set("hw.sig", sig);
            Kit.Log("GPU 인코더: " + (ok.Count == 0 ? "없음" : string.Join(", ", ok)));
            return ok;
        }
    }

    public static class Conv
    {
        static readonly Dictionary<string, string[]> VOk = new Dictionary<string, string[]>
        {
            ["mp4"] = new[] { "h264", "hevc", "av1", "vp9", "mpeg4" }, ["mov"] = new[] { "h264", "hevc", "prores", "mpeg4", "mjpeg" }, ["webm"] = new[] { "vp8", "vp9", "av1" },
            ["mkv"] = new[] { "h264", "hevc", "av1", "vp9", "vp8", "mpeg4", "mpeg2video", "mpeg1video", "vc1", "wmv3", "prores", "theora", "mjpeg", "ffv1" }, ["avi"] = new[] { "mpeg4", "mjpeg" }, ["wmv"] = new[] { "wmv1", "wmv2", "wmv3", "vc1" },
        };
        static readonly Dictionary<string, string[]> AOk = new Dictionary<string, string[]>
        {
            ["mp4"] = new[] { "aac", "mp3", "ac3", "eac3", "alac" }, ["mov"] = new[] { "aac", "mp3", "ac3", "alac", "pcm_s16le", "pcm_s24le" }, ["webm"] = new[] { "opus", "vorbis" },
            ["mkv"] = new[] { "aac", "mp3", "ac3", "eac3", "alac", "flac", "opus", "vorbis", "dts", "truehd", "pcm_s16le", "pcm_s24le", "wmav2" }, ["avi"] = new[] { "mp3", "ac3" }, ["wmv"] = new[] { "wmav2", "wmav1" },
            ["mp3"] = new[] { "mp3" }, ["m4a"] = new[] { "aac" }, ["ogg"] = new[] { "vorbis" }, ["opus"] = new[] { "opus" }, ["flac"] = new[] { "flac" }, ["alac"] = new[] { "alac" }, ["wma"] = new[] { "wmav2" }, ["ac3"] = new[] { "ac3" }, ["wav"] = new[] { "pcm_s16le", "pcm_s24le" }, ["aiff"] = new string[0],
        };
        static readonly string[] TextSubs = { "subrip", "srt", "ass", "ssa", "mov_text", "webvtt", "text" };

        public sealed class Plan
        {
            public List<List<string>> Passes = new List<List<string>>();
            public double Length; public bool Hardware, Copied; public string Note = "", Out; public int VideoKbps;
        }

        // H.264 비트스트림에 넣을 색 정보 번호 (ITU-T H.273)
        static int Prim(string s) => s == "bt709" ? 1 : s == "bt470m" ? 4 : s == "bt470bg" ? 5 : s == "smpte170m" ? 6 : s == "smpte240m" ? 7 : s == "bt2020" ? 9 : 2;
        static int Trc(string s) => s == "bt709" ? 1 : s == "gamma22" ? 4 : s == "gamma28" ? 5 : s == "smpte170m" ? 6 : s == "smpte240m" ? 7 : s == "linear" ? 8 : s == "iec61966-2-1" ? 13 : 2;
        static int Mat(string s) => s == "bt709" ? 1 : s == "fcc" ? 4 : s == "bt470bg" ? 5 : s == "smpte170m" ? 6 : s == "smpte240m" ? 7 : s == "bt2020nc" ? 9 : 2;

        /// <summary>FFmpeg 인자 만들기. hw = 쓸 수 있는 GPU 인코더 (빈 목록이면 CPU)</summary>
        public static Plan Build(Media m, Opt o, string work, string outBase, List<string> hw, int targetKbps = 0)
        {
            string fmt = o.S("fmt", "mp3"); bool audio = Fmt.IsAudio(fmt);
            if (!Fmt.IsCv(fmt)) throw new UserError(I18n.F("모르는 형식입니다: {0}", fmt));
            var v = m.Video; var a = m.Audio;
            if (audio && a == null) throw new UserError("소리가 없는 파일이라 음원으로 바꿀 수 없습니다.");
            if (fmt == "gif" && v == null) throw new UserError("영상이 없는 파일이라 GIF 로 바꿀 수 없습니다.");
            double st = o.N("start") ?? 0, en = o.N("end") ?? (m.Duration > 0 ? m.Duration : double.MaxValue);
            if (o.N("start") != null && m.Duration > 0 && st >= m.Duration) throw new UserError("시작 시간이 파일 길이보다 뒤입니다.");
            if (en <= st) throw new UserError("끝 시간은 시작 시간보다 뒤여야 합니다.");
            bool trim = st > 0 || o.N("end") != null && (m.Duration <= 0 || en < m.Duration - 0.01);
            var p = new Plan { Length = en == double.MaxValue ? 0 : Math.Min(en, m.Duration > 0 ? m.Duration : en) - st, Out = Path.Combine(work, outBase + "." + Fmt.Ext(fmt)) };

            var a0 = new List<string> { "-nostdin", "-hide_banner", "-y", "-v", "error", "-progress", "pipe:1", "-stats_period", "0.3" };
            if (st > 0) { a0.Add("-ss"); a0.Add(Fmt.N(st)); }
            a0.Add("-i"); a0.Add(m.Path);
            var outA = new List<string>();
            if (o.N("end") != null && trim) { outA.Add("-t"); outA.Add(Fmt.N(en - st)); }
            // OGG · Opus 는 곡 정보가 소리 줄기에 붙어 있음 → 파일 정보로 옮김
            if (a != null && m.Container.Contains("ogg")) { outA.Add("-map_metadata"); outA.Add("0:s:" + a.Index); }

            if (audio) { Audio(m, o, fmt, trim, p, outA); p.Passes.Add(a0.Concat(outA).Concat(new[] { p.Out }).ToList()); return p; }
            if (fmt == "gif")
            {
                int gh = o.I("height") > 0 ? o.I("height") : 480, gf = o.I("fps") > 0 ? Math.Min(50, o.I("fps")) : 15;
                bool land = v.Rot % 180 != 0 ? v.H >= v.W : v.W >= v.H;
                string sc = land ? "scale=-2:'min(" + gh + ",ih)'" : "scale='min(" + gh + ",iw)':-2";
                outA.AddRange(new[] { "-filter_complex", "[0:" + v.Index + "]" + (m.Hdr ? Tone + "," : "") + "fps=" + gf + "," + sc + ":flags=lanczos,split[a][b];[a]palettegen=stats_mode=diff[p];[b][p]paletteuse=dither=bayer:bayer_scale=4", "-an", "-loop", "0" });
                p.Passes.Add(a0.Concat(outA).Concat(new[] { p.Out }).ToList()); p.Note = "GIF"; return p;
            }

            // ── 영상 ──
            var vf = new List<string>(); string map = null; bool still = v == null;
            string want = o.S("codec", "auto"); int target = targetKbps;
            bool sizeMode = o.I("targetmb") > 0 && (fmt == "mp4" || fmt == "mkv" || fmt == "mov");
            if (still)
            {
                // 음원 → 영상: 검은 바탕에 표지 (있으면)
                a0.AddRange(new[] { "-f", "lavfi", "-i", "color=c=black:s=1280x720:r=10" });
                if (m.Cover != null) { outA.AddRange(new[] { "-filter_complex", "[0:" + m.Cover.Index + "]scale=640:640:force_original_aspect_ratio=decrease[c];[1:v][c]overlay=(W-w)/2:(H-h)/2,format=yuv420p[v]" }); map = "[v]"; }
                else map = "1:v";
                if (p.Length <= 0) p.Length = m.Duration;
                // -shortest 는 버퍼 때문에 몇 초 더 길어질 수 있어 길이를 직접 정함
                if (p.Length > 0) { if (!outA.Contains("-t")) { outA.Add("-t"); outA.Add(Fmt.N(p.Length)); } } else outA.Add("-shortest");
            }
            int sw = v?.W ?? 1280, sh = v?.H ?? 720; if (v != null && v.Rot % 180 != 0) { int x = sw; sw = sh; sh = x; }
            int lim = o.I("height"); bool scale = !still && lim > 0 && Math.Min(sw, sh) > lim;
            bool cutFps = !still && o.I("fps") > 0 && (v.Fps <= 0 || v.Fps > o.I("fps") + 0.5);
            string codec = fmt == "avi" ? "mpeg4" : fmt == "wmv" ? "wmv2" : fmt == "webm" ? (want == "av1" ? "av1" : "vp9") : want == "auto" ? "h264" : want;
            bool copyV = !still && !trim && !scale && !cutFps && !sizeMode && o.B("copy") && VOk[fmt].Contains(v.Codec) && (want == "auto" || v.Codec == want || fmt == "avi" || fmt == "wmv" || fmt == "webm" && want != "av1" && want != "vp9");
            outA.Add("-map"); outA.Add(map ?? "0:" + v.Index);
            if (copyV) { outA.AddRange(new[] { "-c:v", "copy" }); if (v.Codec == "hevc" && fmt != "mkv") outA.AddRange(new[] { "-tag:v", "hvc1" }); p.Note = Fetch.Codec(v.Codec) + " " + I18n.T("(그대로)"); }
            else
            {
                bool ten = !still && v.Bits >= 10 && (codec == "hevc" || codec == "av1");
                if (m.Hdr && !ten) vf.Add(Tone);
                if (cutFps) vf.Add("fps=" + o.I("fps"));
                if (scale) { vf.Add(sw >= sh ? "scale=-2:" + lim + ":flags=lanczos" : "scale=" + lim + ":-2:flags=lanczos"); }
                else if (!still && (sw % 2 != 0 || sh % 2 != 0)) vf.Add("scale=trunc(iw/2)*2:trunc(ih/2)*2");
                if (scale) { double k = (double)lim / Math.Min(sw, sh); sw = (int)(sw * k); sh = (int)(sh * k); }
                string enc = null, mode = o.S("enc", "auto");
                if (!sizeMode && !still && mode != "cpu" && (codec == "h264" || codec == "hevc" || codec == "av1")) enc = hw.FirstOrDefault(x => x.StartsWith(codec + "_"));
                int q = Math.Max(0, Math.Min(2, o.I("quality", 1)));
                p.Hardware = enc != null;
                if (enc == null) enc = codec == "h264" ? "libx264" : codec == "hevc" ? "libx265" : codec == "av1" ? "libsvtav1" : codec == "vp9" ? "libvpx-vp9" : codec;
                vf.Add("format=" + (ten ? (p.Hardware ? "p010le" : "yuv420p10le") : p.Hardware ? "nv12" : "yuv420p"));
                if (map != "[v]") { outA.Add("-vf"); outA.Add(string.Join(",", vf)); }
                outA.AddRange(new[] { "-c:v", enc });
                if (sizeMode) { outA.AddRange(new[] { "-b:v", target + "k", "-maxrate", target * 3 / 2 + "k", "-bufsize", target * 2 + "k", "-preset", "medium" }); if (codec == "hevc") outA.AddRange(new[] { "-tag:v", "hvc1" }); }
                else outA.AddRange(Quality(enc, q, sw, sh, still ? 10 : cutFps ? o.I("fps") : v.Fps));
                if (codec == "hevc" && !sizeMode && fmt != "mkv") outA.AddRange(new[] { "-tag:v", "hvc1" });
                if (enc == "h264_amf")
                {
                    // AMD H.264 는 첫 키프레임 뒤의 SPS 에서 색 정보를 빼므로 다시 써 넣음 (모르는 값이면 두지 않음)
                    bool sdr = m.Hdr;
                    int pr = sdr ? 1 : Prim(v.Prim), tr = sdr ? 1 : Trc(v.Trc), mt = sdr ? 1 : Mat(v.Space);
                    if (pr != 2 || tr != 2 || mt != 2)
                        outA.AddRange(new[] { "-bsf:v", "h264_metadata=colour_primaries=" + pr + ":transfer_characteristics=" + tr + ":matrix_coefficients=" + mt + ":video_full_range_flag=" + (v.Range == "pc" && !sdr ? 1 : 0) });
                }
                p.Note = Fetch.Codec(codec == "mpeg4" || codec == "wmv2" ? codec.ToUpperInvariant() : codec) + (p.Hardware ? " · GPU" : "");
            }

            // ── 소리 ──
            var auds = fmt == "mp4" || fmt == "mkv" || fmt == "mov" ? m.Streams.Where(s => s.Type == "audio").ToList() : m.Streams.Where(s => s.Type == "audio").Take(1).ToList();
            bool copyA = false;
            if (auds.Count > 0)
            {
                foreach (var s in auds) { outA.Add("-map"); outA.Add("0:" + s.Index); }
                copyA = !trim && !o.B("loud") && o.I("rate") == 0 && o.I("ch") == 0 && o.I("kbps") == 0 && !sizeMode && o.B("copy") && auds.All(s => AOk[fmt].Contains(s.Codec));
                if (copyA) outA.AddRange(new[] { "-c:a", "copy" });
                else
                {
                    string ac = fmt == "webm" ? "libopus" : fmt == "avi" ? "libmp3lame" : fmt == "wmv" ? "wmav2" : "aac";
                    int k = o.I("kbps") > 0 ? o.I("kbps") : sizeMode ? (target < 300 ? 64 : 128) : auds.Max(s => s.Ch) > 2 && o.I("ch") == 0 && ac == "aac" ? 384 : ac == "libopus" ? 160 : 192;
                    outA.AddRange(new[] { "-c:a", ac, "-b:a", k + "k" });
                    AFilters(m, o, ac, outA);
                }
            }
            // ── 자막 ──
            var subs = m.Streams.Where(s => s.Type == "subtitle").ToList();
            if (!still && !trim && (fmt == "mp4" || fmt == "mov" || fmt == "mkv"))
            {
                int n = 0;
                foreach (var s in subs)
                {
                    bool txt = TextSubs.Contains(s.Codec);
                    if (fmt != "mkv" && !txt) continue;   // 그림 자막은 MP4 에 넣을 수 없음
                    outA.AddRange(new[] { "-map", "0:" + s.Index, "-c:s:" + n, fmt != "mkv" ? "mov_text" : s.Codec == "mov_text" ? "srt" : "copy" }); n++;
                }
            }
            p.Copied = copyV && (copyA || auds.Count == 0);
            if (fmt == "mp4" || fmt == "mov") outA.AddRange(new[] { "-movflags", "+faststart" });
            outA.AddRange(new[] { "-max_muxing_queue_size", "4096" });
            if (sizeMode)
            {
                // 2패스: 첫 번째는 소리 없이 재기만
                string log = Path.Combine(work, "pass");
                var first = new List<string>(a0);
                if (o.N("end") != null && trim) first.AddRange(new[] { "-t", Fmt.N(en - st) });
                int vi = outA.IndexOf("-c:v"), mi = outA.IndexOf("-map", outA.IndexOf("-c:v") + 1);
                if (outA.Contains("-filter_complex")) { int f = outA.IndexOf("-filter_complex"); first.AddRange(outA.GetRange(f, 2)); }
                first.Add("-map"); first.Add(map ?? "0:" + v.Index);
                if (map != "[v]") { first.Add("-vf"); first.Add(string.Join(",", vf)); }
                int e2 = outA.FindIndex(vi, x => x == "-map" || x == "-movflags" || x == "-max_muxing_queue_size");
                first.AddRange(outA.GetRange(vi, e2 - vi));
                bool x265 = codec == "hevc";
                Func<int, string[]> pass = n => x265 ? new[] { "-x265-params", "log-level=error:pass=" + n + ":stats=pass.log" } : new[] { "-pass", n.ToString(), "-passlogfile", log };
                first.AddRange(pass(1)); if (still) { first.Add("-t"); first.Add(Fmt.N(p.Length)); }
                first.AddRange(new[] { "-an", "-f", "null", "-" });
                p.Passes.Add(first); outA.AddRange(pass(2)); p.VideoKbps = target;
            }
            p.Passes.Add(a0.Concat(outA).Concat(new[] { p.Out }).ToList());
            return p;
        }

        const string Tone = "zscale=t=linear:npl=203,format=gbrpf32le,zscale=p=bt709,tonemap=hable:desat=0,zscale=t=bt709:m=bt709:r=tv,format=yuv420p";

        static IEnumerable<string> Quality(string enc, int q, int w, int h, double fps)
        {
            string S(params int[] v) => v[q].ToString();
            switch (enc)
            {
                case "libx264": return new[] { "-preset", "medium", "-crf", S(18, 21, 26) };
                case "libx265": return new[] { "-preset", "medium", "-crf", S(20, 24, 29), "-x265-params", "log-level=error" };
                case "libsvtav1": return new[] { "-preset", "7", "-crf", S(25, 32, 42) };
                case "libvpx-vp9": return new[] { "-crf", S(27, 32, 40), "-b:v", "0", "-row-mt", "1", "-deadline", "good", "-cpu-used", "3", "-tile-columns", w >= 1900 ? "2" : "1" };
                case "mpeg4": case "wmv2": return new[] { "-q:v", S(2, 4, 8) };
                case "h264_nvenc": case "hevc_nvenc": case "av1_nvenc": return new[] { "-preset", "p5", "-tune", "hq", "-rc", "vbr", "-cq", enc[0] == 'a' ? S(27, 33, 41) : enc[1] == 'e' ? S(21, 25, 31) : S(19, 23, 28), "-b:v", "0" };
                case "h264_qsv": case "hevc_qsv": case "av1_qsv": return new[] { "-preset", "slow", "-global_quality", S(19, 23, 29) };
                case "h264_amf": return new[] { "-usage", "transcoding", "-quality", "quality", "-rc", "cqp", "-qp_i", S(18, 21, 26), "-qp_p", S(20, 23, 28), "-qp_b", S(22, 25, 30) };
                case "hevc_amf": return new[] { "-usage", "transcoding", "-quality", "quality", "-rc", "cqp", "-qp_i", S(20, 23, 28), "-qp_p", S(22, 25, 30) };
                default: // av1_amf
                    int k = (int)Math.Max(800, w * (double)h * Math.Max(24, Math.Min(60, fps)) * new[] { 0.10, 0.06, 0.03 }[q] / 1000);
                    return new[] { "-usage", "transcoding", "-quality", "quality", "-b:v", k + "k", "-maxrate", k * 2 + "k" };
            }
        }

        static void AFilters(Media m, Opt o, string enc, List<string> r)
        {
            var af = new List<string>(); int rate = o.I("rate") > 0 ? o.I("rate") : m.Audio.Rate;
            if (enc == "libopus") rate = 48000;
            if (o.B("loud")) { af.Add("loudnorm=I=-14:TP=-1.5:LRA=11"); }
            if (enc == "libopus" && o.I("ch") == 0 && m.Audio.Ch > 2) af.Add("aformat=channel_layouts=7.1|5.1|stereo");
            if (af.Count > 0) { r.Add("-af"); r.Add(string.Join(",", af)); }
            if (o.I("ch") > 0) { r.Add("-ac"); r.Add(o.I("ch").ToString()); }
            if ((o.I("rate") > 0 || o.B("loud") && rate > 0) ) { r.Add("-ar"); r.Add(((enc == "libmp3lame" || enc == "aac" || enc == "wmav2" || enc == "ac3") && rate > 48000 ? 48000 : rate).ToString()); }
        }

        static void Audio(Media m, Opt o, string fmt, bool trim, Plan p, List<string> r)
        {
            var a = m.Audio;
            r.Add("-map"); r.Add("0:" + a.Index);
            bool cover = m.Cover != null && (fmt == "mp3" || fmt == "m4a" || fmt == "flac" || fmt == "alac") && (m.Cover.Codec == "mjpeg" || m.Cover.Codec == "png");
            if (cover) r.AddRange(new[] { "-map", "0:" + m.Cover.Index, "-c:v", "copy", "-disposition:v:0", "attached_pic" }); else r.Add("-vn");
            r.Add("-sn"); r.Add("-dn");
            bool copy = o.B("copy") && !trim && !o.B("loud") && o.I("rate") == 0 && o.I("ch") == 0 && o.I("kbps") == 0 && AOk[fmt].Contains(a.Codec);
            int k = o.I("kbps");
            if (copy) { r.AddRange(new[] { "-c:a", "copy" }); p.Copied = true; }
            else
            {
                bool deep = a.Bits > 16 || a.Codec.StartsWith("pcm_") && !a.Codec.Contains("16") && !a.Codec.Contains("8");
                string enc = fmt == "mp3" ? "libmp3lame" : fmt == "m4a" ? "aac" : fmt == "ogg" ? "libvorbis" : fmt == "opus" ? "libopus" : fmt == "flac" ? "flac" : fmt == "alac" ? "alac" : fmt == "wma" ? "wmav2" : fmt == "ac3" ? "ac3" : fmt == "aiff" ? (deep ? "pcm_s24be" : "pcm_s16be") : deep ? "pcm_s24le" : "pcm_s16le";
                r.Add("-c:a"); r.Add(enc);
                if (!Fmt.Lossless(fmt))
                {
                    if (k == 0 && fmt == "mp3") r.AddRange(new[] { "-q:a", "0" });
                    else if (k == 0 && fmt == "ogg") r.AddRange(new[] { "-q:a", "7" });
                    else { r.Add("-b:a"); r.Add((k > 0 ? k : fmt == "m4a" ? 256 : fmt == "opus" ? 192 : fmt == "ac3" ? 448 : 192) + "k"); }
                }
                AFilters(m, o, enc, r);
            }
            if (fmt == "mp3") r.AddRange(new[] { "-id3v2_version", "3" });
            if (fmt == "aiff") r.AddRange(new[] { "-write_id3v2", "1" });
            if (fmt == "m4a" || fmt == "alac") r.AddRange(new[] { "-movflags", "+faststart", "-f", "ipod" });
            p.Note = Fmt.CvAudio.First(x => x.id == fmt).name + (copy ? " " + I18n.T("(그대로)") : k > 0 && !Fmt.Lossless(fmt) ? " " + k + "k" : "");
        }

        /// <summary>한 파일을 변환하고 저장 위치에 놓음</summary>
        public static string Run(string file, Opt o, string work, string target, Fetch.Report rep, Action<string> detail, CancellationToken ct)
        {
            var m = Media.Probe(file, ct);
            string b = Path.GetFileNameWithoutExtension(file), fmt = o.S("fmt", "mp3");
            var hw = !Fmt.IsAudio(fmt) && fmt != "gif" && o.S("enc", "auto") != "cpu" ? Hw.Available(ct) : new List<string>();
            int kb = 0; int mb = o.I("targetmb");
            bool sizeMode = mb > 0 && (fmt == "mp4" || fmt == "mkv" || fmt == "mov");
            if (sizeMode)
            {
                double st = o.N("start") ?? 0, len = Math.Min(o.N("end") ?? m.Duration, m.Duration) - st;
                if (len <= 0) throw new UserError("파일 길이를 알 수 없어 목표 크기에 맞출 수 없습니다.");
                double tot = mb * 8.0 * 1024 * 0.965 * 1.024 / len; kb = (int)(tot - (m.Audio == null ? 0 : o.I("kbps") > 0 ? o.I("kbps") : tot < 430 ? 64 : 128));
                if (kb < 60) throw new UserError(I18n.F("{0} MB 로는 이 길이를 담을 수 없습니다. 더 크게 정하거나 구간을 줄이세요.", mb));
            }
            for (int tryN = 0; ; tryN++)
            {
                var p = Build(m, o, work, b, hw, kb);
                detail?.Invoke(p.Note);
                // CPU 로 영상을 인코딩할 때만 우선순위를 낮춤 (음원 · 그대로 옮기기 · GPU 는 가벼운데, 낮추면 PC 가 바쁠 때 한참 굶음)
                bool heavy = !Fmt.IsAudio(fmt) && !p.Hardware && !p.Copied;
                var err = new StringBuilder(); int code = 0;
                for (int i = 0; i < p.Passes.Count && code == 0; i++)
                {
                    double sec = 0; int idx = i;
                    code = Proc.Run(Tools.Path_(Tool.Ffmpeg), p.Passes[i], work, l =>
                    {
                        int e = l.IndexOf('='); if (e < 0) return;
                        string k = l.Substring(0, e), val = l.Substring(e + 1).Trim();
                        if (k == "out_time_us" && double.TryParse(val, NumberStyles.Any, CultureInfo.InvariantCulture, out var us)) sec = Math.Max(sec, us / 1e6);
                        else if (k == "speed" && double.TryParse(val.TrimEnd('x'), NumberStyles.Any, CultureInfo.InvariantCulture, out var sp))
                        {
                            double f = p.Length > 0 ? Math.Min(0.995, (idx + sec / p.Length) / p.Passes.Count) : -1;
                            rep(f, -sp, p.Length > 0 && sp > 0.01 ? Math.Max(0, (p.Length - sec) + (p.Passes.Count - 1 - idx) * p.Length) / sp : -1, p.Copied ? "옮겨 담는 중" : "변환 중");
                        }
                    }, l => { lock (err) if (err.Length < 20000) err.AppendLine(l); }, ct, heavy && Kit.GetBool("cv.low", true));
                }
                bool ok = code == 0 && File.Exists(p.Out) && new FileInfo(p.Out).Length > 0;
                if (ok && sizeMode && new FileInfo(p.Out).Length > mb * 1048576L && tryN < 2)
                {
                    kb = (int)(kb * (mb * 1048576.0 / new FileInfo(p.Out).Length) * 0.97); if (kb < 40) throw new UserError(I18n.F("{0} MB 로는 이 길이를 담을 수 없습니다. 더 크게 정하거나 구간을 줄이세요.", mb));
                    continue;
                }
                if (ok) return Files.Publish(new[] { p.Out }, b, target)[0];
                string e1 = err.ToString();
                if (Regex.IsMatch(e1, "No space left", RegexOptions.IgnoreCase)) throw new UserError("저장할 드라이브에 남은 공간이 없습니다.", e1);
                // GPU 가 거절하면 CPU 로, 그대로 옮기기가 안 되면 다시 인코딩해서 한 번 더
                if (p.Hardware) { Kit.Log("GPU 변환 실패 → CPU 로 다시 (코드 " + code + ")"); hw = new List<string>(); continue; }
                if (p.Copied || p.Note.Contains(I18n.T("(그대로)"))) { o = o.Copy().Set("copy", false); continue; }
                throw new UserError(I18n.F("변환하지 못했습니다 (코드 {0}). 줄을 두 번 누르면 자세한 내용이 나옵니다.", code), e1);
            }
        }
    }
}
