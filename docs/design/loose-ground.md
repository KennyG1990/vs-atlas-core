# Loose ground slides

**Wanted:** the ground follows physics too. Requested on 26 December 2026.

**Today:** the game lets sand and gravel drop straight down, and now and then to the side. Rock can cave in, if the world has that switched on. A wall of sand ten blocks high stands for ever as long as something is below it.

## What you see then

1. Dig into the foot of a sand dune and it runs after you, until the slope is as steep as sand can be and no steeper.
2. Tip gravel off a cart and it makes a cone, not a tower.
3. A slope with grass on it stands steeper than a bare one. After days of rain it may come down.
4. Whoever stands below is pushed along and hurt, or buried and has to dig. Boats, carts and trunks are carried with it.

## How it works

- **Each loose material has its own steepest slope.** They are close to the real ones:

| | Slope | In blocks |
|---|---|---|
| Dry sand | 34° | 2 up for 3 across |
| Gravel | 38° | 4 up for 5 across |
| Bare soil, damp | 45° | 1 up for 1 across |
| Soil held by grass and roots | 60° | 7 up for 4 across |
| Soaked soil, mud | 20° | 1 up for 3 across |

- **It is sums, not bodies.** A slide moves blocks from the top of the slope to its foot, all at once. What flies through the air is for the eye and at most 40 blocks at a time. A thousand bodies of sand would cost a hundred times more and look the same.
- **It wakes when something changes next to it** and sleeps when the slope is right. A desert at rest costs nothing.
- **It pushes.** How much slides and how fast gives the push on people, carts and ships, with the same rule as for moving water.
- **It takes over from the game's own rule** for these materials. Both at once would work against each other.

## What it may cost

The aim is 0.3 ms a tick for all slides together. One slide moves at most 400 blocks. What is left comes in the next one, as with a real slope.

## Decided

- **Dirt counts, and a dirt hut stays up.** Dirt that somebody puts down by hand is stamped firm. It stands straight up to three blocks high, which is a first shelter or a low wall. Built higher it needs a slope or something to hold it, or it slumps. Packed dirt, paths and fields don't slide.
- **Hills made by the world stay as they are** until somebody digs. Many are steeper than sand should be, and nobody wants a landscape that runs flat while they look at it.
- **Land claims hold.** Sand slides up to them and stops.
- **Heavy things sink into soft ground later.** A ship that lands in mud is a nice story, and it needs this first.

## Done when

- [ ] Each material comes to rest at its own slope, within one block over ten.
- [ ] Not a single block is lost or made, over 10,000 slides.
- [ ] Digging a tunnel into a dune fills it up behind you.
- [ ] A dirt hut, three blocks high and one thick, stands through a week of rain. A dirt tower of eight does not.
- [ ] Ten people digging in a desert cost less than 0.3 ms a tick.
- [ ] Seen in the running game.
