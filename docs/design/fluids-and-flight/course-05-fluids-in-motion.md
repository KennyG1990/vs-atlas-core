# Chapter 5: Fluids in motion

**What this chapter gives you:** how streams behave: why they get faster in narrow places, what that does to pressure, and what happens where a fluid rubs along a surface.

**Pages:** [5.1 Streams and streamlines](#51-streams-and-streamlines) · [5.2 Flow rate and continuity](#52-flow-rate-and-continuity) · [5.3 Bernoulli's theorem](#53-bernoullis-theorem) · [5.4 The Venturi tube and airspeed](#54-the-venturi-tube-and-airspeed) · [5.5 Viscosity](#55-viscosity) · [5.6 Laminar, turbulent and the Reynolds number](#56-laminar-turbulent-and-the-reynolds-number) · [5.7 The boundary layer](#57-the-boundary-layer) · [5.8 Summary and questions](#58-summary-and-questions)

## 5.1 Streams and streamlines

**Relative airflow.** Does it matter whether the air moves past a wing, or the wing through the air? No. Only the motion of one against the other counts. So wings can be tested standing still in a wind tunnel, and in drawings the aircraft stands still and the air comes towards it. Unless said otherwise, "speed" in this course is speed *through the air*, called **airspeed**. Speed over the ground is airspeed plus or minus the wind.

*Example.* 50 metres per second through the air against a wind of 10: 40 over the ground. With it: 60. The wing notices no difference.

**A streamline** is the path that a bit of fluid takes when the flow is steady. Draw many, and you see the flow. Two rules help to read such a picture:

1. Fluid never crosses a streamline. So two neighbouring lines are like the walls of a pipe.
2. **Where the lines come closer together, the fluid is faster.** The next page says why.

**Steady flow** looks the same at every moment, although always new fluid passes through it. A smooth river is steady. A flapping flag is not.

> **Picture.** `<airpicture name="flow" shape="ball" lines="yes" slider="speed" from="1" to="10" start="3"></airpicture>`
> *Dots drift along the lines. Where the lines crowd together the dots hurry.*

**Where a stream hits a body** head on, one streamline ends on its nose. At this **stagnation point** the fluid comes to rest. On both sides of it the stream divides.

**Free stream** is the undisturbed flow far ahead of the body. All speeds and pressures around a wing are compared with it.

**Three things are always preserved** in a flow, and each one gives a tool: mass (page 5.2, continuity), energy (page 5.3, Bernoulli) and momentum (page 1.3, push from changing a stream).

*Back: [4.8 Summary and questions](course-04-atmosphere.md#48-summary-and-questions) · Next: [5.2 Flow rate and continuity](#52-flow-rate-and-continuity)*

## 5.2 Flow rate and continuity

**Flow rate** is how much fluid passes a place in one second.

*Volume flow = area × speed* &nbsp; Q = A × v (cubic metres per second)

*Mass flow = density × area × speed* (kilograms per second)

*Example.* Water runs through a pipe 4 centimetres wide at 2 metres per second. The area is 0.00126 square metres. Q = 0.0025 cubic metres per second, 2.5 litres.

**The law of continuity.** In a steady flow nothing piles up and nothing gets lost. What goes in at one end of a pipe has to come out at the other in the same second. So the mass flow is the same at every place:

*ρ1 × A1 × v1 = ρ2 × A2 × v2*

If the density does not change, it can be left out:

*A1 × v1 = A2 × v2*

**For an incompressible fluid and the same flow rate, speed is inversely proportional to area.** In narrow places it runs faster.

*Example.* The pipe from above narrows from 4 to 2 centimetres. Half the width is a quarter of the area. So the water gets four times as fast: 8 metres per second.

> **Picture.** `<airpicture name="pipe" slider="narrow" from="1" to="0.25" start="0.5"></airpicture>`
> *Count the dots that pass each line. It is always the same number.*
> **Strip.** `<airpicture name="double" if="area 1/2" then="speed 2" held="flow rate and density"></airpicture>`
> **Strip.** `<airpicture name="double" if="speed 2" then="flow rate 2" held="area"></airpicture>`

**In the open** there are no walls, but streamlines take their place. Where they crowd together over a wing, the air is faster.

**Common mistake.** "If I squeeze the end of a hose, more water comes out, because it is faster." It is faster, but there is less of it. The narrow end holds the water back, so the flow rate falls. The law compares two places *in the same stream*, not the hose before and after.

**Near and above the speed of sound** the density changes a lot, and then a narrower pipe no longer always means faster. Chapter 15 touches on this.

*Back: [5.1 Streams and streamlines](#51-streams-and-streamlines) · Next: [5.3 Bernoulli's theorem](#53-bernoullis-theorem)*

## 5.3 Bernoulli's theorem

In the narrow part the fluid is faster. Something must have sped it up, since nothing changes speed without a force (page 1.3). The only force around is pressure. So the pressure in front of it must be *lower* than behind it. **Where a stream has become faster, its pressure is lower.**

How much lower follows from energy. A cubic metre of fluid carries energy as pressure and energy of motion, ½ × ρ × v². If nobody adds or takes any, the sum stays the same:

*p + ½ × ρ × v² = constant along a streamline*

Daniel Bernoulli published the idea in 1738. If the height changes too, ρ × g × h is added as a third part. For air this can be left out.

**The three pressures**

- **Static pressure**, p: what a gauge feels that drifts along with the stream, or a small hole in a wall *along* which the fluid runs.
- **Dynamic pressure**, q = ½ × ρ × v²: what the motion is worth. It is the extra pressure you get when you bring the stream to rest.
- **Total pressure**: both together. It is what acts at a stagnation point.

> **Picture.** `<airpicture name="pipe" tubes="yes" slider="narrow" from="1" to="0.3" start="0.6"></airpicture>`
> *The upright tubes show the static pressure. Where the dots hurry, the column is low.*

*Example.* Water runs at 2 metres per second and in a narrow place at 8. Difference: ½ × 1,000 × (64 - 4) = 30,000 pascals.

*Example.* Air at 40 metres per second, at one place on a wing 80. ½ × 1.225 × (6,400 - 1,600) = 2,940 pascals lower than in the free stream.

> **Strip.** `<airpicture name="double" if="speed 2" then="dynamic pressure 4" held="density"></airpicture>`

**The conditions.** The theorem is right only if

1. you compare places *on the same streamline* (or in a stream that was uniform everywhere further ahead),
2. the flow is steady,
3. friction is small, so outside the thin layer along surfaces,
4. nothing adds or takes energy in between: no propeller, no fan, no burner,
5. the density stays the same: for air, below about 100 metres per second.

**Common mistake: "Fast air has low pressure."** Only compared with slower air *of the same stream*. The air behind a propeller is faster than the air around it, and its static pressure is not lower. The propeller has given it more energy, so its total is higher. The same with the breath from your mouth. The favourite trick of blowing over a strip of paper, which then rises, does not prove Bernoulli. The strip rises because the stream follows its curve and gets bent downwards.

**Common mistake: "The speed makes the low pressure."** The difference in pressure makes the speed. Better still: they come together, and neither is first.

*Back: [5.2 Flow rate and continuity](#52-flow-rate-and-continuity) · Next: [5.4 The Venturi tube and airspeed](#54-the-venturi-tube-and-airspeed)*

## 5.4 The Venturi tube and airspeed

**A Venturi tube** is a pipe that narrows gently and widens again. Giovanni Battista Venturi described it in 1797. In the throat the pressure is low. Connect the throat and the wide part with a gauge, and the difference tells you the flow rate. With another pipe in the throat, the higher pressure outside pushes something in: fuel in a carburettor, paint in a spray gun.

*Drop in pressure = ½ × ρ × (v2² - v1²)*

The widening part has to be long and gentle. There the stream runs from low to higher pressure, uphill so to say, and if it widens too quickly the flow comes off the wall and swirls (page 5.7).

**Half a Venturi is not a wing.** Books sometimes say that the curved upper side of a wing forms a narrow place, with the undisturbed air above as the other wall. There is no such wall. This picture gives wrong speeds, and it cannot explain why a flat plate lifts.

**Measuring airspeed.** A small tube that points forward brings air to rest in it. There acts total pressure. Holes in the side of the fuselage feel static pressure. The difference is dynamic pressure, and from it follows speed. This is the **pitot-static** system, named after Henri Pitot.

*v = √(2 × q ÷ ρ)*

*Example.* The difference is 1,531 pascals. At sea level: √(2 × 1,531 ÷ 1.225) = 50 metres per second.

> **Picture.** `<airpicture name="flow" shape="pitot tube" slider="speed" from="0" to="80" start="50" readout="static,dynamic,total"></airpicture>`
> *Static and total pressure, and the gauge between them.*

**Indicated and true airspeed.** The instrument cannot measure density. It assumes 1.225. In thinner air the same dynamic pressure needs more speed. At 3,000 metres, with a density of 0.909, the instrument shows 50 while the aircraft does 50 × √(1.225 ÷ 0.909) = 58.

This looks like an error, but it is useful. Lift and drag depend on dynamic pressure as well. So an aircraft stalls at the same *indicated* speed at every altitude, although its true speed is higher up there. To navigate you need the true speed. To fly you need the indicated one.

*Back: [5.3 Bernoulli's theorem](#53-bernoullis-theorem) · Next: [5.5 Viscosity](#55-viscosity)*

## 5.5 Viscosity

Two layers of a fluid that slide over each other rub. The faster one drags the slower one along, and the slower one holds the faster one back. How strongly is the **viscosity** of the fluid. Honey has much, water little, air very little: air's is about 60 times smaller than that of water. But it is not nothing, and without it no wing would work.

**The no-slip rule.** Right at a surface a fluid does not move at all against it. The lowest molecules stick. That is why dust stays on a fan that turns fast. A little further out the fluid moves slowly, and still further as fast as the free stream. So close to every surface layers slide over each other, and there friction acts.

*Force on a surface = viscosity × area × (change of speed ÷ distance)*

> **Picture.** `<airpicture name="flow" shape="board" close="yes" slider="viscosity" from="1" to="100" start="10"></airpicture>`
> *A close look at the surface. The arrows are the speed at each distance.*
> **Strip.** `<airpicture name="double" if="viscosity 2" then="friction 2" held="speeds and distance"></airpicture>`

**Temperature works in opposite ways.** Liquids get thinner when warm: think of oil and honey. In them it is the molecules' attraction that causes the drag, and warmth loosens it. Gases get *more* viscous when warm. In them it is molecules flying from one layer into the other, and in warm gas they fly faster. Air at 100 degrees is about 20 percent more viscous than at 15.

**An ideal fluid** without friction exists only on paper. For the flow a little away from a surface it is an excellent approximation, and Bernoulli's theorem belongs to it. Close to the surface it fails completely. The trick of modern aerodynamics is to treat the two regions separately. Ludwig Prandtl proposed this in 1904.

*Back: [5.4 The Venturi tube and airspeed](#54-the-venturi-tube-and-airspeed) · Next: [5.6 Laminar, turbulent and the Reynolds number](#56-laminar-turbulent-and-the-reynolds-number)*

## 5.6 Laminar, turbulent and the Reynolds number

Open a tap a little: the water comes as a smooth, clear thread. Open it fully: it gets rough and white. Smoke from a candle just blown out rises straight for a hand's breadth and then suddenly curls. A flow has two ways to be.

- **Laminar:** in smooth layers that do not mix. Little friction.
- **Turbulent:** full of small eddies that mix fast and slow fluid. More friction.

In 1883 Osborne Reynolds let dye run into water in glass pipes and found that one single number decides which of the two it is:

*Reynolds number = density × speed × length ÷ viscosity* &nbsp; Re = ρ × v × L ÷ μ

The length is whatever is typical: the width of a pipe, the chord of a wing. The number has no unit. It compares two things: how strongly the fluid wants to keep going (its inertia) with how strongly it sticks together (its viscosity).

- Small number: friction rules, flow is laminar. Honey, dust in air, tiny insects.
- Large number: inertia rules, disturbances grow, flow becomes turbulent.

For a pipe the change comes at about 2,300 to 2,900. Along a smooth flat plate at about 500,000, counted from its front edge.

For air at sea level it is easy to remember: *Re = 68,000 × speed × length*.

*Example.* A wing of 1.6 metres chord at 50 metres per second: 68,000 × 50 × 1.6 = 5.4 million. A model with a chord of 10 centimetres at 10 metres per second: 68,000.

> **Picture.** `<airpicture name="flow" shape="ball" slider="Reynolds number" from="1" to="1000000" scale="log" start="100"></airpicture>`
> *From creeping to roaring. The swirls behind the ball are drawn from experiments.*
> **Strip.** `<airpicture name="double" if="speed 2 or length 2" then="Reynolds number 2" held="density and viscosity"></airpicture>`

**What it is good for.** Two flows with the same shape and the same Reynolds number look the same. So a small model tells the truth about a large aircraft only if its Reynolds number is close. This is why wind tunnels are built huge, or filled with cold or compressed air, and why the wing of a small model aircraft performs worse than the same shape in full size.

*Back: [5.5 Viscosity](#55-viscosity) · Next: [5.7 The boundary layer](#57-the-boundary-layer)*

## 5.7 The boundary layer

The thin zone along a surface in which the speed grows from nothing to that of the free stream is called the **boundary layer**. On a wing it is a few millimetres to a few centimetres thick. Outside it, friction can be forgotten. Inside, it is everything.

**It grows.** At the front edge it is very thin. Going back, more and more fluid gets slowed down, and it gets thicker. At first it is laminar. After some way it changes at the **transition point** and is turbulent from there on.

*Example.* On a smooth plate at 50 metres per second the change comes after about 15 centimetres. At the end of a wing 1.6 metres deep, the turbulent layer is about 27 millimetres thick.

| | Laminar | Turbulent |
|---|---|---|
| Thickness | thin | thicker, grows faster |
| Friction | low | high |
| Energy close to the surface | little | much, because fast air is mixed in |
| Sticks to a curved surface | badly | well |

**Separation.** Over the rear of a wing the stream has to slow down, and the pressure rises again towards the trailing edge. Outside the layer the air has enough energy to run against this rising pressure. The slow air close to the surface has not. If the rise is too steep, it stops, turns back, and the whole stream comes off the surface. This is **separation**. Behind it lies a broad, swirling wake with low pressure. It brings much drag and little lift.

> **Picture.** `<airpicture name="flow" shape="wing" close="yes" slider="angle" from="0" to="16" start="4"></airpicture>`
> *A close look at the rear of the upper side. With a larger angle, the slowest layer comes to a stop first.*

**A turbulent layer holds on longer,** because its eddies keep bringing in fast air. So sometimes turbulence is wanted. The dimples of a golf ball make its layer turbulent, it separates further back, the wake gets narrower, and the ball flies much further than a smooth one. Small upright plates on some wings, called **vortex generators**, do the same.

**Common mistake.** "Turbulent means separated." No. A turbulent boundary layer can lie firmly on the surface. A separated flow has left it.

*Back: [5.6 Laminar, turbulent and the Reynolds number](#56-laminar-turbulent-and-the-reynolds-number) · Next: [5.8 Summary and questions](#58-summary-and-questions)*

## 5.8 Summary and questions

- Only the motion between air and body counts. Airspeed is not ground speed.
- Continuity: A × v is the same all along a stream of constant density. Narrow means fast.
- Bernoulli: p + ½ ρ v² is the same along a streamline, if there is little friction, steady flow, constant density and no energy added.
- Dynamic pressure q = ½ ρ v² goes with the square of speed.
- Viscosity is friction inside a fluid. At a surface the fluid stands still.
- Re = ρ v L ÷ μ. Small: laminar. Large: turbulent.
- The boundary layer is thin and slow. If it comes to a stop, the flow separates.

**Check yourself**

1. Water flows at 3 metres per second through 0.02 square metres. How fast is it where the pipe has 0.005?
2. What is the dynamic pressure at 30 metres per second at sea level? And at 60?
3. Air speeds up from 20 to 30 metres per second in a duct. By how much does the static pressure fall?
4. The airspeed indicator shows 40 at an altitude where the density is 0.8. What is the true airspeed?
5. A fan blows air into a room. Is the static pressure in its stream lower than in the room, because the air is fast?
6. A model is one tenth the size of the aircraft and is tested in the same air. How much faster would the wind have to be for the same Reynolds number?

**Answers**

1. A quarter of the area, four times the speed: 12 metres per second.
2. ½ × 1.225 × 900 = 551 pascals. At 60 four times as much: 2,205.
3. ½ × 1.225 × (900 - 400) = 306 pascals.
4. 40 × √(1.225 ÷ 0.8) = 49.5 metres per second.
5. No. The fan has added energy. A free stream has the pressure of the air around it.
6. Ten times. This is mostly not possible, so other ways are used.

*Back: [5.7 The boundary layer](#57-the-boundary-layer) · Next: [6.1 The parts of an aerofoil](course-06-aerofoil.md#61-the-parts-of-an-aerofoil)*
