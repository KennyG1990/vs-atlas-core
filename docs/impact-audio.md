# Impact audio

Atlas uses the two blocks at the contact point. A wood hull hitting granite and a metal hull hitting the same granite have different sounds. An intact hit uses the same set of recordings in either direction. When terrain actually breaks, the sound identifies which side failed. A stone passing through oak plays splintering wood. A wood beam breaking masonry plays crumbling stone.

Each of the 85 impact cues has six mixes. The server selects one pre-mixed mono Vorbis file per accepted event at the contact. Damage, impulse and trajectory are independent of sound. The eight families cover 36 intact pairs. Glass includes ice. Stone includes masonry and ore. Soil includes plants and cloth. Wood, metal, snow, sand and gravel have separate families. Unclassified materials use stone. Six families of breakable terrain yield 48 directional break sounds. Metal and snow have no terrain break cue. Granite against a living target has its own sound.

- Each cue has its own order. A shuffled set uses all six takes. Each take can move at most one slot earlier in the next set, so every five consecutive plays of a cue are different. Atlas and the standalone rig share the order on a paired server.
- Woodcutting adds six stone axe and six metal axe mixes. The local player hears the usual hit cadence. Only the selected clip changes. Heavy World broadcasts the successful final cut to other listeners and requests the [tree fall](tree-sounds.md) separately. Unknown axe materials retain the usual local sound.
- Moving bodies use the existing energetic contact solver. Two moving bodies use the intact cue because their possible cell removals are queued and can still be rejected.
- A body permits up to two different pairs in a rolling 90 ms interval. Both participants must admit the sound. There is a server ceiling of 16 body sounds per 33 ms interval. Quieting dense contacts never suppresses physical responses.
- The standalone trebuchet owns its projectile playback. The field build copies the selector and the 90 applicable recordings into its own namespace. The shared impact service itself stays silent to prevent duplicates. A positive terrain break count selects a directional break.
- Volume compression is an artistic mapping from impact work. These effects use recorded samples and edited layers. They do not predict sound pressure or acoustic propagation.

Run the paired field build, then `python tests/field/audio.py`, `python tests/field/host.py rebound` and `python tests/field/host.py contacts`. Check client playback separately with an oak collision, an iron collision at the same wall and a granite shot through a post.

## Audio credits

Sound effects by [ElevenLabs](https://elevenlabs.io). The following free catalog effects were cut, resampled and layered offline. No external service is used in the game.

| Collection | Source |
|---|---|
| [clink](https://elevenlabs.io/sound-effects/clink) | [m02nz172r7.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/m02nz172r7.mp3) |
| [crunch](https://elevenlabs.io/sound-effects/crunch) | [tskdtxks09c-crunch-sfx-6.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/tskdtxks09c-crunch-sfx-6.mp3) |
| [crunch](https://elevenlabs.io/sound-effects/crunch) | [584i6m60boh-crunch-sfx-8.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/584i6m60boh-crunch-sfx-8.mp3) |
| [crunch](https://elevenlabs.io/sound-effects/crunch) | [2xu7u5xhzxm-crunch-sfx-9.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/2xu7u5xhzxm-crunch-sfx-9.mp3) |
| [dropping](https://elevenlabs.io/sound-effects/dropping) | [1n1gmun7z1j.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/1n1gmun7z1j.mp3) |
| [dropping](https://elevenlabs.io/sound-effects/dropping) | [5i1mcjd58sy.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/5i1mcjd58sy.mp3) |
| [dropping](https://elevenlabs.io/sound-effects/dropping) | [tjgitapqgtm.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/tjgitapqgtm.mp3) |
| [gravel](https://elevenlabs.io/sound-effects/gravel) | [nomi7ol5k.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/nomi7ol5k.mp3) |
| [gravel](https://elevenlabs.io/sound-effects/gravel) | [rosne1i3s4.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/rosne1i3s4.mp3) |
| [gravel](https://elevenlabs.io/sound-effects/gravel) | [7gjx2jxusqf.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/7gjx2jxusqf.mp3) |
| [gravel](https://elevenlabs.io/sound-effects/gravel) | [9yuumm9l4ph.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/9yuumm9l4ph.mp3) |
| [hammer](https://elevenlabs.io/sound-effects/hammer) | [bc1u6nj7wwf-hammer-sfx-0.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/bc1u6nj7wwf-hammer-sfx-0.mp3) |
| [hitting](https://elevenlabs.io/sound-effects/hitting) | [4nu2vk6l8y8.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/4nu2vk6l8y8.mp3) |
| [metal-clang](https://elevenlabs.io/sound-effects/metal-clang) | [9431fomvbmn-metal-clang-sfx-3.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/9431fomvbmn-metal-clang-sfx-3.mp3) |
| [metal-clang](https://elevenlabs.io/sound-effects/metal-clang) | [h701q4k7yqv-metal-clang-sfx-4.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/h701q4k7yqv-metal-clang-sfx-4.mp3) |
| [sand](https://elevenlabs.io/sound-effects/sand) | [amia53a146k.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/amia53a146k.mp3) |
| [thud](https://elevenlabs.io/sound-effects/thud) | [105dar8es7mj-thud-sfx-1.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/105dar8es7mj-thud-sfx-1.mp3) |
| [thud](https://elevenlabs.io/sound-effects/thud) | [fk6m2wk10xe-thud-sfx-10.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/fk6m2wk10xe-thud-sfx-10.mp3) |
| [thud](https://elevenlabs.io/sound-effects/thud) | [b102ismmvb9-thud-sfx-3.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/b102ismmvb9-thud-sfx-3.mp3) |
| [thud](https://elevenlabs.io/sound-effects/thud) | [swq9csq0oe-thud-sfx-7.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/swq9csq0oe-thud-sfx-7.mp3) |
| [thud](https://elevenlabs.io/sound-effects/thud) | [1jh94e1rktf-thud-sfx-9.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/1jh94e1rktf-thud-sfx-9.mp3) |
| [wood-breaking](https://elevenlabs.io/sound-effects/wood-breaking) | [kmgbwycmdsi.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/kmgbwycmdsi.mp3) |
| [wood-breaking](https://elevenlabs.io/sound-effects/wood-breaking) | [zfxotw8qnrh.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/zfxotw8qnrh.mp3) |
| [hammer](https://elevenlabs.io/sound-effects/hammer) | [aevx4cqeqav-hammer-sfx-2.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/aevx4cqeqav-hammer-sfx-2.mp3) |
| [hammer](https://elevenlabs.io/sound-effects/hammer) | [smoix58dxl-hammer-sfx-9.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/smoix58dxl-hammer-sfx-9.mp3) |
| [wood-breaking](https://elevenlabs.io/sound-effects/wood-breaking) | [8khaujnqwap.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/8khaujnqwap.mp3) |
| [wood-breaking](https://elevenlabs.io/sound-effects/wood-breaking) | [nkg2bxfaw6h.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/nkg2bxfaw6h.mp3) |
| [wood-breaking](https://elevenlabs.io/sound-effects/wood-breaking) | [c7ch3pgdbm4.mp3](https://eleven-public-cdn.elevenlabs.io/payloadcms/c7ch3pgdbm4.mp3) |
