# Chapter 10: Stability and control

**What this chapter gives you:** why some aircraft fly straight by themselves and others fall over, what tail, fin and dihedral do, and how the controls work.

**Pages:** [10.1 Axes, and two kinds of stability](#101-axes-and-two-kinds-of-stability) · [10.2 Longitudinal stability](#102-longitudinal-stability) · [10.3 Lateral stability](#103-lateral-stability) · [10.4 Directional stability](#104-directional-stability) · [10.5 The primary controls](#105-the-primary-controls) · [10.6 Adverse yaw and coordination](#106-adverse-yaw-and-coordination) · [10.7 Trim, balance and flutter](#107-trim-balance-and-flutter) · [10.8 Summary and questions](#108-summary-and-questions)

## 10.1 Axes, and two kinds of stability

**Three axes** go through the centre of gravity, square to each other.

| Axis | Motion about it | Control | Stability is called |
|---|---|---|---|
| **Lateral**, from wing tip to wing tip | **pitch**, nose up and down | elevator | longitudinal |
| **Longitudinal**, from nose to tail | **roll**, wing up and down | ailerons | lateral |
| **Normal**, upright | **yaw**, nose left and right | rudder | directional |

> **Picture.** `<airpicture name="forces" what="axes" slider="pitch,roll,yaw"></airpicture>`
> *Three sliders, three motions.*

The names in the last column confuse everybody at first. "Longitudinal stability" keeps the *long axis* steady, so it is about pitch.

**Stability** is about what happens after a disturbance, when nobody touches the controls.

**Static stability** is the *first* reaction.
- **Positive:** a force arises that pushes back. A marble in a bowl.
- **Neutral:** nothing happens, it stays in the new position. A marble on a table.
- **Negative:** a force arises that pushes it further away. A marble on top of a ball.

**Dynamic stability** is what follows *in time*. A thing that is pushed back can swing past the middle and back again.
- The swings get smaller: dynamically stable.
- They stay the same: neutral.
- They grow: unstable, although each first reaction was right.

What makes swings smaller is **damping**. A tail that moves up and down meets the air at a changed angle, and this brakes its motion.

**Stability has a price.** What holds an aircraft in its position also resists the pilot who wants to change it. A trainer is very stable, a fighter hardly. **Controllability** is how readily an aircraft obeys. **Manoeuvrability** is how sharply it can turn and how much load it bears. The builder has to choose.

*Back: [9.9 Summary and questions](course-09-flight.md#99-summary-and-questions) · Next: [10.2 Longitudinal stability](#102-longitudinal-stability)*

## 10.2 Longitudinal stability

A cambered wing on its own is unstable. If its angle of attack grows, its centre of pressure moves forward and turns the nose up even more (page 6.3). So something has to turn it back.

**The tailplane** is a small wing far behind. A gust lifts the nose. The angle of attack grows at the wing *and* at the tail. The wing wants to turn the nose up further, the tail pushes itself up and so the nose down. The tail is small, but it has a long arm. If its moment is larger, the aircraft is stable.

**The centre of gravity decides.** Think of all the extra lift from a gust, wing and tail together. It acts at one point, the **neutral point**.

- Centre of gravity **ahead** of the neutral point: the extra lift acts behind it and turns the nose down, back to where it was. Stable.
- **At** it: neutral.
- **Behind** it: the nose goes up further by itself. Unstable. No trimming helps.

The distance between the two is the **static margin**, often 5 to 15 percent of the mean chord.

> **Picture.** `<airpicture name="forces" what="gust" slider="centre of gravity" from="0.15" to="0.55" start="0.28"></airpicture>`
> *Move the weight, then press for a gust. The neutral point is at 0.42 of the chord.*

**An arrow is the simplest example.** Weight in front, feathers behind.

**What the tail has to do in steady flight.** The centre of gravity mostly lies ahead of the wing's lift. This turns the nose down, and the tail holds against it by pushing *down*. *Example:* the lift of our aeroplane acts 0.1 metres behind the centre of gravity, the tail 5 metres behind. 1,000 × 0.1 ÷ 5 = 20 kg downwards. The wing has to carry 1,020.

**A good side effect: it holds its speed.** If the aircraft gets slower, the tail gets less air and pushes down less. The nose sinks, and it gets faster again. In this way it swings slowly up and down around its speed, in waves that last from a quarter of a minute in a small aircraft to well over a minute in a large, fast one. This is called a **phugoid**. It dies out by itself or is stopped with a touch of the stick.

**A canard** has its small wing in front. It lifts *up*. It must be built so that it always stalls before the main wing.

**Common mistake.** "The tail holds the aircraft up at the back." In most aircraft it pushes down.

*Back: [10.1 Axes, and two kinds of stability](#101-axes-and-two-kinds-of-stability) · Next: [10.3 Lateral stability](#103-lateral-stability)*

## 10.3 Lateral stability

If an aircraft rolls to one side, nothing pushes it back directly. At first the bank has no effect on the angle of attack of the wings. But the lift now leans, and the aircraft starts to **slip** sideways towards the low wing. This slip is what the following devices use.

**Dihedral.** The wings point slightly upwards, like a flat V. In a slip the air comes a little from the side. It meets the lower wing at a larger angle of attack and the higher one at a smaller. The lower wing lifts more, and the aircraft rolls back. A few degrees are enough.

> **Picture.** `<airpicture name="forces" what="plane from behind" slider="dihedral" from="-5" to="10" start="5"></airpicture>`
> *The slip comes first, then the roll back.*

**Other things that work like dihedral:**

- **A high wing.** In a slip the air is pushed up at the side of the fuselage and meets the root of the lower wing at a larger angle. High-wing aircraft often need no dihedral. Large transports with high wings even have their tips pointing *down* (**anhedral**), to take some of it away.
- **Sweep.** In a slip the leading wing meets the air more squarely than the other and lifts more. About 10 degrees of sweep count like one degree of dihedral.
- **A low centre of gravity,** as with a paraglider or a balloon.

**Damping.** While an aircraft *is rolling*, the wing going down meets the air from below, at a larger angle, and lifts more. So roll brakes itself. Only near the stall this turns round: the wing going down is then stalled more deeply and carries less. This is how a spin begins.

**Common mistake.** "With dihedral the lower wing has more area facing up, therefore it lifts more." The effect of that is tiny. It is the slip that does it.

*Back: [10.2 Longitudinal stability](#102-longitudinal-stability) · Next: [10.4 Directional stability](#104-directional-stability)*

## 10.4 Directional stability

**The fin** is a wing standing upright at the tail. If the nose turns to the side, the fin meets the air at an angle, makes a side force, and with its long arm turns the nose back into the wind. A weathercock does the same.

The part of the fuselage *ahead* of the centre of gravity works against it. A long nose, or an engine far forward, needs a larger fin. At large angles a fin can stall. A long low fin in front of it, called a **dorsal fin**, delays this.

*Sweep* helps too: the wing that comes forward has more drag and is pulled back.

**The two work on each other.** Slip makes roll, and roll makes slip. So lateral and directional stability can't be treated separately.

- **Strong fin, little dihedral: spiral instability.** The aircraft slips into a bank. The fin turns the nose into the slip at once. The outer wing gets faster, lifts more and increases the bank. Slowly it winds itself into a tightening spiral. Most aircraft have a little of this. It is slow and easy to correct, as long as the pilot can see the horizon. In cloud it has cost many lives.
- **Much dihedral, weak fin: Dutch roll.** Nose and wings swing to and fro, one after the other, like a skater. It is unpleasant and, if it grows, dangerous. Many swept-wing jets have an automatic damper that works the rudder against it.

Between the two, a little spiral instability is preferred.

> **Picture.** `<airpicture name="forces" what="plane from behind" slider="fin,dihedral"></airpicture>`
> *Two sliders. Look for a mixture that settles.*

**Airships** have the same question. A long hull wants to turn across the stream. Fins at the stern hold it, and mostly not completely: the helmsman always has to steer a little.

*Back: [10.3 Lateral stability](#103-lateral-stability) · Next: [10.5 The primary controls](#105-the-primary-controls)*

## 10.5 The primary controls

All controls work the same way. A hinged part at the trailing edge changes the camber of a surface and with it its lift.

**The elevator** at the tailplane. Stick back: elevator up. The tail makes more force downwards, the nose rises, the wing's angle of attack grows. So the elevator controls the *angle of attack*, and with it speed. On some aircraft the whole tailplane turns (**stabilator**).

**The ailerons** near the wing tips move in opposite directions. Stick to the left: the left one goes up, the right one down. The right wing lifts more, the left less. The aircraft rolls to the left. As long as the stick is held, it goes on rolling. Bring it to the middle, and the bank stays.

**The rudder** at the fin, moved with the feet. Left pedal: rudder to the left, tail to the right, nose to the left.

> **Picture.** `<airpicture name="forces" what="controls" slider="stick back,stick aside,pedals"></airpicture>`
> *Every movement of stick and pedals, and what moves at the tail and the wings.*

**What makes a control strong**

*Moment = force × arm*, and the force goes with area and dynamic pressure.

> **Strip.** `<airpicture name="double" if="airspeed 2" then="effect of the controls 4" held="deflection"></airpicture>`

So all controls are weak at low speed and strong at high speed. In the stream of a propeller they keep some effect even when standing still.

**Fly-by-wire and power.** On large aircraft hydraulic cylinders move the controls, and artificial springs give the pilot a feeling. On an airship they are huge, because it flies slowly.

**The controls and the stall.** A wing tip that is close to the critical angle may stall when its aileron goes down, since that makes its angle larger. Then this wing drops, just the opposite of what the pilot wanted. Near the stall one keeps the wings level with the rudder and first makes the angle of attack smaller.

*Back: [10.4 Directional stability](#104-directional-stability) · Next: [10.6 Adverse yaw and coordination](#106-adverse-yaw-and-coordination)*

## 10.6 Adverse yaw and coordination

Roll to the left. The right aileron goes down, its wing lifts more, *and so it has more induced drag*. The left has less. The right wing is held back, and the nose swings to the *right*, away from the turn. This is **adverse yaw**.

**Cures**

- **Rudder** in the direction of the roll, at the same time. This is coordination, and every pilot has to learn it.
- **Differential ailerons:** the one going up moves further than the one going down. Its form drag balances the induced drag of the other.
- **Frise ailerons:** the front edge of the one going up sticks out below the wing and adds drag there.
- **Spoilers** instead of ailerons, or together with them: the drag is on the correct side.

> **Picture.** `<airpicture name="forces" what="adverse yaw" switch="plain,differential,Frise,spoiler,with rudder"></airpicture>`
> *The same roll five times. Watch the nose.*

**Every control has a second effect.**

| Control | First effect | Second effect |
|---|---|---|
| Ailerons | roll | adverse yaw, then slip, and by the fin yaw *into* the turn |
| Rudder | yaw | the outer wing gets faster and lifts more: roll in the same direction |
| Elevator | pitch | change of speed |
| Throttle | thrust | pitch, if the thrust line does not go through the centre of gravity, and yaw from the propeller |

Because of the second effect of the rudder, model aircraft without ailerons can fly curves: the rudder yaws, dihedral does the rest.

**How to enter a turn.** Stick and pedal together to one side. When the bank is reached, both back to the middle. Pull a little, since more lift is needed. To come out, the same the other way.

*Back: [10.5 The primary controls](#105-the-primary-controls) · Next: [10.7 Trim, balance and flutter](#107-trim-balance-and-flutter)*

## 10.7 Trim, balance and flutter

**Trim.** In steady flight the pilot should not have to hold the stick by force. A small extra surface at the trailing edge of the control, the **trim tab**, does it. It is moved the *opposite* way: tab down pushes the elevator up. Because it sits at the very end, it has a long arm about the hinge and needs little force. In other aircraft the whole tailplane is turned, or springs are set.

The trimmed state belongs to a certain speed, power and loading. Change one, and it has to be trimmed anew.

**Tabs of other kinds.** A **balance tab** moves against the control by itself and makes it lighter to move. A **servo tab** is the only thing the pilot moves, and the tab moves the control. A **ground-adjustable tab** is a strip of metal bent by the mechanic.

**Aerodynamic balance.** Part of a control surface is placed *ahead* of its hinge. The stream helps it to turn. Too much of it, and the control snatches out of the pilot's hand.

**Mass balance.** Weights ahead of the hinge line bring the control's centre of gravity onto the hinge.

**Why this is vital: flutter.** A wing bends upwards in a gust. A control whose weight lies behind the hinge lags behind and so moves down. This makes more lift, and the wing bends further. On the way back it is the opposite. If the airspeed is high enough, each swing feeds the next, and within seconds the wing or tail can break. This is **flutter**. It is an oscillation in which the structure takes energy out of the stream.

> **Picture.** `<airpicture name="flow" shape="wing with aileron" slider="speed" from="20" to="90" start="30" switch="unbalanced,balanced"></airpicture>`
> *At some speed the swings no longer die out.*

It is prevented by stiffness, by mass balance, by tight hinges and cables, and by never flying faster than allowed. **For mechanics:** a control surface that was repaired or painted has to be balanced again. A few grams of paint behind the hinge count.

**Secondary controls** are all those that do not steer directly: trim, flaps, slats, spoilers and speed brakes (chapter 8).

*Back: [10.6 Adverse yaw and coordination](#106-adverse-yaw-and-coordination) · Next: [10.8 Summary and questions](#108-summary-and-questions)*

## 10.8 Summary and questions

- Pitch about the lateral axis, roll about the longitudinal, yaw about the normal.
- Static stability: the first reaction. Dynamic: what happens in time.
- Longitudinal: the centre of gravity has to be ahead of the neutral point. The tail usually pushes down.
- Lateral: dihedral, high wing and sweep work through the slip.
- Directional: the fin.
- Too much fin: spiral. Too much dihedral: Dutch roll.
- Controls change camber. Their effect goes with the square of airspeed.
- Aileron drag makes adverse yaw. Rudder balances it.
- Mass balance prevents flutter.

**Check yourself**

1. An aircraft returns after a gust, but swings more widely each time. What kind of stability has it?
2. What happens when the centre of gravity moves behind the neutral point?
3. At half the airspeed, how strong are the controls?
4. The lift acts 0.2 metres behind the centre of gravity. The aircraft weighs 1,500 kg, the tail is 6 metres back. How large is the tail force, and which way?
5. In a roll to the right, which way does adverse yaw turn the nose?
6. A mechanic paints an elevator with a thick new coat. What has to be checked?

**Answers**

1. Statically stable, dynamically unstable.
2. It becomes unstable in pitch. Every disturbance grows.
3. A quarter as strong.
4. 1,500 × 0.2 ÷ 6 = 50 kg, downwards.
5. To the left.
6. Its mass balance.

*Back: [10.7 Trim, balance and flutter](#107-trim-balance-and-flutter) · Next: [11.1 Why, and the four words](course-11-weight-balance.md#111-why-and-the-four-words)*
