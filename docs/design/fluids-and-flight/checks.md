# Checks

Two things have to be right: **the course** (true outside) and **chapter 16** (true about the game). They are checked separately.

## The course

| What | How | State |
|---|---|---|
| Every sum in the text | `python check_numbers.py` in this folder works out 240 of them again and looks for the printed figure in the chapter | passes |
| Every formula and fact | Against sources, see [Sources](sources.md) | done, with the exceptions named there |
| The word index of chapter 17 | Each word really stands on the page named | checked once |
| It reads well for a beginner | Two or three people without physics read chapters 1 to 4 and answer the questions | open |
| It would pass with a professional | A qualified aircraft maintenance professional, if possible also a flight instructor. A helicopter person for chapter 13 | open |

`check_numbers.py` stays the check when texts are changed later: a wrong figure or a sentence it can no longer find is an error.

## Chapter 16: what the game does

All of this describes the state after the change to real air. **Each row has to be checked again when that is finished.** "Code" means read in the source on 2026-12-25, nothing was run.

| Statement | Where in the code | Proven by |
|---|---|---|
| Density by the gas law. 1.225 kg at 15 degrees at the sea | `Air.Density` | new: five temperatures against the table on page 3.4 |
| It falls with height, 25 metres for each block | `Air.Metres`, `Air.Density` | robot: *the air at .. blocks above the sea*. When I read it, it still multiplied by 250 |
| Temperature from climate, season, hour, height. Coldest at 4, warmest at 16 | the game's `ModTemperature`, `Climate`; ours: `Forces.Weather` | new: temperature for each hour of a day |
| Floating by displaced water, where it acts | `Forces.Float` | robot: *Archimedes: it pushes its own weight of water aside*, *cargo makes it lie deeper, by its weight* |
| Balloon lift = volume × difference | `GasBag.LiftKg` | robot: *hanging still, lift equals weight*, *lift grows with the size of the bag*. New: two outside temperatures |
| Heat through burner and skin | `GasBag.LossWatts`, `Ship.Heat` | new: time to cool by half, two sizes |
| 1.6 kg of air go along for each block | `Air.Along`, `SubGridBody.Moves` | new: push of known size, speed after ten seconds |
| Skin counted by block faces, half as large again as a smooth ball | `HullMap`, `GasBag.Skin` | worked out: 3,240 faces against 2,123 square metres for 9,200 blocks |
| Drag with the square of airspeed | `Forces.Drag`, `Forces.Airflow` | new: rope pull of a moored ship at 8 and 16. It comes to 3.9 times, not 4, because half a block a second of eddies is added |
| A block 1.1, a ball 0.24 as drag coefficient | comment in `Forces.Drag` | not checked here |
| Rudders and sails gain up to 24 degrees, then stay | `Ship.Board`: 3 × sine, at most 1.2, reached at 23.6 degrees | new: push at 10, 20, 24 and 35 degrees |
| Propeller thrust, torque, stream, also backwards | `Ship.Engines` | new: thrust and turns standing still, against 0.13 ρ n² D⁴ and 0.085 ρ n³ D⁵ |
| A windmill on a ship that drifts with the wind stands still | `MillHead.Feel` | robot has windmill checks aboard. New: way equal to the wind |
| Water over a rim: 1.7 × height^1.5 for one block of width | `Forces.Float`, basins | robot part *o* floods a hull. New: against the formula |
| The list of what does not exist | searched `AtlasCore/src` and `HorizonsHulls/src` for it, found nothing | again at every release |

**Weights** from density × volume came in while this was written: [What things weigh](../../weights.md), `Matter.cs`, robot part `kg`. Chapter 16 says so already. The densities of pine, oak, ice and steel on page 1.2 are the same as there. That a chest's contents weigh nothing is said there too, and will change.

## The handbook

One check in the real game (robot part *craft* opens the handbook already):

1. Every page opens, twice, with another in between. No error in the log. ([Why twice](handbook-engine.md#traps).)
2. Every tag is known, every link leads somewhere, no curly brackets.
3. Every slider moves its picture. The figures at both ends match the formula.
4. A picture outside the window costs nothing. In view at most 0.5 ms a frame.
5. In single player with the game paused the pictures still move.
6. ρ, α, μ, π, √ and ² show as letters, not as boxes.
7. Photos of every page at small, normal and large interface size, looked at by a person.

## Found on the way, about the game

Already reported, written down so that it is not lost. Worked out, not measured.

- `HelmClient.Highest` uses `Air.Climbs`, which leaves out that it gets colder with height. It tells too low a ceiling: 56 blocks against about 156 for a balloon that lifts 1.18 times its load.
- One burner of 3 megawatts just balances the heat loss of a round bag of 9,200 blocks at 105 degrees over outside. Larger ones never get there.
- The page *Building a ship* says that a balloon carries a fifth less at 100 blocks. That is right for density. A bag at its hottest loses 10 percent.
