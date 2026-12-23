# Design of the new look

The interface in `src/AiPulse/Web`. The current desktop window has its own palette in `src/AiPulse/DashboardPalette.cs`.

**Purpose.** Someone looks for two seconds and knows whether the computer is fine. If it is not, one press shows why.

**Colour.** 60 percent surfaces, 30 percent text and charts, 10 percent accent.

- Dark uses AI Pulse's navy, light uses its white and pale blue. Both are full themes.
- Violet is the only accent: the GPU, the open page and the main button of a panel.
- Slate is for all other data. Green, amber and red mean good, warning and problem, always with a word or a shape.
- No solid coloured panels. Cyan is only in the logo.
- **Settings, Look** also offers the AI Bridge palette, coral and slate.
- Text has a contrast of at least 4.5 to 1.

**Type.** Red Hat Display for titles and large numbers, Red Hat Text for the rest. Digits have equal width.

**Surfaces.** Soft raised cards. Fields and tracks are pressed in. No card inside a card.

**Movement.** One thing moves by itself: the heartbeat line in the header. Its pace follows the GPU, and it is flat when readings stop. Everything else moves only when it opens or is touched. Destructive buttons are held for one second. Reduced motion stops all of it.

**Layout.** Checked at 375, 768, 1440 and 2560 pixels. The menu folds, and becomes a bar at the bottom on a phone. Nothing scrolls sideways except tab rows and that bar.

**Words.** Short sentences, names people use, the unit beside the number. An empty page says what to do next. An error says what happened and how to go on.
