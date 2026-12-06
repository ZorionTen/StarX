# Design work, not started

## The preload window ("Preparing shaders")

File: `apps/darner/src/preload_ui.rs` (993 lines, Win32 + GDI: `CreateSolidBrush`,
`FillRect`, `DrawTextW`, window class `DarnerPreload`, title `Darner`, icon from the
exe). Strings: `locales/en.json` under `preload.*`. The three steps are
`STEPS` (`preload_ui.rs:43`): the counter files, the pipeline library, the rest.

### What it is now

A plain dark dialog with a green accent: "Preparing shaders", "Step 2 of 3: Building
pipelines (12:54 in this step)", a green progress bar, a count line, a hint, and two
buttons (Quit / Play now). The word "Darner" is in the title bar and in the log path.

### What it should be

1. **ZeeX palette**, the same as the launcher: window `#04070B`, panel `#0C1722`,
   border `#22B8FF`, text `#EDF3FA`, muted `#8AA0B6`, nothing green.
2. **Title `ZeeX`**, the ZX icon (the exe already carries it, `darner.ico`), and no
   "Darner" anywhere in the visible text. (The log *file name* `darner-preload-…`
   comes from the engine; the line may keep it or show only the folder.)
3. **Layout**: the ring on the left, the text column to its right (the text shifts
   right by the ring's width plus a gap). Window roughly 720×360.
   ```
   ┌──────────────────────────────────────────────┐
   │  ◜◝    Preparing shaders                     │
   │ ◟ ◞     Step 2 of 3 · Building pipelines     │
   │  2/3    12:54 in this step                    │
   │         ▓▓▓▓▓▓▓▓░░░░░░░░  26,200 / 66,442    │
   │         about 20 min left                    │
   │         [ Quit ]            [ Play now ]     │
   └──────────────────────────────────────────────┘
   ```
4. **Circular progress on the left**, one ring split into **three arcs with the
   weights 1/4, 1/4, 1/2** — 90°, 90°, 180° — one per step, in order. The track is
   dim (`#12283A`), a finished step's arc is solid `#22B8FF`, the current step's arc
   fills as it progresses, the third (largest) arc is the pipeline build. The step
   number or the overall percentage in the middle of the ring.
5. **The linear bar and the ring both use the GTA 6 gradient**, the one from the
   ZX icon: blue `#2B4BF2` → violet `#8A2BE2` → magenta `#FF2E8A`, left to right for
   the bar, along the arc for the ring. GDI has no gradient brush here: draw the bar
   as ~80 one-pixel slices, and the arcs as short segments whose colour walks the
   same stops.
6. **Buttons** themed like the launcher: Quit = outline, Play now = the gradient with
   dark text. Keep both labels and their behaviour (`Control::Quit` / `Control::Play`).

### Not to change

The progress parsing (`note`, `count_of`, `time_left`, `activity_line`), the
"Play now keeps what is built" hint, the 60 s still timer, the resume/partial logic,
and the log path line. This is a repaint, not a rewrite of the window's state.

### Why it is worth doing

This is the first window a new player sees after each shader rebuild — it currently
looks like a developer tool with a green terminal bar, and it is the only place the
old name is still on screen.
