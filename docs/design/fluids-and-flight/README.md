# Fluids and flight: a course in the handbook

Asked for by Ken on 2026-12-25: a whole course that one can read in the game, as in the theory part of the training for aircraft mechanics. From what a fluid is to how a helicopter lands without an engine. **The text is written in full, in the files below.** Nothing is in the game yet.

**For whom:** a motivated teenager can follow it, an aircraft mechanic can sign it. Nobody has to read it to play. It is about the real world and true there. Only chapter 16 speaks about the game.

## The course

| Chapter | Pages | About |
|---|---|---|
| [1 Measures, forces and motion](course-01-measures.md) | 7 | mass, weight, density, Newton, energy and power, what goes with what, levers |
| [2 Fluids at rest](course-02-fluids-at-rest.md) | 8 | pressure, depth, measuring it, hydraulics, buoyancy, floating upright |
| [3 The gas laws](course-03-gas-laws.md) | 6 | Boyle, Charles, Gay-Lussac, ideal gas, density, slow and fast changes |
| [4 The atmosphere](course-04-atmosphere.md) | 8 | what air is, pressure, temperature, density, damp air, standard atmosphere, altitudes, wind |
| [5 Fluids in motion](course-05-fluids-in-motion.md) | 8 | streamlines, flow rate, Bernoulli, Venturi, viscosity, Reynolds, boundary layer |
| [6 The aerofoil and lift](course-06-aerofoil.md) | 8 | parts, how lift arises, pressures, formula, angle of attack, stall, ice |
| [7 Drag](course-07-drag.md) | 8 | form, friction, interference, induced, best speed, falling |
| [8 The whole wing](course-08-wing.md) | 6 | aspect ratio, vortices, ground effect, washout, flaps, slats, spoilers, speed brakes |
| [9 Theory of flight](course-09-flight.md) | 9 | level, power, climb, glide, turn, load factor, weight, altitude and heat, take-off |
| [10 Stability and control](course-10-stability.md) | 8 | axes, tail, dihedral, fin, controls, adverse yaw, trim, flutter |
| [11 Weight and balance](course-11-weight-balance.md) | 6 | datum, arm, moment, worked example, limits, weighing |
| [12 Propellers](course-12-propellers.md) | 8 | thrust, blade element, pitch and slip, constant speed, forces, turning effects, nacelles |
| [13 Rotary wings](course-13-rotary-wings.md) | 7 | hover, controls, ground effect, flapping, limits, autorotation |
| [14 Balloons and airships](course-14-balloons-airships.md) | 7 | static lift, hot air, light gas, pressure height, airships, mass that floats |
| [15 A look at high speed](course-15-high-speed.md) | 2 | speed of sound, shock waves |
| [16 This world and the real one](course-16-this-world.md) | 3 | what the game works out, simplifies and leaves out |
| [17 Reference](course-17-reference.md) | 3 | letters, units, all formulas, word index |

**112 pages, about 37,000 words.** Each `##` heading is one handbook page, with links back and on. Chapters 1 to 14 end with a summary, questions and answers, chapter 15 with questions.

## Around it

| File | What is in it |
|---|---|
| [Pictures](pictures.md) | nine kinds, used in 131 places. [Mock-up of the wing](wing-mockup.svg) |
| [How it works in the handbook](handbook-engine.md) | how pages are built, how a picture can move, cost, traps |
| [Which mod owns it](owner.md) | Horizons & Hulls, and why |
| [Checks](checks.md) | how the course and chapter 16 are proven. `check_numbers.py` works out 240 sums again |
| [Build order](build-order.md) | steps, size, risks, questions for Ken |
| [Sources](sources.md) | syllabi, NASA, FAA, dates, and what was not looked up |

## Rules for the text

1. Definition, reason, formula in words, formula in letters, example with numbers, common mistakes. In this order where it fits.
2. Every "goes with" says **what is held constant**.
3. Metres, kilograms, seconds, newtons. The same four example machines all the way through.
4. Pages of 200 to 550 words, one subject each.
5. The course never speaks about the game before chapter 16, and gives no building tips anywhere.
6. Titles of pages do not contain names of blocks, so that whoever searches for a part finds the part ([why](handbook-engine.md#traps)).
7. The files here are the only source. A script turns them into pages. Nobody edits the text in two places.
