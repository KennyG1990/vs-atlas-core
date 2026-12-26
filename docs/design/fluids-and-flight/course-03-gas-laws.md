# Chapter 3: The gas laws

**What this chapter gives you:** how pressure, volume, temperature and density of a gas depend on each other. Everything about the atmosphere and about balloons follows from it.

**Pages:** [3.1 Heat and temperature](#31-heat-and-temperature) · [3.2 Boyle's law: pressure and volume](#32-boyles-law-pressure-and-volume) · [3.3 Charles and Gay-Lussac: temperature](#33-charles-and-gay-lussac-temperature) · [3.4 The general gas law, and density](#34-the-general-gas-law-and-density) · [3.5 Slow and fast changes](#35-slow-and-fast-changes) · [3.6 Summary and questions](#36-summary-and-questions)

## 3.1 Heat and temperature

**Temperature** says how fast the molecules of a thing move on average. **Heat** is the energy that goes over from a warmer thing to a colder one. A bathtub of lukewarm water holds far more heat than a glowing nail, although the nail is much hotter.

**How heat travels.** By **conduction**, from molecule to molecule: a spoon in hot soup. By **convection**, carried along by a fluid that moves: warm air over a stove. By **radiation**, without any material: sunlight. Resting air is a poor conductor, so wool and feathers keep you warm by holding air still.

**The absolute scale.** The slower the molecules, the colder. At -273.15 degrees Celsius there is no heat left to take out. Nothing can be colder. A scale that starts here is called **absolute**. Its unit is the **kelvin**, and its steps are as large as those of Celsius.

*Kelvin = Celsius + 273* (exactly 273.15)

Water freezes at 273 kelvin and boils at 373. A mild day of 15 degrees is 288 kelvin.

**All gas laws need kelvin.** Doubling a temperature makes sense only when it is counted from the true zero. Twice 15 degrees Celsius is not 30. It is 2 × 288 = 576 kelvin, and that is 303 degrees Celsius.

> **Picture.** `<airpicture name="gas" show="thermometer" slider="temperature" from="0" to="600" start="288"></airpicture>`
> *Two scales side by side. The dots slow down towards zero kelvin.*

**How much heat for how much warmth?** That depends on the material. One kilogram of water needs 4,190 joules for one degree, one kilogram of air about 1,005 if it is free to expand. This number is called **specific heat**.

*Heat = mass × specific heat × change in temperature*

*Example.* 1 kg of air from 15 to 100 degrees: 1 × 1,005 × 85 = 85,400 joules.

*Back: [2.8 Summary and questions](course-02-fluids-at-rest.md#28-summary-and-questions) · Next: [3.2 Boyle's law: pressure and volume](#32-boyles-law-pressure-and-volume)*

## 3.2 Boyle's law: pressure and volume

Shut some air into a cylinder with a tight piston. Push the piston in until the air has half its room. The same molecules now meet the walls twice as often, and the pressure doubles.

**For a fixed amount of gas at constant temperature, pressure is inversely proportional to volume.**

*p1 × V1 = p2 × V2*

The small figures mean *before* and *after*. Robert Boyle published this in 1662.

> **Picture.** `<airpicture name="gas" hold="temperature" slider="piston" from="0.25" to="2" start="1" curve="yes"></airpicture>`
> *Push the piston. The product of pressure and volume, below, does not change.*
> **Strip.** `<airpicture name="double" if="pressure 2" then="volume 1/2, density 2" held="temperature and amount of gas"></airpicture>`

*Example 1.* 6 litres of air at 100 kilopascals are pressed into 2 litres. p2 = 100 × 6 ÷ 2 = 300 kilopascals absolute. A gauge would show about 200.

*Example 2.* A diving bell holds 4 cubic metres of air at the surface. At 10.3 metres down the pressure has doubled, and the air takes up 2 cubic metres. At 20.7 metres it is three times, and 1.33 cubic metres are left. On the way up it grows again. A diver who holds their breath while rising feels this in their lungs, and that is why nobody may do it.

**Pressure here is absolute.** From 100 to 200 kilopascals *on the gauge* is not twice. It is from 201 to 301.

**Common mistake.** Using Boyle's law for a quick push. Quickly squeezed, air gets hot, as every bicycle pump shows. Then the temperature is not constant, and the pressure rises more than Boyle says. Page 3.5 has the details. The law holds for slow changes, or once everything has cooled again.

*Back: [3.1 Heat and temperature](#31-heat-and-temperature) · Next: [3.3 Charles and Gay-Lussac: temperature](#33-charles-and-gay-lussac-temperature)*

## 3.3 Charles and Gay-Lussac: temperature

Now warm the gas. There are two cases, and which law you need depends on the lid.

**The lid can move.** The pressure stays the same, because the lid always weighs the same. The warmer gas needs more room.

**For a fixed amount of gas at constant pressure, volume is directly proportional to absolute temperature.** This is the law of Jacques Charles, from about 1787.

*V1 ÷ T1 = V2 ÷ T2*

*Example.* 3 cubic metres of air at 10 degrees are warmed to 60 at the same pressure. V2 = 3 × 333 ÷ 283 = 3.53 cubic metres.

**The lid is fixed.** The volume cannot grow. The faster molecules hit harder and more often.

**For a fixed amount of gas at constant volume, pressure is directly proportional to absolute temperature.** This is named after Joseph Louis Gay-Lussac, who worked on it in the early 1800s.

*p1 ÷ T1 = p2 ÷ T2*

*Example.* A tyre has 230 kilopascals on the gauge at 20 degrees. After a drive it is at 50. Absolute: 230 + 101 = 331. p2 = 331 × 323 ÷ 293 = 365 absolute, so 264 on the gauge. It has not been pumped up. It is warm.

> **Picture.** `<airpicture name="gas" switch="lid moves,lid fixed" slider="temperature" from="200" to="600" start="288"></airpicture>`
> *The same warming twice. Once the room grows, once the pressure.*
> **Strip.** `<airpicture name="double" if="temperature in kelvin 2" then="volume 2, density 1/2" held="pressure and amount of gas"></airpicture>`
> **Strip.** `<airpicture name="double" if="temperature in kelvin 2" then="pressure 2" held="volume and amount of gas"></airpicture>`

**The open bag.** A bag that is open below belongs to the first case. The air inside is always at the pressure of the air outside. When it is warmed and grows, the part that no longer fits flows out at the mouth. What stays has the same volume but fewer kilograms. That is a hot-air balloon.

**The names.** Books do not agree on who gets which law. In some countries the first is called Gay-Lussac's. What counts is what stays constant.

*Back: [3.2 Boyle's law: pressure and volume](#32-boyles-law-pressure-and-volume) · Next: [3.4 The general gas law, and density](#34-the-general-gas-law-and-density)*

## 3.4 The general gas law, and density

The three laws are three views of one. For a fixed amount of gas:

*p1 × V1 ÷ T1 = p2 × V2 ÷ T2*

This is the **combined gas law**. Set T1 equal to T2, and Boyle's law is left. Set the pressures equal, and it is Charles's.

*Example.* A weather balloon takes along 2 cubic metres of gas from the ground, at 1,013 hectopascals and 15 degrees. At 10,000 metres there are 265 hectopascals and -50 degrees. V2 = 2 × (1,013 ÷ 265) × (223 ÷ 288) = 5.9 cubic metres. The pressure alone would have made it 7.6. The cold took some back.

**With the amount of gas included** it becomes the **ideal gas law**. For one certain gas:

*p × V = m × R × T*

R is the **gas constant** of that gas. For dry air it is 287 joules for each kilogram and kelvin.

**And now density.** Since density is mass ÷ volume, divide both sides by V:

*p = ρ × R × T*, or turned round: *ρ = p ÷ (R × T)*

This is the most useful line of the chapter.

*Example.* Air at sea level, 101,325 pascals and 15 degrees: ρ = 101,325 ÷ (287 × 288) = 1.225 kg per cubic metre.

> **Picture.** `<airpicture name="gas" hold="none" slider="pressure,temperature" readout="density"></airpicture>`
> *Two sliders. Try to double the density in two different ways.*

**Read it as three statements:**

- At constant temperature, density is directly proportional to pressure. Squeezed air is dense air.
- At constant pressure, density is inversely proportional to absolute temperature. **Warm air is less dense than cold air.**
- If both change, both count.

> **Picture.** `<airpicture name="table" head="temperature|density at 101,325 Pa" rows="-20 °C|1.394;0 °C|1.292;15 °C|1.225;30 °C|1.164;50 °C|1.092;100 °C|0.946"></airpicture>`
> *The same air at different temperatures.*

**Other gases.** At the same pressure and temperature, equal volumes of all gases hold the same number of molecules. So a gas of light molecules is a light gas. Hydrogen has 0.085 kg per cubic metre at 15 degrees, helium 0.169, against 1.225 for air.

**Where the law ends.** It treats molecules as points that do not attract each other. Near the temperature where a gas becomes liquid, or when it is squeezed to hundreds of times normal pressure, this fails. For air in flying it is accurate to a fraction of a percent.

*Back: [3.3 Charles and Gay-Lussac: temperature](#33-charles-and-gay-lussac-temperature) · Next: [3.5 Slow and fast changes](#35-slow-and-fast-changes)*

## 3.5 Slow and fast changes

When a gas is squeezed, somebody does work on it, and this energy has to go somewhere.

**Slowly, with time to cool,** it leaves as heat through the walls. The temperature stays the same. This is called an **isothermal** change, and Boyle's law holds.

**Fast, or without contact with anything,** the energy stays in the gas. It gets warmer when squeezed and colder when it expands. This is an **adiabatic** change. The pressure then changes more than with Boyle.

*Example.* Air at 15 degrees is squeezed to half its volume. Slowly: twice the pressure, still 15 degrees. Fast, without losing heat: 2.6 times the pressure and 107 degrees. When it then cools to 15 in the same room, the pressure falls back to twice.

> **Picture.** `<airpicture name="gas" speed="slow,fast" slider="piston" from="0.5" to="1" start="1" readout="temperature"></airpicture>`
> *Push slowly, then fast. The thermometer tells the difference.*

**Where you meet this:**

- A pump gets warm. A diesel engine squeezes air so fast that fuel catches fire in it without a spark.
- Gas that streams out of a bottle gets cold, and ice forms on the valve.
- **Air that rises expands, because there is less pressure higher up, and cools down.** Nobody takes heat from it. It pays for making room. Dry air loses about 1 degree for each 100 metres it climbs. When it has cooled enough, its water vapour becomes droplets, and a cloud appears. That is why clouds have flat undersides, all at about the same altitude.

**Common mistake.** "Rising air cools because it is colder up there." Even in a warm surrounding, air that expands would cool. The surrounding air and the rising air have their own temperatures, and which is warmer decides whether it goes on rising. Page 4.7 comes back to it.

*Back: [3.4 The general gas law, and density](#34-the-general-gas-law-and-density) · Next: [3.6 Summary and questions](#36-summary-and-questions)*

## 3.6 Summary and questions

- Kelvin = Celsius + 273. Gas laws need kelvin and absolute pressure.
- Boyle, temperature held: p × V stays the same. Inverse.
- Charles, pressure held: V ÷ T stays the same. Direct.
- Gay-Lussac, volume held: p ÷ T stays the same. Direct.
- All together: p × V ÷ T stays the same. With mass: p V = m R T.
- Density: ρ = p ÷ (R T). Direct with pressure, inverse with absolute temperature.
- Squeezed fast, a gas gets hot. Expanding fast, it gets cold.

**Check yourself**

1. What is 27 degrees Celsius in kelvin?
2. A gas has 4 cubic metres at 27 degrees. At what temperature does it have 5, if the pressure stays the same?
3. A bottle holds 10 litres at 15,000 kilopascals absolute. How many litres is that at 100, if it stays equally warm?
4. What is the density of air at 90,000 pascals and 0 degrees?
5. The pressure falls by 10 percent and the absolute temperature by 3 percent. By how much does the density change, about?
6. Why does a tyre gauge show more after a fast drive, although no air was added?

**Answers**

1. 300 kelvin.
2. 300 × 5 ÷ 4 = 375 kelvin, 102 degrees Celsius.
3. 10 × 15,000 ÷ 100 = 1,500 litres.
4. 90,000 ÷ (287 × 273) = 1.15 kg per cubic metre.
5. It falls by about 7 percent: 0.90 ÷ 0.97 = 0.93.
6. The air in it is warmer, and its room is fixed. Gay-Lussac.

*Back: [3.5 Slow and fast changes](#35-slow-and-fast-changes) · Next: [4.1 What air is made of](course-04-atmosphere.md#41-what-air-is-made-of)*
