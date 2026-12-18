# put.py <папка>: последние ссылки media_upload из журнала сессии → PUT файлов с теми же именами
import sys, io, json, re, os, urllib.request
J = r'C:\Users\torej\.claude\projects\D--clode\0a759667-3460-4254-9f21-c939ccef295a.jsonl'
folder = sys.argv[1]
import glob
files = glob.glob(r'C:/Users/torej/.claude/projects/D--clode/0a759667*/**/*.jsonl', recursive=True) + [J]
files.sort(key=os.path.getmtime)
def find(x):
    if isinstance(x, str) and x.lstrip().startswith('{"uploads"'): return x
    if isinstance(x, dict):
        for v in x.values():
            r = find(v)
            if r: return r
    if isinstance(x, list):
        for v in x:
            r = find(v)
            if r: return r
d = None
for f in reversed(files):   # свежие журналы первыми (свой или помощника)
    for l in reversed([l for l in io.open(f, encoding='utf-8') if 'upload.higgsfield.ai' in l]):
        try: t = find(json.loads(l))
        except ValueError: t = None
        if not t: continue
        dd = json.loads(t)
        if all(os.path.exists(os.path.join(folder, re.search(r'--data-binary @(\S+)', u['instructions']).group(1))) for u in dd['uploads']): d = dd; break
    if d: break
out = {}
for u in d['uploads']:
    name = re.search(r'--data-binary @(\S+)', u['instructions']).group(1)
    p = os.path.join(folder, name)
    import subprocess
    c = subprocess.run(['curl', '-s', '-o', os.devnull, '-w', '%{http_code}', '-X', 'PUT', '-H', 'Content-Type: ' + u['content_type'], '-H', 'If-None-Match: *', '--data-binary', '@' + p, u['upload_url']], capture_output=True, text=True).stdout
    print(name, c, u['media_id'])
    if c in ('200', '412'): out[name] = u['media_id']
f = os.path.join(folder, (sys.argv[2] if len(sys.argv) > 2 else 'media') + '.json'); m = json.load(open(f)) if os.path.exists(f) else {}; m.update(out); json.dump(m, open(f, 'w'), indent=1)
