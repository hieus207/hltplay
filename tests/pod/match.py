src=open('/root/room.py').read(); i=src.index("    time.sleep(HOLD)\n"); 
add='''
    from concurrent.futures import ThreadPoolExecutor as TP
    def tool(c, cmd, *x): return subprocess.run(['wine', r'E:\\AoE-SaveTest\\_test\\aoe.exe', cmd, open(c.prof + '/game/game.pid').read().split('\\t')[0]] + [str(q) for q in x], env=E, cwd='/games/AoE-SaveTest/_test', capture_output=True, text=True)
    size = [int(q) for q in [l for l in tool(a, 'win').stdout.splitlines() if '] Age of Empires' in l][0].split()[-1].split('x')]; w, h = size; log('window', size)
    if h > 1080 or h % 10: w, h = (1600, 900) if w < 1700 else (1920, 1080)
    def ready(c): tool(c, 'click', int(.35*w), int(.07*h)); time.sleep(.3); tool(c, 'click', int((.0381 if c is a else .1786)*w), int(.948*h))
    for c in cs[1:] + [a]: ready(c)
    log('ready clicks done'); time.sleep(1.5); tool(a, 'shot', r'Z:\\root\\run\\readyA.png', 'full'); tool(cs[1], 'shot', r'Z:\\root\\run\\readyB.png', 'full')
    tool(a, 'click', int(.4597*w), int(.948*h))
    wait('all playing', lambda: all(c.g('Phase') in ('Playing', 'Paused') for c in cs), 40)
    time.sleep(4); shot('match'); got = peek(cs, 'looks', str(N)); log('players (name, number, colour)', got[0]); log('RESULT looks', 'OK' if all(g == got[0] for g in got) and sorted(int(x.split(':')[2]) for x in got[0].split()) == sorted(want) and [x.split(':')[0] for x in got[0].split()] == [c.n for q, c in sorted(zip(want, cs), key=lambda t: t[0])] else 'FAILED')
    wait('saves', lambda: min(len(c.g('Saves') or []) for c in cs) > 0, 60); time.sleep(3)
    m = [{x['WorldTimeMs']: x.get('Sync') for x in c.g('Saves')} for c in cs]; both = set(m[0]).intersection(*m[1:]); log('compared', [(t, len({x[t] for x in m})) for t in both]); log('clocks', [c.g('WorldTimeMs') for c in cs])
    log('RESULT sync', 'OK' if both and all(len({x[t] for x in m}) == 1 for t in both) else 'FAILED')
'''
exec(compile(src[:i]+add+src[i:], 'match', 'exec'))
