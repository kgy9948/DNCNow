// 대기열: 받기 · 변환 작업, 동시에 몇 개씩, 취소 · 다시 시도, 기록 저장 (data\queue.json)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NowKit;

namespace DNCNow
{
    public enum JobState { Ready, Waiting, Running, Done, Failed, Cancelled }

    public sealed class Job
    {
        public string Id = Guid.NewGuid().ToString("N").Substring(0, 8);
        public bool Convert;
        public string Source;              // 링크 또는 파일
        public string Title = "", Site = "", Detail = "", Stage = "", Error = "", ErrorDetail = "", Key = "";
        public JobState State = JobState.Waiting;
        public double Frac, Speed, Eta = -1;
        public Opt Opt = new Opt();
        public List<string> Outputs = new List<string>();
        public string WorkDir;
        public DateTime Added = DateTime.Now;
        public Info Info;                  // 미리 읽어 둔 정보 (저장하지 않음)
        public List<Entry> Choices;        // 고르기를 기다리는 재생목록
        public string ChoiceTitle;
        internal CancellationTokenSource Cts;
        public bool Active => State == JobState.Waiting || State == JobState.Running;
        /// <summary>저장할 곳</summary>
        public string Target
        {
            get
            {
                string d = Opt.S("dir");
                if (Convert) return d.Length > 0 ? d : Path.GetDirectoryName(Source);
                if (d.Length == 0) d = Opt.DlDir;
                return Opt.S("pltitle").Length > 0 && Opt.B("plfolder") ? Path.Combine(d, Files.Safe(Opt.S("pltitle"), 80)) : d;
            }
        }
        public void Touch() => Interlocked.Increment(ref Jobs.Version);
    }

    public static class Jobs
    {
        public static int Version;
        static readonly List<Job> _all = new List<Job>();
        static readonly object Lock = new object();
        public static event Action AllDone;
        /// <summary>--shot 처럼 실제로 돌리면 안 될 때</summary>
        public static bool Frozen;

        public static List<Job> List(bool convert) { lock (Lock) return _all.Where(j => j.Convert == convert).ToList(); }
        public static int ActiveCount { get { lock (Lock) return _all.Count(j => j.Active); } }
        public static int RunningCount { get { lock (Lock) return _all.Count(j => j.State == JobState.Running); } }

        public static void Add(IEnumerable<Job> js) { lock (Lock) _all.AddRange(js); Changed(); }
        public static void AddAfter(Job after, IEnumerable<Job> js) { lock (Lock) { int i = _all.IndexOf(after); _all.InsertRange(i < 0 ? _all.Count : i + 1, js); } Changed(); }
        public static void Remove(IEnumerable<Job> js)
        {
            foreach (var j in js.ToList()) { Cancel(j); lock (Lock) _all.Remove(j); if (j.State != JobState.Running) Clean(j); }
            Changed();
        }
        static void Clean(Job j) { var w = j.WorkDir; j.WorkDir = null; if (w != null && Path.GetFileName(w).StartsWith(".dncnow-")) Files.Drop(w); }

        static bool HasPart(string w) { try { return w != null && Directory.Exists(w) && Directory.EnumerateFiles(w).Any(f => !Path.GetFileName(f).StartsWith(".") && new FileInfo(f).Length > 0); } catch { return false; } }

        public static void Cancel(Job j)
        {
            lock (Lock)
            {
                if (j.State == JobState.Running) { j.Stage = "취소하는 중"; j.Cts?.Cancel(); j.Touch(); return; }
                if (j.State != JobState.Waiting) return;
                j.State = JobState.Cancelled; j.Error = "";
            }
            Clean(j); Changed();
        }
        public static void Retry(Job j)
        {
            lock (Lock)
            {
                if (j.Active) return;
                j.State = JobState.Waiting; j.Error = j.ErrorDetail = j.Stage = ""; j.Frac = 0; j.Speed = 0; j.Eta = -1; j.Info = null; j.Choices = null; j.Outputs.Clear();
            }
            Changed();
        }
        public static void CancelAll() { foreach (var j in List(false).Concat(List(true)).Where(x => x.Active)) Cancel(j); }

        static void Changed() { Interlocked.Increment(ref Version); SaveSoon(); Pump(); }

        // ── 돌리기 ──
        public static void Pump()
        {
            if (Frozen) return;
            lock (Lock)
            {
                foreach (bool cv in new[] { false, true })
                {
                    int max = (int)Math.Max(1, Math.Min(6, Kit.GetNum(cv ? "cv.parallel" : "dl.parallel", cv ? 1 : 2)));
                    int run = _all.Count(j => j.Convert == cv && j.State == JobState.Running);
                    foreach (var j in _all.Where(j => j.Convert == cv && j.State == JobState.Waiting).Take(Math.Max(0, max - run)).ToList())
                    {
                        j.State = JobState.Running; j.Cts = new CancellationTokenSource(); j.Stage = cv ? "준비 중" : "정보 읽는 중";
                        var x = j; Task.Factory.StartNew(() => Work(x), TaskCreationOptions.LongRunning);
                    }
                }
            }
        }

