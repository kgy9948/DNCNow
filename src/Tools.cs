// 외부 도구: yt-dlp(다운로드) · FFmpeg(변환) · Deno(유튜브에 필요한 JavaScript 실행기)
//  · 공식 GitHub 릴리스에서만 받고, 같은 릴리스의 SHA-256 목록과 맞을 때만 설치
//  · 설치 위치: %LOCALAPPDATA%\NAMU.LABS\DNCNow\tools (포터블은 data\tools)
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NowKit;

namespace DNCNow
{
    public enum Tool { YtDlp, Ffmpeg, Deno }

    public static class Tools
    {
        public static readonly Tool[] All = { Tool.YtDlp, Tool.Ffmpeg, Tool.Deno };
        public static string Name(Tool t) => t == Tool.YtDlp ? "yt-dlp" : t == Tool.Ffmpeg ? "FFmpeg" : "Deno";
        public static string What(Tool t) => t == Tool.YtDlp ? "링크에서 영상 · 음원을 받습니다 (유튜브 등 1,000곳이 넘는 사이트)" : t == Tool.Ffmpeg ? "형식을 바꾸고, 영상과 소리를 하나로 합칩니다" : "유튜브의 화질 목록을 빠짐없이 읽는 데 필요합니다";
        public static string Licence(Tool t) => t == Tool.YtDlp ? "Unlicense" : t == Tool.Ffmpeg ? "GPL-3.0" : "MIT";
        public static string Home(Tool t) => t == Tool.YtDlp ? "https://github.com/yt-dlp/yt-dlp" : t == Tool.Ffmpeg ? "https://github.com/BtbN/FFmpeg-Builds" : "https://github.com/denoland/deno";
        public static int SizeMb(Tool t) => t == Tool.YtDlp ? 25 : t == Tool.Ffmpeg ? 90 : 43;

        static string _root;
        public static string Root => _root ?? (_root = Kit.Portable ? Path.Combine(Kit.DataDir, "tools") : Path.Combine(Kit.Moved(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Kit.Meta.Name), "tools"));
        static string Dir(Tool t) => Path.Combine(Root, t == Tool.YtDlp ? "yt-dlp" : t == Tool.Ffmpeg ? "ffmpeg" : "deno");
        static string Exe(Tool t) => Path.Combine(Dir(t), t == Tool.YtDlp ? "yt-dlp.exe" : t == Tool.Ffmpeg ? "ffmpeg.exe" : "deno.exe");

        public static bool Managed(Tool t) => File.Exists(Exe(t));
        static string _sysFf, _sysJs; static bool _looked;
        static void Look() { if (_looked) return; _sysFf = Proc.Which("ffmpeg.exe", "ffprobe.exe"); _sysJs = Proc.Which("deno.exe") ?? Proc.Which("node.exe"); _looked = true; }
        /// <summary>쓸 실행 파일 (앱이 받은 것 → PC 에 이미 있는 것 → 없으면 null). yt-dlp 는 업데이트를 맡기 위해 앱이 받은 것만</summary>
        public static string Path_(Tool t)
        {
            if (Managed(t)) return Exe(t);
            Look();
            return t == Tool.Ffmpeg ? _sysFf : t == Tool.Deno ? _sysJs : null;
        }
        public static string Ffprobe { get { var f = Path_(Tool.Ffmpeg); return f == null ? null : Path.Combine(Path.GetDirectoryName(f), "ffprobe.exe"); } }
        public static bool Have(Tool t) => Path_(t) != null;
        public static List<Tool> Missing => All.Where(t => !Have(t)).ToList();
        public static void Need(params Tool[] ts)
        {
            foreach (var t in ts) if (!Have(t)) throw new UserError(I18n.F("{0} 이(가) 필요합니다. '도구' 에서 받아 주세요.", Name(t)));
        }

