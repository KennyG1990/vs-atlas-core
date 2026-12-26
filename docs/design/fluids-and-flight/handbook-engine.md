# How it works in the handbook

Read in the decompiled game, 1.22.7. Nothing was tried in the running game. What still needs a try is marked.

## The answer

**A tag of our own that puts a picture into the page. It moves by placing small ready-made textures anew in every frame, and it can be dragged with the mouse.** The game has everything for it, no patching is needed. Horizons & Hulls already draws its gauges this way.

```
<airpicture name="flow" shape="wing" curve="lift" slider="angle" from="-6" to="22" start="4"></airpicture>
```

## How a page is built

| Step | Where |
|---|---|
| Every `config/handbook/*.json` of every mod becomes a page: `pageCode`, `title`, `text`, `categoryCode` | `GuiDialogSurvivalHandbook.initCustomPages`, `GuiHandbookTextPage` (VSSurvivalMod) |
| At joining a world, the text of **every** page is cut into parts at once and kept | `ModSystemSurvivalHandbook.Event_LevelFinalize`, `GuiHandbookTextPage.Init` |
| The text is VTML. Known tags: `br`, `strong`, `i`, `font` (size, scale, color, opacity, weight, align, lineheight, family), `a href`, `icon` (name or path), `itemstack`, `hk`, `code`, `clear` | `VtmlUtil.Richtextify` (VintagestoryAPI) |
| **Any other tag is looked up in `VtmlUtil.TagConverters`, and mods may add to it** | `VtmlUtilApiAdditions.RegisterVtmlTagConverter`, delegate `Tag2RichTextDelegate` |
| Each part is a `RichTextComponentBase`. It draws once into the page (`ComposeElements`) and is **called again in every frame** (`RenderInteractiveElements(dt, x, y, z)`) | `GuiElementRichtext.ComposeFor`, `GuiElementRichtext.RenderInteractiveElements` |
| It also gets the mouse: `OnMouseDown`, `OnMouseMove`, `OnMouseUp`, counted from the corner of the page | `GuiElementRichtext.OnMouse...` |
| Code can add pages of its own kind too | event `ModSystemSurvivalHandbook.OnInitCustomPages` |

The game does this itself: `SlideshowItemstackTextComponent` counts down with `deltaTime` and shows the next item every second.

The rigging manual uses the simpler way: `RiggingArt.Register` puts drawings into `capi.Gui.Icons.CustomIcons`, and `<icon name="...">` draws one (`IconComponent.ComposeElements`). That happens **once**, into the page. Such a picture is always square and cannot move.

## Our part: `MovingPicture : RichTextComponentBase`

1. **Made:** reads its settings and nothing else. No textures here, since all pages are made at joining a world.
2. **`CalcBounds`:** works out its size, 480 by 220 for most. Every time, because the interface size may have changed.
3. **`ComposeElements`:** draws all that stands still into the page: frame, walls, labels, and the moving things in one good position. It then scrolls for free, and if moving fails there is still a complete picture.
4. **`RenderInteractiveElements`:** puts the moving things on top: dots, arrows, a piston, a wing at its angle. Each is a small texture painted once, then only moved, turned, stretched or tinted. This is `GaugeBoard.Put` in Horizons & Hulls.
5. **Slider or button:** `OnMouseDown` takes hold, `OnMouseMove` changes the value, `OnMouseUp` lets go. The wheel never reaches a part, so it always scrolls the page.
6. **`Dispose`:** throws its textures away, ready to make them again.

A click on a picture without a slider stops it, another click goes on. Some people can't read beside something that moves.

## From these files to the game

The chapters here are the only source of the text. A small script turns them into the handbook, so nothing is ever written twice:

| In the chapter | In the game |
|---|---|
| `## 5.3 Title` | one page: a json file, title *Flight 5.3: Title* |
| `**bold**`, `*italic*`, lists | `<strong>`, `<i>`, lines with a dot |
| `> **Picture.**` and `> **Strip.**` with a tag, and the caption below | the tag and the caption, or nothing if this picture is not built yet |
| A table | `<airpicture name="table" ...>`. **The handbook has no tag for tables** |
| *Back* and *Next* | links to the neighbouring pages |
| All chapters | a contents page with links to each |

