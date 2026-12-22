// 외부 도구 실행: 인자는 하나씩 Windows 규칙대로 따옴표 처리 (셸을 거치지 않음), 자식까지 작업 개체(Job)로 묶어 취소 · 앱 종료 때 함께 끝냄
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace DNCNow
{
    /// <summary>사용자에게 그대로 보여 줄 오류 (한국어 원문 → 화면에서 번역)</summary>
    public sealed class UserError : Exception
    {
        public readonly string Detail;
        public UserError(string msg, string detail = null) : base(msg) { Detail = detail; }
    }

    public static class Proc
    {
        /// <summary>CommandLineToArgvW · MSVC 규칙대로 한 인자를 감쌈 (따옴표 · 끝의 \ 까지 정확히)</summary>
        public static string Quote(string a)
        {
            if (a == null) a = "";
            if (a.IndexOf('\0') >= 0) throw new UserError("이름에 쓸 수 없는 글자가 있습니다.");
            if (a.Length > 0 && a.IndexOfAny(new[] { ' ', '\t', '\n', '\r', '\v', '"' }) < 0) return a;
            var sb = new StringBuilder("\"");
            int bs = 0;
            foreach (char c in a)
            {
                if (c == '\\') { bs++; continue; }
                if (c == '"') { sb.Append('\\', bs * 2 + 1).Append('"'); bs = 0; continue; }
                sb.Append('\\', bs).Append(c); bs = 0;
            }
            return sb.Append('\\', bs * 2).Append('"').ToString();
        }
        public static string Join(IEnumerable<string> args) => string.Join(" ", args.Select(Quote));

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateJobObject(IntPtr sa, string name);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr proc);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool TerminateJobObject(IntPtr job, uint code);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetInformationJobObject(IntPtr job, int cls, ref EXT info, int size);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [StructLayout(LayoutKind.Sequential)] struct BASIC { public long A, B; public uint LimitFlags; public UIntPtr Min, Max; public uint Active; public UIntPtr Affinity; public uint Priority, Sched; }
        [StructLayout(LayoutKind.Sequential)] struct IOC { public ulong A, B, C, D, E, F; }
        [StructLayout(LayoutKind.Sequential)] struct EXT { public BASIC Basic; public IOC Io; public UIntPtr PM, JM, PPM, PJM; }

        static IntPtr NewJob()
        {
            var j = CreateJobObject(IntPtr.Zero, null);
            if (j == IntPtr.Zero) return j;
            var e = new EXT(); e.Basic.LimitFlags = 0x2000;   // KILL_ON_JOB_CLOSE: DNCNow 가 갑자기 꺼져도 도구가 남지 않음
            SetInformationJobObject(j, 9, ref e, Marshal.SizeOf(typeof(EXT)));
            return j;
        }

        /// <summary>실행하고 끝날 때까지 기다림. 취소하면 자식까지 끝내고 OperationCanceledException</summary>
        public static int Run(string exe, IEnumerable<string> args, string cwd, Action<string> onOut, Action<string> onErr, CancellationToken ct, bool low = false)
        {
            ct.ThrowIfCancellationRequested();
            var psi = new ProcessStartInfo(exe, Join(args))
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, WorkingDirectory = cwd ?? Path.GetDirectoryName(exe),
            };
            var env = psi.EnvironmentVariables;
            env["PYTHONUTF8"] = "1"; env["PYTHONIOENCODING"] = "utf-8"; env["YTDLP_NO_PLUGINS"] = "1"; env["NO_COLOR"] = "1"; env["DENO_NO_UPDATE_CHECK"] = "1";
            env["NoDefaultCurrentDirectoryInExePath"] = "1";
            foreach (var k in new[] { "PYTHONPATH", "PYTHONHOME", "PYTHONSTARTUP" }) env.Remove(k);
            var job = NewJob();
            try
            {
                using (var p = new Process { StartInfo = psi })
                {
                    p.OutputDataReceived += (s, e) => { if (e.Data != null) onOut?.Invoke(e.Data); };
                    p.ErrorDataReceived += (s, e) => { if (e.Data != null) onErr?.Invoke(e.Data); };
                    p.Start();
                    if (job != IntPtr.Zero) AssignProcessToJobObject(job, p.Handle);
                    try { if (low) p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
                    try { p.StandardInput.Close(); } catch { }
                    p.BeginOutputReadLine(); p.BeginErrorReadLine();
                    using (ct.Register(() => { try { if (job != IntPtr.Zero) TerminateJobObject(job, 1); else p.Kill(); } catch { } }))
                        p.WaitForExit();
                    ct.ThrowIfCancellationRequested();
                    return p.ExitCode;
                }
            }
            finally { if (job != IntPtr.Zero) CloseHandle(job); }
        }

        /// <summary>출력 전체 받기</summary>
        public static int Capture(string exe, IEnumerable<string> args, string cwd, out string output, out string error, CancellationToken ct)
        {
            var o = new StringBuilder(); var er = new StringBuilder();
            int c = Run(exe, args, cwd, l => { lock (o) o.AppendLine(l); }, l => { lock (er) er.AppendLine(l); }, ct);
            lock (o) output = o.ToString(); lock (er) error = er.ToString();
            return c;
        }

        /// <summary>PATH 에서 찾기 (지금 폴더 · 상대 경로는 보지 않음)</summary>
        public static string Which(string exe, params string[] with)
        {
            foreach (var d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            {
                try
                {
                    var dir = d.Trim().Trim('"');
                    if (dir.Length < 3 || dir[1] != ':' && !dir.StartsWith(@"\\")) continue;
                    var f = Path.Combine(dir, exe);
                    if (File.Exists(f) && with.All(w => File.Exists(Path.Combine(dir, w)))) return f;
                }
                catch { }
            }
            return null;
        }
    }

    public static class Files
    {
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint f, IntPtr tok, out IntPtr path);
        public static string Downloads
        {
            get
            {
                try { if (SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, IntPtr.Zero, out var p) == 0) { var s = Marshal.PtrToStringUni(p); Marshal.FreeCoTaskMem(p); return s; } } catch { }
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            }
        }
        public static string Safe(string name, int max = 120)
        {
            var bad = Path.GetInvalidFileNameChars();
            var s = new string((name ?? "").Select(c => bad.Contains(c) ? '_' : c).ToArray()).Trim().TrimEnd('.', ' ');
            if (s.Length > max) s = s.Substring(0, char.IsHighSurrogate(s[max - 1]) ? max - 1 : max).TrimEnd('.', ' ');
            string b = s.Split('.')[0].ToUpperInvariant();
            if (s.Length == 0 || new[] { "CON", "PRN", "AUX", "NUL" }.Contains(b) || b.Length == 4 && (b.StartsWith("COM") || b.StartsWith("LPT")) && char.IsDigit(b[3])) s = "_" + s;
            return s;
        }
        public static void Drop(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return;
            for (int i = 0; i < 6; i++) { try { if (Directory.Exists(dir)) Directory.Delete(dir, true); return; } catch { Thread.Sleep(150); } }
        }
        /// <summary>받을 폴더 안에 숨긴 작업 폴더를 만듦 (같은 드라이브라 끝나면 옮기기가 즉시, 취소하면 통째로 지움)</summary>
        public static string Work(string target, string id)
        {
            string d = Path.Combine(target, ".dncnow-" + id);
            try { Directory.CreateDirectory(target); var di = Directory.CreateDirectory(d); di.Attributes |= FileAttributes.Hidden; }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException || ex is ArgumentException || ex is NotSupportedException)
            { throw new UserError("저장 위치에 쓸 수 없습니다. 다른 폴더를 고르세요.", ex.Message); }
            return d;
        }
        static readonly object MoveLock = new object();
        /// <summary>작업 폴더의 결과를 저장 위치로. 같은 이름이 있으면 전부 같은 번호를 붙임 (덮어쓰지 않음)</summary>
        public static List<string> Publish(IList<string> files, string mainBase, string target)
        {
            lock (MoveLock)
            {
                Directory.CreateDirectory(target);
                Func<string, int, string> name = (f, n) =>
                {
                    string fn = Path.GetFileName(f);
                    if (n == 1) return Path.Combine(target, fn);
                    return Path.Combine(target, fn.StartsWith(mainBase, StringComparison.Ordinal) ? mainBase + " (" + n + ")" + fn.Substring(mainBase.Length) : Path.GetFileNameWithoutExtension(fn) + " (" + n + ")" + Path.GetExtension(fn));
                };
                int k = 1;
                while (files.Any(f => File.Exists(name(f, k)) || Directory.Exists(name(f, k)))) k++;
                var r = new List<string>();
                foreach (var f in files) { var to = name(f, k); File.Move(f, to); r.Add(to); }
                return r;
            }
        }
    }
}
