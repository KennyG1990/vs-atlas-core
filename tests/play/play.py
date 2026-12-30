"""Plays Atlas Core in the real game (the editor without a screen), with keys. Needs the vs-live repository, see VSLIVE_ROOT.
Usage: play.py ropes,ship,reload,back,ride,cart,step,hold,guest | build. The parts run one after the other in one world: ropes over edges with pictures and their cost, a ship that sails and sinks, reload closes the world and opens it again, back looks where the player is then, ride an elk over a bridge, cart is hauled over a slab and up stairs, step walks from the ground onto a bridge, hold raises a hull from the bottom of a basin, guest is a passenger in a cabin in a foreign harbour.
Optional: VSLIVE_ROOT the editor, RUNS where the run goes (run/play here), CLIENT_PORT an even number (the editor takes the odd one above it), SIZE=1280x720. A run that passed keeps its pictures and logs only."""
import html, importlib.util, json, os, re, shutil, subprocess, sys, time, uuid, zipfile
from pathlib import Path

sys.dont_write_bytecode = True
HERE = Path(__file__).resolve().parent; REPO = HERE.parents[1]; GAME = Path(os.environ.get("VINTAGE_STORY") or Path(os.environ["APPDATA"]) / "Vintagestory")
ROOT = Path(os.environ.get("VSLIVE_ROOT", REPO.parent / "vs-live")); RUNS = Path(os.environ.get("RUNS", REPO / "run/play")); BUILT = REPO / "run/play-build"


def compile_mod(name, sources, refs):
    work = BUILT / name; work.mkdir(parents=True, exist_ok=True)
    deps = [GAME / "VintagestoryAPI.dll", GAME / "VintagestoryLib.dll", *(GAME / f"Mods/{n}.dll" for n in ("VSEssentials", "VSSurvivalMod", "VSCreativeMod")), *(GAME / f"Lib/{n}.dll" for n in ("0Harmony", "Newtonsoft.Json", "protobuf-net", "cairo-sharp", "OpenTK.Mathematics", "OpenTK.Graphics", "OpenTK.Core")), *refs]
    xml = '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultItems>false</EnableDefaultItems><AllowUnsafeBlocks>true</AllowUnsafeBlocks><LangVersion>latest</LangVersion><DebugType>none</DebugType><NoWarn>CS0618;CS0649;CS0169;CS0414;CS8632;MSB3277</NoWarn></PropertyGroup><ItemGroup>'
    xml += "".join(f'<Reference Include="{p.stem}"><HintPath>{html.escape(str(p))}</HintPath><Private>false</Private></Reference>' for p in deps) + "".join(f'<Compile Include="{html.escape(str(p))}"/>' for p in sorted(sources))
    (work / f"{name}.csproj").write_text(xml + "</ItemGroup></Project>", "utf-8")
    subprocess.run(["dotnet", "build", str(work / f"{name}.csproj"), "-c", "Release", "--nologo", "-v:q", "-o", str(work / "out")], check=True)
    return work / f"out/{name}.dll"


core = REPO / "AtlasCore"; dll = compile_mod("AtlasCore", (core / "src").rglob("*.cs"), []); hands = compile_mod("AtlasPlay", HERE.glob("*.cs"), [dll])
with zipfile.ZipFile(BUILT / "atlasphysics.zip", "w", zipfile.ZIP_DEFLATED) as z:
    z.write(dll, dll.name)
    for p in sorted([core / "modinfo.json", core / "modicon.png", *(core / "assets").rglob("*")]):
        if p.is_file(): z.write(p, p.relative_to(core))
with zipfile.ZipFile(BUILT / "atlasplay.zip", "w", zipfile.ZIP_DEFLATED) as z:
    z.write(hands, hands.name)
    z.writestr("modinfo.json", json.dumps(dict(type="code", modid="atlasplay", name="Atlas play", version="0.0.1", description="Plays Atlas Core with keys. For testing only.", side="Universal", requiredOnClient=True, dependencies={"game": "1.22.8", "atlasphysics": ""})))
parts = sys.argv[1].split(",")
if parts == ["build"]: sys.exit()

tag = uuid.uuid4().hex[:6]; run = RUNS / tag; mods, shots = run / "data/Mods", run / "shots"; mods.mkdir(parents=True); shots.mkdir()
for n in ("atlasphysics", "atlasplay"): shutil.copyfile(BUILT / f"{n}.zip", mods / f"{n}.zip")
blank = run / "blank"; (blank / "assets/atlasblank/lang").mkdir(parents=True); (blank / "assets/atlasblank/lang/en.json").write_text("{}")
(blank / "modinfo.json").write_text(json.dumps(dict(type="content", modid="atlasblank", name="Blank", version="0.0.1", dependencies={"game": "1.22.0"})))
os.environ["VSLIVE_API_PORT"] = os.environ.get("CLIENT_PORT", "47864")
sys.path.insert(0, str(ROOT / "scripts/harness/hotload8"))
import test as h
spec = importlib.util.spec_from_file_location("cb1", ROOT / "scripts/harness/crossbow1/test.py"); cb1 = importlib.util.module_from_spec(spec); spec.loader.exec_module(cb1)
# Only now: the import above has chosen the secrets with which the editor answers, and put them into the environment.
env = {k: v for k, v in os.environ.items() if k not in ("VSLIVE_TEST_WORLD", "VSLIVE_MCP_TOKEN")}
env.update(VSLIVE_DATA_PATH=str(run / "data"), VSLIVE_PREFS_PATH=str(run / "prefs.json"), VSLIVE_MCP_AGENTS_PATH=str(run / "agents.json"), VSLIVE_LAYOUT_PROFILE="atlas-" + tag, VSLIVE_MUTE="1", VSLIVE_HEADLESS="1", VSLIVE_SCRUB_SIGNIN="1")
for k in ("VSLIVE_DATA_PATH", "VSLIVE_PREFS_PATH", "VSLIVE_MCP_AGENTS_PATH"): os.environ[k] = env[k]
world = "atlas-" + tag; log = run / "data/Logs/client-main.log"; t0 = time.time(); good = True; errs = set()