**Letters to try in step 1:** ρ, α, μ, π, √, ². They are in the usual fonts of Windows. The game's own English texts do not use them, so it is not proven. If one is missing, the script writes the word instead (*rho*, *root of*). The sign for *proportional* and small lowered figures are not used at all.

## What it costs

- **Closed: nothing.** Open: only the player's own computer, never the server.
- **At joining a world** 113 more texts are cut into parts. Not measured. Limit: 0.1 seconds.
- **Measured for the same method:** the six gauges with their needles and figures take 0.35 ms a frame on a busy PC, and at most 24 ms once, when they are painted ([gauges](https://github.com/KennyG1990/vs-horizons-hulls/blob/ship-parts/docs/design/gauges.md)).
- **Limit for one picture: 0.5 ms a frame, at most 150 moving things.** Not measured yet. Step 1 measures it.
- Painting a whole picture anew in every frame would also work (`IGuiAPI.LoadOrUpdateCairoTexture` overwrites a texture of the same size in place). It is only for what cannot be put together from pieces, such as a curve after the slider moved, and then once per change.

## When the page scrolls

The page is one long texture. Scrolling only changes where it is put (`GuiDialogHandbook.OnNewScrollbarvalueDetailPage`), and the new place is handed to every part in the next frame. What sticks out of the window is cut off by the graphics card (`GuiElementClip`, `RenderAPIBase.PushScissor`). So the picture stays in its place and never draws over the frame.

But the game also calls parts that are scrolled out of sight. Ours looks at `api.Render.ScissorStack.Peek()` and does nothing when it is outside.

## When the game is paused

In single player the handbook pauses the game by default. Then game ticks stop (`ClientMain`: `if (!IsPaused)` stands only before `TriggerGameTick`), but windows are still drawn with the real time between frames (`RenderToDefaultFramebuffer`, `GuiManager.OnRenderFrameGUI`). So pictures count with the `dt` they are given, never with game time or a tick listener.

## Traps

| Trap | What to do |
|---|---|
| **A part is thrown away and then used again.** Opening another page disposes the last one with all its parts (`GuiDialogHandbook.initDetailGui`), but `GuiHandbookTextPage` keeps them for the next time | Make textures when they are first needed, in `RenderInteractiveElements`. Test: open, leave, open again |
| **Order.** Pages are sorted by their full path, mod name first. A mod whose name begins with *a* stands above the game's own starter guide | One more reason for [Horizons & Hulls](owner.md) |
| **Search.** Titles win, and guide pages count more than blocks (`GuiHandbookTextPage.SearchWeightOffset`) | No names of parts in page titles. Checked: none of the 112 has *propeller*, *balloon*, *sail*, *rudder* or *engine* |
| 113 more pages in the *Guides* list | A tab of its own: `categoryCode` in the page file, and its name as `game:handbook-category-...` in our language file. The code allows both. **To try.** In the tab *Everything* they still show, after the game's guides. If that disturbs, a page class of our own can hide them there, but then the search does not find them either |
| An unknown tag shows nothing and says nothing | A check that looks for every tag and every link |
| A dead link does nothing when clicked | The same check |
| Curly brackets in a text make the game report an error (`TranslationService.TryFormat`). `<` and `>` must be `&lt;` and `&gt;` | The same check |
| A tag with the name of one of the game's own adds a second thing instead of replacing it | `airpicture` is new |
| The list of tags is emptied when leaving a world (`ClientMain.Dispose`) | Register in `StartClientSide`, which runs again |
| Uploading a texture outside the main thread stops the game with an error | Everything here is on the main thread anyway |

## If it does not work out

**Fallback:** the same drawing as a still icon, with two or three positions side by side (narrow, narrower, narrowest). The drawing code is the same, since step 3 above needs it anyway. The text is complete without pictures.
