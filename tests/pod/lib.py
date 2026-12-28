import json, os, subprocess, sys, threading, time, struct, glob, re
W = '/root/run'; os.makedirs(W, exist_ok=True); T0 = time.time()
E = dict(os.environ, DISPLAY=':7', WINEARCH='win32', WINEPREFIX='/root/pfx11', WINEDEBUG='-all', LANG='C.UTF-8')
def log(*a): print('%6.1f' % (time.time() - T0), *a, flush=True)
def Z(p): return 'Z:' + p.replace('/', '\\')
class C:
    def __init__(s, name, folder, port, extra=()):
        s.n, s.prof, s.st, s.sig = name, W + '/' + name, {}, None
        s.p = subprocess.Popen(['wine', '/root/w/DeCheLAN-test.exe', '--headless', '--profile', Z(s.prof), '--tag', name, '--port', str(port), '--loopback-test'] + list(extra), stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, env=E, cwd='/root/w')
        threading.Thread(target=s.read, daemon=True).start()
        s.do('SetNickname', name); s.do('SetGameDir', folder); s.do('SetSaveDir', Z(s.prof) + '\\Luu tran'); s.do('SetDisplay', 'Window')
    def do(s, *a): s.p.stdin.write((' '.join(a) + '\n').encode()); s.p.stdin.flush()
    def read(s):
        for l in s.p.stdout:
            try: j = json.loads(l)
            except Exception: log(s.n, 'RAW', l[:300]); continue
            if 'Notice' in j or 'Error' in j: log(s.n, 'NOTICE' if 'Notice' in j else 'ERROR', j.get('Notice') or j.get('Error')); continue
            s.st = j; g, r = j.get('Game') or {}, j.get('Room') or {}
            sig = (j.get('Page'), r.get('Phase'), r.get('PhaseNote'), g.get('Phase'), g.get('Step'), g.get('Error'), j.get('StartHint'))
            if sig != s.sig: s.sig = sig; log(s.n, '|'.join(str(x) for x in sig if x is not None), g.get('WorldTimeMs') or '')
        log(s.n, 'client ended', s.p.wait())
    def g(s, k): return (s.st.get('Game') or {}).get(k)
    def r(s, k): return (s.st.get('Room') or {}).get(k)
def wait(what, f, limit):
    t = time.time()
    while time.time() - t < limit:
        try:
            if f(): log('OK', what); return
        except Exception: pass
        time.sleep(.2)
    raise SystemExit('FAILED: ' + what)
def games():
    r = []
    for d in glob.glob('/proc/[0-9]*'):
        try:
            if open(d + '/comm').read().strip().lower().startswith('empiresx') and '\nState:\tZ' not in open(d + '/status').read(): r.append(int(d[6:]))
        except Exception: pass
    return sorted(r)
def mem(pid, f):
    with open('/proc/%d/mem' % pid, 'rb', 0) as h:
        def rd(a, n): h.seek(a); return h.read(n)
        return f(rd, lambda a: struct.unpack('<I', rd(a, 4))[0])
def rows(rd, u): c = u(0x585df8); return u(c + 0x10e0), struct.unpack('<8I', rd(c + 0x16d8, 32))
def shot(n): subprocess.run(['import', '-window', 'root', W + '/' + n + '.png'], env=E)
def end(cs):
    for c in cs:
        try: c.do('CloseGame'); c.do('quit')
        except Exception: pass
    time.sleep(3)
    for c in cs:
        if c.p.poll() is None: c.p.kill()
    for p in games(): os.kill(p, 9)
def peek(cs, *a):
    pids = ','.join(open(c.prof + '/game/game.pid').read().split('\t')[0] for c in cs)
    return subprocess.run(['wine', '/root/w/peek.exe', a[0], pids] + list(a[1:]), env=E, capture_output=True, text=True).stdout.splitlines()
