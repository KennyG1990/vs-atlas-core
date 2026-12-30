"""Build isolated 1.22.8 prototypes. VINTAGE_STORY can point at a nonstandard game folder."""
import os, subprocess, sys, zipfile, html, json
from pathlib import Path
root = Path(__file__).resolve().parents[2]
game = Path(os.environ.get("VINTAGE_STORY") or Path(os.environ['APPDATA'])/'Vintagestory')
out = root/'run'/'field'
mods = out/'mods'
mods.mkdir(parents=True,exist_ok=True)
def stone_sounds():
    # Standalone shots are granite. Include both orders for intact pairs,
    # but only the stone-as-source order for terrain fracture.
    bank=root/'AtlasCore/assets/atlasphysics/sounds/impact'
    for path in sorted(bank.glob('*.ogg')):
        pair=path.stem.split('-')
        if pair[-1].isdigit():
            pair.pop()
        if 'axe' not in pair and (pair[0]=='stone' or pair[1:] == ['stone']):
            yield path

def build(name, sources, refs=(), folder=None, rig_version=None):
    work=out/name
    work.mkdir(exist_ok=True)
    deps = [game/'VintagestoryAPI.dll',game/'VintagestoryLib.dll',
            *[game/'Mods'/f'{s}.dll' for s in ('VSEssentials','VSSurvivalMod','VSCreativeMod')],
            *[game/'Lib'/f'{s}.dll' for s in ('0Harmony','Newtonsoft.Json','protobuf-net','cairo-sharp','OpenTK.Mathematics','OpenTK.Graphics','OpenTK.Core')], *refs]
    xml = '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultItems>false</EnableDefaultItems><AllowUnsafeBlocks>true</AllowUnsafeBlocks><AssemblyVersion>1.0.0.0</AssemblyVersion><DefineConstants>'+('FIELD_STANDALONE' if name=='Trebuchet' else '')+'</DefineConstants></PropertyGroup><ItemGroup>'
    xml += ''.join(f'<Reference Include="{p.stem}"><HintPath>{html.escape(str(p))}</HintPath><Private>false</Private></Reference>' for p in deps)
    xml += ''.join(f'<Compile Include="{html.escape(str(p))}"/>' for p in sorted(sources))
    project=work/(name+'.csproj')
    project.write_text(xml+'</ItemGroup></Project>')
    subprocess.run(['dotnet','build',str(project),'-c','Release','--nologo','-v:q','-o',str(work/'binout')],check=True)
    dll = work/'binout'/(name+'.dll')
    dest = mods if folder else out/'fixtures'
    dest.mkdir(exist_ok=True)
    with zipfile.ZipFile(dest/(name+'-field.zip'),'w',zipfile.ZIP_DEFLATED) as z:
        z.write(dll,dll.name)
        if folder:
            for p in sorted([folder/'modinfo.json',folder/'modicon.png',*(folder/'assets').rglob('*')]):
                if p.is_file(): z.write(p,p.relative_to(folder))
            if name=='Trebuchet':
                for p in stone_sounds():
                    z.write(p,'assets/trebuchet/sounds/impact/'+p.name)
        else:
            z.writestr('modinfo.json',json.dumps(dict(type="code", modid="fieldchecks", name="Field checks",
                version="0.0.1", side="server", dependencies={"game":"1.22.8","atlasphysics":"0.3.0-rc.9","trebuchet":rig_version})))
    return dll
if __name__=='__main__':
    core=root/'AtlasCore'
    rig=Path(sys.argv[1]).resolve() if len(sys.argv)>1 else root.parent/'vs-trebuchet'
    a=build('AtlasCore',list((core/'src').rglob('*.cs')),folder=core)
    if not (rig/'src/Machine.cs').is_file():
        print("Built Atlas Core. Pass the path to the separate vs-trebuchet checkout to also build the field tests.")
        sys.exit()
    # Reuse the owning source in a separate namespace without an Atlas DLL dependency.
    shared=[core/'src/Impact/ImpactSounds.cs']
    for name in ("Air","Matter"):
        src=(core/'src/Physics'/(name+'.cs')).read_text(encoding='utf-8-sig')
        copy=out/('Field'+name+'.cs')
        copy.write_text(src.replace('namespace AtlasCore.Physics','namespace Trebuchet.Physics'),encoding='utf-8')
        shared.append(copy)
    t=build('Trebuchet',[*shared,*(core/'src/Flight').glob('*.cs'),*(rig/'src').rglob('*.cs')],folder=rig)
    if (root/'tests/field/Field.cs').exists():
        version=json.loads((rig/'modinfo.json').read_text(encoding='utf-8-sig'))['version']
        build('FieldChecks',list((root/'tests/field').glob('*.cs')),[a,t],rig_version=version)
