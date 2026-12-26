# Chapter 11: Weight and balance

**What this chapter gives you:** how to find the total weight and the centre of gravity of anything that flies, what happens when either is wrong, and how to put it right.

**Pages:** [11.1 Why, and the four words](#111-why-and-the-four-words) · [11.2 A worked example](#112-a-worked-example) · [11.3 Moving, adding and taking away](#113-moving-adding-and-taking-away) · [11.4 Limits, and why they are there](#114-limits-and-why-they-are-there) · [11.5 Weighing an aircraft](#115-weighing-an-aircraft) · [11.6 Summary and questions](#116-summary-and-questions)

## 11.1 Why, and the four words

Two questions are asked before every flight. **Is it too heavy? Is the weight in the right place?** An aircraft can be well below its greatest weight and still be impossible to fly, because everything lies at the back. No instrument aboard shows this. It has to be calculated on the ground.

**Too heavy:** higher stall speed, longer take-off, poor climb, lower ceiling, less strength in reserve (chapter 9).
**Wrong place:** unstable, or not controllable (chapter 10).

**Four words are enough.**

- **Datum:** an imagined upright plane from which all distances are measured. The builder chooses it, often at the nose or at the firewall. Where it lies does not matter, as long as everybody uses the same.
- **Arm:** the horizontal distance from the datum to the thing, in metres. Behind it is positive, ahead of it negative.
- **Moment:** weight × arm. It is given here in kilogram-metres. Since g is the same for everything, it can be left out.
- **Centre of gravity, CG:** the point at which it would balance.

*CG = sum of all moments ÷ sum of all weights*

> **Picture.** `<airpicture name="forces" what="beam" slider="weight 1,place 1,weight 2,place 2"></airpicture>`
> *A beam with two weights. The small triangle shows where one support would hold both.*

**Weights with names.** The words differ slightly from country to country.

- **Empty weight:** aircraft with everything built in, oil and the fuel that cannot be used.
- **Useful load:** people, baggage and usable fuel.
- **Take-off weight:** both together.
- **Maximum weight:** what it may weigh at most. There can be separate limits for take-off and landing.

*Back: [10.8 Summary and questions](course-10-stability.md#108-summary-and-questions) · Next: [11.2 A worked example](#112-a-worked-example)*

## 11.2 A worked example

Our aeroplane, with datum at the tip of its nose. The empty weight and its arm are in its papers. The arms of the seats, tank and baggage space are fixed.

| | Weight, kg | Arm, m | Moment, kg m |
|---|---|---|---|
| Empty | 650 | 2.10 | 1,365 |
| Two people in front | 160 | 2.20 | 352 |
| One person behind | 80 | 3.00 | 240 |
| Fuel | 90 | 2.50 | 225 |
| Baggage | 20 | 3.60 | 72 |
| **Total** | **1,000** | | **2,254** |

CG = 2,254 ÷ 1,000 = **2.25 metres** behind the datum.

**Now compare with the limits.** The papers of this aeroplane say: at most 1,000 kg, CG between 2.10 and 2.35 metres. It is exactly at its weight limit, and its balance is good.

> **Picture.** `<airpicture name="graph" curves="cg envelope" slider="front,rear,fuel,baggage" start="160,80,90,20"></airpicture>`
> *Load it yourself. The dot has to stay inside the frame.*

**The method in five steps**

1. List all weights with their arms.
2. Multiply each to get its moment.
3. Add up the weights. Compare with the maximum.
4. Add up the moments and divide by the total weight.
5. Compare the CG with the limits, *for take-off and for landing*, because the fuel will be gone.

*Landing.* 70 kg of fuel have been burned at an arm of 2.50. Weight 930, moment 2,254 - 175 = 2,079. CG = 2.24 metres. It has moved hardly at all, because the tank is close to the CG. This is why tanks are put there.

**A bad loading.** Only the pilot in front, two people of 80 kg behind, 60 kg of baggage, 20 kg of fuel. Total 970 kg, *under* the limit. Moments: 1,365 + 176 + 480 + 50 + 216 = 2,287. CG = 2.36 metres. *Behind* the limit. It must not fly like this, although it is not too heavy.

*Back: [11.1 Why, and the four words](#111-why-and-the-four-words) · Next: [11.3 Moving, adding and taking away](#113-moving-adding-and-taking-away)*

## 11.3 Moving, adding and taking away

Often one wants to know only what a change does. There are short ways.

**Something is moved inside the aircraft.** The total weight stays the same.

*Shift of CG = weight moved × distance moved ÷ total weight*

*Example.* 20 kg of baggage from 3.60 forward to 2.20: 20 × 1.40 ÷ 1,000 = 0.028 metres. The CG goes from 2.254 to 2.226.

> **Strip.** `<airpicture name="double" if="distance moved 2" then="shift of cg 2" held="weight moved, total weight"></airpicture>`
> **Strip.** `<airpicture name="double" if="total weight 2" then="shift of cg 1/2" held="weight moved, distance"></airpicture>`

**Something is added or taken away.** Work with total moments:

*new CG = (old moment ± weight × arm) ÷ (old weight ± weight)*

Added *behind* the CG it moves the CG back, *ahead* of it forward, *at* the CG not at all.

**Ballast.** How much weight has to be put at a certain place, to bring the CG to where one wants it?

*Ballast = total weight × (CG now - CG wanted) ÷ (CG wanted - arm of the ballast)*

*Example.* The CG should go from 2.254 to 2.20. The ballast can be fixed at 0.50 metres. 1,000 × 0.054 ÷ 1.70 = 31.8 kg. The farther from the CG it is, the less is needed. Ballast is dead weight, so one tries moving things first.

**Something hangs below on a rope.** It acts where the rope is tied, not where the load is. If a hook lies straight below the CG, a load on it changes the weight but not the balance. If the hook is one metre behind, the full weight of the load acts there. Therefore cargo hooks sit under the CG.

**Across, not only along.** For helicopters, airships and ships the same sum is done sideways. More fuel in the left wing than in the right one has to be held with the aileron.

*Back: [11.2 A worked example](#112-a-worked-example) · Next: [11.4 Limits, and why they are there](#114-limits-and-why-they-are-there)*

## 11.4 Limits, and why they are there

**The forward limit.** With the CG far forward the aircraft is very stable. But the tail has to push down harder. This has the effect of extra weight:

- higher stall speed, more drag, less range,
- heavy controls, and at low speed the elevator may not be strong enough to raise the nose for landing.

The last point usually sets the limit.

**The aft limit.** With the CG far back the tail has little to do. The aircraft is a bit faster and stalls later. But

- the static margin gets small, the aircraft restless, the controls very light,
- the elevator has less arm to push the nose *down*, so a stall or spin may be impossible to leave.

Behind the neutral point it is no longer flyable. **The aft limit is the more dangerous one.**

> **Picture.** `<airpicture name="forces" what="tail force" slider="centre of gravity" from="2.0" to="2.5" start="2.25"></airpicture>`
> *Move the CG and watch the tail force. The forward side costs lift, the aft side costs stability.*

**In percent of the chord.** Because what counts is the position compared with the wing, the CG is often given in percent of the mean aerodynamic chord, counted from its leading edge.

*% MAC = (CG - leading edge of MAC) ÷ MAC × 100*

*Example.* Leading edge at 1.80, chord 1.60: (2.254 - 1.80) ÷ 1.60 = 28 percent. The limits 2.10 and 2.35 are 19 and 34 percent.

**The envelope.** Plot weight upwards and CG sideways. The permitted region is a figure with corners. Mostly the forward limit moves back for heavy weights. A loading is good if its point lies inside.

**Loose cargo.** What can slide back in a climb moves the CG while flying. This has brought down large aircraft. So everything is tied down.

**Common mistake.** "It is under the maximum weight, so it is fine." Half the question was left out.

*Back: [11.3 Moving, adding and taking away](#113-moving-adding-and-taking-away) · Next: [11.5 Weighing an aircraft](#115-weighing-an-aircraft)*

## 11.5 Weighing an aircraft

The numbers in the papers come from somewhere. After building, painting, larger repairs, and in many countries every few years, an aircraft is **weighed**.

**How it is done**

1. Clean and dry it. Empty the fuel, or fill up completely and subtract it. Make a list of everything that is aboard.
2. Put it into a closed hall. Even light wind on the wings falsifies the result.
3. Set each wheel on a scale and level the aircraft as in flight.
4. Read the scales. Measure the arms of the wheels from the datum.
5. Calculate.

*Example.* The nose wheel at 0.50 metres shows 177 kg, the two main wheels at 2.70 show 236.5 kg each.

| | kg | Arm, m | Moment |
|---|---|---|---|
| Nose wheel | 177 | 0.50 | 88.5 |
| Main wheels | 473 | 2.70 | 1,277.1 |
| **Total** | **650** | | **1,365.6** |

CG empty = 1,365.6 ÷ 650 = 2.10 metres.

> **Picture.** `<airpicture name="forces" what="weighing" slider="centre of gravity" from="1.8" to="2.6" start="2.1"></airpicture>`
> *Three scales. The further back the weight, the less the nose wheel shows.*

If a prop or chock lay on a scale, its weight (the **tare**) has to be taken off.

**Between weighings** every change is written down: a new radio, a different propeller, a repaired skin. Weight, arm and moment are added or subtracted. So the current empty weight is always known. Aircraft tend to get heavier over the years: dirt, paint, forgotten tools.

**It works for anything.** A boat, a balloon's basket, a crane load: weigh it at two or three points, add the moments, and you know where it wants to hang.

*Back: [11.4 Limits, and why they are there](#114-limits-and-why-they-are-there) · Next: [11.6 Summary and questions](#116-summary-and-questions)*

## 11.6 Summary and questions

- Weight × arm = moment. Sum of moments ÷ sum of weights = CG.
- Both have to be checked: total weight *and* CG, for take-off and landing.
- Moving something: shift = weight × distance ÷ total.
- A hanging load acts where it is tied.
- CG too far forward: high stall speed, weak elevator. Too far back: unstable, no way out of a stall.
- An aircraft is weighed on its wheels, level, clean, without wind.

**Check yourself**

1. 500 kg at 2.0 metres and 100 kg at 5.0 metres. Where is the CG?
2. In question 1 the 100 kg are moved to 3.8 metres. How far does the CG move?
3. An aircraft is 50 kg below its limit, with the CG 1 centimetre behind the aft limit. May it fly?
4. Where should a tank be, so that using it up does not change the balance?
5. Two people change seats and the total weight stays the same. Does the CG?
6. A load of 200 kg hangs on a rope 10 metres long, tied exactly under the CG. How far does the CG of the aircraft move along?

**Answers**

1. (1,000 + 500) ÷ 600 = 2.5 metres.
2. 100 × 1.2 ÷ 600 = 0.2 metres forward, to 2.3.
3. No.
4. At the CG.
5. Only if they do not weigh the same and the seats have different arms.
6. Not at all.

*Back: [11.5 Weighing an aircraft](#115-weighing-an-aircraft) · Next: [12.1 Thrust from a stream of air](course-12-propellers.md#121-thrust-from-a-stream-of-air)*
