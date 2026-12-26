# Which mod owns it

**Horizons & Hulls. Text, pictures and tag, all of it.**

| | Atlas Core | **Horizons & Hulls** | A mod of its own |
|---|---|---|---|
| Who sees it | Everybody, also those who only want ropes | Whoever has ships | Whoever finds and installs it |
| Is chapter 16 true? | Only if ships are there too. It would need two versions | **Always.** Atlas Core is always there with it | Not always |
| Place in the list | Above the game's own starter guide, unless added by code | After the game's guides | Depends on its name |
| Fits the mod | Atlas Core is a library and shows players nothing today | It is the mod about flying | Yes |
| More to look after | No | No | One more mod to publish |

**Nothing has to hide or change.** Only chapter 16 speaks about the game at all, and there everything it needs is present. The course never mentions ropes, winches or other mods that may be missing.

If a second mod ever wants moving pictures, `MovingPicture` moves down into Atlas Core. Tag and pages stay as they are. Not before: sharing code that has one user only costs work.

**What Ken should know:** somebody who installs only Real Ropes does not get the course.

**If it has to be in Atlas Core after all:** the pages are then added by code through `ModSystemSurvivalHandbook.OnInitCustomPages`, after the game's own, and chapter 16 is chosen by whether Horizons & Hulls is loaded.
