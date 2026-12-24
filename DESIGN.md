# Design of the new look

The interface in `src/AiPulse/Web`. The current desktop window has its own palette in `src/AiPulse/DashboardPalette.cs`.

**Purpose.** Someone looks for two seconds and knows whether the computer is fine. If it is not, one press shows why.

**Colour.** 60 percent page, 30 percent cards, text and lines, 10 percent accent at most. The values are at the top of `pulse.css`.

| | Light | Dark |
|---|---|---|
| Page | `#F5F7FA` | `#0D1117` |
| Cards | `#FFFFFF` | `#161B22` |
| Borders and dividers | `#E2E8F0` | `#30363D` |
| Text | `#0F172A` | `#F0F6FC` |
| Quiet text | `#64748B` | `#8B949E` |
| Accent | `#D23F35` | `#D23F35` |

- Red is the only accent: the pill of the open page or tab, the main button, switches that are on and the heartbeat line.
- Charts are grey. Green, amber and red marks mean good, warning and problem, always with a word or a shape.
- The main reading of each page lies on the page itself, without a card. Cards are for the rest and for what you act on. Measured on a 1440 by 900 screen, each page is 58 to 77 percent page colour and 1 to 2 percent red.
- Text has a contrast of at least 4.5 to 1. For that reason quiet text on the light page, outside a card, is a little darker: `#5F6F86`.

**Type.** Red Hat Display for titles and large numbers, Red Hat Text for the rest. Digits have equal width.

**Surfaces.** Flat cards with a thin line. Fields and tracks are pressed in. No card inside a card.

**Movement.** Movement answers a press or shows a real change. The heartbeat line in the header is the one thing that moves by itself: its pace follows the GPU, and it is flat when readings stop. Reduced motion stops all of it.

- The red pill glides between tabs and menu items. A switch squashes as it flips. A main button leans towards the pointer.
- A button turns into a progress bar, then a tick with a pulse. Destructive buttons are held for one second while a ring fills.
- A menu opens from the place you pressed. Search opens out of its icon. The heart that keeps a sensor at the top fills like a liquid.
- Loading shapes have the form of what is coming, and the content is uncovered in their place. A page is uncovered only the first time you open it; what you use often moves least.
- What you press grows into the panel it opens, and everything behind the panel is dimmed. Icons cross over with a blur. Cards lean with the scroll speed, and the edge gives and springs back.
- Every press shows an answer within 400 ms. Targets are at least 44 pixels high. A row of choices shows the few that are used most, the others are one press away.

**Layout.** Checked at 375, 768, 1440 and 2560 pixels. The menu folds, and becomes a bar at the bottom on a phone. Nothing scrolls sideways except tab rows and that bar.

**Words.** Short sentences, names people use, the unit beside the number. An empty page says what to do next. An error says what happened and how to go on.
