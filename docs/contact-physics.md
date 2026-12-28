# What happens when a hull strikes a wall

At 60° from a head-on hit, the hull has only a quarter of the energy available to crush the wall, given the same contact speed and effective mass. Much of the motion runs along the wall. A turning bow can hit hard even when the centre of the hull barely moves.

## Work at the contact point

For one rigid body against fixed terrain, take the velocity at the hit, `v = vCentre + ω × r`, where `r` runs from the centre of mass to the hit. With the outward unit normal `n`, closing speed is `u = max(0, −v · n)`. A separating point supplies no impact energy. For any unit direction `d`, the effective mass satisfies `1/m_d = 1/m + (r × d) · I⁻¹(r × d)`, using world-space inertia. An off-centre impulse changes angular momentum by `r × J`. [Baraff, collision response](https://www.cs.cmu.edu/~baraff/pbm/rigid2.pdf#page=14)

The normal energy `E = ½ m_n u²` scales with `cos² θ` for angle θ from head-on. For an intact, frictionless bounce with restitution `e`, normal impulse is `(1 + e) m_n u` and normal energy loss is `(1 − e²) E`. For sliding, recompute the slip after the normal impulse. Oppose it with at most `min(m_t × slipSpeed, μ × normalImpulse)`, where `t` follows the slip and μ is friction. [Catto, sequential impulses](https://box2d.org/files/ErinCatto_SequentialImpulses_GDC2006.pdf#page=25)

## What experiments measured

| Contact | Result |
|---|---|
| [Granite spheres, each 1 m across](https://doi.org/10.1016/j.icarus.2010.09.003) | 66 head-on impacts near 1 m/s gave e = 0.83 ± 0.06. |
| [Pine balls dropped on pine, tables 1 and 2](https://mostwiedzy.pl/pl/publication/download/1/theoretical-and-experimental-assessment-of-parameters-for-the-non-linear-viscoelastic-model-of-struc_66459.pdf#page=7) | e fell from 0.53–0.58 at 1 m/s to 0.40–0.44 at 4 m/s. |
| [Sawn Scots pine sliding on pine](https://doi.org/10.3989/mc.2014.03913) | Kinetic μ was 0.08 along the grain on radial faces and 0.17 across the grain on end faces. |

[Limestone drops onto concrete](https://doi.org/10.5194/nhess-18-3045-2018) showed that rebound and spin varied with angle, measured there from the surface. These tests give comparisons only. Atlas material coefficients and [block fracture costs](../AtlasCore/src/Physics/Matter.cs) are game estimates. [Twenty quarry drops](https://doi.org/10.1016/j.ijrmms.2008.09.007) found no single energy threshold for fragmenting layered rock. In a breach, crushing, fracture and debris motion share one energy budget. Only the remainder can drive the hull through.

## When snow moves

A disturbance asks the [snow solver](../AtlasCore/src/Snow/Avalanche.cs) to check for a downhill path. From rest, the transferred layer must drop more than `tan(30°)` blocks per horizontal block. Level snow stays put. This game rule approximates [loose snow gathering more snow downhill](https://avalanche.org/avalanche-encyclopedia/avalanche/avalanche-type/loose-snow-avalanche/). Atlas omits the [weak-layer cracking involved in slab release](https://doi.org/10.5194/nhess-23-293-2023).
