# Avalanche sounds

A listener hears one sustained, positional rumble as the nearby snow moves. A single isolated transfer stays quiet. Two transfers within 750 ms start a slide. The client selects one of six mono loops (15 to 20 seconds) once, then moves the source and adjusts its level until the last sheets settle and the tail fades. A sustained slide can cross many loop boundaries without another attack. Simultaneous branches within hearing range share a voice, so two unrelated slides heard together also blend into one position.

The existing server journal carries only committed snow movements within 80 blocks. For each transfer, volume times squared exit speed weights a moving centre and loudness. A 650 ms decay discounts older movements. Short packet gaps are covered by travel time and a two-second release. The client stops and disposes the sound at rest, on leaving the dimension or during world teardown. The renderer's sheet limit cannot mute the sound. No new packets, terrain scans or changes to snow resistance are needed.

## Verification

After the paired field build, run `python tests/field/host.py snow`. The fixture checks silence, an isolated transfer, sustained flow, fading and a second slide. It also compares every transfer and final deposit across three time budgets. The sum of initial depth minus minimum remaining depth at each cell gives a lower bound on fresh material. Total layer crossings include that snow again as it travels. Reverse crossings alone cannot identify individual grains.

Run `python tests/field/audio.py --seams` with FFmpeg to check packaged audio, including decoded continuity at each wrap. On a joined client, record a slide longer than 40 seconds. Check one playback handle through multiple wraps, motion of its position, gain during runout and disposal after rest. A separate impact can precede the rumble.

## Credits

Sound effects by [ElevenLabs](https://elevenlabs.io). These mixes combine edited snow recordings, synthesized filtered noise and the [credited impact layers](impact-audio.md) for ice, loose ground, stone and wood.

| Collection | Source |
|---|---|
| [snow-falling](https://elevenlabs.io/sound-effects/snow-falling) | [3lq1yg2kb88.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/3lq1yg2kb88.mp3) |
| [snow-falling](https://elevenlabs.io/sound-effects/snow-falling) | [fli5qdh72wr.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/fli5qdh72wr.mp3) |
| [snow-falling](https://elevenlabs.io/sound-effects/snow-falling) | [738jqco7blg.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/738jqco7blg.mp3) |
| [snow-falling](https://elevenlabs.io/sound-effects/snow-falling) | [std4i1g12b.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/std4i1g12b.mp3) |
