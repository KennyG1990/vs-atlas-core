# Ropes with weight and tension

Asked for by Ken on 2026-12-24, in full on 2026-12-25.

**The trip it makes possible:** park the ship over a place you want to explore, throw a rope down, rappel, tie the rope to something solid so that the ship stays moored, look around, climb back up the rope or a rope ladder, untie and fly on.

**Two parts.** The physics are in Atlas Core, for every mod to use. The coils, chains and ladders are in a small mod of their own, Real Ropes. It works in a cave or on a cliff without any ship.

## A rope is real

- **Tension.** A slack rope hangs in a curve and pulls on nothing. A tight one pulls on both ends with the same force. The pull follows at every step from what hangs and tugs on it.
- **It breaks** when the pull stays above what its material bears for a tenth of a second. A jerk of 1.6 times that breaks it at once. Above half of it, the rope creaks. Then it is two ropes, and what hung from it falls.
- **Length** from half a block to 60 blocks. Two coils make a longer one, one cut in half makes two.
- **Weight.** A long rope is heavy, and a climber weighs 80 kg. The ship carries both.
- **It stretches** a little under load: flax by 8 percent before it breaks.

| Material | Rope bears | Ladder bears |
|---|---|---|
| Reed | 0.5 t | 1 t |
| Leather | 1 t | 2 t |
| Flax | 4 t | 8 t |
| Iron chain | 10 t | |
| Steel chain | 25 t | |

**What that means for a moored ship.** The air is as thick as the one that carries ships, so wind pulls hard. A 13 t airship in a wind of 3 blocks a second pulls 2.3 t on its rope, which flax holds. The pull grows with the square of the wind: at 4 blocks a second it is 4 t and flax gives way. For storms take chain, or several ropes.

## In your hands

| You want to | Do this |
|---|---|
| Tie an end | Right-click a block with the coil, on land or aboard. The rest pays out while you walk. |
| Throw the rest | Aim into the air, hold right-click, let go |
| Pick up a loose end | Right-click it with an empty hand |
| Take hold | Right-click the rope, or its knot |
| Climb | W up, S down, Shift slides, A and D swing, Space lets go. Keep W pressed at the top to step off. |
| Haul in | Hold right-click on a knot. You can pull 70 kg. |
| Let out | The same with Shift |
| Coil it up | Ctrl and right-click a knot or a loose end |
| Hang a ladder | Right-click the edge of a deck or a wall with it |

Look at a rope to see its length, how much it carries and how close that is to breaking.

## Balloons on ropes

A bag tied to a hull with ropes is a body of its own. The capstan finds it by following the ropes up, launches both together and turns both back into blocks after landing.

- A rope between a hull and balloon cloth is a **stay**: a straight line with no bends, as cheap to work out as a joint.
- Every stay carries its share. When one breaks, the others take over its load. When they cannot, the balloon flies off without you.
- A balloon over a ship that lies still keeps itself up with a small flame.
- Ships in one piece, held together by rigging blocks, fly as before.

## How it works

- The server works out each rope as a chain of points, one every 0.8 blocks. All the pulls of ropes that share a ship are solved together, so a moored ship with twelve stays doesn't shake.
- Ropes run round blocks and over the rails of ships that lie at any angle.
- A rope at rest costs nothing until something moves it. Every few seconds it checks that what it lies on is still there.
- Each player's game draws the rope in step with the ships and ties its ends exactly to them. The climber moves in their own game at once and tells the server *so far along this rope*. Nobody is shaken off on a slow line.

## For other mods

`IAtlasPhysicsApi`: `AddRope`, `TieRope`, `SetRopeLength`, `ThrowRope`, `RemoveRope`, `GrabRope`, and the events `RopeBroke` and `RopeCameOff`. An end is loose, in somebody's hand, or tied to the world or to a body.

## Left for later

- A drum that hauls in more than a hand can, and a cargo hook on the end of a rope
- A grapnel that catches an edge or a tree
- Ropes in three thicknesses, and wear before the break
