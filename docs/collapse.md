# Structural collapse on Vintage Story 1.22.8

The server still tests the same six faces, refuses protected or supported sections, and moves at most 72 connected blocks as one body. The change reduces temporary positions, resolves repeated ordinary materials once per assembly, and stores the last observed block IDs in 128-cell pages. Empty areas need no mirror until occupied. Dirty chunks still scan every page, including areas previously full of air. As before, a chunk with no block layer and no known blocks can skip the scan. A densely filled chunk pays some extra array overhead.

## Field comparison

The [fixture](../tests/field/Collapse.cs) runs 64 alternating tree and tower failures per fresh server. The candidate was `87fca48`, before the separate ground-friction change in `962002c`. The order was baseline (`52844f1`), candidate, candidate, baseline with identical fixtures and Trebuchet `bf118a2`. Exclude the first four of each shape per server for the warm comparison. Each row covers 56 observations per build. Times are elapsed milliseconds. The 95th percentile uses nearest rank.

| Detached blocks | Median ms before → after | p95 ms before → after | Maximum ms before → after | Median bytes before → after |
| --- | ---: | ---: | ---: | ---: |
| 66 timber tower | 1.225 → 0.923 | 2.065 → 1.284 | 30.78 → 15.20 | 1,187,120 → 124,352 |
| 55 tree | 1.021 → 0.862 | 1.648 → 1.298 | 14.79 → 9.64 | 1,178,000 → 116,392 |

The stopwatch surrounds one real queue pass after the support is cut. Bytes cover allocations on the calling thread. Setup, the projectile sweep, later body ticks, rendering and background work are outside the measurement. The shared host was under variable load. First detachments took 107.85 and 71.99 ms before, 161.11 and 71.28 ms after. Across all 128 observations per build including warmup, the mean went from 2.90 to 3.04 ms. Cold latency remains unresolved.

The fixture checks every cell and repeats the initial physical state on each release. Matching the two `shape` records across builds verifies the same mass, local centre of mass, inertia, position and initial linear and angular velocities. Each run also checks an actual landing, three rejection cases, edits across chunk and page boundaries, then a server restart and another removal. Landing is a bounded check. Paths through the air can vary between runs.

## Reproduce

With the game and .NET 10 available, run from this repository with the separate Trebuchet checkout alongside it.

```shell
python tests/field/build.py ../vs-trebuchet
python tests/field/host.py collapse
```

For the baseline, use a separate checkout at `52844f1` and copy the three fixture files `tests/field/{Collapse.cs,Field.cs,host.py}` from the candidate before building. Compare the two shape lines and retain all timing lines, including the first release. Each run should report nine checks and two more on restore.
