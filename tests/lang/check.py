# check.py : the language files src/lang/*.json against the sentences in the source.
#   py tests/lang/check.py          says what a file lacks, what is no longer used and where {0} {1} do not fit; exit code 1 when something is wrong
#   py tests/lang/check.py --add    adds the new sentences to every file (Vietnamese as they are, the others empty, to be filled in) and drops the unused ones
# Left in a file is the sentence as the program builds it ({0} {1} = what is put in), right what the player reads. "" = not translated yet.
# [0:room|rooms] = the first word when {0} is 1, else the second. A new language is a new file, for example de.json, with its "_name".
import re, glob, sys, json, collections
V = re.compile('[àáảãạăằắẳẵặâầấẩẫậèéẻẽẹêềếểễệìíỉĩịòóỏõọôồốổỗộơờớởỡợùúủũụưừứửữựỳýỷỹỵđ]', re.I)
TOK = re.compile(r'//[^\n]*|/\*.*?\*/|\s+|^#.*?$|(?P<s>@"(?:[^"]|"")*"|"(?:\\.|[^"\\\n])*")|(?P<c>\'(?:\\.|[^\'\\])\')|(?P<w>[\w.]+)|(?P<o>\+=|==|!=|<=|>=|&&|\|\||\?\?|=>|\+\+|--|.)', re.S | re.M)
LOG = re.compile(r'(^|\.)(_log|Write|Noise|Log|Do|LogSink|Close|WriteLine|NetProtocolException|FormatException)$')
SKIP = ('Lang.cs', 'FakeApp.cs', 'AssemblyInfo.cs', 'Headless.cs', 'CoreJson.cs', 'SettingsStore.cs', 'NetPeer.cs')
SEP = set(', ; ? : = += == != && || ?? => < > <= >= { }'.split())
def dec(t):
    if t[0] == '@': return t[2:-1].replace('""', '"')
    return re.sub(r'\\(.)', lambda m: {'n': '\n', 't': '\t', 'r': '\r'}.get(m.group(1), m.group(1)), t[1:-1])
def templates(path):
    s = open(path, encoding='utf-8-sig').read(); toks = []
    for m in TOK.finditer(s):
        k = m.lastgroup
        if k: toks.append((k, m.group(0), m.start()))
    out = []
    def flush(seg, plus, log):
        # seg = operands: lists of ('L', text) / other tokens
        parts, any_vi = [], False
        for op in seg:
            for q in range(len(op) - 1, -1, -1):
                if op[q][0] == 'w' and op[q][1] in ('return', 'case', 'else', 'throw'): op = op[q + 1:]; break
            if len(op) == 1 and op[0][0] == 's':
                t = dec(op[0][1]); parts.append(t); any_vi |= bool(V.search(t)); pos.append(op[0][2])
            elif op: parts.append(None)
        if any_vi and not log:
            if plus: parts.insert(0, None)
            t, n = '', 0
            for p in parts:
                if p is None:
                    if t.endswith('}') and re.search(r'\{\d\}$', t): continue
                    t += '{%d}' % n; n += 1
                else: t += p
            if t.startswith('{0}|'): t = re.sub(r'\{(\d)\}', lambda m: '{%d}' % (int(m.group(1)) - 1), t[4:])      # key of a report, cut off before it is shown
            if t.startswith('àáạảã'): del pos[:]; return
            out.append((t, s.count('\n', 0, pos[0]) + 1))
        del pos[:]
    pos = []
    def group(i, name, log):
        # parses until the closing bracket of this group
        seg, op, plus = [], [], False
        prev = ''
        while i < len(toks):
            k, t, p = toks[i]
            if k == 'o' and t in ')]}':
                seg.append(op); flush(seg, plus, log); return i + 1
            if k == 'o' and t in '([{':
                block = t == '{' and name == 'block' and not log
                if t == '{': seg.append(op); flush(seg, plus, log); seg, op, plus = [], [], False
                nm = prev if t == '(' else ''
                i = group(i + 1, nm, (False if t == '{' else log) or bool(nm and LOG.search(nm)))
                if t != '{': op.append(('g', t, p))
                prev = ''; continue
            if k == 'o' and t == '+' : seg.append(op); op = []
            elif k == 'o' and t in SEP: seg.append(op); flush(seg, plus, log); seg, op, plus = [], [], t == '+='
            else: op.append((k, t, p))
            prev = t if k == 'w' else ''
            i += 1
        seg.append(op); flush(seg, plus, log); return i
    i = 0
    while i < len(toks): i = group(i, 'block', False)
    return out
def xaml(path):
    s = re.sub(r'<!--.*?-->', '', open(path, encoding='utf-8-sig').read(), flags=re.S); r = []
    for m in re.finditer(r'"([^"]*)"|>([^<]+)<', s):
        t = (m.group(1) if m.group(1) is not None else m.group(2)).strip()
        if V.search(t): r.append((t, 0))
    return r
def everything():
    d = collections.OrderedDict()
    for f in sorted(glob.glob('src/**/*.cs', recursive=True)) + sorted(glob.glob('src/**/*.xaml', recursive=True)):
        f = f.replace('\\', '/')
        if f.endswith(SKIP) or '/test/' in f: continue
        for t, ln in (xaml if f.endswith('.xaml') else templates)(f): d.setdefault(t, '%s:%d' % (f, ln))
    return d
def unesc(t): return re.sub(r'\\(.)', lambda m: {'n': '\n', 't': '\t'}.get(m.group(1), m.group(1)), t)
EXTRA = ['cam', 'Thua']      # Vietnamese words without any mark, which the search does not see
def save(path, d):
    with open(path, 'w', encoding='utf-8', newline='\n') as f:
        f.write('{\n' + ',\n'.join('  %s: %s' % (json.dumps(a, ensure_ascii=False), json.dumps(b, ensure_ascii=False)) for a, b in d.items()) + '\n}\n')
if __name__ == '__main__':
    need = list(everything()) + EXTRA; where = everything(); bad = 0
    for path in sorted(glob.glob('src/lang/*.json')):
        have = json.load(open(path, encoding='utf-8'), object_pairs_hook=collections.OrderedDict); vi = path.endswith('vi.json')
        miss = [t for t in need if t not in have]; old = [t for t in have if t not in need and t != '_name']; empty = [t for t in need if have.get(t) == '']
        if '--add' in sys.argv:
            save(path, collections.OrderedDict([('_name', have.get('_name', path))] + [(t, have.get(t, t if vi else '')) for t in need]))
            print('%s: %d added, %d dropped' % (path, len(miss), len(old))); continue
        for t in miss: print('LACKS  %s  (%s)' % (t, where.get(t)))
        for t in empty: print('EMPTY  %s  (%s)' % (t, where.get(t)))
        for t in old: print('UNUSED  %s' % t)
        for a, b in have.items():
            if b and a != '_name' and set(re.findall(r'\{\d\}', a)) != set(re.findall(r'\{\d\}', b)): bad += 1; print('HOLES  %s -> %s' % (a, b))
            if path.endswith('en.json') and V.search(b): bad += 1; print('STILL VIETNAMESE  ' + b)
        bad += len(miss) + len(empty) + len(old); print('%s: %d sentences' % (path, len(have) - 1))
    print('ALL OK' if not bad else '%d wrong' % bad); sys.exit(1 if bad else 0)
