# Unity rally prototype

One nighttime rally stage with a road-following entity, text pace notes, simple road hazards, and an automatic tunnel finish. The original daytime circuit and single-car Vehicles page are also included.

The rally follows a winding 2.38 km road, 14 m wide, with chicanes, sharp bends and return hairpins. Twenty-four rock clusters, broken fences and mud patches require changes of line. Large distance-based warnings identify the obstruction and the clear side of the road.

Going too far off-road starts a pulsing red 10-second restricted-zone countdown. Returning to the road or shoulder clears it; letting it expire recovers the car without resetting the stage clock or entity chase.

## Open and play

1. Open this folder in Unity Hub with **Unity 6000.3.21f1**.
2. Open `Assets/Scenes/RedeyeCircuit.unity` and press **Play**.
3. Choose **Start → Night rally**. The stage clock and pursuing entity begin with the first gas input.

The road, car, menu, and atmosphere are created at runtime, so the edit-mode scene is intentionally minimal. Choose **Start → Original circuit** for the original track.

## Controls

| Action | Keyboard | Controller |
| --- | --- | --- |
| Accelerate | W / Up arrow | Right trigger |
| Brake / reverse | S / Down arrow | Left trigger |
| Steer | A/D / Left/Right arrows | Left stick |
| Handbrake | Space | South button |
| Pause | Escape | Start |
| Recover onto road | R | |
| Track overview | Tab | |
| Mute | M | |

## Source and validation

Game source and prepared art/audio are under `Assets/Redline`. Project settings and package versions are included. Unity caches, generated builds, local recordings, and downloaded tool dependencies are excluded.

`Tools/Audio` contains the reproducible engine-loop preparation and offline audio checks. `Source.json` beside the prepared WAVs records their source, extraction windows, RPM estimates, and blower separation. Asset preparation uses Python with NumPy and SciPy; the game itself needs no Python installation.

Opt-in player verification modes:

- `--redline-check <output-directory>` checks the car, dashboard, audio, and original circuit.
- `--rally-check <output-directory>` checks the stage start, hazards, fog, pace notes, and tunnel finish.
- `--rally-drive-check <output-directory>` drives the full route using normal throttle/brake/steering and records RPM telemetry.

The checks cover a complete drive of the route, the restricted-zone countdown, road-hazard effects, pause, entity capture and the automatic tunnel finish. Sustained audio was checked across a 91-second acceleration, shift, hold, lift, and reapplication sequence.

The rally requires acknowledging a hard difficulty warning. A road-following entity rapidly crossfades three supplied horror faces, with animated distortion. Its faster pursuit leaves little margin for mistakes.

The top HUD uses plain text. Entity distance grows redder and shakes with proximity; camera shake and continuous low distorted presence audio also increase nearby. Independently fading faces overlap inside emissive red mist. Solid road-obstacle collisions explode the car and end the run.
