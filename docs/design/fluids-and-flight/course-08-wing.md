# Chapter 8: The whole wing

**What this chapter gives you:** how the outline of a wing changes what the aerofoil does, and how flaps, slats, spoilers and speed brakes change a wing in flight.

**Pages:** [8.1 Measures of a wing](#81-measures-of-a-wing) · [8.2 Tip vortices, downwash and ground effect](#82-tip-vortices-downwash-and-ground-effect) · [8.3 Planform, stall and washout](#83-planform-stall-and-washout) · [8.4 High-lift devices](#84-high-lift-devices) · [8.5 Spoilers and speed brakes](#85-spoilers-and-speed-brakes) · [8.6 Summary and questions](#86-summary-and-questions)

## 8.1 Measures of a wing

Up to now the wing was a slice. A real one has ends, and an outline seen from above, its **planform**.

- **Span, b:** from tip to tip.
- **Wing area, S:** the area of the outline seen from above, including the part inside the fuselage.
- **Mean chord:** S ÷ b. For moments one uses a slightly different average, the **mean aerodynamic chord**, MAC for short. It is the chord of a rectangular wing that would behave the same.
- **Aspect ratio, AR:** b² ÷ S. For a rectangular wing simply span ÷ chord. A long narrow wing has a high one.
- **Taper:** tip chord ÷ root chord. 1 is a rectangle.
- **Sweep:** how far the wing is angled backwards.
- **Dihedral:** how far the tips lie higher than the root (chapter 10).

> **Picture.** `<airpicture name="forces" what="planform" slider="aspect ratio" from="4" to="25" start="6.25"></airpicture>`
> *The area stays the same, the shape changes. Less drag has to be paid for at the root.*

**Our aeroplane:** 10 metres of span, 16 square metres. Mean chord 1.6 metres. AR = 100 ÷ 16 = 6.25. Fighters have 2 to 4, airliners about 9 to 10, gliders 15 and far more.

**Wing loading** is weight ÷ area, mostly in kilograms per square metre. Ours: 1,000 ÷ 16 = 62.5. It decides how fast an aircraft has to be. Put the lift formula into it: for the same CL, speed goes with the root of the wing loading.

> **Strip.** `<airpicture name="double" if="wing loading 4" then="stall speed 2" held="density, CL max"></airpicture>`

A light wing loading allows slow flight and short take-offs, but every gust shakes the aircraft. A high one gives a smooth, fast ride and needs long runways. Birds have between 1 and 20 kilograms on each square metre, a large airliner more than 600.

**What a high aspect ratio costs.** Less induced drag, as page 7.5 shows. But a long thin wing bends more and must be built stronger and so heavier, it rolls slowly, and it does not fit in every hangar. Every real wing is a compromise.

*Back: [7.8 Summary and questions](course-07-drag.md#78-summary-and-questions) · Next: [8.2 Tip vortices, downwash and ground effect](#82-tip-vortices-downwash-and-ground-effect)*

## 8.2 Tip vortices, downwash and ground effect

**The vortices.** Behind each wing tip air rolls up into a tight whirl. Seen from behind, the left one turns clockwise and the right one counter-clockwise: down between them, up outside. In damp air one can see them as thin white threads.

They are strongest when much lift is made at low speed: a *heavy, slow* aircraft with flaps up. Behind a large aircraft they last for minutes and sink slowly. A small one that flies into them can be rolled on its back. Hence the distances that are kept on take-off and landing.

**Geese know it.** Outside the tip the air rises. Whoever flies there, a little behind and beside, gets a free lift. This is why they fly in a V.

**Downwash at the tail.** The tailplane flies in air that the wing has already turned down. So its angle of attack is smaller than one would think. When flaps change the downwash, the tail feels it, and the nose goes up or down.

**Ground effect.** Close to the ground the air cannot sink freely. The vortices cannot spread. The downwash gets smaller, the lift leans back less, and *induced drag* falls.

| Altitude of the wing above the ground | Induced drag |
|---|---|
| One span | hardly less (about 1 percent) |
| A quarter of the span | about a quarter less |
| A tenth of the span | about half |

> **Picture.** `<airpicture name="flow" shape="wing" view="behind" slider="height" from="0.1" to="1.5" start="1.5" ground="yes"></airpicture>`
> *The lower the wing, the flatter the whirls.*

Our aeroplane with 10 metres of span feels it below about 5 metres, and strongly at 1. On landing it floats and does not want to come down. On take-off it is a trap: the aircraft lifts off at a speed at which it cannot climb out of the ground effect.

**Common mistake.** "Ground effect is a cushion of compressed air under the wing." Mainly it is less induced drag.

*Back: [8.1 Measures of a wing](#81-measures-of-a-wing) · Next: [8.3 Planform, stall and washout](#83-planform-stall-and-washout)*

## 8.3 Planform, stall and washout

**An even share.** The lowest induced drag comes when the lift is spread along the span like half an ellipse, and the downwash is the same everywhere. A wing with an elliptical outline does this. It is hard to build. A wing with straight edges and moderate taper comes within a few percent.

**Where does it stall first?** This matters as much as drag. If the *tips* stall first, the ailerons there lose their effect just when they are needed, and one wing drops. If the *root* stalls first, the swirls shake the tail as a warning, and the ailerons still work.

- **Rectangular:** the root stalls first. Good-natured, simple, somewhat more drag.
- **Elliptical:** stalls everywhere at once. Little warning.
- **Strongly tapered:** the tips stall first.
- **Swept back:** the boundary layer drifts outwards, so the tips stall first. Because they lie far back, the nose then rises, which makes it worse.

> **Picture.** `<airpicture name="forces" what="planform" switch="rectangle,ellipse,taper,sweep" slider="angle,washout"></airpicture>`
> *Red is stalled. The curve shows how much lift each place is asked for. Try some washout.*

**Washout** is the cure. The wing is twisted, so that the tips have a smaller angle than the root, usually by 2 to 3 degrees. The root then reaches the critical angle first. The opposite, *wash-in*, is used now and then to balance out a propeller's twist.

Others are: a rounder aerofoil with a higher critical angle towards the tips, small **stall strips** at the leading edge near the root that make it separate early, slots in front of the ailerons, and vortex generators.

**Winglets** are small upright wings at the tips. They stand in the whirling flow there and turn a part of it into a little thrust. They act like some extra span without making the wing much longer.

*Back: [8.2 Tip vortices, downwash and ground effect](#82-tip-vortices-downwash-and-ground-effect) · Next: [8.4 High-lift devices](#84-high-lift-devices)*

## 8.4 High-lift devices

A wing for fast cruise is small and thin. For landing one would like a large, strongly curved one. **High-lift devices** turn one into the other.

**Flaps** sit at the trailing edge. Lowered, they add camber, some also area.

| Kind | How it works | Gain in lift |
|---|---|---|
| Plain flap | the rear part is hinged down | moderate |
| Split flap | only the lower skin comes down | moderate, very much drag |
| Slotted flap | a gap lets fresh air from below onto the flap's upper side | large |
| Fowler flap | slides back *and* down, with a slot | very large, because the area grows too |

**Slats and slots** sit at the leading edge. A slat moves forward and opens a slot. Air from below streams through it, feeds the tired boundary layer on top with energy, and it separates only at a larger angle.

**The difference is important:**
- **Flaps move the lift curve up.** More lift at the *same* angle, higher CL max, but a slightly *smaller* critical angle. The aircraft can fly slowly with its nose low, and the pilot sees the runway.
- **Slats make the curve longer.** The same lift at the same angle, but it goes on to larger angles. To use it one has to raise the nose.

> **Picture.** `<airpicture name="flow" shape="wing" curve="lift" switch="clean,flap,slat,both" slider="angle" from="-6" to="26" start="6"></airpicture>`
> *Four wings and four curves.*

*Example.* Our aeroplane with flaps: CL max 2.1 instead of 1.5. Stall speed 25.8 × √(1.5 ÷ 2.1) = 21.8 metres per second. The energy of motion that the brakes have to take away falls by 29 percent.

**And drag.** The first 10 to 20 degrees of flap bring mainly lift and little drag: good for take-off. The rest brings mainly drag: good for a steep, slow approach. Raising the flaps all at once near the ground takes the lift away while the speed is still low.

**Common mistake.** "Flaps are brakes." They brake as well. First of all they lower the stall speed.

*Back: [8.3 Planform, stall and washout](#83-planform-stall-and-washout) · Next: [8.5 Spoilers and speed brakes](#85-spoilers-and-speed-brakes)*

## 8.5 Spoilers and speed brakes

Sometimes there is too much lift, or too little drag.

**Spoilers** are plates on the *upper side* of the wing that rise into the stream. Behind them the flow separates. They *spoil* the lift there and add drag. They are used

- **in flight on both sides,** to descend steeply without getting faster. Gliders steer their glide path to landing with them.
- **on one side,** to roll the aircraft. The wing with the raised spoiler sinks. Its extra drag pulls the nose to the same side, which is just right for the turn (page 10.6).
- **on the ground,** all at once. The weight then rests on the wheels and not on the wings, so the brakes can bite. This is called *lift dumping*.

**Speed brakes** are plates that make drag and change the lift as little as possible. They sit on the fuselage or come out above *and* below the wing.

*Example.* A plate of 0.5 square metres with CD = 1.28 at 50 metres per second: 1,531 × 0.5 × 1.28 = 980 newtons. That is as much as our whole aeroplane has at this speed. Its drag doubles, and it can come down twice as steeply without speeding up.

At 25 metres per second the same plate gives only a quarter, 245 newtons. **Speed brakes work with the square of speed:** strong when fast, weak when slow.

**Reverse thrust.** A propeller or jet that pushes backwards slows down as well. It does not lose its effect as the aircraft gets slower. On wet or icy ground, where brakes slip, it is worth much. How a propeller does it is in chapter 12.

> **Picture.** `<airpicture name="forces" what="roll-out" switch="clean,spoilers,speed brake,reverse thrust" slider="speed" from="5" to="28" start="25"></airpicture>`
> *Just landed. What each of them adds, and how far the aircraft still rolls.*

*Back: [8.4 High-lift devices](#84-high-lift-devices) · Next: [8.6 Summary and questions](#86-summary-and-questions)*

## 8.6 Summary and questions

- AR = b² ÷ S. High aspect ratio: little induced drag, heavy structure.
- Wing loading decides how fast an aircraft has to fly: speed goes with its root.
- Tip vortices are strongest behind heavy, slow aircraft.
- Ground effect: less induced drag below about half a span.
- The root should stall first. Washout sees to it.
- Flaps raise the lift curve, slats lengthen it.
- Spoilers destroy lift, speed brakes add drag, reverse thrust pushes back.

**Check yourself**

1. A wing has 12 metres of span and 18 square metres. What are its aspect ratio and mean chord?
2. Two aircraft have the same CL max. One has 50, the other 200 kg per square metre. How do their stall speeds compare?
3. Induced drag at altitude is 700 newtons. About how much is it at a tenth of the span above the runway?
4. With slats out but at the same small angle, does the wing lift more?
5. Why are spoilers raised right after touching down?
6. A speed brake gives 1,000 newtons at 60 metres per second. How much at 20?

**Answers**

1. AR = 144 ÷ 18 = 8. Mean chord = 1.5 metres.
2. Four times the wing loading, twice the stall speed.
3. About half: 350 newtons.
4. Hardly. Slats allow a larger angle.
5. To take the lift away, so that the weight presses on the wheels and the brakes work.
6. A ninth: 111 newtons.

*Back: [8.5 Spoilers and speed brakes](#85-spoilers-and-speed-brakes) · Next: [9.1 Straight and level](course-09-flight.md#91-straight-and-level)*
