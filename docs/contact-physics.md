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

## How much comes back

[ImpactResponse](../AtlasCore/src/Impact/ImpactResponse.cs) models the fraction of normal energy returned, e². Wood uses the pine observations above, interpolated from 1 to 4 m/s. Rock and ore use the low-speed granite value at 1 m/s. Metal uses the stainless steel sphere reference of 0.95 at 0.3 m/s. Other solids retain the Atlas fallback of 0.1 at 1 m/s. Above each upper reference speed, e falls with the inverse fourth root of the normal speed, following the high-speed branch of [this particle collision model, equation 1](https://arxiv.org/pdf/cond-mat/0502172#page=2). The reference speeds are calibration anchors. Applying this trend to other materials and sizes is an extrapolation.

For two different solids, Atlas weights their returned energy fractions using the same inverse resistance split as compression. A target with less resistance takes more work. For a projectile or swept hull cell, the remaining intact fraction further limits the returned energy. Rebound cannot use work spent on wear. For two moving bodies, the lost energy sets the budget for wear, and impulses are equal and opposite. Persistent spin is tracked on moving bodies. For a free spherical shot, the single-contact friction limit allows for spin-up, but the flight state stores only translation.

## Loose ground

The normal resistance in a loose cell is **F = kz + bu²**, with depth z and normal speed u. For swept area A = πr² and densities ρ of the source and ρg of the bed, b = 2.7μρgA and k = 8μ√(ρρg)gA. These terms come from [Katsuragi and Durian, equation 8](https://arxiv.org/pdf/1304.4212#page=4). The measurements use small projectiles and dry grains. Soil cohesion, packing and moisture are not resolved. Atlas approximates μ with its [loose ground slopes](design/loose-ground.md), using 2/3 for sand, 4/5 for gravel and 1 for soil.

Integrating dK/dz = −2bK/m − kz gives the remaining normal energy, clamped at zero. Gravity is already in the motion step. Each breached cell uses its own thickness along the struck axis, starting depth at zero per voxel. Resistance and breaking the cell represent overlapping displacement work, so the larger cost applies once. The next sweep tests the actual backing. This is a discrete approximation, especially across deep beds or irregular shapes.

Loose contacts return no elastic normal impulse. Real [grazing experiments in sand](https://arxiv.org/abs/2002.01468) include skips and roll-out. Atlas allows a friction-limited skid and omits lift from ejected grains. A supported projectile sheds speed at μg over a bounded horizontal sweep. The slope is a proxy for skid resistance. Solid faces use 0.5 for the skid. Support is checked every step. Ordinary body support stays with the ground solver.

Run `python tests/field/host.py rebound` after a field build to check the energy balance, layered contacts, skids, assembled bodies and symmetric pair impulses.

## When snow moves

A disturbance asks the [snow solver](../AtlasCore/src/Snow/Avalanche.cs) to check for a downhill path. From rest, the transferred layer must drop more than `tan(30°)` blocks per horizontal block. Level snow stays put. This game rule approximates [loose snow gathering more snow downhill](https://avalanche.org/avalanche-encyclopedia/avalanche/avalanche-type/loose-snow-avalanche/). Atlas omits the [weak-layer cracking involved in slab release](https://doi.org/10.5194/nhess-23-293-2023).
