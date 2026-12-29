# Avalanche sounds

A moving slide has six positional mixes, from short powder bursts to a low rolling rumble. The server uses only snow transfers that already changed the terrain. A disturbance alone is silent, as is a single isolated transfer.

Nearby transfers within 24 blocks of a moving center contribute to one voice. Snow volume times squared exit speed drives the mix level with a short decay. This audio approximation never feeds the snow solver. At most eight fronts are tracked. Continued movement can start another mix after 3.8 seconds at the updated position. Playback reaches the same 80-block range as the visible snow. There is no continuous sound timer, new block scan or extra per-cell packet.

Run `python tests/field/host.py snow` after the paired field build. Verify a still slope, an isolated transfer, two distant slides, a dense burst and continuing flow. Check the six mono clips with `python tests/field/audio.py`. A rendered client should hear the separate snow impact before the moving slide.

## Credits

Sound effects by [ElevenLabs](https://elevenlabs.io). These mixes combine edited snow recordings, synthesized filtered noise and the [credited impact layers](impact-audio.md) for ice, loose ground, stone and wood.

| Collection | Source |
|---|---|
| [snow-falling](https://elevenlabs.io/sound-effects/snow-falling) | [3lq1yg2kb88.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/3lq1yg2kb88.mp3) |
| [snow-falling](https://elevenlabs.io/sound-effects/snow-falling) | [fli5qdh72wr.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/fli5qdh72wr.mp3) |
| [snow-falling](https://elevenlabs.io/sound-effects/snow-falling) | [738jqco7blg.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/738jqco7blg.mp3) |
| [snow-falling](https://elevenlabs.io/sound-effects/snow-falling) | [std4i1g12b.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/std4i1g12b.mp3) |
