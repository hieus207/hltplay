from lib import *
N=int(sys.argv[1]); HOLD=float(sys.argv[2]) if len(sys.argv)>2 else 0
HD, R2R = r'E:\AoE-SaveTest', r'E:\AoE-SaveTest-R2R'
KIND=os.environ.get('KIND','mix')
cs=[]
try:
    for i in range(N): cs.append(C('ABCDEFGH'[i], HD if KIND=='hd' or (KIND=='mix' and i%2==0) else R2R, 48800+i))
    a=cs[0]
    wait('all checked', lambda: all((c.st.get('Setup') or {}).get('CanPlay') and c.st.get('MyIp') for c in cs), 45)
    for c in cs: c.do('GoHome')
    wait('all home', lambda: all(c.st.get('Page') == 'Home' for c in cs), 8)
    a.do('CreateRoom', 'MAY THU'); wait('room', lambda: a.st.get('Page') == 'Room', 5)
    for c in cs[1:]: c.do('JoinByIp', a.st['MyIp'] + ':48800'); wait('joined', lambda: c.st.get('Page') == 'Room', 10)
    wait('can start', lambda: len(a.r('Members'))==N and a.st.get('CanStart'), 15); t=time.time(); a.do('StartMatch')
    wait('all in lobby', lambda: all(c.g('Phase') == 'InLobby' for c in cs), 75); log('start to lobby %.1f s' % (time.time()-t)); time.sleep(3)
    got=peek(cs, 'rows'); [log('own row, then rows 1 to 8:', c.n, x) for c, x in zip(cs, got)]
    want=[i//2+1 if i%2==0 else i//2+5 for i in range(N)]
    log('RESULT rows', 'OK' if [int(x.split()[0]) for x in got]==want else 'FAILED', 'want', want); shot('lobby')
    time.sleep(HOLD)
except SystemExit as e: log(e); shot('fail')
finally: end(cs)
