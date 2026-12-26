# Chapter 9: Theory of flight

**What this chapter gives you:** how the forces work together in level flight, climbing, gliding and turning, and what weight, altitude and temperature do to an aircraft's performance.

**Pages:** [9.1 Straight and level](#91-straight-and-level) · [9.2 Speed and power in level flight](#92-speed-and-power-in-level-flight) · [9.3 Climbing](#93-climbing) · [9.4 Gliding](#94-gliding) · [9.5 Turning](#95-turning) · [9.6 Load factor and the limits of flight](#96-load-factor-and-the-limits-of-flight) · [9.7 Weight, altitude and temperature](#97-weight-altitude-and-temperature) · [9.8 Taking off and landing](#98-taking-off-and-landing) · [9.9 Summary and questions](#99-summary-and-questions)

## 9.1 Straight and level

Four forces act on an aeroplane in flight:

- **Weight**, straight down, at the centre of gravity.
- **Lift**, square to the airflow.
- **Drag**, along the airflow, backwards.
- **Thrust**, forwards, roughly along the long axis.

**In steady level flight they are balanced in pairs:** lift = weight and thrust = drag. *Steady* is the important word: no change of speed, altitude or direction. The aircraft can be slow or fast, the balance is the same.

> **Picture.** `<airpicture name="forces" what="plane" slider="speed" from="26" to="60" start="50"></airpicture>`
> *Lift and weight stay equal. The angle of attack sets itself. Drag changes, and thrust has to follow.*

**What if the balance is disturbed?** Open the throttle. Thrust is larger than drag, and the aircraft gets faster. Drag grows until it equals thrust again, and it goes on steadily at a higher speed. But with more speed it also has more lift, if the angle stays, and it begins to climb. To stay level the pilot has to lower the nose a little.

**Not only the forces, also the moments have to cancel.** Lift and weight rarely act at the same point, and thrust and drag rarely on the same line. The remaining turning effect is balanced by the tail. In most aircraft the centre of gravity lies ahead of the lift, so weight and lift together turn the nose down, and the tail pushes down. This has a good side: if the engine stops, the nose drops by itself and the aircraft keeps its speed.

**The sizes differ a lot.** Lift and weight of our aeroplane are 9,810 newtons, thrust and drag at 50 metres per second only 985. A tenth. This is the whole advantage of wings: one newton of thrust carries ten newtons of weight.

**Common mistake.** "To fly level, thrust must be larger than drag." Then it would get faster and faster.

*Back: [8.6 Summary and questions](course-08-wing.md#86-summary-and-questions) · Next: [9.2 Speed and power in level flight](#92-speed-and-power-in-level-flight)*

## 9.2 Speed and power in level flight

How much power does level flight take? From the table on page 7.6: 28.8 kilowatts at 30 metres per second, 49.3 at 50, 73.9 at 60. This is the **power required**. An engine with propeller delivers a certain **power available**. Ours gives 100 kilowatts at the shaft, and with an efficiency of 0.75 there are 75 left for the air.

> **Picture.** `<airpicture name="graph" curves="power required,power available" slider="speed" from="25" to="65" start="50"></airpicture>`
> *Where the curves cross, there is nothing left over. That is top speed.*

**Top speed** is where both are equal: here at just over 60 metres per second. To go faster takes much more power. At high speed the power goes nearly with the cube: 10 percent more speed needs about 30 percent more power.

**The gap between the curves** is power to spare. It is used for climbing. It is largest near the speed of least power, at about 29 metres per second, and nothing at top speed.

**Range and endurance**

- **Endurance** is how long an aircraft can stay up. A propeller aircraft burns fuel in proportion to power. So it stays up longest at the speed of *least power*.
- **Range** is how far it gets. What counts is fuel for each kilometre. For a propeller aircraft it is lowest at the speed of *least drag*, best L/D.

*Example.* At 30 metres per second it uses 28.8 kilowatts, at 38 it uses 32.7. For 100 kilometres it flies 3,333 seconds or 2,618, and needs 96 or 86 million joules. The faster flight is the cheaper one.

**Wind** shifts this. Against the wind one should fly somewhat faster than the best speed, with it somewhat slower.

**Two speeds with the same power.** Below the speed of least power the need rises again. So there is a slow and a fast way to fly with one throttle setting. In the slow one, on the back side of the curve, any loss of speed gets worse by itself (page 7.6).

*Back: [9.1 Straight and level](#91-straight-and-level) · Next: [9.3 Climbing](#93-climbing)*

## 9.3 Climbing

**In a steady climb** the flight path points up at an angle. Lift still stands square to the path. Weight still points straight down. Split the weight into two parts: one square to the path, one along it, pointing backwards. So

*Lift = weight × cos(angle)*, a little *less* than the weight.
*Thrust = drag + weight × sin(angle)*

The aircraft climbs because thrust is larger than drag, not because lift is larger than weight. Thrust carries part of the weight up the slope, like somebody pushing a cart up a ramp.

> **Picture.** `<airpicture name="forces" what="plane" slider="climb" from="0" to="90" start="8"></airpicture>`
> *At 90 degrees it stands on its thrust, and the lift is nothing.*

**Angle of climb.** *sin(angle) = (thrust - drag) ÷ weight*. It depends on spare *thrust*. The speed for the steepest climb, **Vx**, is used to get over trees at the end of a field.

**Rate of climb.** *metres per second = spare power ÷ weight*. It depends on spare *power*. The speed for the fastest climb, **Vy**, is a little higher. It is used to gain altitude soon.

*Example.* At 38.2 metres per second thrust is 75,000 ÷ 38.2 = 1,964 newtons and drag 857. sin(angle) = 1,107 ÷ 9,810 = 0.113, so 6.5 degrees. Rate of climb: (75,000 - 32,700) ÷ 9,810 = 4.3 metres per second.

> **Strip.** `<airpicture name="double" if="spare power 2" then="rate of climb 2" held="weight"></airpicture>`

**Weight hurts twice.** It stands below the division line, and it also needs more power for level flight, so less is to spare.

**Ceilings.** Going up, the air gets thinner, the engine weaker and the spare power less. Where the rate of climb has fallen to about half a metre per second is the **service ceiling**. Where it is nothing is the **absolute ceiling**. There one single speed is possible, and no turn.

**Common mistake.** "In a climb lift is larger than weight." Only for a moment, while the path is being bent upwards. After that it is smaller.

*Back: [9.2 Speed and power in level flight](#92-speed-and-power-in-level-flight) · Next: [9.4 Gliding](#94-gliding)*

## 9.4 Gliding

Without thrust three forces are left: weight, lift and drag. They can be in balance only if the path slopes down. Then a part of the weight points along the path and takes the place of thrust. A glider coasts down an endless hill of air.

*tan(glide angle) = drag ÷ lift*

**The glide ratio** says how far it goes for each metre of altitude. It is the same number as L/D.

*Example.* Our aeroplane with the engine stopped: best L/D is 11.4, at 38.2 metres per second. From 1,000 metres it gets 11.4 kilometres far. It sinks at 38.2 ÷ 11.4 = 3.3 metres per second.

> **Picture.** `<airpicture name="forces" what="glider" slider="speed" from="26" to="60" start="38"></airpicture>`
> *Slower or faster than the best speed: both make the path steeper.*
> **Strip.** `<airpicture name="double" if="lift/drag 2" then="distance 2" held="height, no wind"></airpicture>`

**Stretching a glide.** Whoever sees that it will not reach the field is tempted to raise the nose. If the aircraft is already at best speed, this makes it slower, the drag grows, and it comes down *sooner*.

**Weight does not change the distance.** A heavier aircraft has the same best L/D, only at a higher speed. With 1,200 kg it flies 41.8 metres per second and gets just as far, but arrives earlier. Gliders for competitions carry water for this reason: to be faster at the same glide angle. When there are weak thermals, they let it out.

**Wind does.** The ratio holds in the air, and the air moves. Against a wind of 10 metres per second our aeroplane covers only 28.2 over the ground each second and gets 8.4 kilometres far.

**Two speeds again.** Best glide is for distance. A little slower, at the speed of least power, the *sink rate* is lowest: for staying up as long as possible.

*Back: [9.3 Climbing](#93-climbing) · Next: [9.5 Turning](#95-turning)*

## 9.5 Turning

To move in a curve a force must point towards its middle all the time. It is called **centripetal** force. On a road the tyres provide it. In the air it is a part of the lift.

**The aircraft banks.** The lift, still square to the wing, now leans to the side. Its upright part carries the weight. Its sideways part pulls the aircraft round.

- upright: *L × cos(bank) = weight*
- sideways: *L × sin(bank) = mass × v² ÷ radius*

From both: *radius = v² ÷ (g × tan(bank))*

> **Picture.** `<airpicture name="forces" what="plane from behind" slider="bank" from="0" to="75" start="30"></airpicture>`
> *The upright part has to stay as large as the weight. So the lift itself has to grow.*

| Bank, at 40 m/s | Radius, m | Time for a full circle, s |
|---|---|---|
| 15° | 609 | 96 |
| 30° | 282 | 44 |
| 45° | 163 | 26 |
| 60° | 94 | 15 |

> **Strip.** `<airpicture name="double" if="speed 2" then="radius 4" held="bank"></airpicture>`

**Weight does not appear.** A light glider and a heavy airliner at the same speed and bank fly the same circle.

**What the rudder does.** It does not turn the aircraft. It keeps the nose pointing along the path. In a **coordinated** turn the air comes exactly from ahead. Too little rudder, and the aircraft **slips** inwards. Too much, and it **skids** outwards. A ball in a bent glass tube shows it: in the middle is right.

**More lift is needed.** Because only a part of the lift points up, the whole has to be larger. The pilot pulls a little, the angle of attack grows, induced drag grows, and more power is needed to hold speed.

**Common mistake: "Centrifugal force pulls it outwards."** Seen from the ground there is no force outwards. There is only one inwards, and because of it the path curves. In the aircraft you feel pressed into the seat, because your body wants to go straight on and the seat bends its path. Whoever turns along can calculate with an outward "centrifugal force" and get right results, but must not then draw it into the picture seen from the ground.

*Back: [9.4 Gliding](#94-gliding) · Next: [9.6 Load factor and the limits of flight](#96-load-factor-and-the-limits-of-flight)*

## 9.6 Load factor and the limits of flight

*Load factor, n = lift ÷ weight*

In level flight it is 1. In a level turn it is *1 ÷ cos(bank)*.

| Bank | Load factor | Stall speed |
|---|---|---|
| 0° | 1.00 | 25.8 |
| 30° | 1.15 | 27.8 |
| 45° | 1.41 | 30.7 |
| 60° | 2.00 | 36.5 |
| 75° | 3.86 | 50.8 |

At 60 degrees everything aboard weighs twice as much: a person of 80 kg presses into the seat like 160. **The wing has to carry twice as well, so it stalls earlier:**

*Stall speed in a turn = stall speed × √n*

> **Strip.** `<airpicture name="double" if="load factor 4" then="stall speed 2" held="weight, density, CL max"></airpicture>`

A turn is not the only cause. Pulling out of a dive, or a gust from below, raises n too.

**How much can it bear?** Aircraft are built for a certain **limit load factor**. For ordinary small aeroplanes it is 3.8 upwards and about 1.5 downwards. Up to it nothing may bend for good. At one and a half times that, it may break.

**The flight envelope** is a drawing of speed against load factor. It shows where an aircraft may fly.

> **Picture.** `<airpicture name="graph" curves="flight envelope" slider="speed" from="0" to="80" start="40" start2="1"></airpicture>`
> *Left border: it stalls. Upper border: it breaks. Right border: too fast.*

**Manoeuvring speed, VA.** The left and the upper border meet at one point: 25.8 × √3.8 = 50 metres per second. *Below* this speed the wing stalls before it can be overloaded. *Above* it a full pull can break it. In rough air one therefore flies below it.

**Light is not safer here.** With less weight a gust shakes the aircraft harder, and VA is *lower*, because it goes with the root of the weight.

**On the right** is the never-exceed speed. Beyond it parts can begin to flutter (page 10.7).

*Back: [9.5 Turning](#95-turning) · Next: [9.7 Weight, altitude and temperature](#97-weight-altitude-and-temperature)*

## 9.7 Weight, altitude and temperature

**More weight.** Lift has to grow, and speed for the same CL grows with the root. With 20 percent more weight: stall speed, best glide and climb speed all 9.5 percent higher. Take-off run at the same thrust: 44 percent longer, because there is more mass to speed up *and* a higher speed to reach. Climb is much worse.

**Thinner air,** from altitude, from heat or from both: this is density altitude (page 4.6). Three things happen:

1. **The wing** needs more true speed for the same lift, by the root. The indicated speeds stay the same.
2. **The propeller** throws back less air at the same turns.
3. **The engine** gets less air to burn. A piston engine without a compressor loses power about in proportion to density.

*Example.* An airfield at 1,500 metres on a day with 30 degrees. Density 0.972, which is 79 percent of standard. Speed to lift off: 1 ÷ √0.79 = 12 percent higher. Energy to reach it: 26 percent more. Thrust: about 21 percent less. Together the run gets about 1.26 ÷ 0.79 = 1.6 times as long. The climb after it is far flatter.

> **Picture.** `<airpicture name="forces" what="take-off" slider="height,temperature,weight" show="run length"></airpicture>`
> *Three sliders and one runway.*

**High, hot and humid** is the worst combination, **low, cold and dry** the best. None of it can be seen from the cockpit. The aircraft looks the same, and the airspeed indicator shows the usual numbers. Only the end of the runway comes nearer than usual.

**Up high it has advantages too.** Thin air has less drag. The same indicated speed is a higher true speed. An aircraft whose engine can still deliver enough up there travels faster and further for the same fuel. This is why airliners fly at 10,000 metres and more.

> **Strip.** `<airpicture name="double" if="density 1/4" then="true speed 2" held="lift, angle of attack, thrust"></airpicture>`

**Common mistake.** "Humid air carries better." It is thinner (page 4.4).

*Back: [9.6 Load factor and the limits of flight](#96-load-factor-and-the-limits-of-flight) · Next: [9.8 Taking off and landing](#98-taking-off-and-landing)*

## 9.8 Taking off and landing

**Take-off** is a change from rolling to flying. The run gets longer with the *square* of the speed to be reached: *distance = speed² ÷ (2 × acceleration)*.

*Example.* 28 metres per second at 2 m/s²: 784 ÷ 4 = 196 metres.

**Headwind.** The wing needs airspeed, the wheels only groundspeed. Against a wind of 8, only 20 metres per second have to be reached over the ground: 400 ÷ 4 = 100 metres. Half the runway for a good breeze. With the same wind from behind it would be 36² ÷ 4 = 324. That is why one takes off and lands against the wind.

> **Picture.** `<airpicture name="forces" what="take-off" slider="wind" from="-10" to="15" start="0" show="run length"></airpicture>`
> *The same aircraft, the same airspeed, three different runways.*

**The runway** counts too. Grass, snow and mud hold back. Uphill is longer. A wet surface hardly matters on take-off, but a lot when braking.

**Landing** is the opposite: get rid of altitude and speed at the same place. The approach is flown at about 1.3 times the stall speed: enough distance from the stall, not too much energy. With flaps ours stalls at 21.8, so it comes in at 28. Shortly above the ground the pilot raises the nose slowly, the descent flattens, drag rises, and the aircraft settles as the speed runs out. This is the **flare**.

**Ground effect** (page 8.2) reduces drag in the last metres. Coming in too fast, the aircraft floats far down the runway. 10 percent too much speed is 21 percent too much energy.

**Crosswind.** With wind from the side the aircraft has to point a little into it to follow the runway. Just before touching down it is straightened with the rudder, and the wing towards the wind is lowered.

*Back: [9.7 Weight, altitude and temperature](#97-weight-altitude-and-temperature) · Next: [9.9 Summary and questions](#99-summary-and-questions)*

## 9.9 Summary and questions

- Steady level flight: lift = weight, thrust = drag.
- Top speed is where power required equals power available. What is left over below it serves to climb.
- Climb: sin(angle) = (thrust - drag) ÷ weight. Rate = spare power ÷ weight. Lift is slightly less than weight.
- Glide: distance ÷ altitude = L/D. Weight changes the speed, not the distance.
- Turn: the leaning lift pulls it round. Radius = v² ÷ (g tan(bank)).
- n = 1 ÷ cos(bank). Stall speed grows with √n.
- Thin air: higher true speeds, weaker propeller and engine, longer run.
- Wind changes everything that is measured over the ground, and nothing about how the wing works.

**Check yourself**

1. An aircraft of 2,000 kg climbs steadily with 200 kilowatts to spare. What is its rate of climb?
2. A glider with L/D = 40 is 800 metres high. How far does it get in still air?
3. What is the load factor in a level turn with 60 degrees of bank, and by how much does the stall speed rise?
4. Two aircraft fly 60 metres per second with 30 degrees of bank. One weighs three times as much. Who flies the smaller circle?
5. Lift-off speed is 30 metres per second. By what factor does a headwind of 6 shorten the run?
6. Why does an aircraft on a mountain airfield lift off at the usual *indicated* speed?

**Answers**

1. 200,000 ÷ (2,000 × 9.81) = 10.2 metres per second.
2. 32 kilometres.
3. 2. By √2, 41 percent.
4. Neither. Weight does not matter.
5. (24 ÷ 30)² = 0.64. A third shorter.
6. Because the indicator measures dynamic pressure, and lift depends on just that. The true speed is higher.

*Back: [9.8 Taking off and landing](#98-taking-off-and-landing) · Next: [10.1 Axes, and two kinds of stability](course-10-stability.md#101-axes-and-two-kinds-of-stability)*
