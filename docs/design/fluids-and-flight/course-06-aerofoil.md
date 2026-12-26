# Chapter 6: The aerofoil and lift

**What this chapter gives you:** the names of the parts of a wing section, how lift arises, how to calculate it, and why it breaks down when a wing is tilted too far.

**Pages:** [6.1 The parts of an aerofoil](#61-the-parts-of-an-aerofoil) · [6.2 How lift arises](#62-how-lift-arises) · [6.3 Pressure around the aerofoil](#63-pressure-around-the-aerofoil) · [6.4 The lift formula](#64-the-lift-formula) · [6.5 The lift curve](#65-the-lift-curve) · [6.6 The stall](#66-the-stall) · [6.7 Ice, dirt and dents](#67-ice-dirt-and-dents) · [6.8 Summary and questions](#68-summary-and-questions)

## 6.1 The parts of an aerofoil

Cut a wing from front to back, and the cut surface is an **aerofoil** (also *wing section*). It is a shape made to give much lift for little drag. Propeller blades, rotor blades, tailplanes, rudders and sails are aerofoils too.

- **Leading edge:** the front, mostly rounded.
- **Trailing edge:** the back, mostly sharp.
- **Chord line:** the straight line from the one to the other. Its length is the **chord**.
- **Mean line:** the line halfway between upper and lower surface.
- **Camber:** how far the mean line bends away from the chord line. An aerofoil without camber is **symmetrical**: its upper and lower sides are mirror images.
- **Thickness:** the greatest distance between upper and lower side, given in percent of the chord. For slow aircraft 12 to 18 percent is usual.

> **Picture.** `<airpicture name="flow" shape="wing" labels="yes" slider="camber,thickness"></airpicture>`
> *Chord line, mean line, camber and thickness.*

**Angles.** Two are easily mixed up.

- The **angle of attack** lies between the chord line and the *relative airflow*. It changes in flight all the time. Its sign is the Greek letter α, *alpha*. Everything in this chapter depends on it.
- The **angle of incidence** lies between the chord line and the *long axis of the fuselage*. The builder sets it, and it stays.

And there is **pitch attitude**, the angle of the nose against the horizon. An aircraft that descends steeply with its nose level can have a large angle of attack, because the air comes from below.

**Common mistake.** "Nose high means a large angle of attack." Not necessarily. In a fast climb the nose is high and the angle of attack small. It is the direction the air comes from that counts.

*Back: [5.8 Summary and questions](course-05-fluids-in-motion.md#58-summary-and-questions) · Next: [6.2 How lift arises](#62-how-lift-arises)*

## 6.2 How lift arises

**Lift** is defined as the part of the air's force that points *square to the relative airflow*. **Drag** is the part that points *along* it. Both are parts of one single force. Note that lift does not have to point up.

**First view: the wing turns air downwards.** Air comes in level. It follows both surfaces and leaves the sharp trailing edge slanting downwards. This is called **downwash**. To send air down, the wing had to push it down. By Newton's third law the air pushes the wing up just as hard.

*Lift = kilograms of air per second × downward speed given to it*

*Example.* Our aeroplane, 10 metres of span, at 40 metres per second. The air it affects is about as much as passes through a circle as wide as the span: 1.225 × 78.5 × 40 = 3,850 kg per second. To carry 9,810 newtons it has to give that air 2.55 metres per second downwards. Not much. It is the large amount of air that does it.

**Second view: pressure.** Air can touch the wing only by pressing on it and rubbing along it. On the upper side the air is fast and the pressure is below that of the free stream. On the lower side it is mostly a little above. Add up the differences over the whole surface, and the result is the same lift. For our aeroplane it is 9,810 ÷ 16 = 613 pascals on average, 0.6 percent of the pressure of the air.

**These are not two parts of lift but two ways of measuring one lift.** Whoever adds "the Bernoulli part" and "the Newton part" counts it twice. The downwash cannot exist without the pressures, nor the pressures without the downwash.

> **Picture.** `<airpicture name="flow" shape="wing" race="yes" slider="angle" from="-4" to="14" start="6"></airpicture>`
> *Every column of dots sets off together. Those above reach the trailing edge well before those below.*

**Why does the air follow the upper side?** Because if it went straight on, an empty space would open there. The pressure falls, and the higher pressure further out pushes the stream down onto the surface. And why does it leave at the sharp edge, instead of curling round it from below? Because it would need endless speed to turn round a sharp edge, and friction does not let it. This is why the trailing edge is sharp, and why even this frictionless-looking business of lift needs a little friction.

**Three explanations that are wrong**

1. *"The way over the top is longer, so the air there has to be faster, to arrive together with the air below."* Nothing makes them arrive together, and they do not. The upper air is far ahead. Flat plates and symmetrical aerofoils lift too, and aeroplanes can fly on their backs.
2. *"The wing is half a Venturi tube."* There is no second wall (page 5.4).
3. *"Air bounces off the underside like a stone skipping on water."* This leaves out the upper side, which usually does the greater part.

*Back: [6.1 The parts of an aerofoil](#61-the-parts-of-an-aerofoil) · Next: [6.3 Pressure around the aerofoil](#63-pressure-around-the-aerofoil)*

## 6.3 Pressure around the aerofoil

Measure the pressure at many small holes along a wing section, and draw it as arrows. Arrows away from the surface stand for pressure lower than in the free stream, arrows towards it for higher.

- **At the nose**, at the stagnation point, the pressure is highest. With a growing angle of attack this point moves to the underside.
- **Just behind the nose on top** the air runs round the curve very fast. Here the pressure is lowest. With a growing angle this peak gets higher and sharper and moves forward.
- **From there to the trailing edge** the pressure rises again. It is against this rise that the boundary layer has to run.

> **Picture.** `<airpicture name="flow" shape="wing" arrows="pressure" slider="angle" from="-4" to="16" start="4"></airpicture>`
> *Pressure arrows. Watch the peak behind the nose, and the point where the resultant acts.*

**Centre of pressure.** All of these small forces can be replaced by one, the **resultant**. The point on the chord where it acts is the **centre of pressure**. On a cambered aerofoil it moves: with a growing angle of attack it goes *forward*, up to the stall, and then suddenly back. In fast flight at a small angle it lies far back. On a symmetrical aerofoil it stays put at about a quarter of the chord.

**This movement makes a wing alone unstable.** A gust lifts the nose, the angle grows, the lift moves forward and lifts the nose even more. That is why most aircraft need a tail (chapter 10).

**Aerodynamic centre.** There is a point about which the turning moment does *not* change with the angle of attack. At low speed it lies at about one quarter of the chord behind the leading edge, for nearly every aerofoil. This makes calculations easy: let the lift act there and add one constant moment. On a cambered aerofoil this moment turns the nose down.

**Common mistake.** To mix up the two. The centre of pressure moves and has no moment about it. The aerodynamic centre stays and has a constant moment.

*Back: [6.2 How lift arises](#62-how-lift-arises) · Next: [6.4 The lift formula](#64-the-lift-formula)*

## 6.4 The lift formula

*Lift = ½ × density × speed² × wing area × lift coefficient*

*L = ½ × ρ × v² × S × CL*

The first part, ½ ρ v², is the dynamic pressure q from chapter 5. So lift is dynamic pressure × area × a number.

**The lift coefficient, CL,** holds everything that is left: the shape of the aerofoil, the angle of attack, the form of the wing seen from above, and small effects of the Reynolds number. It has no unit. It is measured in a wind tunnel or calculated.

**What goes with what**

> **Strip.** `<airpicture name="double" if="speed 2" then="lift 4" held="density, area, angle of attack"></airpicture>`
> **Strip.** `<airpicture name="double" if="density 1/2" then="lift 1/2" held="speed, area, angle of attack"></airpicture>`
> **Strip.** `<airpicture name="double" if="wing area 2" then="lift 2" held="density, speed, angle of attack"></airpicture>`
> **Strip.** `<airpicture name="double" if="lift coefficient 2" then="lift 2" held="density, speed, area"></airpicture>`

*Example 1.* Our aeroplane at 50 metres per second at sea level. q = ½ × 1.225 × 2,500 = 1,531 pascals. Which CL does it need to carry 9,810 newtons on 16 square metres? CL = 9,810 ÷ (1,531 × 16) = 0.40.

*Example 2.* At 30 metres per second q is 551, and CL = 9,810 ÷ (551 × 16) = 1.11. Slower means a larger lift coefficient, and so a larger angle.

**In level flight the lift is always the same:** equal to the weight. So speed and angle of attack are tied together. Whoever flies slower has to raise the nose, whoever flies faster has to lower it. The pilot chooses one, and the other follows.

**Common mistake.** "At twice the speed an aeroplane has four times the lift." It would have, *at the same angle of attack*, and it would shoot upwards. In level flight at twice the speed it has the same lift, with a quarter of the lift coefficient.

*Back: [6.3 Pressure around the aerofoil](#63-pressure-around-the-aerofoil) · Next: [6.5 The lift curve](#65-the-lift-curve)*

## 6.5 The lift curve

Put an aerofoil into a wind tunnel, turn it step by step and draw CL against the angle of attack. The result is the **lift curve**, and it looks alike for all.

> **Picture.** `<airpicture name="flow" shape="wing" curve="lift" slider="angle" from="-6" to="22" start="4"></airpicture>`
> *The dot on the curve belongs to the wing beside it.*

1. **The straight part.** From about -10 to +10 degrees each degree adds the same. For a very long wing this is 0.11 for each degree. For a wing of normal length it is less, because of the flow round its tips. Our aeroplane: 0.083.
2. **The point of no lift.** A symmetrical aerofoil has no lift at 0 degrees. A cambered one still lifts at 0, and reaches no lift only at a few degrees below it. For ours: -2 degrees.
3. **The bend.** Above about 10 to 12 degrees the curve flattens, because near the trailing edge the flow begins to separate.
4. **The top.** The highest value is **CL max**. For a plain wing about 1.2 to 1.6. The angle that belongs to it is the **critical angle**, often between 15 and 20 degrees, depending on the wing. For ours 18.
5. **Beyond.** CL falls. The wing is stalled.

*Example.* Which angle does our aeroplane need for CL = 0.40? 0.40 ÷ 0.083 = 4.8 degrees, counted from no lift at -2. So about 3 degrees. For 1.11: 13.4 - 2 = about 11.

**What camber does:** it moves the whole curve up, or to the left. The slope hardly changes. Flaps do the same (chapter 8).
**What thickness does:** a rounder nose lets the air get round it at larger angles, so CL max is higher and the stall comes more gently. Very thin aerofoils stall suddenly.
**What a longer wing does:** it makes the curve steeper.

*Back: [6.4 The lift formula](#64-the-lift-formula) · Next: [6.6 The stall](#66-the-stall)*

## 6.6 The stall

Beyond the critical angle the boundary layer on the upper side can no longer run against the rising pressure. It comes off, usually from the trailing edge forwards. The upper surface now lies in a wake of swirls. Air is no longer turned down properly. **Lift falls, drag rises steeply.** This is the **stall**.

**It is decided by the angle, and only by the angle.** A certain wing in a certain condition always stalls at the same critical angle of attack. It can do so at any speed, in any attitude and at any engine power.

**Then why do pilots speak of a stall speed?** Because in level flight a certain weight ties speed and angle together. The slowest speed is the one where CL max is needed:

*Stall speed = √(2 × weight ÷ (ρ × S × CL max))*

*Example.* Our aeroplane with CL max = 1.5: √(2 × 9,810 ÷ (1.225 × 16 × 1.5)) = 25.8 metres per second.

> **Strip.** `<airpicture name="double" if="weight 4" then="stall speed 2" held="density, area, CL max"></airpicture>`
> **Strip.** `<airpicture name="double" if="density 1/4" then="stall speed 2" held="weight, area, CL max"></airpicture>`

With 1,200 kg it is √1.2 = 1.095 times as high: 28.3. In a turn it rises as well (chapter 9). But the critical angle is always the same.

**How it feels.** The controls get soft. The aircraft shakes, because swirls from the wing hit the tail. Then the nose drops, or one wing, whichever stalls first.

**The way out** is always the same: **make the angle of attack smaller.** Stick forward. As soon as the flow lies on again, the wing carries. Then power and gently back to level. Pulling holds the wing in the stall.

**A spin** arises when one wing is stalled more deeply than the other. It carries less and drags more, so the aircraft turns down in a tight corkscrew and keeps itself in it. Opposite rudder stops the turning, and a smaller angle of attack ends the stall.

**Common mistakes.** "A stall means that the engine has stopped." It has nothing to do with the engine. "If I am fast I cannot stall." A hard pull on the stick at high speed will do it.

*Back: [6.5 The lift curve](#65-the-lift-curve) · Next: [6.7 Ice, dirt and dents](#67-ice-dirt-and-dents)*

## 6.7 Ice, dirt and dents

An aerofoil works because the air follows a smooth curve. The most sensitive part is the front third of the upper side, where the pressure is lowest and the boundary layer is thin.

**Frost, ice and snow** roughen it. The boundary layer gets thick early and separates at a smaller angle. Wind tunnel and flight tests, quoted by the American aviation authority, show that a layer no rougher than medium or coarse sandpaper on the leading edge and upper surface can take away up to 30 percent of the lift and add 40 percent of drag. The weight of the frost is not the problem. The changed shape is.

What this does to our aeroplane: with CL max down from 1.5 to 1.05, the stall speed goes up from 25.8 to 30.9 metres per second. It may roll down the runway, lift off near the ground where flying is easier (page 8.2), and stall a few metres up.

This is why the rule for aircraft is so plain: **the wing has to be clean before take-off.** Not nearly clean.

**In flight** ice grows where drops of water that are colder than freezing hit the leading edges. It changes the shape there, adds weight, blocks the holes of the speed indicator, and unbalances propellers.

**For whoever maintains aircraft:** dents, badly fitted panels, thick paint edges and wrong rivets near the leading edge do the same on a small scale. The nearer to the front and to the top, the more care.

*Back: [6.6 The stall](#66-the-stall) · Next: [6.8 Summary and questions](#68-summary-and-questions)*

## 6.8 Summary and questions

- Angle of attack: between chord line and relative airflow.
- Lift is square to the airflow, drag along it.
- Lift is the answer to air turned downwards. The pressures around the wing are how it arrives. Two views, one lift.
- L = ½ ρ v² S CL. With the square of speed, directly with everything else.
- CL grows evenly with the angle up to about 10 degrees, reaches CL max at the critical angle, then falls.
- A stall depends on the angle alone. The stall speed depends on weight, density, area and load.
- The cure is always a smaller angle of attack.
- Roughness at the leading edge costs much lift.

**Check yourself**

1. A wing of 20 square metres flies at 40 metres per second in air of 1.0 kg per cubic metre with CL = 0.5. How large is its lift?
2. What becomes of the lift if speed rises by 10 percent at the same angle?
3. An aeroplane stalls at 26 metres per second. At what speed does it stall with 21 percent more weight?
4. An aircraft flies level at half the speed. How does its lift coefficient change?
5. Why can a symmetrical aerofoil lift, although both ways round it are equally long?
6. An aircraft falls with its nose level and too little speed. The engine runs at full power. Is it stalled?

**Answers**

1. ½ × 1.0 × 1,600 × 20 × 0.5 = 8,000 newtons.
2. 1.1² = 1.21. It grows by 21 percent.
3. 26 × √1.21 = 28.6 metres per second.
4. It becomes four times as large.
5. At an angle of attack it turns the air downwards. The length of the ways does not matter.
6. If the air meets the wing from below at more than the critical angle, yes. Neither nose position nor engine says anything about it.

*Back: [6.7 Ice, dirt and dents](#67-ice-dirt-and-dents) · Next: [7.1 The drag formula and the two families](course-07-drag.md#71-the-drag-formula-and-the-two-families)*