def say(*a):
    global good
    t = " ".join(map(str, a)); good &= not t.startswith("FAIL"); print(f"[{time.time() - t0:4.0f}s]", t, flush=True)
def shot(to):
    for _ in range(4):
        try: return cb1.save_shot_fast(to)
        except Exception as e: why = e; time.sleep(2)
    say(f"NO PICTURE {to.name}: {why}")
def ask(path, body, seconds=180): h.wait(lambda: (h.api(path, body), True)[1], seconds)
def settle():
    try: h.ready(world)
    except OSError as e: say("slow:", str(e)[:120]); ask("dialogs/close", {}); h.wait(lambda: h.api("status")["paused"] is False, 180)
    for c in ("/time set 11:00", "/time speed 0", "/weather setprecip -1", "/weather acp 0", "/weather setw lightbreeze", "/gamemode survival"): ask("command", {"text": c})
    ask("viewport", {"mode": "free", "cameraMode": "firstperson"}); time.sleep(2)
def errors():
    """A server begins new logs with every world, so they are read before that and at the end."""
    for f in ("client-main.log", "server-main.log"):
        if (at := run / "data/Logs" / f).exists(): errs.update(l[20:320] for l in at.read_text("utf-8", "replace").splitlines() if re.search(r"\[(Error|Fatal)\]", l))
def again():
    """Leaves the world and enters it again. The answer comes while the old world is still open. Whoever takes that for the new one sends commands into a game that is loading, and it loses its server for good."""
    errors(); ask("world/reload", {})
    for inside, most in ((False, 60), (True, 300)):
        end = time.time() + most; phase = None
        while phase is None or (phase == "in world") != inside:
            if time.time() > end: say("FAIL the world was not", "entered again" if inside else "left", f"in {most} seconds, it is: {phase}"); return False
            time.sleep(.2)
            try: phase = h.api("status").get("phase")
            except OSError: phase = None      # no answer says nothing
    settle(); return True
def lines(): return [l.split("[play] ", 1)[1] for l in log.read_text("utf-8", "replace").splitlines() if "[play] " in l] if log.exists() else []


wide, high = os.environ.get("SIZE", "1280x720").split("x"); start = subprocess.STARTUPINFO(); start.dwFlags |= subprocess.STARTF_USESHOWWINDOW; start.wShowWindow = 4
ed = subprocess.Popen([str(ROOT / "bin/VsLive.Editor.exe"), "--headless", "--play", "--width", wide, "--height", high, "--api-port", str(h.G), "--world", world, "--mod", str(blank)], cwd=ROOT, env=env, startupinfo=start)
try:
    h.wait(lambda: h.editor("state").get("pid") == ed.pid, 120); settle(); say("in world"); seen = 0
    for part in parts:
        say("----", part)
        if part == "reload":
            if again(): say("the world is open again"); continue
            break
        # The log may have been started anew with the world.
        seen = min(seen, len(lines())); ask("command", {"text": ".atlasplay " + part}); end = time.time() + 240; done = False
        while time.time() < end and not done:
            now = lines()
            for t in now[seen:]:
                if t.startswith("SHOT "): shot(shots / (t[5:].strip() + ".png"))
                elif t.startswith("DONE"): done = True
                else: say(t[:600])
            seen = len(now); time.sleep(.1)
            if (run / "data/Logs/client-crash.log").exists(): say("FAIL the game crashed"); break
            if (run / "stop").exists(): say("FAIL stopped by hand"); break        # an empty file called stop ends the run in an orderly way
        if not done: say("FAIL the part did not come to an end"); break
except Exception as e: say("FAIL", type(e).__name__, str(e)[:300])
finally:
    try: cb1.stop_and_close_editor(ed.pid)
    except Exception as e:
        say("FAIL the game did not close by itself:", e)      # only what was started here is ended
        q = "Get-CimInstance Win32_Process | Where-Object { $_.CommandLine -like '*" + run.name + "*' -and $_.Name -like 'VsLive.E*' } | ForEach-Object { taskkill /F /PID $_.ProcessId }"
        print(subprocess.run(["powershell", "-NoProfile", "-Command", q], capture_output=True, text=True).stdout)
    for n in ("clientsettings.json", "clientsettings.json.bkp", "clientsettings.bkp"): (run / "data" / n).unlink(missing_ok=True)   # these copies hold sign-in data
    errors()
    say("FAIL" if errs else "PASS", "no errors in the logs of the game:", len(errs)); print("\n".join(sorted(errs)[:12]))
    if good:
        shutil.move(run / "data/Logs", run / "logs")
        for n in ("data", "blank"): shutil.rmtree(run / n, ignore_errors=True)
    print("PASSED" if good else "FAILED", "pictures:", shots)
sys.exit(not good)
