# What a server can carry

The question, 2026-12-25: how far can the physics go without taxing the game or the server? Wanted is what [Aglade](https://store.steampowered.com/app/5548080/Aglade/) shows, and performance on multiplayer servers first. Aglade is made for playing alone or with friends, so its way of doing things can't simply be copied.

## The short answer

Everything Aglade shows fits on a server, and flowing water as well, where it is on the move. Only one thing does not: calculating all the air around every ship.

## Measured

On the development computer, with six other game servers running beside it. Every method was first checked against known answers. Run it again with `dotnet run --project tests/limits -c Release`.

| What | Cost | Verdict |
|---|---|---|
| Wings, tail and rudder of one plane, with lift, drag and stall | 0.01 ms a step | Yes. 100 planes: 2 ms a tick |
| Air over wings and sails that shade and lift each other | 0.02 to 0.08 ms a step for 50 to 300 blocks. 10 to 90 ms once when the shape changes | Yes. The one-off part runs beside the game |
| Big waves under one hull | 0.08 ms a tick | Yes. 20 ships: 1.6 ms |
| Does a building still stand after losing a block | 0.06 ms for 1,500 blocks, 0.5 ms for 15,000 | Yes, a few a tick |
| Flowing water, 64 by 64 blocks on the move | 0.3 ms a step | Yes |
| Flowing water, 128 by 128 | 1.4 ms a step | Yes, one or two such places |
| Flowing water, 256 by 256 | 5 ms a step | Too much at full pace. In turns, or slower |
| A lake at rest | nothing | Yes |
| All the air round one ship, block by block | 66 ms a step, several steps a tick | No. A tick lasts 33 ms |

Today's airships, for comparison: a whole test server with one under way took 2.1 ms a tick, with three 2.9 ms. So each further one costs about 0.4 ms.

## Limits

All physics together may use **8 of the 33 ms** a tick has. What goes over waits its turn, in this order: far water first, then water nearby, then checks on buildings. Ships people stand on never wait.

| Part | Limit a tick |
|---|---|
| Ships, planes and their ropes | 4 ms |
| Flowing water | 2 ms |
| Things that break and fall | 1.5 ms |
| Waves | 0.5 ms, by checking big hulls at fewer places |

## Who calculates what

- **The server:** everything that moves, breaks, floods or hurts.
- **Each player's computer:** what it looks like. Waves are drawn from the same formula the server uses, so nothing has to be sent. Spray, smoke, streaks of air over a wing and splinters are pictures only.

## Order

1. **Wings.** Cheapest, and ships gain at once: gliders, planes, keels and better sails.
2. **Waves.** Boats ride the swell. Storms get dangerous.
3. **Diving.** Tanks that take in and pump out water. Diving planes are wings in water.
4. **Things that break and fall.** Trees, walls and roofs come loose as solid bodies.
5. **Flowing water,** as planned in [water](water.md).

Arms that move by themselves on animals are animation and not physics. They belong to a mod about animals.

## How we know a step is done

It stays within its limit with 20 ships and 8 players, two players 100 ms apart see the same thing, and its numbers match known answers.
