# Tree fall sounds

Atlas plays a positional cue at the cut once a grown trunk comes free. The server shuffles six clips independently of other sounds. Each plays once per set of six. Every five consecutive falls use distinct clips. Ground contact and individual block impacts stay separate.

- Atlas waits for successful detachment of a grown log with another grown log above it. Placed posts, loose splinters and supported trees are silent.
- Heavy World asks for the same cue after a successful axe cut. If Heavy World owns trees, Atlas still skips its own impact detachment of timber. The two paths are alternatives.
- The server callback atlasphysics.treefall.v1 takes the cut position and block count. It returns the selected variant from 1 to 6 or zero if unavailable. Older Atlas builds retain the existing Heavy World sounds.

A newly released tree can register its body for a positional landing. A downward impact plays wood against the actual terrain, using the saved material when damage has already removed the block. The ground solver uses the strongest supporting contact. A hinged tree can hit a hillside before it comes free. The tracking lasts only for the life of the body in memory and does not survive a world reload.

Heavy World uses the optional server callback `atlasphysics.treecut.v1` for a final axe strike heard by other players and to register the new body. Older builds without this callback retain the stock landing. See [material impacts](impact-audio.md) for the clip sets.

Run the paired field build and then python tests/field/host.py collapse on 1.22.8. Check a placed post with leaves and two sets of six grown trees. Verify client playback for impact detachment and axe felling separately.

## Sound credits

Sound effects by [ElevenLabs](https://elevenlabs.io). The clips below were cut, resampled and mixed offline.

| Collection | Source |
|---|---|
| [rustle](https://elevenlabs.io/sound-effects/rustle) | [wkdmohafid-rustle-sfx-1.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/wkdmohafid-rustle-sfx-1.mp3) |
| [rustle](https://elevenlabs.io/sound-effects/rustle) | [wylagl2wt9k-rustle-sfx-6.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/wylagl2wt9k-rustle-sfx-6.mp3) |
| [rustle](https://elevenlabs.io/sound-effects/rustle) | [s0oqz4dotn-rustle-sfx-7.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/s0oqz4dotn-rustle-sfx-7.mp3) |
| [tree-falling](https://elevenlabs.io/sound-effects/tree-falling) | [u9b92bmi8c.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/u9b92bmi8c.mp3) |
| [tree-falling](https://elevenlabs.io/sound-effects/tree-falling) | [va96n3erpbf.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/va96n3erpbf.mp3) |
| [tree-falling](https://elevenlabs.io/sound-effects/tree-falling) | [kqjhvy8jchd.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/kqjhvy8jchd.mp3) |
| [tree-falling](https://elevenlabs.io/sound-effects/tree-falling) | [cd97te0uxz8.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/cd97te0uxz8.mp3) |
| [tree-falling](https://elevenlabs.io/sound-effects/tree-falling) | [fifnnsvjo7t.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/fifnnsvjo7t.mp3) |
| [tree-falling](https://elevenlabs.io/sound-effects/tree-falling) | [mr0gsmi54rj.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/mr0gsmi54rj.mp3) |
| [tree-falling](https://elevenlabs.io/sound-effects/tree-falling) | [td43etg4ah.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/td43etg4ah.mp3) |
| [tree-falling](https://elevenlabs.io/sound-effects/tree-falling) | [zfkb5ky1kd.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/zfkb5ky1kd.mp3) |
| [wood-breaking](https://elevenlabs.io/sound-effects/wood-breaking) | [kmgbwycmdsi.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/kmgbwycmdsi.mp3) |
