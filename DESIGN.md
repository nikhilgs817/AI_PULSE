# Design

The interface in `src/AiPulse/Web`. The earlier window has its own code in `src/AiPulse/*View.cs`.

**Purpose.** Someone looks for two seconds and knows whether the computer is fine. If it is not, one press shows why.

**Colour.** The look AI Pulse always had: deep navy, bordered cards, coloured numbers and violet for what is open or chosen. About 60 percent page and cards, 30 percent text and graphs, 10 percent accent. The values are at the top of `app.css` and match `src/AiPulse/DashboardPalette.cs`.

| | Light | Dark |
|---|---|---|
| Page | `#EDF2FA` | `#0B111C` |
| Cards | `#FFFFFF` | `#121C2B` |
| Borders | `#CCD8E8` | `#26344A` |
| Text | `#2B3D58` | `#C6D1E3` |
| Quiet text | `#435974` | `#91A4BE` |
| Chosen | `#E3D9FF` | `#443477` |
| Good, warning, problem | `#08694F` `#865010` `#AE263F` | `#59DFAE` `#FFBE61` `#FF7187` |

- Green, amber and red mean good, warning and problem, always with a word or a shape.
- A graph line keeps its colour everywhere: cyan for CPU, violet for GPU, orange for heat at its hottest.
- A problem card has one even red border of one pixel. Never a thick or coloured border on one side only, and no coloured stripe beside a log line.

**Type.** Segoe UI Variable, or the font of the system. Digits have equal width. The clock has 24 hours, memory is in GiB.

**Graphs.** Gridlines, both axes, a legend with now, lowest, average and highest, and the events and alerts of that time on every graph. All graphs share one time range and one pointer.

**Surfaces.** Flat cards with a thin border, no empty space beside them: cards of a row share its height, and rows fill the width up to 2560 pixels.

**Movement.** Movement answers a press or shows a real change. The heartbeat line in the header is the one thing that moves by itself: its pace follows the GPU, and it is flat when readings stop. Reduced motion stops all of it.

- The violet mark glides between tabs and menu items. A switch squashes as it flips.
- A button turns into a progress bar, then a tick with a pulse. Destructive buttons are held for one second while the button fills.
- A menu opens from the place you pressed. Search opens out of its icon. The heart that keeps a sensor at the top fills like a liquid.
- Loading shapes have the form of what is coming, and the content is uncovered in their place. A page is uncovered only the first time you open it; what you use often moves least.
- What you press grows into the panel it opens, and everything behind the panel is dimmed. Icons cross over with a blur.
- Every press shows an answer within 400 ms. A row of choices shows the few that are used most, the others are one press away.

**Layout.** Checked at 390, 768, 1440 and 2516 pixels. The menu folds, and becomes a bar at the bottom on a phone. Nothing scrolls sideways except tab rows and that bar.

**Words.** Short sentences, names people use, the unit beside the number. An empty page says what to do next. An error says what happened and how to go on.
