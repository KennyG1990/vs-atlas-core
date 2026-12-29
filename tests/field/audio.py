"""Check both packaged contact libraries after the paired field build."""
from pathlib import Path
from itertools import combinations_with_replacement, product
from zipfile import ZipFile
import hashlib

root=Path(__file__).resolve().parents[2]
materials='glass gravel metal sand snow soil stone wood'.split()
fragile='glass gravel sand soil stone wood'.split()
hits={a+'-'+b for a,b in combinations_with_replacement(materials,2)}
breaks={a+'-'+b+'-break' for a,b in product(materials,fragile)}
stone={name for name in hits if 'stone' in name.split('-')}
stone.update('stone-'+b+'-break' for b in fragile)
sound_dir=root/'AtlasCore/assets/atlasphysics/sounds/impact'
for mod,domain,keys in [('AtlasCore','atlasphysics',hits|breaks),('Trebuchet','trebuchet',stone)]:
    with ZipFile(root/'run/field/mods'/(mod+'-field.zip')) as package:
        assert package.testzip() is None
        assert len(set(package.namelist()))==len(package.namelist())
        prefix='assets/'+domain+'/sounds/impact/'
        expected={prefix+key+'.ogg' for key in keys|{'stone-body'}}
        actual={name for name in package.namelist() if '/sounds/impact/' in name}
        assert actual==expected,(mod,expected-actual,actual-expected)
        assert b'elevenlabs.io' in package.read('modinfo.json')
        hashes=set()
        for path in sorted(expected):
            data=package.read(path)
            assert data==(sound_dir/Path(path).name).read_bytes()
            assert data.startswith(b'OggS') and b'\x01vorbis\x00\x00\x00\x00\x01' in data[:80]
            hashes.add(hashlib.sha256(data).digest())
        assert len(hashes)==len(expected)
        print(mod,len(hashes),'unique mono effects matched the source bank')
