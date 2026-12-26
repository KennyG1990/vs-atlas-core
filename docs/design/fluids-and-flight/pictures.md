# Pictures

The course has 80 pictures and 51 strips. They are not 131 drawings but **nine kinds with settings**. Each place in the text already carries its exact tag and its caption.

| Kind | Moves | Shows | Settings used | Places |
|---|---|---|---|---|
| `double` | no | One strip: *this ×2, that ×½, while the other stays* | `if`, `then`, `held` | 51 |
| `table` | no | A table. The handbook's own text cannot do any (see below) | `head`, `rows` | 4, and every table in the text |
| `gas` | yes | Dots in a box with a piston, gauges beside it | `hold`, `slider` = piston, temperature, pressure, humidity; `switch`; `speed`; `tub`; `readout` | 8 |
| `column` | yes | Water, mercury or air in layers, with a pointer and gauges | `of`, `slider` = depth, height, temperature; `show`; `switch` | 7 |
| `float` | yes | A body in water or air, with two columns: its weight, and what it displaces | `in`, `slider`, `gas`, `tilt`, `shape`, `ballonets`, `button` | 7 |
| `pipe` | yes | Dots through a pipe that narrows, with upright tubes for the pressure | `slider` = narrow; `tubes` | 2 |
| `flow` | yes | Dots stream past a body | `shape`, `slider` = angle, speed, span, Reynolds number, Mach number; `curve`, `arrows`, `race`, `close`, `view`, `switch` | 16 |
| `disc` | yes | Air through a propeller or rotor, seen from the side, from above or along one blade | `slider`, `lying`, `view`, `ground`, `flapping`, `show`, `switch` | 11 |
| `graph` | slider only | Curves with a dot that follows the slider | `curves`, `slider` | 7 |
| `forces` | yes | A thing with arrows for every push. Their lengths come from the formula on the page | `what`, `slider`, `switch`, `show` | 23 |

## All of them are built

The code is in `src/Course`, one file for each family. `python tests/Course/run.py` paints every picture at the settings listed in `tests/Course/pictures.txt` and compares their figures with the text. A picture that is not in that list makes the check fail, so that nobody forgets to look at it.

Two places changed on the way. "Parts of drag" on page 7.4 is gone, since it could only have shown invented figures. Page 15.1 shows rings of sound instead of the wing near Mach 1, which cannot be worked out here.

## Slider or film?

**A slider** wherever the page says what goes with what. The reader makes the change and sees the answer. That stays longer than a film, and it is honest: the figures come from the formula.
**A film** where the motion itself is the matter: dots past a wing, a gust that swings out.
**Still** for strips and tables.

## Rules

1. **Lengths, speeds and figures come from the formula.** Where something is only drawn, such as swirls after a stall, the word *drawn* stands in the corner.
2. Every moving picture is also a good still one. It is drawn that way into the page first.
3. Never colour alone. Also position, size or a word. Blue and orange, no red against green.
4. No words in it except figures, units and at most five labels. They come from the language file.
5. A click stops and starts it, if it has no slider.

## The race past a wing

![Mock-up](wing-mockup.svg)

The dots are worked out, not drawn by eye. A circle turned into a wing shape (Joukowski's way) gives the exact flow of air without friction. A game can do these few lines of arithmetic for each dot in each frame. At 8 degrees, the dot over the top reaches the trailing edge after 5.0 seconds, the one below after 7.3, and air that meets no wing after 5.6. So the picture itself disproves the "they arrive together" story of page 6.2.

It holds up to the stall. Beyond that the stream is drawn: it comes off the upper side along a set line, swirls are added, and the lift follows the curve of a measured wing.
