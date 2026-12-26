# Chapter 12: Propellers

**What this chapter gives you:** how a propeller makes thrust, what pitch, slip and efficiency are, why blades are twisted, and what a propeller does to the aircraft besides pushing it.

**Pages:** [12.1 Thrust from a stream of air](#121-thrust-from-a-stream-of-air) · [12.2 The blade as a wing](#122-the-blade-as-a-wing) · [12.3 Pitch, slip and efficiency](#123-pitch-slip-and-efficiency) · [12.4 Changing the pitch](#124-changing-the-pitch) · [12.5 What a blade has to bear](#125-what-a-blade-has-to-bear) · [12.6 Turning effects on the aircraft](#126-turning-effects-on-the-aircraft) · [12.7 Tips, blades and nacelles](#127-tips-blades-and-nacelles) · [12.8 Summary and questions](#128-summary-and-questions)

## 12.1 Thrust from a stream of air

Look at a propeller from far away, as a disc that does something to the air passing through it. In front the air comes in, behind it leaves faster. Faster means more momentum, and that takes a force. The air pushes back on the disc: **thrust**.

*Thrust = kilograms of air per second × gain in speed*

**Half and half.** The air does not get faster suddenly at the disc. The disc lowers the pressure in front of it and so draws the air in. Half of the gain in speed comes before the disc, half behind it. As the stream gets faster it gets narrower (continuity).

*Example.* Our propeller, 1.9 metres across, disc area 2.84 square metres. At 50 metres per second it gives 1,500 newtons. The air goes through the disc at 54 metres per second: 1.225 × 2.84 × 54 = 188 kg per second. Behind it is 8 metres per second faster than before. 188 × 8 = 1,500.

> **Picture.** `<airpicture name="disc" slider="speed" from="0" to="60" start="50"></airpicture>`
> *The stream before and behind the disc. The faster the aircraft, the less the stream is squeezed.*

**What does it cost?** Power = thrust × speed *at the disc*: 1,500 × 54 = 81 kilowatts. Useful are only 1,500 × 50 = 75, since the aircraft moves at 50. The rest stays in the air as wind. This loss can't be avoided, not even by a perfect propeller. It gets smaller, the smaller the gain in speed.

**So: much air, a little faster, is better than little air, much faster.** Large propellers that turn slowly are more efficient than small quick ones.

> **Strip.** `<airpicture name="double" if="disc area 2" then="thrust 1.26" held="power, standing still"></airpicture>`
> **Strip.** `<airpicture name="double" if="power 2" then="thrust 1.6" held="disc area, standing still"></airpicture>`

**Standing still,** the same 100 kilowatts give much more thrust than in flight. A perfect disc of this size would make 4,100 newtons, a real propeller about two thirds to three quarters of it. The faster the aircraft moves, the less thrust is left for the same power.

**Common mistake.** "A propeller pulls itself through the air like a screw through wood." Wood stays where it is. Air gives way, and thrust exists only because it does.

*Back: [11.6 Summary and questions](course-11-weight-balance.md#116-summary-and-questions) · Next: [12.2 The blade as a wing](#122-the-blade-as-a-wing)*

## 12.2 The blade as a wing

Now go close. Each small piece of a blade is an aerofoil on a path of its own. This way of looking at it is called **blade element theory**.

**The path is a screw line.** A piece at distance *r* from the hub moves sideways with *2 × π × r × turns per second* and forward with the aircraft. The angle of its path against the plane of the propeller is the **helix angle**.

*tan(helix angle) = airspeed ÷ speed of rotation at that place*

*Example.* 2,400 turns a minute are 40 per second. At 50 metres per second:

| Place on the blade | Speed of rotation, m/s | Helix angle | Blade angle for 4° angle of attack |
|---|---|---|---|
| 0.30 m from the hub | 75 | 34° | 38° |
| 0.60 m | 151 | 18° | 22° |
| 0.95 m, the tip | 239 | 12° | 16° |

**Blade angle** (also *pitch angle*) is the angle between the chord and the plane of rotation. **Angle of attack** is what is left between chord and path:

*Angle of attack = blade angle - helix angle*

**That is why a blade is twisted:** steep near the hub, flat at the tip. Then every part meets the air at the same good angle.

> **Picture.** `<airpicture name="disc" view="blade" slider="place" from="0.2" to="0.95" start="0.6" arrows="rotation,forward,path"></airpicture>`
> *Slide along the blade. The arrows show how it meets the air.*

**Lift and drag of the piece.** Lift stands square to the *path* and drag along it. Turned into the directions of the aircraft, they give **thrust** forwards and **torque resistance** against the rotation. The engine has to overcome the latter.

**What changes the angle of attack in flight?** The faster the aircraft at the same turns, the larger the helix angle and the *smaller* the angle of attack. At some speed nothing is left, and thrust is zero. Faster still, and the air drives the propeller. Standing still, the helix angle is almost nothing and the angle of attack large. The inner part of a coarse blade is then stalled.

**Most of the thrust** comes from the outer half, at about three quarters of the radius, because there it is fast. The last bit at the tip gives little, for the same reason as a wing tip.

*Back: [12.1 Thrust from a stream of air](#121-thrust-from-a-stream-of-air) · Next: [12.3 Pitch, slip and efficiency](#123-pitch-slip-and-efficiency)*

## 12.3 Pitch, slip and efficiency

**Geometric pitch** is how far the propeller would move forward in one turn if the air were solid like butter. It follows from the blade angle:

*Geometric pitch = 2 × π × r × tan(blade angle)*, measured at about three quarters of the radius.

**Effective pitch** is how far it really gets: *airspeed ÷ turns per second*.

**Slip** is the difference, mostly given in percent.

*Example.* Our propeller has a geometric pitch of 1.5 metres. At 40 turns per second it would go 60 metres per second. The aircraft does 50, so the effective pitch is 50 ÷ 40 = 1.25 metres. Slip = 0.25 ÷ 1.5 = 17 percent.

> **Picture.** `<airpicture name="disc" view="screw line" slider="airspeed" from="0" to="60" start="50" readout="slip,efficiency"></airpicture>`
> *Two screw lines, one for the geometric and one for the effective pitch.*

**Slip is not a fault.** Without it the blade would have no angle of attack and make no thrust. Standing still, slip is 100 percent.

**Efficiency** is useful power ÷ shaft power:

*Efficiency = thrust × airspeed ÷ power*

*Example.* 1,500 newtons at 50 metres per second from 100 kilowatts: 75,000 ÷ 100,000 = 0.75. Good propellers reach 0.80 to 0.90 at their best point.

Standing still, efficiency is *zero*, although thrust is greatest. Nothing moves, so no useful work is done. This is no contradiction. The formula just measures something else.

**The advance ratio, J** = airspeed ÷ (turns per second × diameter) is the "angle of attack" of the whole propeller. For each blade angle there is one J where the efficiency is best. *Example:* 50 ÷ (40 × 1.9) = 0.66.

**Fine and coarse pitch**

- **Fine** (small blade angle): turns easily, the engine reaches its full speed at once. Good for take-off and climb. In fast flight the engine would race.
- **Coarse** (large blade angle): takes a big bite. Good for cruise. On take-off the engine is held down and the blade partly stalled.

It is like the gears of a bicycle.

**Turns, diameter and power.** For a given shape at the same J: thrust goes with turns² × diameter⁴, power with turns³ × diameter⁵.

> **Strip.** `<airpicture name="double" if="turns 2" then="thrust 4, power 8" held="diameter, air, standing still"></airpicture>`

*Back: [12.2 The blade as a wing](#122-the-blade-as-a-wing) · Next: [12.4 Changing the pitch](#124-changing-the-pitch)*

## 12.4 Changing the pitch

**Fixed pitch.** Cut from one piece, or with blades set on the ground. Simple, light, cheap. It is right for one speed only, so one buys a "climb propeller" or a "cruise propeller", or something in between.

**Two-position and variable pitch.** The pilot can turn the blades in flight.

**Constant speed.** The pilot sets the number of turns. A **governor** keeps it by turning the blades. If the engine starts to turn faster, for example in a dive, the governor makes the pitch coarser, the load rises, and the turns fall back. In a climb it makes it finer. So the engine always runs at the speed where it gives its best. The usual way to do this is with oil pressure on a piston in the hub, against a spring, a weight or the forces on the blades themselves.

> **Picture.** `<airpicture name="disc" view="governor" slider="airspeed" from="0" to="70" start="30" switch="fixed,constant speed"></airpicture>`
> *The same engine with both. Watch the turns and the angle of attack.*

**Feathering.** If an engine fails, the stream keeps turning the propeller. This **windmilling** brakes as hard as a solid disc and can destroy the engine. So the blades are turned until their edges point into the wind, near 90 degrees. The propeller stops, and the drag almost vanishes. For aircraft with several engines this decides whether they stay up.

**Reverse and beta.** Turn the blades past flat to a *negative* angle, and the propeller pushes forwards while turning the same way as before. This brakes after landing, and lets an aircraft or airship move backwards. A propeller with fixed blades can only be reversed by turning the engine the other way round. It then works badly: its round edge is at the back and its camber on the wrong side.

**Common mistake.** "In reverse the propeller turns backwards." With turning blades it goes on in the same direction.

*Back: [12.3 Pitch, slip and efficiency](#123-pitch-slip-and-efficiency) · Next: [12.5 What a blade has to bear](#125-what-a-blade-has-to-bear)*

## 12.5 What a blade has to bear

Propellers look simple and are among the most heavily loaded parts of an aircraft.

1. **Centrifugal force** tries to tear the blade out of the hub. *Example:* a blade of 4 kg with its centre of gravity 0.5 metres from the axis, at 2,400 turns a minute (251 radians per second): 4 × 251² × 0.5 = 126,000 newtons. That is nearly 13 tonnes, for a blade of four kilograms. It goes with the *square* of the turns: 10 percent too fast is 21 percent more load.
2. **Thrust bending:** thrust bends the tips forwards.
3. **Torque bending:** the resistance of the air bends the blades against the direction of rotation.
4. **Centrifugal twisting:** the masses of the leading and trailing edge want to move into the plane of rotation. This turns the blade towards *fine* pitch.
5. **Aerodynamic twisting:** lift acts ahead of the axis about which the blade turns. This turns it towards *coarse* pitch. It is weaker than the fourth. When windmilling both act towards fine.
6. **Vibration:** all of these change a little during every turn. If their rhythm meets the blade's own, it swings more and more. That is why some engines have forbidden ranges of turns, marked red on the instrument.

> **Picture.** `<airpicture name="disc" view="forces on a blade" switch="1,2,3,4,5"></airpicture>`
> *Five forces, one after the other.*

**What this means for care.** A small nick in the leading edge concentrates the force of tonnes at one point. A crack can start there and grow with every turn. So nicks are filed out into a long, smooth hollow, following the maker's limits, and the same amount is taken off the opposite blade for balance.

**Balance.** The blades must be equal in weight and in pitch, and must run in the same track. An uneven propeller shakes the engine loose.

**Beware of standing propellers.** A magneto that is still live can fire a warm engine when somebody turns the propeller by hand. Treat it as if it could start at any moment.

*Back: [12.4 Changing the pitch](#124-changing-the-pitch) · Next: [12.6 Turning effects on the aircraft](#126-turning-effects-on-the-aircraft)*

## 12.6 Turning effects on the aircraft

Seen from behind, most propellers turn clockwise. The following is for these. For the others, swap left and right.

**1. Torque reaction.** The engine turns the propeller to the right, and so the propeller turns the aircraft to the *left*. (Newton's third law.) *Torque = power ÷ angular speed*. *Example:* 100,000 ÷ 251 = 398 newton-metres. That is like 40 kg on one wing at a distance of one metre. On the ground it presses the left wheel down harder.

**2. Slipstream.** The stream behind the propeller also turns. It winds round the fuselage like a corkscrew and hits the fin from the left. The nose goes *left*. Strong with much power at low speed.

**3. Asymmetric blade effect (P-factor).** When the propeller axis is tilted up against the stream, as in a steep climb, the blade going *down*, on the right, meets the air at a larger angle and somewhat faster than the one going up. It makes more thrust. The pull is off centre to the right, and the nose goes *left*. In level flight the effect is nothing.

**4. Gyroscopic effect.** A fast-turning mass resists being tilted. If you push its axis, it gives way *a quarter turn later in the direction of rotation*. This is called **precession**. If the nose is pushed *down*, as when a tailwheel aircraft lifts its tail, it swings to the *left*. If the nose goes *up*, to the right. It acts only *while* the axis is being turned, and the stronger the faster it is done.

> **Picture.** `<airpicture name="disc" view="turning effects" switch="torque,slipstream,p-factor,gyro" slider="power"></airpicture>`
> *Four causes, and where the nose goes with each.*

**In a take-off all four can act to the left.** So a pilot of such an aircraft keeps some right rudder. Builders help by setting the fin or the engine at a slight angle. These corrections are right for cruise only.

**Two propellers that turn in opposite directions** cancel most of it. They can sit on two engines, or one behind the other on one axis. The rear one then also takes the swirl out of the stream and gains some thrust from it.

**With two engines side by side** something else is added: if one fails, the other turns the aircraft. The longer the arm, the stronger. Below a certain speed the rudder is no longer enough.

*Back: [12.5 What a blade has to bear](#125-what-a-blade-has-to-bear) · Next: [12.7 Tips, blades and nacelles](#127-tips-blades-and-nacelles)*

## 12.7 Tips, blades and nacelles

**Tip speed.** The tip moves on its screw line faster than anything else on the aircraft: √(239² + 50²) = 244 metres per second. That is 0.72 of the speed of sound. Close to it drag rises steeply, efficiency falls and the noise gets terrible. So a large propeller has to turn slowly. Engines often turn faster than is good for it, and a **reduction gear** sits between them.

**How many blades?** Two are light and efficient. To take up more power without a larger diameter or higher tip speed, there is only one way: more blade area. So more or broader blades. Each blade disturbs the next a little, so efficiency falls slightly.

**In front or behind?** A **tractor** propeller sits in front and gets undisturbed air. Its stream then washes over what lies behind and adds drag there. But it also gives control surfaces a flow when the aircraft is slow. A **pusher** sits behind. The aircraft flies in calm air, but the propeller works in the wake of wing or fuselage. Every blade gets a knock when it passes through, which makes noise and wears it.

**Nacelles.** An engine that is not in the fuselage gets a housing of its own, a **nacelle**. It has to do several things:

- **Clean air for the propeller.** On an arm to the side or ahead of the wing it stands clear of the fuselage, with room in front and behind.
- **Low drag.** An engine is a rugged box. A shell with a round nose and a slender tail around it lowers its drag several times over (page 7.2). The strut that carries it is shaped like an aerofoil too. Where they join there is interference drag, so there are fairings.
- **Cooling air,** led through on purpose and let out again smoothly.
- **An arm.** Thrust at a distance from the middle makes a moment. Different thrust left and right turns the aircraft, even without any rudder. Airships use this at low speed. The other side of it is the turning moment when one engine fails.

If a nacelle can be tilted, it can point its thrust up as well as ahead. Then it works as a rotor (chapter 13) or as a propeller, and in every position in between it does a part of both.

> **Picture.** `<airpicture name="flow" switch="bare engine,nacelle,nacelle with strut" speed="50"></airpicture>`
> *Three wakes of different width.*

*Back: [12.6 Turning effects on the aircraft](#126-turning-effects-on-the-aircraft) · Next: [12.8 Summary and questions](#128-summary-and-questions)*

## 12.8 Summary and questions

- Thrust = kg of air per second × gain in speed. Half of the gain comes before the disc.
- Angle of attack = blade angle - helix angle. So blades are twisted.
- Slip = geometric minus effective pitch. It is needed.
- Efficiency = thrust × airspeed ÷ power.
- Fine pitch for take-off, coarse for cruise. A constant-speed propeller does both.
- Feathering stops the braking, reverse pitch brakes on purpose.
- Centrifugal force goes with the square of the turns and is measured in tonnes.
- Torque, slipstream, P-factor and precession turn the nose.

**Check yourself**

1. A propeller moves 200 kg of air per second and makes it 15 metres per second faster. How large is the thrust?
2. Turns go from 2,000 to 2,200 a minute. How much does the centrifugal force on the blades grow?
3. Geometric pitch 1.2 metres, 2,500 turns a minute, airspeed 40. How large is the slip?
4. An aircraft with a fixed propeller dives. What does the engine do, and why?
5. 60 kilowatts at 1,800 turns a minute. What is the torque?
6. An aircraft flies level and fast. Is there a P-factor?

**Answers**

1. 3,000 newtons.
2. 1.1² = 1.21, by 21 percent.
3. 41.7 turns per second × 1.2 = 50. (50 - 40) ÷ 50 = 20 percent.
4. It turns faster. The angle of attack of the blades gets smaller, so there is less resistance.
5. 1,800 ÷ 60 × 2 × 3.14 = 188 radians per second. 60,000 ÷ 188 = 318 newton-metres.
6. Practically none. The axis points along the stream.

*Back: [12.7 Tips, blades and nacelles](#127-tips-blades-and-nacelles) · Next: [13.1 The rotor and the hover](course-13-rotary-wings.md#131-the-rotor-and-the-hover)*
