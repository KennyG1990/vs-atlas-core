"""Check both packaged contact libraries after the paired field build."""
from pathlib import Path
from itertools import combinations_with_replacement, product
from zipfile import ZipFile
import hashlib
import sys

def seamless(data):
    from array import array
    import subprocess
    raw=subprocess.check_output(['ffmpeg','-loglevel','error','-i','pipe:0','-ar','44100',
                                 '-ac','1','-f','f32le','pipe:1'],input=data)
    pcm=array('f',raw)
    if sys.byteorder!='little':
        pcm.byteswap()
    assert len(pcm)>=15*44100-512 and max(map(abs,pcm))<1
    # A wrap cannot be louder than a typical transient in the same recording.
    jumps=sorted(abs(pcm[i]-pcm[i-1]) for i in range(1,len(pcm),8))
    assert abs(pcm[0]-pcm[-1])<=jumps[int(len(jumps)*.95)]
    # Detect recurring silent holes and tails in the decoded sustain.
    power=[sum(x*x for x in pcm[i:i+8820]) for i in range(0,len(pcm)-8819,8820)]
    assert min(power)>max(power)/10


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
        axes={'stone-wood-axe','metal-wood-axe'} if mod=='AtlasCore' else set()
        expected={prefix+key+suffix+'.ogg' for key in keys|axes|{'stone-body'}
                  for suffix in ('','-2','-3','-4','-5','-6')}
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
        if mod=='AtlasCore':
            for folder,stem in [('avalanche','slide'),('treefall','fall')]:
                base='assets/atlasphysics/sounds/'+folder+'/'
                clips=[package.read(base+stem+str(i)+'.ogg') for i in range(1,7)]
                assert len(set(clips))==6 and all(b'\x01vorbis\x00\x00\x00\x00\x01' in x[:80] for x in clips)
                if folder=='avalanche' and '--seams' in sys.argv:
                    for clip in clips:
                        seamless(clip)
                    print('Six decoded avalanche loops passed sustain and seam checks')
        print(mod,len(hashes),'unique mono effects matched the source bank')
