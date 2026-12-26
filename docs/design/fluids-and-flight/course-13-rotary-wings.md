# Chapter 13: Rotary wings

**What this chapter gives you:** how a helicopter hovers and flies in any direction, why its blades are allowed to flap, where its limits lie, and how it lands without an engine.

**Pages:** [13.1 The rotor and the hover](#131-the-rotor-and-the-hover) · [13.2 Controls and the tail rotor](#132-controls-and-the-tail-rotor) · [13.3 Ground effect and forward flight](#133-ground-effect-and-forward-flight) · [13.4 Unequal lift, and blades that flap](#134-unequal-lift-and-blades-that-flap) · [13.5 The limits](#135-the-limits) · [13.6 Autorotation](#136-autorotation) · [13.7 Summary and questions](#137-summary-and-questions)

## 13.1 The rotor and the hover

A rotor is a set of long wings that go round. So it has airspeed even when the aircraft stands still. The circle that the blades sweep is the **rotor disc**. The line of the blade tips is the **tip path plane**, and the lift of the whole rotor stands square to it.

**Hovering** means standing still in the air. The rotor lift equals the weight. The rotor does the same as the propeller of chapter 12 at standstill: it takes air from above and throws it down.

*Example.* A helicopter of 1,000 kg, rotor 10 metres across. Disc area 78.5 square metres. To make 9,810 newtons it draws 687 kg of air through the disc each second. The air passes the disc at 7.1 metres per second and reaches 14.3 further down. 687 × 14.3 = 9,810.

*Least power = weight × √(weight ÷ (2 × ρ × disc area))*

Here 9,810 × 7.14 = 70 kilowatts. A real rotor needs more, because its blades also have drag. Ordinary rotors reach about 60 percent of the ideal, good ones 70 and more. With 70 it takes 100 kilowatts. For comparison: our aeroplane needs 29 to stay up. Hovering is the most expensive way to fly.

**Disc loading** is weight ÷ disc area, here 12.7 kg per square metre. It decides the power needed for each kilogram.

> **Strip.** `<airpicture name="double" if="disc area 4" then="power to hover 1/2" held="weight, density"></airpicture>`
> **Strip.** `<airpicture name="double" if="weight 2" then="power to hover 2.8" held="disc area, density"></airpicture>`

With 8 metres instead of 10 the same helicopter would need 125 kilowatts. That is why helicopters have such large rotors.

> **Picture.** `<airpicture name="disc" lying="yes" slider="diameter" from="3" to="14" start="10" readout="power"></airpicture>`
> *Same weight, different rotors. Watch the speed of the stream and the power.*

**Hot and high.** In thinner air the power to hover rises with 1 ÷ √density. At 1,500 metres and 30 degrees 12 percent more is needed, just where the engine gives less. Many helicopters that hover easily at sea level cannot do so in the mountains.

**Several rotors.** Two or four rotors share the weight. What counts is the total disc area. Four small ones with together the same area need the same power as one large one.

*Back: [12.8 Summary and questions](course-12-propellers.md#128-summary-and-questions) · Next: [13.2 Controls and the tail rotor](#132-controls-and-the-tail-rotor)*

## 13.2 Controls and the tail rotor

**The twist.** The engine turns the rotor one way, so it turns the fuselage the other way. *Example:* 100 kilowatts at 390 turns a minute (40.8 radians per second) make 2,450 newton-metres. Without a remedy the fuselage would spin.

**The tail rotor** pushes the tail sideways and holds against it. At an arm of 6 metres it needs 2,450 ÷ 6 = 408 newtons. This costs some of the power, very roughly a tenth, and brings no lift. Because it pushes to one side, the whole helicopter would drift that way. The pilot or the builder tilts the main rotor slightly against it, so many helicopters hover with one side a little low.

Other solutions: two rotors that turn opposite ways, one above the other, one behind the other or side by side. Or a fan inside the tail fin. Or a jet of air from the tail boom.

**Three controls**

| Control | What it does to the blades | What the helicopter does |
|---|---|---|
| **Collective**, a lever at the left hand | angle of *all* blades at the same time, larger or smaller | rises or sinks |
| **Cyclic**, the stick | angle of each blade changes *during each turn*: larger on one side of the disc, smaller on the other | the disc tilts, and the lift pulls that way |
| **Pedals** | angle of the tail rotor blades | the nose turns |

The number of turns stays almost constant. A governor sees to it.

A **swashplate** passes the movements of the stick to the turning blades. It consists of two rings. The lower one stands still and is moved by the pilot, the upper one turns with the rotor, and rods lead from it to the blades.

> **Picture.** `<airpicture name="forces" what="helicopter" slider="collective,cyclic,pedals"></airpicture>`
> *Three sliders. Watch the angle of the blades as they go round.*

**Everything hangs together.** More collective needs more power, more power makes more twist, more twist needs more pedal, and this changes the drift, which needs cyclic. Hovering is balancing on a ball with both hands and both feet.

**A gyroscope again.** The rotor answers about *a quarter turn later*. To tilt the disc forwards, the blade must get its smallest angle a quarter turn before it reaches the front. The linkage is built so. The pilot does not notice it: stick forward, disc forward.

*Back: [13.1 The rotor and the hover](#131-the-rotor-and-the-hover) · Next: [13.3 Ground effect and forward flight](#133-ground-effect-and-forward-flight)*

## 13.3 Ground effect and forward flight

**Near the ground** the stream from the rotor cannot flow off freely downwards. It has to turn aside. This slows the air going down through the disc, and the blades meet the air at a better angle. Less power is needed for the same lift. It works up to an altitude of about one rotor diameter, and best over smooth, hard ground. Over long grass, water or a slope it is weaker.

So a helicopter can hover *in* ground effect with a load that it cannot hold *out of* it. If it moves off over the edge of a roof or a cliff, it sinks.

> **Picture.** `<airpicture name="disc" lying="yes" slider="height" from="0.45" to="2" start="2" ground="yes" readout="power"></airpicture>`
> *The altitude is given in rotor diameters.*

**Translational lift.** In hover the rotor stays in air that it has itself set in motion downwards. When it moves off, it gets fresh, resting air from the side in every moment. It handles more kilograms per second and has to give each less speed. So the power needed falls, as for a wing (page 7.5). At about 16 to 24 knots, 8 to 12 metres per second, the helicopter leaves its own swirls behind for good. The pilot feels a shudder and then a lift. A wind of this strength does the same in hover.

**The power curve** has the same shape as that of an aeroplane: high at standstill, lowest at a medium speed, then rising steeply because of drag. At medium speed a helicopter needs often only half of what it needs to hover. This is why a loaded helicopter sometimes has to roll or skim along the ground to take off.

**How it flies forward.** The cyclic tilts the disc forwards. The lift now has a part that points ahead. The upright part must still carry the weight, so more collective is needed. The nose drops, and the machine gets faster. To stop, the disc is tilted back. This is the **flare**.

> **Strip.** `<airpicture name="double" if="air through the disc each second 2" then="speed given to it 1/2, power for lift 1/2" held="lift"></airpicture>`

**Common mistake.** "Ground effect is pressed air between rotor and ground." The main thing is that the air goes down more slowly.

*Back: [13.2 Controls and the tail rotor](#132-controls-and-the-tail-rotor) · Next: [13.4 Unequal lift, and blades that flap](#134-unequal-lift-and-blades-that-flap)*

## 13.4 Unequal lift, and blades that flap

When the helicopter flies forward, its two sides are no longer alike. Our rotor has a tip speed of 204 metres per second. At 50 metres per second of flight

- the **advancing** blade, going forward, meets the air at its tip with 204 + 50 = 254,
- the **retreating** blade, going back, with only 204 - 50 = 154.

At the same angle of attack lift goes with the square: (254 ÷ 154)² = 2.7. The advancing side would lift almost three times as much, and the machine would roll over. This is called **dissymmetry of lift**. The first builders of gyroplanes learned about it the hard way.

**The solution is to let the blades flap.** They are fixed with a hinge, or bend, or tilt together like a seesaw. The advancing blade lifts more, so it rises. *While it rises*, the air meets it more from above, its angle of attack gets smaller, and so does its lift. The retreating one sinks, meets the air more from below, and lifts more. So the two sides even out by themselves. The price is that the disc tilts a little back and to the side, which the pilot corrects with the stick.

> **Picture.** `<airpicture name="disc" lying="yes" view="from above" slider="speed" from="0" to="80" start="50" flapping="yes,no"></airpicture>`
> *Colours for the airspeed at each place. Switch off the flapping and watch the lift.*

**Coning.** Lift bends all blades upwards, centrifugal force pulls them straight. Between the two they stand like a very flat cone. With more weight or fewer turns it gets steeper. If the turns fall too low, the blades fold up, and nothing brings them back. So a pilot guards the rotor speed above everything else.

**Leading and lagging.** When a blade flaps up, its mass comes closer to the axis. Like a skater who draws in their arms, it wants to turn faster. When it goes down it wants to turn slower. This is the **Coriolis effect**. So the blade swings a little forward and back in the plane of rotation. On rotors with three and more blades there is often a second hinge for this, with a damper. On two-bladed seesaw rotors the hub is built so that the effect stays small.

**In the middle of the retreating side** there is a round patch near the hub where the air comes from *behind*, since the blade moves slower there than the aircraft flies. In our example it is 1.2 metres across. It gives no lift.

*Back: [13.3 Ground effect and forward flight](#133-ground-effect-and-forward-flight) · Next: [13.5 The limits](#135-the-limits)*

## 13.5 The limits

**Retreating blade stall.** The faster the flight, the slower the retreating blade meets the air. To carry its share, it has to have an ever larger angle. At some speed it reaches the critical angle, from the tip inwards. The rotor begins to shake, the nose rises, and the machine rolls towards the retreating side. This sets the top speed of a helicopter. High weight, low rotor speed, thin air, steep turns and turbulence bring it on sooner. The way out: *lower the collective first*, then reduce speed.

On the other side the advancing blade tip gets close to the speed of sound: 254 metres per second are 0.75 of it. So one can neither turn the rotor faster, because of the advancing blade, nor slower, because of the retreating one. Ordinary helicopters reach 70 to 90 metres per second. Those that are faster have a wing or a propeller besides.

> **Picture.** `<airpicture name="disc" view="limits" slider="speed,weight" from="0" to="100" start="60"></airpicture>`
> *Two regions that grow as speed rises. More weight brings the left one sooner.*

**Vortex ring state** (also *settling with power*). A helicopter that sinks nearly straight down comes into the air it has just thrown down. The stream then flows round the edge of the disc back to the top, in a large ring like that of a smoker. The rotor stirs the same air round and round and carries less and less. Three things have to come together:

1. a nearly vertical descent of about 1.5 metres per second (300 feet per minute) or more,
2. power on: 20 to 100 percent,
3. forward speed below that of translational lift.

It shakes, rolls and pitches, and sinks ever faster. **More collective makes it worse,** because it feeds the ring. The way out is to leave the ring: stick forward or to the side to get airspeed, and lower the collective. This costs altitude. So one avoids steep, slow descents with power on.

**Do not mix them up.** In the first the machine is *too fast forward*, in the second *too slow*.

**Not enough tail rotor.** With high power, thin air and wind from an unfavourable side the tail rotor may not be able to hold the nose. It then starts to turn by itself. Full opposite pedal, less power and some forward speed help.

*Back: [13.4 Unequal lift, and blades that flap](#134-unequal-lift-and-blades-that-flap) · Next: [13.6 Autorotation](#136-autorotation)*

## 13.6 Autorotation

What if the engine stops? A helicopter does not fall like a stone. It can glide, with its rotor turning by itself. This is **autorotation**.

**The air now comes from below.** The pilot lowers the collective at once. The blades get a small angle, the machine begins to sink, and the air streams up through the disc. It meets the blades from below. Lift stands square to the air that a blade meets, so it now leans slightly *forward* in the direction of rotation. On a part of the blade this forward pull is greater than the drag. That part drives the rotor. A freewheel between engine and rotor makes sure that the dead engine is not dragged along.

**Three zones on each blade,** in a vertical descent:

- **Inner quarter: stalled.** It moves too slowly, and the angle is too large. It brakes.
- **From about 25 to 70 percent of the radius: driving.** Its lift leans forward and keeps the rotor turning.
- **The outer 30 percent: driven.** It is fast and makes most of the lift, but its drag brakes.

If the driving part and the braking parts are equal, the number of turns is constant. The pilot adjusts it with the collective.

> **Picture.** `<airpicture name="disc" view="blade zones" slider="collective" from="0" to="8" start="2"></airpicture>`
> *Three colours along the blade. Too much collective, and the driving zone vanishes.*

**Where does the energy come from?** From altitude. 1,000 kg sinking at 8 metres per second set free 9,810 × 8 = 78 kilowatts. This is what the rotor lives on. With some forward speed it needs less, so the sink rate is lowest at medium speed, not straight down.

**The landing.** The turning rotor is a flywheel. Shortly above the ground the pilot tilts the disc back, the flare. The machine slows down, and the stronger stream speeds the rotor up. Then the collective is raised, once. The energy in the rotor is turned into lift, and for a few seconds the machine floats and touches down softly. There is no second try.

**So altitude *or* speed is needed.** Low and slow at the same time, there is not enough energy for this. Every helicopter's papers have a drawing of the region to avoid, called the **height-velocity diagram** or dead man's curve.

**Gyroplanes** always fly in autorotation. An ordinary propeller pushes them ahead, the rotor is driven only by the stream. They cannot hover, but they do not stall like a wing either: too slow, they simply sink.

*Back: [13.5 The limits](#135-the-limits) · Next: [13.7 Summary and questions](#137-summary-and-questions)*

## 13.7 Summary and questions

- A hovering rotor throws air down. Power for each kilogram gets less with a larger disc.
- The tail rotor holds against the torque. Collective: up and down. Cyclic: direction. Pedals: nose.
- Ground effect up to about one rotor diameter. Translational lift from about 8 to 12 metres per second.
- Advancing blade fast, retreating blade slow. Flapping evens out the lift.
- Top speed is limited by the stall of the retreating blade.
- Vortex ring: slow, steep descent with power. Way out: airspeed and less collective.
- Autorotation: air from below turns the rotor. The energy comes from altitude.

**Check yourself**

1. A helicopter doubles its rotor diameter at the same weight. What does that do to the ideal power to hover?
2. Why does a helicopter need less power at 25 metres per second than in hover?
3. The rotor turns counter-clockwise seen from above. Which side has the advancing blade?
4. A helicopter descends steeply and slowly with power on. It starts to shake and sinks faster. The pilot raises the collective. Good?
5. Which part of the blade keeps the rotor turning in autorotation?
6. Why is a hover at 20 metres with no speed riskier than fast flight at 20 metres?

**Answers**

1. Four times the area, half the power.
2. It gets fresh air every moment, so it handles more kilograms per second and gives each less speed.
3. The right side.
4. No. It feeds the vortex ring.
5. The middle part, from about 25 to 70 percent of the radius.
6. In fast flight there is energy in the speed to bring the rotor up for a landing. In a slow hover there is neither altitude nor speed.

*Back: [13.6 Autorotation](#136-autorotation) · Next: [14.1 Static lift](course-14-balloons-airships.md#141-static-lift)*
