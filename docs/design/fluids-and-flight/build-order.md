# Build order

**Lane:** Standard. Only the player's own computer, no saved data, nothing on the server, easy to take out.

The text is written. What is left is to get it into the game, to draw, and to let people read it.

| Step | What | Done when |
|---|---|---|
| **1. One page, one picture** | `MovingPicture`, the tag, `float` with a slider, the kinds `double` and `table`, page 2.6 on a tab of its own | It opens twice, scrolls without drawing over the frame, moves while the game is paused, and costs less than 0.5 ms a frame. The special letters show. If the picture fails: [fallback](handbook-engine.md#if-it-does-not-work-out) |
| **2. The whole text** | A script that turns the 17 chapters into pages, language entries, links and a contents page. `check_numbers.py` runs with every build | All 113 pages open, no dead link, no unknown tag. Joining a world takes at most 0.1 seconds longer |
| **3. Check readability** | In the game, chapter by chapter | His corrections are in the chapters |
| **4. The first sixteen pictures** | The list in [Pictures](pictures.md#what-to-build-first) | Each passes check 3 of [the handbook](checks.md#the-handbook) |
| **5. Chapter 16** | After the change to real air: go through its rows in [Checks](checks.md) | Every row has a passing check, or the sentence is changed |
| **6. The other pictures** | Kind by kind, `forces` last | As step 4 |
| **7. Links** | One line at the end of *Building a ship* and *Reading the gauges* | A player finds the course without being told |

Steps 2 and 3 do not wait for the change to real air: only chapter 16 speaks about the game.

## Size

- 17 chapters, 112 pages and a contents page, about 37,000 words. On average 330 words a page, at most about 570
- 51 strips and the tables: two still kinds
- 85 places for moving pictures: seven moving kinds and curves. Sixteen come first
- About ten new checks of the game, one of the handbook

## Risks

| Risk | What helps |
|---|---|
| It is long, and few read all of it | It is meant to be there, not to be read by all. Each chapter opens with what it gives, and the word index leads straight to a page |
| Something in it is wrong | 240 sums checked by script, sources, and a readability check |
| 85 pictures never get finished | The text stands without them. Sixteen first |
| The game changes, and chapter 16 turns wrong | It is the only chapter about the game, with one check for each sentence |
| 113 pages slow down joining, or searching in the handbook | Measured in steps 1 and 2 |
| Other languages | English at first. All text is in the language file, the pictures hold hardly any words |
| Version 1.23 changes the handbook | Only `RichTextComponentBase` and the tag list are used, both open to mods |

## Open questions

1. **Will you read it as somebody who learned this in AME school?** Above all: is anything missing that you would expect, and is anything in there that you would strike?
2. **Is it all right that people with only Real Ropes do not get it?** [Why](owner.md). My advice: yes.
