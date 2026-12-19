# Speed test: can the browser keep up?

**Verdict: go.** Rain World's own simulation code runs in a browser on .NET WebAssembly. Compiled ahead of time, it ran as fast there as on desktop .NET, using 1 to 19% of the time available on average. Run the simple way, through the .NET interpreter, it is fast enough for ordinary rooms but too slow for crowded ones.

The game updates 40 times a second, so each tick has 25 ms.

This file holds timings only. It contains no game code and no game files.

## Results

Average milliseconds per tick, for the game update plus the CPU work of preparing sprites. Lower is better, and 25 is the limit. The percentage is how many ticks went over 25 ms.

| Scene | Desktop .NET | Browser, compiled | Browser, interpreter |
| --- | ---: | ---: | ---: |
| Quiet: player only | 0.4 (0%) | 0.3 (0%) | 1.5 (0.1%) |
| 5 lizards | 1.1 (0%) | 0.8 (0%) | 5.1 (0.1%) |
| 4 scavengers and a vulture | 1.6 (0.1%) | 1.2 (0.4%) | 7.3 (2%) |
| 22 creatures fighting | 4.3 (0.2%) | 3.1 (0.2%) | 23.4 (28%) |
| Large flooded room, 23 creatures | 3.7 (0.2%) | 3.3 (0.2%) | 16.9 (4%) |
| Very large room, 22 creatures | 6.8 (0.5%) | 4.7 (0.2%) | 28.2 (58%) |

Each figure is the median of three runs of 600 or 800 ticks. Creatures die or leave as a scene plays out, and not identically in each version, so small differences between columns mean little.

- **Worst case:** the first 100 ticks of the two 22-creature scenes, with everything alive and the code still warming up, averaged 46 and 54 ms in the interpreter and 11 and 12 ms compiled.
- **Hitches:** while a neighbouring room loads, ticks averaged 24 to 68 ms in the interpreter and 12 to 34 ms compiled, not counting one compiled scene with a single 2 ms loading tick. The game normally does this on another thread. The test does it on the main thread in slices of about 10 ms, so smaller slices should help.
- **Startup:** the runtime started in 0.5 to 1.1 seconds. Loading and preparing the first room took up to 2.8 seconds in the interpreter and 0.8 seconds compiled.

### Other modes tried

| Scene | Interpreter | Unity maths compiled, game interpreted | Interpreter in Firefox | Compiled in Firefox |
| --- | ---: | ---: | ---: | ---: |
| 5 lizards | 5.1 | 5.7 | 7.7 | 1.2 |
| 22 creatures fighting | 23.4 | 30.0 | 34.9 | 3.4 |
| Large flooded room | 16.9 | 29.7 | 31.9 | 3.7 |
| Very large room | 28.2 | 36.1 | 42.4 | 5.6 |

- **Compiling only our Unity replacement does not help.** It made busy scenes 19 to 76% slower. The likely reason is the cost of crossing between interpreted and compiled code on huge numbers of tiny vector calls. The gain only comes from compiling the game's own code too.
- **Firefox** was 1.4 to 1.9 times slower than Edge with the interpreter, and nearly level with it when compiled. Its figures are single runs.
- **JIT flags:** asking the runtime to switch off the interpreter's JIT made no clear difference. The test did not confirm that the flags took effect.

## What this means for the plan

1. **Carry on to graphics.** The interpreter is enough to build and test against: a player and several creatures in a normal room leave more than half of each tick free.
2. **Crowded rooms need the compiled version.** This project cannot ship compiled game code, because that would be distributing the game. Each player would have to compile their own copy. A one-time build on the player's PC works: it is what this test did, in 11 minutes on this machine with about 700 MB of free Microsoft tools. Compiling inside the browser would be nicer, but nobody has tried it here.
3. **Threads are not a blocker.** The world and room loaders ran on one thread after small automatic edits to a copy of the player's DLLs.

## What was measured

- The real game code from v1.11.8: player physics with scripted running and jumping, creature AI and pathfinding, water, room updates, world loading, and sprite positioning.
- **Scenes:** SU_A22 (48 by 35 tiles, close to the game's median room of 54 by 37), SL_F01 (210 by 78, flooded) and LF_J01 (276 by 78).
- **Machine:** Intel Core i7-8700 (2017, 6 cores), 32 GB of memory, Windows 10, Edge 159, Firefox 162, .NET 10.0.16 in the browser and 10.0.12 on the desktop.

## What was not measured

- **Drawing.** No meshes were sent to a graphics card and no shaders ran. That cost comes on top of these numbers.
- **Sound, saving and menus.**
- **Downpour, The Watcher, Remix and mods.** All were off.
- **Slower computers.** A laptop at half this speed would double every figure.
- **One crash to look into.** One run with lizards, in the JIT-flags test, stopped on a null reference inside the lizard AI. No other run in the final set crashed, and the cause is unknown.
- **Correctness.** The scenes behave plausibly, with creatures moving, fighting and changing rooms, but results were not compared with the real game. Unity's noise function and some rotations are approximations.

The harness is in [`speed-test/`](../speed-test/README.md).