        static void Work(Job j)
        {
            var st = JobState.Failed; int last = 0;
            Fetch.Report rep = (f, sp, eta, stage) =>
            {
                j.Frac = f >= 0 ? f : j.Frac; j.Speed = sp; j.Eta = eta; if (!j.Cts.IsCancellationRequested) j.Stage = stage;
                if (Environment.TickCount - last > 100 || f < 0) { last = Environment.TickCount; j.Touch(); }
            };
            try { st = Execute(j, rep) ? JobState.Done : JobState.Ready; j.Frac = 1; }
            catch (OperationCanceledException) { st = JobState.Cancelled; }
            catch (UserError ex) { j.Error = ex.Message; j.ErrorDetail = ex.Detail ?? ""; }
            catch (Exception ex)
            {
                var b = ex.GetBaseException();
                j.Error = b is IOException && (b.HResult & 0xFFFF) == 112 ? "저장할 드라이브에 남은 공간이 없습니다." : b is UnauthorizedAccessException ? "저장 위치에 쓸 수 없습니다. 다른 폴더를 고르세요." : b.Message;
                j.ErrorDetail = b.GetType().Name + ": " + b.Message;
            }
            if (st == JobState.Failed && j.Cts.IsCancellationRequested) st = JobState.Cancelled;
            // 받다가 실패한 것은 이어받을 수 있게 작업 폴더를 남김 (다시 시도하면 이어서, 목록에서 지우면 함께 지움)
            if (st != JobState.Failed || j.Convert || !HasPart(j.WorkDir)) Clean(j);
            // 기록에는 주소 · 파일 이름을 남기지 않음 (버그 리포트에 들어갈 수 있으므로)
            Kit.Log((j.Convert ? "변환 " : "받기 ") + (j.Convert ? j.Opt.S("fmt") : j.Site.Length > 0 ? j.Site : Fetch.Host(j.Source)) + " → " + st + (st == JobState.Failed ? ": " + j.Error : ""));
            bool gone, idle;
            lock (Lock) { j.State = st; if (st != JobState.Failed) { j.Error = ""; } j.Stage = ""; j.Speed = 0; j.Eta = -1; j.Info = null; gone = !_all.Contains(j); idle = !_all.Any(x => x.Active); }
            if (gone) Clean(j);
            Changed();
            if (idle && st != JobState.Cancelled) AllDone?.Invoke();
        }

        /// <summary>true = 끝남, false = 재생목록이라 고르기를 기다림</summary>
        static bool Execute(Job j, Fetch.Report rep)
        {
            var ct = j.Cts.Token;
            if (j.Convert)
            {
                if (!File.Exists(j.Source)) throw new UserError("파일을 찾지 못했습니다. 옮겼거나 지웠을 수 있습니다.");
                j.WorkDir = Files.Work(j.Target, j.Id); SaveSoon();
                j.Outputs = new List<string> { Conv.Run(j.Source, j.Opt, j.WorkDir, j.Target, rep, d => j.Detail = d, ct) };
                return true;
            }
            Tools.Need(Tool.YtDlp, Tool.Ffmpeg);
            bool wantAll = j.Opt.B("playlist") && !j.Opt.B("single");
            j.WorkDir = Files.Work(j.Target, j.Id); SaveSoon();
            var inf = j.Info ?? Fetch.Read(j.Source, wantAll, j.WorkDir, ct);
            j.Site = inf.Site; if (inf.Title.Length > 0) j.Title = inf.Title; j.Touch();
            if (inf.IsPlaylist)
            {
                if (inf.Entries == null) j.Opt = j.Opt.Copy().Set("multi", true).Set("pltitle", inf.Title);
                else if (wantAll || inf.Entries.Count == 1)
                {
                    int n = Expand(j, inf.Title, inf.Entries);
                    j.Detail = I18n.F("재생목록 {0}개", n);
                    return true;
                }
                else { j.Choices = inf.Entries; j.ChoiceTitle = inf.Title; j.Detail = I18n.F("재생목록 {0}개", inf.Entries.Count); return false; }
            }
            j.Key = inf.Site + " " + inf.Id;
            j.Outputs = Fetch.Download(j.Opt, inf, j.Source, j.WorkDir, j.Target, rep, d => j.Detail = d, ct);
            if (j.Opt.B("skipdone")) Archive.Add(j.Key);
            return true;
        }

        /// <summary>재생목록에서 고른 것들을 대기열에 (순서 번호 · 폴더 이름 포함)</summary>
        public static int Expand(Job j, string title, List<Entry> es)
        {
            bool one = es.Count == 1;
            var had = j.Opt.B("skipdone") ? Archive.Load() : null;
            var js = es.Where(e => had == null || !had.Contains(e.Key)).Select(e => new Job
            {
                Source = e.Url, Title = e.Title, Site = j.Site,
                Opt = j.Opt.Copy().Set("single", true).Set("pltitle", one || title.Length == 0 ? null : title).Set("plindex", one ? (object)null : (double)e.Index),
            }).ToList();
            AddAfter(j, js);
            return js.Count;
        }

