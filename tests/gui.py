# 실제 창 조작: 창 글자로 컨트롤을 찾아 마우스 메시지를 보냄 (커서 · 포커스를 빼앗지 않음)
import ctypes as C, time, subprocess, sys, os
from ctypes import wintypes as W
from PIL import Image
u=C.windll.user32; g=C.windll.gdi32; u.SetProcessDpiAwarenessContext(C.c_void_p(-4))
u.SendMessageW.argtypes=[W.HWND,W.UINT,W.WPARAM,C.c_void_p]; u.PostMessageW.argtypes=[W.HWND,W.UINT,W.WPARAM,W.LPARAM]
P=C.WINFUNCTYPE(W.BOOL,W.HWND,W.LPARAM)
k=C.windll.kernel32
u.CreateDesktopW.restype=C.c_void_p; u.SetThreadDesktop.argtypes=[C.c_void_p]; u.CreateDesktopW.argtypes=[W.LPCWSTR,C.c_void_p,C.c_void_p,W.DWORD,W.DWORD,C.c_void_p]
DESK=u.CreateDesktopW('dnctest',None,None,0,0x10000000,None); assert DESK and u.SetThreadDesktop(DESK)   # 사용자에게 보이지 않는 데스크톱
class SI(C.Structure): _fields_=[('cb',W.DWORD),('a',W.LPWSTR),('desk',W.LPWSTR),('t',W.LPWSTR),('n',W.DWORD*7),('fl',W.DWORD),('sw',W.WORD),('c2',W.WORD),('r2',C.c_void_p),('h',C.c_void_p*3)]
class PI(C.Structure): _fields_=[('hp',W.HANDLE),('ht',W.HANDLE),('pid',W.DWORD),('tid',W.DWORD)]
class Pr:
    def __init__(s,exe,cwd):
        si=SI(); si.cb=C.sizeof(SI); si.desk='dnctest'; pi=PI()
        assert k.CreateProcessW(exe,None,None,None,False,0,None,cwd,C.byref(si),C.byref(pi)); s.h=pi.hp; s.pid=pi.pid; s.returncode=None
    def wait(s,t):
        k.WaitForSingleObject(W.HANDLE(s.h),int(t*1000)); return s.poll()
    def poll(s):
        c=W.DWORD(); k.GetExitCodeProcess(W.HANDLE(s.h),C.byref(c)); s.returncode=None if c.value==259 else c.value; return s.returncode
    def kill(s): k.TerminateProcess(W.HANDLE(s.h),1)
class App:
    def __init__(s,exe,cwd): s.p=Pr(exe,cwd); s.pid=s.p.pid
    def tops(s):
        r=[]
        def f(h,_):
            d=W.DWORD(); u.GetWindowThreadProcessId(h,C.byref(d))
            if d.value==s.pid and u.IsWindowVisible(h) and s.rect(h)[2]>150: r.append(h)
            return True
        u.EnumWindows(P(f),0); return r
    def text(s,h):
        b=C.create_unicode_buffer(4096); u.SendMessageW(h,13,4096,C.cast(b,C.c_void_p)); return b.value
    def cls(s,h): b=C.create_unicode_buffer(200); u.GetClassNameW(h,b,200); return b.value
    def rect(s,h): r=W.RECT(); u.GetWindowRect(h,C.byref(r)); return r.left,r.top,r.right-r.left,r.bottom-r.top
    def kids(s,h):
        r=[]
        def f(c,_):
            if u.IsWindowVisible(c): r.append(c)
            return True
        u.EnumChildWindows(h,P(f),0); return r
    def find(s,t,top=None,wait=15,nth=0,contains=False):
        e=time.time()+wait
        while time.time()<e:
            for w in ([top] if top else s.tops()):
                m=[c for c in s.kids(w) if (t in s.text(c) if contains else s.text(c)==t)]
                if len(m)>nth: return m[nth]
            time.sleep(.15)
        raise SystemExit('not found: '+t)
    def front(s,h):
        while u.GetParent(h): h=u.GetParent(h)
        u.SetWindowPos(h,-1,0,0,0,0,0x13)
    def click(s,h,x=None,y=None,dbl=False,right=False):
        s.front(h); time.sleep(.08); _,_,w,hh=s.rect(h); x=w//2 if x is None else x; y=hh//2 if y is None else y; l=(y<<16)|x
        dn,up,bt=(0x204,0x205,2) if right else (0x201,0x202,1)
        u.PostMessageW(h,dn,bt,l); u.PostMessageW(h,up,0,l)
        if dbl: u.PostMessageW(h,0x203,1,l); u.PostMessageW(h,up,0,l)
        time.sleep(.35)
    def btn(s,t,**k): s.click(s.find(t,**k))
    def edit(s,h,t): b=C.create_unicode_buffer(t); u.SendMessageW(h,12,0,C.cast(b,C.c_void_p))
    def shot(s,h,path):
        _,_,w,hh=s.rect(h); dc=u.GetDC(0); m=g.CreateCompatibleDC(dc); b=g.CreateCompatibleBitmap(dc,w,hh); g.SelectObject(m,b); u.PrintWindow(h,m,2)
        class BI(C.Structure): _fields_=[('s',W.DWORD),('w',W.LONG),('h',W.LONG),('p',W.WORD),('b',W.WORD),('c',W.DWORD),('z',W.DWORD*5)]
        bi=BI(40,w,-hh,1,32); buf=C.create_string_buffer(w*hh*4); g.GetDIBits(m,b,0,hh,buf,C.byref(bi),0)
        Image.frombuffer('RGB',(w,hh),buf,'raw','BGRX',0,1).save(path); g.DeleteObject(b); g.DeleteDC(m); u.ReleaseDC(0,dc)
    def close(s,h): u.PostMessageW(h,0x112,0xF060,0)
