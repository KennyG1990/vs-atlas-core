# Chapter 7: Drag

**What this chapter gives you:** where drag comes from, how each kind changes with speed, and why every aircraft has one speed at which it flies with the least effort.

**Pages:** [7.1 The drag formula and the two families](#71-the-drag-formula-and-the-two-families) · [7.2 Form drag and streamlining](#72-form-drag-and-streamlining) · [7.3 Skin friction](#73-skin-friction) · [7.4 Interference, cooling and leaks](#74-interference-cooling-and-leaks) · [7.5 Induced drag](#75-induced-drag) · [7.6 Total drag, and the best speed](#76-total-drag-and-the-best-speed) · [7.7 Falling through air](#77-falling-through-air) · [7.8 Summary and questions](#78-summary-and-questions)

## 7.1 The drag formula and the two families

**Drag** is the part of the air's force that points along the relative airflow, against the motion. The formula is built like that for lift:

*Drag = ½ × ρ × v² × S × CD*

S is an area that must be stated. For wings and whole aircraft it is the wing area. For cars, balls and struts it is the **frontal area**, the shadow the body throws forwards. A drag coefficient is worth nothing without knowing which one was used.

> **Strip.** `<airpicture name="double" if="speed 2" then="drag 4, power 8" held="density, area, drag coefficient"></airpicture>`

**The two families**

1. **Parasite drag** has nothing to do with lift. It comes from pushing a body through air. To it belong **form drag**, **skin friction** and **interference drag**.
2. **Induced drag** is the price of lift. No lift, no induced drag.

Near the speed of sound a third kind joins them, **wave drag** (chapter 15).

> **Picture.** `<airpicture name="table" head="kind,comes from,with twice the speed" rows="form,wake behind the body,4 times;skin friction,rubbing in the boundary layer,nearly 4 times;interference,streams that disturb each other,4 times;induced,making lift,a quarter"></airpicture>`
> *The kinds of drag. The last one goes the other way. Page 7.5 says why.*

**Power.** To overcome drag costs power = drag × speed. If drag goes with the square, power goes with the cube. Twice the speed through the same air takes eight times the power. That is why it is so hard to make a fast aircraft faster, and why slow ones get by with small engines.

*Back: [6.8 Summary and questions](course-06-aerofoil.md#68-summary-and-questions) · Next: [7.2 Form drag and streamlining](#72-form-drag-and-streamlining)*

## 7.2 Form drag and streamlining

Hold a flat board square into the wind. In front the air piles up, and the pressure rises. Behind, it cannot follow round the sharp edges. It separates, and a broad wake of swirls remains, with low pressure. High in front, low behind: the board is pressed backwards. This is **form drag**, also called pressure drag.

**The back matters more than the front.** Put a long, tapering tail behind the board and a rounded nose in front of it. Now the air can close up gently. The pressure behind recovers almost to that in front, and the two cancel. This is called **streamlining**.

| Body, same frontal area | Drag coefficient on frontal area |
|---|---|
| Flat plate across the stream | 1.28 |
| Wedge with its flat side to the wind and its point behind | 1.14 |
| Ball | 0.07 to 0.5, depending on the Reynolds number |
| Bullet | 0.30 |
| Streamlined, like an aerofoil | 0.045 |

> **Picture.** `<airpicture name="flow" switch="board,wedge,ball,drop" speed="40"></airpicture>`
> *The same frontal area four times. Compare the width of the wake with the length of the arrow.*

*Example.* A round wire 10 millimetres thick and 10 metres long has a frontal area of 0.1 square metres. At 40 metres per second, with CD = 1.1: ½ × 1.225 × 1,600 × 0.1 × 1.1 = 108 newtons. A streamlined strut with the *same* frontal area at 0.045 has 4.4. Or the other way round: at equal drag it could be some 24 times as thick as the wire. This is why old biplanes with all their round wires were slow.

**Fineness ratio** is length ÷ greatest thickness. Too short, and the flow separates at the back. Too long, and there is much surface to rub on. In between is an optimum. For the least pressure drag with a given front it lies at about 3. For the most room inside at the least drag, as in fuselages and airships, at about 5 to 6. The wedge in the table shows how little a short, steep taper helps.

**Common mistake.** "A sharp point in front cuts the air." At low speed a round nose is better, because a sharp one lets the flow separate as soon as the air comes from slightly aside. The blunt end belongs in front, the sharp one behind.

*Back: [7.1 The drag formula and the two families](#71-the-drag-formula-and-the-two-families) · Next: [7.3 Skin friction](#73-skin-friction)*

## 7.3 Skin friction

Even a perfectly streamlined body has a boundary layer, and there layers of air rub against each other and against the skin. The sum of this over the whole surface is **skin friction drag**. For a clean aircraft in fast flight it is the largest part of parasite drag.

It depends on

- **the wetted area:** all surface that the air touches, not only the front. A long thin body has much of it.
- **the kind of boundary layer.** A turbulent one rubs several times as much as a laminar one at the same place.
- **roughness.** Rivet heads, seams, dirt and insects that stick up through the lowest layer wake up turbulence early.

**Laminar aerofoils** have their greatest thickness far back, near the middle of the chord. The pressure then keeps falling for a long way, which holds the layer laminar longer. This lowers drag at small angles of attack. The price: the gain is lost as soon as the surface is not very smooth and clean.

**So there is a contest.** Against form drag you want a turbulent layer that sticks well. Against friction you want a laminar one. For blunt bodies the first wins, for slender ones the second.

> **Picture.** `<airpicture name="graph" curves="form drag,skin friction,sum" slider="fineness ratio" from="1" to="10" start="4"></airpicture>`
> *A body with fixed frontal area gets longer. One kind of drag falls, the other grows.*

**What helps:** little surface for the room that is needed, flush rivets, tight seams, clean and polished skin. On a glider, wiping the insects off the leading edge is worth many metres of altitude.

*Back: [7.2 Form drag and streamlining](#72-form-drag-and-streamlining) · Next: [7.4 Interference, cooling and leaks](#74-interference-cooling-and-leaks)*

## 7.4 Interference, cooling and leaks

**Interference drag.** Put a wing and a fuselage together, and their drag is more than the sum of both. In the corner between them two boundary layers meet and grow thick, and two streams that both have to slow down share one narrow channel. The flow separates there first. Cure: smooth rounded transitions, called **fairings**, and joints at right angles rather than sharp ones. Wheels, struts, aerials and engine pods that sit close to each other disturb each other in the same way.

**Cooling drag.** Air led through an engine to cool it loses speed. If it is taken in and let out through well-shaped ducts, it costs little. If it is simply blown into an open engine compartment, it costs much.

**Leaks.** Air that gets through gaps from the high to the low pressure side, for instance at an aileron, costs lift and makes swirls. That is why gaps are sealed.

**Trim drag.** If the tail has to press down to hold the nose up, the wing has to carry this as well. Both cost drag (chapter 11).

**All of it in one number.** The parasite drag of a whole aircraft is often given as the coefficient **CD0**, "zero-lift drag". For our aeroplane 0.03 on 16 square metres. That is the same as a flat plate of 0.03 × 16 ÷ 1.28 = 0.38 square metres held square into the wind. The whole aircraft, with wings, wheels and tail, brakes no more than a board of 60 by 60 centimetres. This is what streamlining can do.

*Back: [7.3 Skin friction](#73-skin-friction) · Next: [7.5 Induced drag](#75-induced-drag)*

## 7.5 Induced drag

A wing makes lift by sending air downwards. At the tips the higher pressure below meets the lower pressure above, and air slips round from below to above. So behind each tip a strong **wing-tip vortex** trails, and between them the whole stream sinks.

**Why this is drag.** Because of the sinking stream the wing flies in air that comes slightly from above. Its lift stands square to *this* air and so leans back a little. The part that points backwards is **induced drag**.

**The same seen as energy.** Air that was at rest is now moving down. Someone has to pay for that energy, in every second. Our aeroplane at 40 metres per second gives 3,850 kg of air 2.55 metres per second: ½ × 3,850 × 2.55² = 12,500 joules each second. 12.5 kilowatts only for being carried.

*CDi = CL² ÷ (π × AR × e)*

**AR** is the **aspect ratio**, span ÷ chord, or span² ÷ area. **e** is an efficiency between 0.7 and 1, depending on how evenly the lift is spread along the span. It would be 1 for a lift that falls off towards the tips in the shape of an ellipse.

> **Strip.** `<airpicture name="double" if="speed 2" then="induced drag 1/4" held="lift, span, density"></airpicture>`
> **Strip.** `<airpicture name="double" if="lift 2" then="induced drag 4" held="speed, span, density"></airpicture>`
> **Strip.** `<airpicture name="double" if="span 2" then="induced drag 1/4" held="lift, speed, density"></airpicture>`

**Why does it fall with speed?** The faster the aircraft, the more air it meets in each second, and the less it has to push each kilogram down.

*Example.* Our aeroplane, AR = 6.25, e = 0.8. At 30 metres per second CL = 1.11. CDi = 1.11² ÷ (3.14 × 6.25 × 0.8) = 0.079. Induced drag = 551 × 16 × 0.079 = 695 newtons. At 60 it is 174.

> **Picture.** `<airpicture name="flow" shape="wing" view="behind" slider="span" from="6" to="20" start="10"></airpicture>`
> *The wing seen from behind, with its two vortices. The lift stays the same, the span changes.*

**Common mistake.** "Induced drag comes from the tip vortices, so a plate at the wing tip gets rid of it." The vortices are a sign of it, not its cause. As long as a wing of limited span makes lift, it has to leave sinking air behind. One can only make it less, mainly by more span.

*Back: [7.4 Interference, cooling and leaks](#74-interference-cooling-and-leaks) · Next: [7.6 Total drag, and the best speed](#76-total-drag-and-the-best-speed)*

## 7.6 Total drag, and the best speed

Add up both families. Parasite drag grows with the square of speed. Induced drag falls with it. The sum has a lowest point.

| Speed, m/s | CL | Parasite, N | Induced, N | Total, N | Lift ÷ drag | Power, kW |
|---|---|---|---|---|---|---|
| 26 | 1.48 | 199 | 925 | 1,124 | 8.7 | 29.2 |
| 30 | 1.11 | 265 | 695 | 959 | 10.2 | 28.8 |
| **38.2** | **0.69** | **429** | **429** | **857** | **11.4** | **32.7** |
| 50 | 0.40 | 735 | 250 | 985 | 10.0 | 49.3 |
| 60 | 0.28 | 1,058 | 174 | 1,232 | 8.0 | 73.9 |

> **Picture.** `<airpicture name="graph" curves="parasite,induced,total" slider="speed" from="25" to="65" start="38"></airpicture>`
> *Our aeroplane at 1,000 kg and sea level. The lowest point lies where the two curves cross.*

**The lowest drag** is where both kinds are equal. There the ratio of lift to drag is best, **L/D max**. For our aeroplane 11.4: it carries 1,000 kg with a push of only 87 kg. At this speed it glides furthest without an engine.

**The lowest power** comes at a lower speed, here about 29 metres per second. Drag is already higher there, but power is drag × speed, and speed counts too. At this speed the least fuel is burned per hour, and it stays up longest.

**On the back side of the curve,** below the speed of least drag, flying *slower* needs *more* thrust. An aircraft that gets slower there has too little thrust to hold its altitude, gets slower still, and sinks. On approach to landing this is a trap.

**The polar** is the curve of CL against CD. A straight line from the origin that just touches it marks the best L/D.

**What L/D means:** gliders reach 30 and more, a large airliner about 17, small aeroplanes 8 to 12, a helicopter as a whole about 4 to 5.

**With more weight** the best speed gets higher, by the root of the weight, but the best L/D stays the same.

*Back: [7.5 Induced drag](#75-induced-drag) · Next: [7.7 Falling through air](#77-falling-through-air)*

## 7.7 Falling through air

A body falls. At first only its weight acts, and it gains 9.81 metres per second each second. As it gets faster, drag grows. When drag has become as large as the weight, nothing is left over, and the speed stays the same. This is the **terminal velocity**.

*½ × ρ × v² × S × CD = weight*, so *v = √(2 × weight ÷ (ρ × S × CD))*

*Example.* A person of 80 kg falls flat, S × CD = 0.7 square metres. v = √(2 × 785 ÷ (1.225 × 0.7)) = 43 metres per second, about 150 kilometres per hour. The same person, now 90 kg with the gear, under a parachute of 50 square metres and CD = 1.5: 4.4 metres per second.

> **Strip.** `<airpicture name="double" if="weight 4" then="terminal velocity 2" held="size, shape, density of air"></airpicture>`
> **Strip.** `<airpicture name="double" if="area 4" then="terminal velocity 1/2" held="weight, shape, density of air"></airpicture>`

**Large and small.** Take a ball twice as wide, of the same material. It has eight times the weight and four times the area, so its terminal velocity is √2 times as high. Small things fall slowly. A mouse survives a fall from any height, a horse does not. Fog drops are so small that they hardly fall at all.

> **Picture.** `<airpicture name="forces" what="falling" slider="weight" from="10" to="200" start="80"></airpicture>`
> *Two arrows, weight and drag. Watch the speed until they are equal.*

**Common mistake.** "Heavy things fall faster." Without air all fall alike. With air, those fall faster that are heavy *for their size and shape*. In thinner air everything falls faster.

*Back: [7.6 Total drag, and the best speed](#76-total-drag-and-the-best-speed) · Next: [7.8 Summary and questions](#78-summary-and-questions)*

## 7.8 Summary and questions

- D = ½ ρ v² S CD. Always say which area is meant.
- Parasite drag = form + skin friction + interference. It grows with the square of speed.
- Form drag comes from the wake. Round in front, tapered behind.
- Induced drag is the price of lift: CDi = CL² ÷ (π AR e). At constant lift it falls with the square of speed.
- Total drag is lowest where both are equal. There L/D is best.
- Lowest power comes at a lower speed than lowest drag.
- Terminal velocity: drag equals weight.

**Check yourself**

1. A sign of 2 square metres with CD = 1.28 stands in a wind of 20 metres per second. How hard is it pushed?
2. And in a wind of 40?
3. Our aeroplane flies at 38.2 metres per second. Both kinds of drag are 429 newtons. How large are they at 76.4?
4. Two wings have the same area and carry the same at the same speed. One has twice the span. How do their induced drags compare?
5. Why does a glider have long narrow wings, while a fast racing aircraft has short ones?
6. A ball and a drop-shaped body have the same frontal area. Which has more skin friction, which more form drag?

**Answers**

1. ½ × 1.225 × 400 × 2 × 1.28 = 627 newtons.
2. Four times as hard: 2,509 newtons.
3. Parasite 4 × 429 = 1,716, induced 429 ÷ 4 = 107. Together 1,823 newtons.
4. The longer one has a quarter.
5. The glider flies slowly, and there induced drag rules. The racer flies fast, where skin friction rules. It wants little surface.
6. The drop has more skin friction, because it has more surface. The ball has much more form drag, and more in total.

*Back: [7.7 Falling through air](#77-falling-through-air) · Next: [8.1 Measures of a wing](course-08-wing.md#81-measures-of-a-wing)*