        // ── 기록 저장 ──
        static string FileName => Path.Combine(Kit.DataDir, "queue.json");
        static Timer _save;
        static void SaveSoon() { if (Frozen) return; lock (Lock) { if (_save == null) _save = new Timer(_ => Save(), null, 700, Timeout.Infinite); else _save.Change(700, Timeout.Infinite); } }
        static readonly object SaveLock = new object();
        public static void Save()
        {
            if (Frozen) return;
            List<object> l;
            lock (Lock)
            {
                // 끝난 기록은 최근 300개까지
                var old = _all.Where(j => !j.Active && j.State != JobState.Ready).ToList();
                foreach (var j in old.Take(Math.Max(0, old.Count - 300))) if (j.WorkDir == null) _all.Remove(j);
                l = _all.Select(j => (object)new Dictionary<string, object>
                {
                    ["id"] = j.Id, ["convert"] = j.Convert, ["source"] = j.Source, ["title"] = j.Title, ["site"] = j.Site, ["detail"] = j.Detail, ["error"] = j.Error, ["errdetail"] = j.ErrorDetail, ["state"] = j.State.ToString(),
                    ["opt"] = j.Opt.D, ["outputs"] = j.Outputs.Cast<object>().ToList(), ["work"] = j.WorkDir, ["added"] = j.Added.ToString("o"),
                }).ToList();
            }
            lock (SaveLock)
                try { string t = FileName + ".tmp"; File.WriteAllText(t, MiniJson.Write(l), new UTF8Encoding(false)); if (File.Exists(FileName)) File.Replace(t, FileName, null); else File.Move(t, FileName); }
                catch (Exception ex) { Kit.Log("대기열 저장 실패: " + ex.Message); }
        }
        public static void Load()
        {
            try
            {
                if (!File.Exists(FileName)) return;
                foreach (var d in (MiniJson.Arr(MiniJson.Parse(File.ReadAllText(FileName, Encoding.UTF8))) ?? new List<object>()).Select(MiniJson.Obj).Where(x => x != null))
                {
                    var j = new Job
                    {
                        Id = MiniJson.Str(d, "id") ?? Guid.NewGuid().ToString("N").Substring(0, 8), Convert = MiniJson.Bool(d, false, "convert"), Source = MiniJson.Str(d, "source") ?? "", Title = MiniJson.Str(d, "title") ?? "", Site = MiniJson.Str(d, "site") ?? "",
                        Detail = MiniJson.Str(d, "detail") ?? "", Error = MiniJson.Str(d, "error") ?? "", ErrorDetail = MiniJson.Str(d, "errdetail") ?? "", WorkDir = MiniJson.Str(d, "work"), Opt = new Opt(MiniJson.Obj(MiniJson.Get(d, "opt"))),
                        Outputs = (MiniJson.Arr(MiniJson.Get(d, "outputs")) ?? new List<object>()).OfType<string>().ToList(),
                    };
                    Enum.TryParse(MiniJson.Str(d, "state"), out j.State);
                    if (DateTime.TryParse(MiniJson.Str(d, "added"), null, DateTimeStyles.RoundtripKind, out var a)) j.Added = a;
                    if (j.Active) { j.State = JobState.Failed; j.Error = "앱이 꺼져 멈췄습니다. '다시 시도' 를 누르면 이어서 받습니다."; j.ErrorDetail = ""; if (j.Convert) { Clean(j); j.Error = "앱이 꺼져 멈췄습니다."; } }
                    if (j.State == JobState.Ready && !j.Convert) { j.State = JobState.Cancelled; Clean(j); }   // 고르던 재생목록
                    _all.Add(j);
                }
                Interlocked.Increment(ref Version);
            }
            catch (Exception ex) { Kit.Log("대기열 읽기 실패: " + ex.Message); }
        }
        /// <summary>앱을 끝낼 때: 돌던 것을 멈추고 저장</summary>
        public static void Shutdown()
        {
            if (Frozen) return;
            Save(); Frozen = true;
            // 받던 것은 이어받을 수 있게 작업 폴더를 그대로 둠 (도구는 앱과 함께 꺼짐). 변환은 이어 할 수 없으므로 멈추고 치움
            var cv = List(true).Where(x => x.State == JobState.Running).ToList();
            foreach (var j in cv) j.Cts?.Cancel();
            for (int i = 0; i < 40 && cv.Any(j => j.State == JobState.Running); i++) Thread.Sleep(50);
        }
    }

    /// <summary>실험실 › 이미 받은 것 건너뛰기: 받은 영상의 사이트 + ID 만 기억</summary>
    public static class Archive
    {
        static string F => Path.Combine(Kit.DataDir, "downloaded.txt");
        static readonly object L = new object();
        public static HashSet<string> Load() { lock (L) try { return File.Exists(F) ? new HashSet<string>(File.ReadAllLines(F)) : new HashSet<string>(); } catch { return new HashSet<string>(); } }
        public static void Add(string key) { lock (L) try { if (!Load().Contains(key)) File.AppendAllText(F, key + Environment.NewLine); } catch { } }
        public static void Clear() { lock (L) try { File.Delete(F); } catch { } }
    }
}
