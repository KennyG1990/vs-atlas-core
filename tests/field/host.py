"""Local, disposable stock server. Never reads or writes a player save."""
import argparse, json, os, re, shutil, socket, subprocess, tempfile, time
from pathlib import Path
root=Path(__file__).resolve().parents[2]
out=root/'run'/'field'
game=Path(os.environ.get('VINTAGE_STORY') or Path(os.environ['APPDATA'])/'Vintagestory')
parser=argparse.ArgumentParser()
parser.add_argument('mode',choices=['heavy','solo','full','snow','off','impacts','blows','builds','towers','ashore','ways','contacts','collapse','rebound','lash','away','loads'])
parser.add_argument('--heavy',type=Path)
args=parser.parse_args()
mode=args.mode
if mode=='heavy':
    files=[args.heavy, Path(os.environ['APPDATA'])/'VintagestoryData/Mods/AtlasCore_0.3.0-rc.9.zip']
elif mode=='solo':
    files=[out/'mods/Trebuchet-field.zip']
else:
    files=[out/'mods/AtlasCore-field.zip',out/'mods/Trebuchet-field.zip',out/'fixtures/FieldChecks-field.zip']
    if args.heavy: files.append(args.heavy)
out.mkdir(parents=True,exist_ok=True)
data=Path(tempfile.mkdtemp(prefix=mode+'-',dir=out))
print('Scratch server',data,flush=True)
env={k:v for k,v in os.environ.items() if not k.upper().startswith('VSLIVE_') and k.upper() not in ('DOTNET_STARTUP_HOOKS','DOTNET_MODIFIABLE_ASSEMBLIES')}
env['ATLAS_SCRATCH_FIELD']='1'
env['APPDATA']=env['LOCALAPPDATA']=str(data)
with socket.socket() as s:
    s.bind(('127.0.0.1',0))
    port=s.getsockname()[1]
cmd=[str(game/'VintagestoryServer.exe'),'--dataPath',str(data)]
opt=dict(cwd=data,env=env,creationflags=subprocess.CREATE_NO_WINDOW)
subprocess.run([*cmd,'--genconfig'],**opt,timeout=60,capture_output=True,check=True)
p=data/'serverconfig.json'
config=json.loads(p.read_text('utf-8-sig'))
config.update(AdvertiseServer=False,Ip='127.0.0.1',Port=port,Upnp=False,WhitelistMode=1)
config['WorldConfig'].update(WorldName='Field test',PlayStyle='creativebuilding',WorldType='superflat')
p.write_text(json.dumps(config,indent=2),encoding='utf-8')
(data/'Mods').mkdir(exist_ok=True)
(data/'ModConfig').mkdir(exist_ok=True)
(data/'ModConfig/atlas-snow.json').write_text(json.dumps(dict(Enabled=mode!='off',TickBudgetMs=.5)))
for path in files: shutil.copyfile(path,data/'Mods'/path.name)
def run(part):
    log=data/'Logs/server-main.log'
    log.unlink(missing_ok=True)   # the one of the last start says ready long before this one is
    def read(): return log.read_text('utf-8-sig','replace') if log.is_file() else ''
    with (data/f'console-{part}.txt').open('wb') as f:
        proc=subprocess.Popen([*cmd,'--ip','127.0.0.1','--port',str(port)],**opt,stdin=subprocess.PIPE,stdout=f,stderr=subprocess.STDOUT)
        def send(s): proc.stdin.write((s+'\r\n').encode()); proc.stdin.flush()
        def wait(token,timeout=80):
            end=time.monotonic()+timeout
            while time.monotonic()<end and proc.poll() is None:
                if token in read(): return True
                if '[Error]' in read() or '[Fatal]' in read(): return False
                time.sleep(.25)
            return False
        try:
            time.sleep(1)
            ok=wait('Dedicated Server now running')
            if ok and mode not in ('heavy','solo'):
                send('/fieldcheck '+part)
                ok=wait('[field] DONE '+part,100)
            elif ok:
                time.sleep(2)
        finally:
            if proc.poll() is None:
                send('/stop')
                try: proc.wait(35)
                except subprocess.TimeoutExpired: proc.kill(); proc.wait()
    lines=read().splitlines()
    (data/f'result-{part}.log').write_text(read(),encoding='utf-8')
    for line in lines:
        if re.search(r'\[field\]|\[(?:Fatal|Error|Warning)\]|Running on Version|Dedicated Server now running|atlasphysics@|heavyworld@|trebuchet@|Exception',line,re.I): print(line[:480])
    print('EXIT',proc.returncode,flush=True)
    assert ok and not proc.returncode and not any(re.search(r'\[field\] FAIL|\[(Fatal|Error)\]',l) for l in lines)
run(mode)
if mode=='full': run('reload')
if mode=='collapse': run('restored')