        // ── 버전 ──
        static string VerFile(Tool t) => Path.Combine(Dir(t), "dncnow-version.txt");
        public static string Version(Tool t) { try { return Managed(t) && File.Exists(VerFile(t)) ? File.ReadAllLines(VerFile(t))[0].Trim() : null; } catch { return null; } }
        public static string NewVersion(Tool t) { var v = Kit.Get("tool.new." + t); return !string.IsNullOrEmpty(v) && Managed(t) && v != Version(t) ? v : null; }

        // ── 받기 ──
        static HttpClient _http;
        static HttpClient Http
        {
            get
            {
                if (_http != null) return _http;
                System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12;
                var h = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true }) { Timeout = Timeout.InfiniteTimeSpan };
                h.DefaultRequestHeaders.UserAgent.ParseAdd("DropIn");
                return _http = h;
            }
        }
        static string YtRepo => Labs.On("nightly") ? "yt-dlp/yt-dlp-nightly-builds" : "yt-dlp/yt-dlp";

        static async Task<string> Text(string url, CancellationToken ct)
        {
            using (var c = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                c.CancelAfter(30000);
                try { using (var r = await Http.GetAsync(url, c.Token).ConfigureAwait(false)) { r.EnsureSuccessStatusCode(); return await r.Content.ReadAsStringAsync().ConfigureAwait(false); } }
                catch (Exception ex) when (!ct.IsCancellationRequested) { throw new UserError("도구 배포처에 연결하지 못했습니다. 인터넷 연결을 확인하세요.", ex.GetBaseException().Message); }
            }
        }
        /// <summary>releases/latest 가 가리키는 태그 (GitHub API 를 쓰지 않아 요청 한도와 무관)</summary>
        static async Task<string> LatestTag(string repo, CancellationToken ct)
        {
            using (var c = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                c.CancelAfter(30000);
                try
                {
                    using (var r = await Http.SendAsync(new HttpRequestMessage(HttpMethod.Head, "https://github.com/" + repo + "/releases/latest"), c.Token).ConfigureAwait(false))
                    {
                        r.EnsureSuccessStatusCode();
                        var m = Regex.Match(r.RequestMessage.RequestUri.AbsolutePath, @"/releases/tag/([\w.\-]+)$");
                        if (m.Success) return m.Groups[1].Value;
                    }
                }
                catch (Exception ex) when (!ct.IsCancellationRequested) { throw new UserError("도구 배포처에 연결하지 못했습니다. 인터넷 연결을 확인하세요.", ex.GetBaseException().Message); }
            }
            throw new UserError("도구의 최신 버전을 찾지 못했습니다.");
        }

        sealed class Pack { public string Ver, Url, Sha; }
        static async Task<Pack> Resolve(Tool t, CancellationToken ct)
        {
            if (t == Tool.YtDlp)
            {
                string tag = await LatestTag(YtRepo, ct).ConfigureAwait(false), b = "https://github.com/" + YtRepo + "/releases/download/" + tag + "/";
                var m = Regex.Match(await Text(b + "SHA2-256SUMS", ct).ConfigureAwait(false), @"^([0-9a-f]{64})\s+\*?yt-dlp_win\.zip\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase);
                if (!m.Success) throw new UserError("도구의 확인 값(SHA-256)을 찾지 못했습니다.");
                return new Pack { Ver = tag, Url = b + "yt-dlp_win.zip", Sha = m.Groups[1].Value };
            }
            if (t == Tool.Deno)
            {
                string tag = await LatestTag("denoland/deno", ct).ConfigureAwait(false), u = "https://github.com/denoland/deno/releases/download/" + tag + "/deno-x86_64-pc-windows-msvc.zip";
                var m = Regex.Match(await Text(u + ".sha256sum", ct).ConfigureAwait(false), @"\b[0-9a-fA-F]{64}\b");
                if (!m.Success) throw new UserError("도구의 확인 값(SHA-256)을 찾지 못했습니다.");
                return new Pack { Ver = tag.TrimStart('v'), Url = u, Sha = m.Value };
            }
            {
                // FFmpeg: 정식 가지(n9.1 …) 중 가장 높은 것의 공유 라이브러리 빌드 (ffmpeg.exe + ffprobe.exe 가 DLL 을 함께 써서 작음)
                const string b = "https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/";
                var best = Regex.Matches(await Text(b + "checksums.sha256", ct).ConfigureAwait(false), @"^([0-9a-f]{64})\s+\*?(ffmpeg-n(\d+\.\d+)-latest-win64-gpl-shared-\3\.zip)\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)
                    .Cast<Match>().OrderByDescending(x => new Version(x.Groups[3].Value)).FirstOrDefault();
                if (best == null) throw new UserError("도구의 확인 값(SHA-256)을 찾지 못했습니다.");
                return new Pack { Ver = best.Groups[3].Value + " (" + best.Groups[1].Value.Substring(0, 8) + ")", Url = b + best.Groups[2].Value, Sha = best.Groups[1].Value };
            }
        }

        static async Task Fetch(string url, string file, Action<double, string> prog, string name, CancellationToken ct)
        {
            try
            {
                using (var r = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
                {
                    r.EnsureSuccessStatusCode();
                    long total = r.Content.Headers.ContentLength ?? 0, got = 0; var buf = new byte[1 << 17]; int last = 0;
                    using (var s = await r.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (var f = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.None))
                        while (true)
                        {
                            // 60초 동안 한 바이트도 안 오면 멈춘 것으로 봄
                            var rd = s.ReadAsync(buf, 0, buf.Length, ct);
                            if (await Task.WhenAny(rd, Task.Delay(60000, ct)).ConfigureAwait(false) != rd) { ct.ThrowIfCancellationRequested(); throw new IOException("timeout"); }
                            int n = await rd.ConfigureAwait(false);
                            if (n == 0) break;
                            f.Write(buf, 0, n); got += n;
                            if (Environment.TickCount - last > 120) { last = Environment.TickCount; prog?.Invoke(total > 0 ? (double)got / total : -1, I18n.F("{0} 받는 중… {1} / {2}", name, Kit.Size(got), Kit.Size(total))); }
                        }
                    if (total > 0 && got != total) throw new IOException("incomplete");
                }
            }
            catch (Exception ex) when (!(ex is OperationCanceledException) || !ct.IsCancellationRequested) { throw new UserError(I18n.F("{0} 을(를) 받지 못했습니다. 인터넷 연결을 확인하고 다시 시도하세요.", name), ex.GetBaseException().Message); }
        }

        static string Sha(string file) { using (var h = SHA256.Create()) using (var f = File.OpenRead(file)) return BitConverter.ToString(h.ComputeHash(f)).Replace("-", ""); }

        static readonly SemaphoreSlim One = new SemaphoreSlim(1, 1);
        /// <summary>받아서 확인하고 설치 (업데이트도 같은 길)</summary>
        public static async Task Install(Tool t, Action<double, string> prog, CancellationToken ct)
        {
            await One.WaitAsync(ct).ConfigureAwait(false);
            string name = Name(t), dir = Dir(t), stage = dir + ".new", zip = Path.Combine(Root, t + ".zip.part");
            try
            {
                Directory.CreateDirectory(Root);
                Pack p = null;
                for (int tryN = 0; ; tryN++)
                {
                    prog?.Invoke(0, I18n.F("{0} 최신 버전 확인 중…", name));
                    p = await Resolve(t, ct).ConfigureAwait(false);
                    await Fetch(p.Url, zip, prog, name, ct).ConfigureAwait(false);
                    prog?.Invoke(1, I18n.F("{0} 확인 중… (SHA-256)", name));
                    string got = Sha(zip);
                    if (string.Equals(got, p.Sha, StringComparison.OrdinalIgnoreCase)) break;
                    File.Delete(zip);
                    Kit.Log(name + " SHA-256 불일치: " + got);
                    if (tryN >= 1) throw new UserError(I18n.F("{0} 파일이 배포처의 확인 값(SHA-256)과 달라 설치하지 않았습니다. 잠시 뒤 다시 시도하세요.", name));   // 매일 새로 올라오는 순간일 수 있어 한 번은 다시
                }
                prog?.Invoke(1, I18n.F("{0} 푸는 중…", name));
                Files.Drop(stage); Directory.CreateDirectory(stage);
                using (var z = ZipFile.OpenRead(zip))
                    foreach (var e in z.Entries)
                    {
                        ct.ThrowIfCancellationRequested();
                        string rel = e.FullName.Replace('\\', '/');
                        if (rel.EndsWith("/")) continue;
                        if (t == Tool.Ffmpeg)
                        {
                            // 맨 위 폴더를 벗기고 bin 의 실행 파일 · DLL 과 라이선스만 (ffplay 는 쓰지 않음)
                            if (rel.EndsWith("/LICENSE.txt")) rel = "LICENSE.txt";
                            else if (rel.Contains("/bin/") && !rel.EndsWith("ffplay.exe")) rel = Path.GetFileName(rel);
                            else continue;
                        }
                        string to = Path.GetFullPath(Path.Combine(stage, rel));
                        if (!to.StartsWith(Path.GetFullPath(stage) + "\\", StringComparison.OrdinalIgnoreCase)) throw new UserError("압축 파일의 경로가 올바르지 않습니다.");
                        Directory.CreateDirectory(Path.GetDirectoryName(to));
                        e.ExtractToFile(to, true);
                    }
                if (!File.Exists(Path.Combine(stage, Path.GetFileName(Exe(t))))) throw new UserError(I18n.F("{0} 압축 파일에 실행 파일이 없습니다.", name));
                File.WriteAllText(Path.Combine(stage, "dncnow-version.txt"), p.Ver + "\r\n" + p.Url + "\r\nsha256 " + p.Sha.ToLowerInvariant() + "\r\n");
                // 바꿔 끼우기 (옛 것은 새 것이 자리 잡은 뒤에 지움)
                string old = dir + ".old"; Files.Drop(old);
                if (Directory.Exists(dir)) try { Directory.Move(dir, old); } catch (Exception ex) { throw new UserError(I18n.F("{0} 을(를) 쓰는 중이라 바꾸지 못했습니다. 작업이 끝난 뒤 다시 시도하세요.", name), ex.Message); }
                try { Directory.Move(stage, dir); } catch { if (Directory.Exists(old) && !Directory.Exists(dir)) Directory.Move(old, dir); throw; }
                Files.Drop(old);
                Kit.Set("tool.new." + t, null);
                Kit.Log(name + " " + p.Ver + " 설치함");
            }
            finally { try { File.Delete(zip); } catch { } Files.Drop(stage); One.Release(); Changed?.Invoke(); }
        }
        public static event Action Changed;

        /// <summary>새 버전 확인 (받지는 않음)</summary>
        public static async Task<bool> Check(CancellationToken ct)
        {
            bool any = false;
            foreach (var t in All.Where(Managed))
            {
                var p = await Resolve(t, ct).ConfigureAwait(false);
                bool nu = p.Ver != Version(t);
                Kit.Set("tool.new." + t, nu ? p.Ver : null);
                any |= nu;
            }
            Kit.Set("tool.checked", DateTime.UtcNow.ToString("o"));
            Changed?.Invoke();
            return any;
        }
        public static bool CheckDue => Kit.GetBool("tool.autocheck", true) && (!DateTime.TryParse(Kit.Get("tool.checked"), null, System.Globalization.DateTimeStyles.RoundtripKind, out var d) || (DateTime.UtcNow - d).TotalHours > 20);
        public static void Remove(Tool t) { Files.Drop(Dir(t)); Changed?.Invoke(); }
    }
}
